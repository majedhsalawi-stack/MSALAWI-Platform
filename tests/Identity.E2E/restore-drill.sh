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
blocker_pid=
candidate_a_pid=
candidate_b_pid=
cleanup() {
    for child in "$blocker_pid" "$candidate_a_pid" "$candidate_b_pid"; do
        if [ -n "$child" ]; then kill "$child" >/dev/null 2>&1 || true; wait "$child" 2>/dev/null || true; fi
    done
    if [ "$created" = 1 ]; then
        dropdb -U "$migrator" --if-exists "$target_db" >/dev/null 2>&1 || true
    fi
    rm -rf "$work"
}
trap cleanup EXIT
start=$(date +%s)

# Independently seed a revision lineage AFTER the synthetic browser scenario.
# This tenant, issuer, records and race identifiers exist only in this disposable
# lab, so browser scenarios and real data are not changed. A second run on the
# same source intentionally refuses to overwrite the fixture.
psql -X -q -U "$migrator" -d "$source_db" -v ON_ERROR_STOP=1 <<'SQL'
DO $seed_revision$
DECLARE
    t constant uuid:='a2200000-0000-4000-8000-000000000001';
    actor constant uuid:='a2200000-0000-4000-8000-000000000002';
    unit_id constant uuid:='a2200000-0000-4000-8000-000000000003';
    body_id constant uuid:='a2200000-0000-4000-8000-000000000004';
    meeting_id constant uuid:='a2200000-0000-4000-8000-000000000005';
    original_id constant uuid:='a2200000-0000-4000-8000-000000000006';
    manager_role constant uuid:='a0120000-0000-4000-8000-000000000012';
    issuer constant text:='urn:msalawi:synthetic-governance-recovery';
    meeting_day date:=(clock_timestamp() AT TIME ZONE 'UTC')::date-1;
BEGIN
    INSERT INTO public.organizations(id,name_ar,name_en) VALUES(t,'اختبار استعادة التصحيحات','Synthetic revision recovery');
    INSERT INTO public.user_accounts(id,issuer,subject) VALUES(actor,issuer,actor::text);
    INSERT INTO public.organization_memberships(tenant_id,user_id) VALUES(t,actor);
    INSERT INTO public.tenant_roles(tenant_id,id,name) VALUES(t,manager_role,'Institutional manager (system)');
    INSERT INTO public.role_assignments(tenant_id,user_id,role_id) VALUES(t,actor,manager_role);
    INSERT INTO public.organization_units(tenant_id,id,code,name_ar,name_en,unit_type)
        VALUES(t,unit_id,'RECOVERY-UNIT','وحدة تجريبية','Synthetic unit','department');
    IF public.apply_organization_governance_register(issuer,actor::text,t,'body',body_id,NULL,
        jsonb_build_object('code','RECOVERY-BOARD','kind','board','nameAr','مجلس تجريبي','nameEn','Synthetic board'),gen_random_uuid()) IS DISTINCT FROM body_id THEN RAISE EXCEPTION 'Could not prepare revision recovery body'; END IF;
    IF public.apply_organization_governance_register(issuer,actor::text,t,'meeting',meeting_id,NULL,
        jsonb_build_object('code','RECOVERY-MEETING','bodyId',body_id,'date',meeting_day,'title','Synthetic meeting','summary','Synthetic minutes'),gen_random_uuid()) IS DISTINCT FROM meeting_id THEN RAISE EXCEPTION 'Could not prepare revision recovery meeting'; END IF;
    IF public.apply_organization_governance_register(issuer,actor::text,t,'resolution',original_id,NULL,
        jsonb_build_object('code','RECOVERY-ORIGINAL','meetingId',meeting_id,'unitId',unit_id,'date',meeting_day+30,
            'title','Original synthetic decision','summary','Synthetic decision'),gen_random_uuid()) IS DISTINCT FROM original_id THEN RAISE EXCEPTION 'Could not prepare original recovery decision'; END IF;
    IF public.apply_organization_governance_register(issuer,actor::text,t,'progress',original_id,1,
        jsonb_build_object('progress',50,'note','Synthetic original progress'),gen_random_uuid()) IS DISTINCT FROM original_id
    THEN RAISE EXCEPTION 'Could not prepare revision recovery fixture'; END IF;
END;
$seed_revision$;
SQL

# A real concurrent race, not two sequential stale requests. A distinct
# connection holds the same advisory lock as both writers. Confirm that both
# candidate sessions are blocked BEFORE release; one must win and exactly one
# must receive the stale-version SQLSTATE. All output stays in the lab.
PGAPPNAME=msalawi_revision_guard psql -X -qAt -U "$migrator" -d "$source_db" -v ON_ERROR_STOP=1 \
    -c "BEGIN; SELECT pg_advisory_xact_lock(hashtextextended('a2200000-0000-4000-8000-000000000001',0)); SELECT pg_sleep(20); COMMIT;" \
    >"$work/revision-guard.out" 2>"$work/revision-guard.err" &
