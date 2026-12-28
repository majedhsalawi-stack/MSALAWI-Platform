#!/bin/sh
# Run ONLY through the disposable identity-e2e PostgreSQL container.
# No dump, database content, or credentials are uploaded as artifacts.
set -eu
set -o pipefail
umask 077

source_db=msalawi_identity_e2e
target_db=msalawi_identity_e2e_restore
migrator=msalawi_migrator
if [ "${POSTGRES_DB:-}" != "$source_db" ] || [ "${POSTGRES_USER:-}" != "$migrator" ]; then
    echo 'Refusing to run outside the synthetic identity lab.' >&2
    exit 1
fi
target_exists=$(psql -X -qAt -U "$migrator" -d postgres -v ON_ERROR_STOP=1 \
    -c "SELECT count(*) FROM pg_database WHERE datname='msalawi_identity_e2e_restore'")
if [ "$target_exists" != 0 ]; then
    echo 'Restore target already exists; refusing to overwrite it.' >&2
    exit 1
fi

work=$(mktemp -d /tmp/msalawi-restore.XXXXXX)
created=0
cleanup() {
    if [ "$created" = 1 ]; then
        dropdb -U "$migrator" --if-exists "$target_db" >/dev/null 2>&1 || true
    fi
    rm -rf "$work"
}
trap cleanup EXIT
start=$(date +%s)

# Keep ACLs in the archive. The disposable cluster already has the separately
# provisioned runtime login; role credentials are not part of a pg_dump archive.
pg_dump -U "$migrator" -d "$source_db" --format=custom --no-owner --file="$work/snapshot.dump"
sha256sum "$work/snapshot.dump" > "$work/snapshot.sha256"
sha256sum -c "$work/snapshot.sha256"
createdb -U "$migrator" --template=template0 "$target_db"
created=1
pg_restore -U "$migrator" --exit-on-error --no-owner --dbname="$target_db" "$work/snapshot.dump"

inventory() {
    psql -X -qAt -U "$migrator" -d "$1" -v ON_ERROR_STOP=1 \
        -c "SELECT format('%I.%I',schemaname,tablename) FROM pg_tables WHERE schemaname='public' ORDER BY schemaname,tablename"
}
inventory "$source_db" > "$work/source.tables"
inventory "$target_db" > "$work/restored.tables"
cmp -s "$work/source.tables" "$work/restored.tables" || { echo 'Restored table inventory differs.' >&2; exit 1; }

# Hash canonical rows without printing or writing plaintext row dumps. This
# fixture is quiescent: source changes during the drill intentionally fail it.
fingerprint() {
    db=$1
    while IFS= read -r relation; do
        digest=$(psql -X -qAt -U "$migrator" -d "$db" -v ON_ERROR_STOP=1 \
            -c "SELECT to_jsonb(t)::text FROM $relation t ORDER BY to_jsonb(t)::text COLLATE \"C\"" | sha256sum | cut -d ' ' -f 1)
        printf '%s %s\n' "$relation" "$digest"
    done < "$work/source.tables"
}
fingerprint "$source_db" > "$work/source.fingerprints"
fingerprint "$target_db" > "$work/restored.fingerprints"
cmp -s "$work/source.fingerprints" "$work/restored.fingerprints" || {
    echo 'Restored institutional table content differs.' >&2; exit 1;
}

