using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001600_OrganizationUnitManagement")]
public sealed class OrganizationUnitManagement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.organization_units ADD COLUMN revision integer NOT NULL DEFAULT 1 CHECK (revision > 0);
            CREATE OR REPLACE FUNCTION public.guard_organization_hierarchy() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF NEW.tenant_id <> OLD.tenant_id OR NEW.id <> OLD.id THEN
                        RAISE EXCEPTION 'Organization unit identity is immutable' USING ERRCODE = '23514';
                    END IF;
                END IF;
                -- Serialize hierarchy changes within each organization.
                PERFORM pg_advisory_xact_lock(hashtextextended(NEW.tenant_id::text, 0));
                IF NEW.parent_id IS NOT NULL AND EXISTS (
                    WITH RECURSIVE ancestors(id, parent_id) AS (
                        SELECT id, parent_id FROM public.organization_units
                        WHERE tenant_id = NEW.tenant_id AND id = NEW.parent_id
                        UNION
                        SELECT u.id, u.parent_id FROM public.organization_units u
                        JOIN ancestors a ON u.id = a.parent_id
                        WHERE u.tenant_id = NEW.tenant_id
                    )
                    SELECT 1 FROM ancestors WHERE id = NEW.id
                ) THEN
                    RAISE EXCEPTION 'Organization hierarchy cycle' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $$;
            CREATE FUNCTION public.advance_unit_revision() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $revision$
            BEGIN
                NEW.revision := OLD.revision;
                IF (NEW.parent_id,NEW.code,NEW.name_ar,NEW.name_en,NEW.unit_type,NEW.active)
                    IS DISTINCT FROM (OLD.parent_id,OLD.code,OLD.name_ar,OLD.name_en,OLD.unit_type,OLD.active) THEN
                    NEW.revision := OLD.revision + 1;
                END IF;
                RETURN NEW;
            END;
            $revision$;
            CREATE TRIGGER advance_unit_revision BEFORE UPDATE ON public.organization_units
                FOR EACH ROW EXECUTE FUNCTION public.advance_unit_revision();

            CREATE TABLE public.organization_unit_audit_events (
                id uuid PRIMARY KEY,
                tenant_id uuid NOT NULL,
                unit_id uuid NOT NULL,
                actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                occurred_at timestamptz NOT NULL,
                action text NOT NULL CHECK (action IN ('created','updated')),
                before_state jsonb,
                after_state jsonb NOT NULL,
                CHECK ((action='created')=(before_state IS NULL)),
                FOREIGN KEY(tenant_id,unit_id) REFERENCES public.organization_units(tenant_id,id)
            );
            CREATE INDEX ix_unit_audit_tenant ON public.organization_unit_audit_events(tenant_id,occurred_at DESC,id DESC);
            CREATE TRIGGER organization_unit_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON public.organization_unit_audit_events
                FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON public.organization_unit_audit_events FROM PUBLIC;

            CREATE FUNCTION public.organization_unit_snapshot(p_unit public.organization_units)
            RETURNS jsonb LANGUAGE sql IMMUTABLE SET search_path=pg_catalog,pg_temp AS $snapshot$
                SELECT jsonb_build_object('id',(p_unit).id,'parentId',(p_unit).parent_id,'code',(p_unit).code,
                    'nameAr',(p_unit).name_ar,'nameEn',(p_unit).name_en,'unitType',(p_unit).unit_type,
                    'active',(p_unit).active,'revision',(p_unit).revision);
            $snapshot$;
            REVOKE ALL ON FUNCTION public.organization_unit_snapshot(public.organization_units) FROM PUBLIC;

            CREATE FUNCTION public.read_organization_unit_management(p_issuer text,p_subject text,p_tenant uuid)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
                WITH actor AS MATERIALIZED (
                    SELECT u.id FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    JOIN public.organization_memberships m ON m.tenant_id=o.id AND m.user_id=u.id AND m.active
                    JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=u.id
                        AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                    WHERE u.issuer=p_issuer AND u.subject=p_subject AND NOT u.suspended AND NOT u.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                ), recent AS (
                    SELECT e.*,CASE WHEN au.issuer=p_issuer AND NOT au.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=au.id)
                        THEN e.actor_id END AS local_actor
                    FROM public.organization_unit_audit_events e JOIN public.user_accounts au ON au.id=e.actor_id
                    WHERE e.tenant_id=p_tenant ORDER BY e.occurred_at DESC,e.id DESC LIMIT 25
                )
                SELECT jsonb_build_object('snapshotAt',statement_timestamp(),'eventLimit',25,
                    'units',COALESCE((SELECT jsonb_agg(public.organization_unit_snapshot(x) ORDER BY x.code,x.id)
                        FROM public.organization_units x WHERE x.tenant_id=p_tenant),'[]'::jsonb),
                    'events',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',e.id,'unitId',e.unit_id,
                        'actorId',e.local_actor,'occurredAt',e.occurred_at,'action',e.action,
                        'before',e.before_state,'after',e.after_state) ORDER BY e.occurred_at DESC,e.id DESC)
                        FROM recent e),'[]'::jsonb)) FROM actor;
            $read$;
            REVOKE ALL ON FUNCTION public.read_organization_unit_management(text,text,uuid) FROM PUBLIC;

            CREATE FUNCTION public.apply_organization_unit(p_issuer text,p_subject text,p_tenant uuid,p_id uuid,
                p_expected integer,p_parent uuid,p_code text,p_ar text,p_en text,p_type text,p_active boolean,p_audit uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $apply$
            DECLARE v_actor uuid; v_old public.organization_units%ROWTYPE; v_new public.organization_units%ROWTYPE;
                v_code text:=upper(btrim(p_code) COLLATE "C"); v_ar text:=btrim(p_ar); v_en text:=btrim(p_en);
            BEGIN
                IF p_tenant IS NULL OR p_id IS NULL OR p_id='00000000-0000-0000-0000-000000000000'
                    OR p_audit IS NULL OR p_active IS NULL OR p_expected < 1 OR v_code IS NULL
                    OR v_code !~ '^[A-Z0-9][A-Z0-9._-]{0,79}$'
                    OR v_ar IS NULL OR length(v_ar) NOT BETWEEN 1 AND 250
                    OR v_en IS NULL OR length(v_en) NOT BETWEEN 1 AND 250
                    OR p_type IS NULL OR p_type NOT IN ('administration','department','section','unit','branch','office','committee','division','team')
                    OR (p_expected IS NULL AND NOT p_active) THEN
                    RAISE EXCEPTION 'Invalid unit request' USING ERRCODE='22023';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
                PERFORM 1 FROM public.organizations WHERE id=p_tenant AND active FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                SELECT u.id INTO v_actor FROM public.user_accounts u
                JOIN public.organization_memberships m ON m.tenant_id=p_tenant AND m.user_id=u.id AND m.active
                JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=u.id
                    AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                WHERE u.issuer=p_issuer AND u.subject=p_subject AND NOT u.suspended AND NOT u.platform_protected
                    AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                FOR SHARE OF u,m,a;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF p_expected IS NOT NULL THEN
                    SELECT * INTO v_old FROM public.organization_units WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    IF v_old.revision<>p_expected THEN RAISE EXCEPTION 'Unit revision conflict' USING ERRCODE='40001'; END IF;
                    IF (v_old.parent_id,v_old.code,v_old.name_ar,v_old.name_en,v_old.unit_type,v_old.active)
                        IS NOT DISTINCT FROM (p_parent,v_code,v_ar,v_en,p_type,p_active) THEN RETURN p_id; END IF;
                END IF;
                IF EXISTS(SELECT 1 FROM public.organization_units WHERE tenant_id=p_tenant AND id<>p_id
                    AND upper(code COLLATE "C")=v_code) THEN
                    RAISE EXCEPTION 'Duplicate unit code' USING ERRCODE='23505';
                END IF;
                IF p_parent IS NOT NULL AND (p_parent=p_id OR NOT EXISTS(
                    SELECT 1 FROM public.organization_units WHERE tenant_id=p_tenant AND id=p_parent)
                    OR EXISTS(WITH RECURSIVE ancestors(id,parent_id,active) AS (
                        SELECT id,parent_id,active FROM public.organization_units WHERE tenant_id=p_tenant AND id=p_parent
                        UNION SELECT u.id,u.parent_id,u.active FROM public.organization_units u
                        JOIN ancestors a ON u.id=a.parent_id WHERE u.tenant_id=p_tenant
                    ) SELECT 1 FROM ancestors WHERE id=p_id OR (p_active AND NOT active))) THEN
                    RAISE EXCEPTION 'Invalid unit parent' USING ERRCODE='23514';
                END IF;
                IF NOT p_active AND EXISTS (
                    WITH RECURSIVE descendants(id) AS (
                        SELECT p_id UNION SELECT u.id FROM public.organization_units u JOIN descendants d ON u.parent_id=d.id
                        WHERE u.tenant_id=p_tenant
                    )
                    SELECT 1 FROM descendants d JOIN public.organization_units u ON u.tenant_id=p_tenant AND u.id=d.id
                    WHERE (u.id<>p_id AND u.active) OR EXISTS(SELECT 1 FROM public.positions p
                        WHERE p.tenant_id=p_tenant AND p.unit_id=u.id AND p.active)
                ) THEN RAISE EXCEPTION 'Active unit dependencies' USING ERRCODE='23514'; END IF;
                IF p_expected IS NULL THEN
                    INSERT INTO public.organization_units(tenant_id,id,parent_id,code,name_ar,name_en,unit_type,active)
                    VALUES(p_tenant,p_id,p_parent,v_code,v_ar,v_en,p_type,p_active) RETURNING * INTO v_new;
                ELSE
                    UPDATE public.organization_units SET parent_id=p_parent,code=v_code,name_ar=v_ar,name_en=v_en,
                        unit_type=p_type,active=p_active WHERE tenant_id=p_tenant AND id=p_id RETURNING * INTO v_new;
                END IF;
                INSERT INTO public.organization_unit_audit_events(id,tenant_id,unit_id,actor_id,occurred_at,action,before_state,after_state)
                VALUES(p_audit,p_tenant,p_id,v_actor,clock_timestamp(),CASE WHEN p_expected IS NULL THEN 'created' ELSE 'updated' END,
                    CASE WHEN p_expected IS NOT NULL THEN public.organization_unit_snapshot(v_old) END,public.organization_unit_snapshot(v_new));
                RETURN p_id;
            END;
            $apply$;
            REVOKE ALL ON FUNCTION public.apply_organization_unit(text,text,uuid,uuid,integer,uuid,text,text,text,text,boolean,uuid) FROM PUBLIC;
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Unit revisions and immutable audit require a verified pre-migration backup for rollback.");
}