blocker_pid=$!
attempt=0
while [ "$(psql -X -qAt -U "$migrator" -d "$source_db" -v ON_ERROR_STOP=1 \
    -c "SELECT count(*) FROM pg_stat_activity WHERE application_name='msalawi_revision_guard' AND wait_event='PgSleep'")" != 1 ]; do
    attempt=$((attempt+1))
    [ "$attempt" -lt 50 ] || { echo 'Revision race guard never acquired its lock.' >&2; exit 1; }
    sleep 0.2
done

run_revision_candidate() {
    exec env PGAPPNAME="$1" psql -X -qAt -U "$migrator" -d "$source_db" \
        -v ON_ERROR_STOP=1 -v VERBOSITY=verbose -v candidate="$2" -v code="$3" <<'SQL'
SELECT public.apply_organization_governance_revision('urn:msalawi:synthetic-governance-recovery',
    'a2200000-0000-4000-8000-000000000002','a2200000-0000-4000-8000-000000000001',
    'a2200000-0000-4000-8000-000000000006',:'candidate'::uuid,1,2,'correction',
    jsonb_build_object('code',:'code','meetingId','a2200000-0000-4000-8000-000000000005',
        'unitId','a2200000-0000-4000-8000-000000000003','date',(clock_timestamp() AT TIME ZONE 'UTC')::date+29,
        'title','Corrected synthetic decision','summary','Synthetic correction',
        'externalAuthorityReference','SYNTHETIC-RECOVERY-001','reason','Test competing corrections'),gen_random_uuid());
SQL
}
run_revision_candidate msalawi_revision_candidate_a a2200000-0000-4000-8000-000000000007 RECOVERY-CORRECTION-A \
    >"$work/revision-a.out" 2>"$work/revision-a.err" &
candidate_a_pid=$!
run_revision_candidate msalawi_revision_candidate_b a2200000-0000-4000-8000-000000000008 RECOVERY-CORRECTION-B \
    >"$work/revision-b.out" 2>"$work/revision-b.err" &
candidate_b_pid=$!

attempt=0
while [ "$(psql -X -qAt -U "$migrator" -d "$source_db" -v ON_ERROR_STOP=1 \
    -c "SELECT count(*) FROM pg_stat_activity WHERE application_name IN ('msalawi_revision_candidate_a','msalawi_revision_candidate_b') AND cardinality(pg_blocking_pids(pid))>0")" != 2 ]; do
    attempt=$((attempt+1))
    [ "$attempt" -lt 50 ] || { echo 'Both revision contenders did not overlap behind the lock.' >&2; exit 1; }
    sleep 0.2
done
wait "$blocker_pid"
blocker_pid=
if wait "$candidate_a_pid"; then status_a=0; else status_a=$?; fi
candidate_a_pid=
if wait "$candidate_b_pid"; then status_b=0; else status_b=$?; fi
candidate_b_pid=
if [ "$status_a" = 0 ] && [ "$status_b" = 3 ]; then
    grep -Fxq 'a2200000-0000-4000-8000-000000000007' "$work/revision-a.out"
    grep -Fq '40001:' "$work/revision-b.err"
elif [ "$status_b" = 0 ] && [ "$status_a" = 3 ]; then
    grep -Fxq 'a2200000-0000-4000-8000-000000000008' "$work/revision-b.out"
    grep -Fq '40001:' "$work/revision-a.err"
else
    echo 'Revision race did not yield one committed correction and one stale conflict.' >&2
    exit 1
fi

# Verify the losing record did not persist. Advance the current record, append
# a third version, then revoke the manager before taking the backup.
psql -X -q -U "$migrator" -d "$source_db" -v ON_ERROR_STOP=1 <<'SQL'
DO $finish_revision$
DECLARE
    t constant uuid:='a2200000-0000-4000-8000-000000000001';
    actor constant uuid:='a2200000-0000-4000-8000-000000000002';
    original_id constant uuid:='a2200000-0000-4000-8000-000000000006';
    final_id constant uuid:='a2200000-0000-4000-8000-000000000009';
    issuer constant text:='urn:msalawi:synthetic-governance-recovery';
    winner uuid;