# Compare normalized ACLs, owners, RLS, exact function definitions/configuration,
# constraints, indexes and application triggers. FK internal trigger OIDs are
# deliberately excluded; FK definitions are compared instead.
security_manifest() {
    psql -X -qAt -U "$migrator" -d "$1" -v ON_ERROR_STOP=1 <<'SQL'
-- PostgreSQL 17 may round-trip these two reviewed legacy VARCHAR[] casts as
-- equivalent per-literal text casts. Accept ONLY the exact known source
-- definitions, mapping them to their exact restored definitions. All other
-- expressions and all other constraints are still compared without changes.
WITH normalized_check(relname,conname,source_def,restored_def) AS (VALUES
    ('platform_audit_events','platform_audit_events_action_check',
     $check$CHECK (action::text = ANY (ARRAY['platform.organization.created'::character varying, 'platform.organization.updated'::character varying, 'platform.organization.status_changed'::character varying]::text[]))$check$,
     $check$CHECK (action::text = ANY (ARRAY['platform.organization.created'::character varying::text, 'platform.organization.updated'::character varying::text, 'platform.organization.status_changed'::character varying::text]))$check$),
    ('platform_permission_grants','platform_permission_grants_permission_check',
     $check$CHECK (permission::text = ANY (ARRAY['platform.organizations.read'::character varying, 'platform.organizations.create'::character varying, 'platform.organizations.update'::character varying, 'platform.organizations.status'::character varying, 'platform.users.read'::character varying, 'platform.users.create'::character varying, 'platform.users.status'::character varying, 'platform.managers.read'::character varying, 'platform.managers.manage'::character varying]::text[]))$check$,
     $check$CHECK (permission::text = ANY (ARRAY['platform.organizations.read'::character varying::text, 'platform.organizations.create'::character varying::text, 'platform.organizations.update'::character varying::text, 'platform.organizations.status'::character varying::text, 'platform.users.read'::character varying::text, 'platform.users.create'::character varying::text, 'platform.users.status'::character varying::text, 'platform.managers.read'::character varying::text, 'platform.managers.manage'::character varying::text]))$check$)
), manifest(entry) AS (
SELECT format('schema|%s|%s|%s',n.nspname,pg_get_userbyid(n.nspowner),
    COALESCE((SELECT string_agg(format('%s:%s:%s:%s',a.grantee,a.grantor,a.privilege_type,a.is_grantable),',' ORDER BY a.grantee,a.grantor,a.privilege_type,a.is_grantable)
        FROM aclexplode(COALESCE(n.nspacl,acldefault('n',n.nspowner))) a),''))
FROM pg_namespace n WHERE n.nspname='public'
UNION ALL
SELECT format('table|%I.%I|%s|%s|%s|%s',n.nspname,c.relname,pg_get_userbyid(c.relowner),c.relrowsecurity,c.relforcerowsecurity,
    COALESCE((SELECT string_agg(format('%s:%s:%s:%s',a.grantee,a.grantor,a.privilege_type,a.is_grantable),',' ORDER BY a.grantee,a.grantor,a.privilege_type,a.is_grantable)
        FROM aclexplode(COALESCE(c.relacl,acldefault('r',c.relowner))) a),''))
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind IN ('r','p')
UNION ALL
SELECT format('function|%I.%I(%s)|%s|%s|%s|%s|%s',n.nspname,p.proname,pg_get_function_identity_arguments(p.oid),
    pg_get_userbyid(p.proowner),p.prosecdef,p.proconfig,pg_get_functiondef(p.oid),
    COALESCE((SELECT string_agg(format('%s:%s:%s:%s',a.grantee,a.grantor,a.privilege_type,a.is_grantable),',' ORDER BY a.grantee,a.grantor,a.privilege_type,a.is_grantable)
        FROM aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) a),''))
FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='public' AND p.prokind IN ('f','p')
UNION ALL
SELECT format('constraint|%I.%I|%s|%s|%s',n.nspname,c.relname,k.conname,k.convalidated,
    CASE WHEN k.contype='c' AND pg_get_constraintdef(k.oid,true)=nc.source_def THEN nc.restored_def ELSE pg_get_constraintdef(k.oid,true) END)
FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
LEFT JOIN normalized_check nc ON nc.relname=c.relname AND nc.conname=k.conname
WHERE n.nspname='public'
UNION ALL
SELECT format('trigger|%I.%I|%s|%s|%s',n.nspname,c.relname,t.tgname,t.tgenabled,pg_get_triggerdef(t.oid,true))
FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname='public' AND NOT t.tgisinternal
UNION ALL
SELECT format('policy|%s|%s|%s|%s|%s|%s|%s|%s',schemaname,tablename,policyname,permissive,roles,cmd,qual,with_check)
FROM pg_policies WHERE schemaname='public'
UNION ALL
SELECT format('index|%s|%s|%s',schemaname,indexname,indexdef) FROM pg_indexes WHERE schemaname='public'

)
SELECT concat_ws('|',split_part(entry,'|',1),split_part(entry,'|',2),
    CASE WHEN split_part(entry,'|',1) IN ('constraint','trigger','policy') THEN split_part(entry,'|',3) END,
    encode(sha256(convert_to(entry,'UTF8')),'hex')) FROM manifest ORDER BY 1;
SQL
}
security_manifest "$source_db" > "$work/source.security"
security_manifest "$target_db" > "$work/restored.security"
cmp -s "$work/source.security" "$work/restored.security" || {
    echo 'Restored security or schema definitions differ (object identifiers and hashes only).' >&2
    diff -u "$work/source.security" "$work/restored.security" >&2 || true
    exit 1;
}

# Independent preflight verifies the migrated/seeded schema without browser installation.
# The full identity-browser run MUST still execute the workflow-specific assertions below.
if [ "${MSALAWI_RESTORE_SCHEMA_PREFLIGHT:-0}" = 1 ]; then
    dropdb -U "$migrator" "$target_db"
    created=0
    echo 'Restore schema preflight passed: table fingerprints and security manifest (synthetic lab only).'
    exit 0
fi