BEGIN
    SELECT new_resolution_id INTO STRICT winner FROM public.organization_governance_revision_links
        WHERE tenant_id=t AND predecessor_id=original_id AND root_resolution_id=original_id
          AND lineage_version=2 AND predecessor_version=2 AND prior_progress=50 AND kind='correction';
    IF winner NOT IN ('a2200000-0000-4000-8000-000000000007','a2200000-0000-4000-8000-000000000008')
        OR (SELECT count(*) FROM public.organization_governance_resolutions WHERE tenant_id=t)<>2
        OR (SELECT count(*) FROM public.organization_governance_register_audit WHERE tenant_id=t)<>5
    THEN RAISE EXCEPTION 'Race left an unexpected record or journal entry'; END IF;
    IF public.apply_organization_governance_register(issuer,actor::text,t,'progress',winner,1,
        jsonb_build_object('progress',30,'note','Synthetic correction progress'),gen_random_uuid()) IS DISTINCT FROM winner
    THEN RAISE EXCEPTION 'Winning correction could not advance'; END IF;
    IF public.apply_organization_governance_revision(issuer,actor::text,t,winner,final_id,2,2,'supersession',
        jsonb_build_object('code','RECOVERY-SUPERSEDING','meetingId','a2200000-0000-4000-8000-000000000005',
            'unitId','a2200000-0000-4000-8000-000000000003','date',(clock_timestamp() AT TIME ZONE 'UTC')::date+29,
            'title','Superseding synthetic decision','summary','Synthetic supersession',
            'externalAuthorityReference','SYNTHETIC-RECOVERY-002','reason','Test history restore'),gen_random_uuid()) IS DISTINCT FROM final_id
    THEN RAISE EXCEPTION 'Third lineage record was not created'; END IF;
    UPDATE public.role_assignments SET active=false WHERE tenant_id=t AND user_id=actor
        AND role_id='a0120000-0000-4000-8000-000000000012';
END;
$finish_revision$;
SQL
echo 'Governance revision race passed: overlapping requests, one correction, one stale conflict; full synthetic lineage seeded.'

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

# This independent verification runs for BOTH preflight and full browser
# restore, before the preflight's early exit. It checks populated revision
# history, not only empty tables or a schema fingerprint.
psql -X -q -U "$migrator" -d "$target_db" -v ON_ERROR_STOP=1 <<'SQL'
DO $revision_restore$
DECLARE
    t constant uuid:='a2200000-0000-4000-8000-000000000001';
    actor constant uuid:='a2200000-0000-4000-8000-000000000002';
    original_id constant uuid:='a2200000-0000-4000-8000-000000000006';
    final_id constant uuid:='a2200000-0000-4000-8000-000000000009';
    issuer constant text:='urn:msalawi:synthetic-governance-recovery';
    winner uuid;
BEGIN
    SELECT new_resolution_id INTO STRICT winner FROM public.organization_governance_revision_links
        WHERE tenant_id=t AND predecessor_id=original_id AND root_resolution_id=original_id
          AND lineage_version=2 AND predecessor_version=2 AND prior_progress=50 AND kind='correction'
          AND actor_id=actor AND external_authority_reference='SYNTHETIC-RECOVERY-001' AND reason='Test competing corrections';
    IF winner NOT IN ('a2200000-0000-4000-8000-000000000007','a2200000-0000-4000-8000-000000000008')
        OR (SELECT count(*) FROM public.organization_governance_revision_links WHERE tenant_id=t)<>2
        OR (SELECT count(*) FROM public.organization_governance_resolutions WHERE tenant_id=t)<>3
        OR (SELECT count(*) FROM public.organization_governance_register_audit WHERE tenant_id=t)<>7
        OR NOT EXISTS(SELECT 1 FROM public.organization_governance_revision_links WHERE tenant_id=t AND predecessor_id=winner
            AND new_resolution_id=final_id AND root_resolution_id=original_id AND lineage_version=3 AND predecessor_version=2
            AND prior_progress=30 AND kind='supersession' AND actor_id=actor
            AND external_authority_reference='SYNTHETIC-RECOVERY-002' AND reason='Test history restore')
        OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=t AND id=original_id AND revision=2 AND progress=50)
        OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=t AND id=winner AND revision=2 AND progress=30)
        OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=t AND id=final_id AND revision=1 AND progress=0)
        OR NOT EXISTS(SELECT 1 FROM public.organization_governance_register_audit WHERE tenant_id=t AND resolution_id=final_id AND action='resolution_recorded')
    THEN RAISE EXCEPTION 'Restored revision data, progress, or audit differs'; END IF;
    IF EXISTS(SELECT 1 FROM public.role_assignments WHERE tenant_id=t AND user_id=actor AND active)
        OR public.read_organization_governance_register(issuer,actor::text,t,'lineage',final_id,0) IS NOT NULL
        OR public.apply_organization_governance_revision(issuer,actor::text,t,final_id,gen_random_uuid(),3,1,'correction',
            jsonb_build_object('code','RECOVERY-REVOKED','meetingId','a2200000-0000-4000-8000-000000000005',
                'unitId','a2200000-0000-4000-8000-000000000003','date',(clock_timestamp() AT TIME ZONE 'UTC')::date+29,
                'title','Denied','summary','Denied','externalAuthorityReference','SYNTHETIC-DENIED','reason','Revoked manager'),gen_random_uuid()) IS NOT NULL
        OR has_function_privilege('msalawi_runtime','public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid)','EXECUTE')
        OR has_function_privilege('msalawi_runtime','public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)','EXECUTE')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','INSERT')
    THEN RAISE EXCEPTION 'Restored revision authority boundary differs'; END IF;
    BEGIN
        UPDATE public.organization_governance_resolutions SET progress=60,revision=3,progress_note='Must be rejected'
            WHERE tenant_id=t AND id=original_id;
        RAISE EXCEPTION 'Restored historical resolution accepted update';
    EXCEPTION WHEN serialization_failure THEN NULL; END;
    BEGIN
        DELETE FROM public.organization_governance_revision_links WHERE tenant_id=t;
        RAISE EXCEPTION 'Restored revision history accepted deletion';
    EXCEPTION WHEN SQLSTATE '55000' THEN NULL; END;
END;
$revision_restore$;
SQL
echo 'Populated governance revision restore passed: original, correction, supersession, progress, audit, revocation and immutable history.'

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
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261228002400_GovernanceRevisionPreparation') THEN
        RAISE EXCEPTION 'Latest migration missing after restore';
    END IF;
    IF NOT EXISTS(SELECT 1 FROM public.organization_approval_requests r
        JOIN public.organization_approval_policies p ON p.tenant_id=r.tenant_id AND p.id=r.policy_id
        WHERE p.code='PILOT-APPROVAL' AND r.state='approved' AND r.revision=3
          AND r.requester_id<>r.reviewer_id AND r.requester_id<>r.approver_id AND r.reviewer_id<>r.approver_id)
        OR (SELECT count(*) FROM public.organization_approval_audit_events WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>7 THEN
        RAISE EXCEPTION 'Approved workflow or journal missing after restore';
    END IF;
    -- The browser pilot records one original and one correction. Preserve
    -- the exact old progress, new progress, lineage, authority, reason and
    -- five journal entries; do not merely relax the previous count of four.
    IF NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions r
        JOIN public.organization_governance_meetings m ON m.tenant_id=r.tenant_id AND m.id=r.meeting_id
        JOIN public.organization_governance_bodies b ON b.tenant_id=m.tenant_id AND b.id=m.body_id
        JOIN public.organization_governance_revision_links l
            ON l.tenant_id=r.tenant_id AND l.predecessor_id=r.id AND l.root_resolution_id=r.id
        JOIN public.organization_governance_resolutions corrected
            ON corrected.tenant_id=l.tenant_id AND corrected.id=l.new_resolution_id
        WHERE r.tenant_id='22222222-2222-4222-8222-222222222222'
            AND b.code='PILOT-BOARD' AND m.reference='PILOT-MINUTES'
            AND r.code='PILOT-RESOLUTION' AND r.progress=100 AND r.revision=2
            AND corrected.code='PILOT-RESOLUTION-V2' AND corrected.progress=0 AND corrected.revision=1
            AND corrected.meeting_id=r.meeting_id AND corrected.responsible_unit_id=r.responsible_unit_id
            AND l.lineage_version=2 AND l.predecessor_version=2 AND l.prior_progress=100
            AND l.kind='correction' AND l.external_authority_reference='PILOT-AUTHORITY-02'
            AND l.reason='Synthetic revised correction reason.'
            AND EXISTS(SELECT 1 FROM public.organization_governance_register_audit a
                WHERE a.tenant_id=r.tenant_id AND a.resolution_id=r.id AND a.action='resolution_recorded')
            AND EXISTS(SELECT 1 FROM public.organization_governance_register_audit a
                WHERE a.tenant_id=corrected.tenant_id AND a.resolution_id=corrected.id AND a.action='resolution_recorded'))
        OR (SELECT count(*) FROM public.organization_governance_resolutions WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>2
        OR (SELECT count(*) FROM public.organization_governance_revision_links WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>1
        OR (SELECT count(*) FROM public.organization_governance_register_audit WHERE tenant_id='22222222-2222-4222-8222-222222222222')<>5 THEN
        RAISE EXCEPTION 'Restored governance original, correction, lineage or ledger missing';
    END IF;
    IF has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','SELECT')
        OR has_table_privilege('msalawi_runtime','public.organization_governance_revision_links','INSERT')
        OR has_function_privilege('msalawi_runtime','public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid)','EXECUTE')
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