psql -X -q -U "$migrator" -d "$target_db" -v ON_ERROR_STOP=1 <<'SQL'
DO $verify$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261228002200_GovernanceRevisionLinks') THEN
        RAISE EXCEPTION 'Latest migration missing after restore';
    END IF;
    IF NOT EXISTS(SELECT 1 FROM public.organization_approval_requests r
        JOIN public.organization_approval_policies p ON p.tenant_id=r.tenant_id AND p.id=r.policy_id
        WHERE p.code='PILOT-APPROVAL' AND r.state='approved' AND r.revision=3
          AND r.requester_id<>r.reviewer_id AND r.requester_id<>r.approver_id AND r.reviewer_id<>r.approver_id)
        OR (SELECT count(*) FROM public.organization_approval_audit_events WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>7 THEN
        RAISE EXCEPTION 'Approved workflow or journal missing after restore';
    END IF;
    IF NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions r
        JOIN public.organization_governance_meetings m ON m.tenant_id=r.tenant_id AND m.id=r.meeting_id
        JOIN public.organization_governance_bodies b ON b.tenant_id=m.tenant_id AND b.id=m.body_id
        WHERE b.code='PILOT-BOARD' AND m.reference='PILOT-MINUTES' AND r.code='PILOT-RESOLUTION' AND r.progress=100 AND r.revision=2)
        OR (SELECT count(*) FROM public.organization_governance_register_audit WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>4 THEN
        RAISE EXCEPTION 'Restored governance register or ledger missing';
    END IF;
    IF has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','INSERT')
        OR has_function_privilege('msalawi_runtime','public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)','EXECUTE')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_resolutions','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_register_audit','INSERT')
        OR NOT has_function_privilege('msalawi_runtime','public.read_organization_governance_register(text,text,uuid,text,uuid,integer)','EXECUTE')
        OR NOT has_function_privilege('msalawi_runtime','public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid)','EXECUTE')
        OR has_table_privilege('msalawi_runtime','public.organization_approval_requests','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_approval_audit_events','INSERT')
        OR has_table_privilege('msalawi_runtime','public.organization_position_occupancies','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_units','UPDATE')
        OR NOT has_function_privilege('msalawi_runtime','public.read_organization_approval_monitoring(text,text,uuid,text,text,text,integer)','EXECUTE')
        OR NOT has_function_privilege('msalawi_runtime','public.read_organization_executive_summary(text,text,uuid,integer)','EXECUTE') THEN
        RAISE EXCEPTION 'Restored restricted login boundary differs';
    END IF;
    BEGIN
        DELETE FROM public.organization_approval_audit_events WHERE false;
        RAISE EXCEPTION 'Restored journal accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL;
    END;
    BEGIN
        DELETE FROM public.organization_workforce_audit_events WHERE false;
        RAISE EXCEPTION 'Restored workforce journal accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL;
    END;
    BEGIN
        DELETE FROM public.organization_governance_revision_links WHERE false;
        RAISE EXCEPTION 'Restored revision links accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL;
    END;
    BEGIN
        DELETE FROM public.organization_governance_register_audit WHERE false;
        RAISE EXCEPTION 'Restored governance journal accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL;
    END;
    BEGIN
        DELETE FROM public.organization_unit_audit_events WHERE false;
        RAISE EXCEPTION 'Restored structural journal accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL;
    END;
END;
$verify$;
SET ROLE msalawi_runtime;
DO $runtime$
BEGIN
    IF public.read_organization_approval_monitoring('https://identity.msalawi.test:8443/realms/msalawi-e2e',
        '99999999-9999-4999-8999-999999999999','22222222-2222-4222-8222-222222222222',
        'all','all',NULL,0) IS NOT NULL THEN
        RAISE EXCEPTION 'Revoked manager regained access after restore';
    END IF;
    IF public.read_organization_executive_summary('https://identity.msalawi.test:8443/realms/msalawi-e2e',
        '99999999-9999-4999-8999-999999999999','22222222-2222-4222-8222-222222222222',7) IS NOT NULL THEN
        RAISE EXCEPTION 'Revoked manager regained executive access after restore';
    END IF;
    IF public.read_organization_governance_register('https://identity.msalawi.test:8443/realms/msalawi-e2e',
        '99999999-9999-4999-8999-999999999999','22222222-2222-4222-8222-222222222222','bodies',NULL,0) IS NOT NULL THEN
        RAISE EXCEPTION 'Revoked manager regained governance register access after restore';
    END IF;
    BEGIN
        PERFORM count(*) FROM public.organization_approval_requests;
        RAISE EXCEPTION 'Restored runtime gained direct request access';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
END;
$runtime$;
RESET ROLE;
SQL

dropdb -U "$migrator" "$target_db"
created=0
elapsed=$(( $(date +%s) - start ))
table_count=$(wc -l < "$work/source.tables" | tr -d ' ')
echo "Restore drill passed: $table_count table fingerprints, security manifest, append-only triggers, revoked authority; elapsed ${elapsed}s (synthetic lab only)."
# Cleanup happens on every exit; no archived database leaves the isolated container.
