using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001200_InstitutionalManagerAssignment")]
public sealed class InstitutionalManagerAssignment : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.platform_permission_grants DROP CONSTRAINT platform_permission_grants_permission_check;
            ALTER TABLE public.platform_permission_grants ADD CONSTRAINT platform_permission_grants_permission_check
                CHECK (permission IN ('platform.organizations.read', 'platform.organizations.create',
                    'platform.organizations.update', 'platform.organizations.status',
                    'platform.users.read', 'platform.users.create', 'platform.users.status',
                    'platform.managers.read', 'platform.managers.manage'));

            -- A fixed role ID is reserved for the pilot manager in each tenant.
            CREATE UNIQUE INDEX ix_single_active_institutional_manager ON public.role_assignments(tenant_id)
                WHERE role_id='a0120000-0000-4000-8000-000000000012' AND active;
            CREATE TABLE public.platform_manager_audit_events (
                id uuid PRIMARY KEY,
                actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                tenant_id uuid NOT NULL REFERENCES public.organizations(id),
                target_id uuid NOT NULL REFERENCES public.user_accounts(id),
                occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
                old_active boolean,
                new_active boolean NOT NULL,
                membership_created boolean NOT NULL,
                CHECK (actor_id <> target_id),
                CHECK ((old_active IS NULL AND new_active) OR (old_active IS NOT NULL AND old_active <> new_active)),
                CHECK (NOT membership_created OR (old_active IS NULL AND new_active))
            );
            CREATE INDEX ix_manager_audit_tenant ON public.platform_manager_audit_events(tenant_id,occurred_at);
            CREATE TRIGGER platform_manager_audit_no_mutation BEFORE UPDATE OR DELETE OR TRUNCATE
                ON public.platform_manager_audit_events FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON TABLE public.platform_manager_audit_events FROM PUBLIC;

            -- Only future first-owner bootstrap gains the additional explicit permissions.
            -- Existing central operators are not silently elevated by this migration.
            CREATE OR REPLACE FUNCTION public.bootstrap_platform_owner(p_issuer text, p_subject text, p_id uuid, p_audit_id uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY INVOKER
            SET search_path = pg_catalog, pg_temp
            AS $bootstrap_owner$
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_audit_id IS NULL OR p_issuer IS NULL OR length(p_issuer) > 500
                   OR p_issuer !~ '^https://[^[:space:]]+$'
                   OR p_subject IS NULL OR p_subject COLLATE "C" !~ '^[!-~]{1,255}$' THEN
                    RAISE EXCEPTION 'Invalid verified identity or identifiers' USING ERRCODE = '22023';
                END IF;
                LOCK TABLE public.platform_permission_grants IN SHARE ROW EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM public.platform_permission_grants)
                   OR EXISTS (SELECT 1 FROM public.platform_user_audit_events WHERE action = 'platform.owner.bootstrapped') THEN
                    RAISE EXCEPTION 'First owner bootstrap is closed' USING ERRCODE = '55000';
                END IF;
                INSERT INTO public.user_accounts(id,issuer,subject,suspended,platform_protected) VALUES (p_id,p_issuer,p_subject,false,true);
                INSERT INTO public.platform_permission_grants(user_id,permission)
                    SELECT p_id, permission FROM unnest(ARRAY[
                        'platform.organizations.read', 'platform.organizations.create', 'platform.organizations.update',
                        'platform.organizations.status', 'platform.users.read', 'platform.users.create', 'platform.users.status',
                        'platform.managers.read', 'platform.managers.manage'
                    ]) AS grants(permission);
                INSERT INTO public.platform_user_audit_events(id,actor_id,target_id,action,new_suspended)
                    VALUES (p_audit_id,p_id,p_id,'platform.owner.bootstrapped',false);
                RETURN p_id;
            END;
            $bootstrap_owner$;

            CREATE FUNCTION public.set_platform_organization_manager(p_issuer text, p_actor_subject text,
                p_tenant uuid, p_target uuid, p_active boolean, p_audit_id uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $manager_assignment$
            DECLARE
                v_actor uuid; v_org_active boolean; v_suspended boolean; v_protected boolean;
                v_membership boolean; v_created boolean := false; v_old boolean; v_role_new boolean;
                v_role constant uuid := 'a0120000-0000-4000-8000-000000000012';
                v_permissions constant text[] := ARRAY['organization.read','organization.units.read',
                    'organization.job_titles.read','organization.positions.read'];
            BEGIN
                IF p_tenant IS NULL OR p_tenant='00000000-0000-0000-0000-000000000000'
                   OR p_target IS NULL OR p_target='00000000-0000-0000-0000-000000000000'
                   OR p_active IS NULL OR p_audit_id IS NULL THEN
                    RAISE EXCEPTION 'Invalid manager assignment' USING ERRCODE='22023';
                END IF;
                SELECT u.id INTO v_actor FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id=u.id
                WHERE u.issuer=p_issuer AND u.subject=p_actor_subject AND NOT u.suspended
                    AND g.active AND g.permission='platform.managers.manage'
                FOR SHARE OF u,g;
                IF NOT FOUND OR v_actor=p_target THEN RETURN NULL; END IF;

                -- Serialize manager changes with other tenant lifecycle/structure writes.
                PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
                SELECT active INTO v_org_active FROM public.organizations WHERE id=p_tenant FOR UPDATE;
                IF NOT FOUND OR (p_active AND NOT v_org_active) THEN RETURN NULL; END IF;
                SELECT suspended,platform_protected INTO v_suspended,v_protected
                    FROM public.user_accounts WHERE id=p_target AND issuer=p_issuer FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF p_active AND (v_suspended OR v_protected OR EXISTS(
                    SELECT 1 FROM public.platform_permission_grants WHERE user_id=p_target)) THEN RETURN NULL; END IF;

                SELECT active INTO v_old FROM public.role_assignments
                    WHERE tenant_id=p_tenant AND user_id=p_target AND role_id=v_role FOR UPDATE;
                IF NOT p_active THEN
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    IF NOT v_old THEN RETURN p_target; END IF;
                    UPDATE public.role_assignments SET active=false
                        WHERE tenant_id=p_tenant AND user_id=p_target AND role_id=v_role;
                ELSE
                    IF EXISTS(SELECT 1 FROM public.role_assignments WHERE tenant_id=p_tenant
                        AND role_id=v_role AND active AND user_id<>p_target) THEN RETURN NULL; END IF;
                    SELECT active INTO v_membership FROM public.organization_memberships
                        WHERE tenant_id=p_tenant AND user_id=p_target FOR UPDATE;
                    -- Do not implicitly reactivate an existing suspended membership.
                    IF FOUND AND NOT v_membership THEN RETURN NULL; END IF;

                    INSERT INTO public.tenant_roles(tenant_id,id,name)
                        VALUES(p_tenant,v_role,'Institutional manager (system)')
                        ON CONFLICT (tenant_id,id) DO NOTHING;
                    v_role_new := FOUND;
                    IF v_role_new THEN
                        INSERT INTO public.role_permissions(tenant_id,role_id,permission)
                            SELECT p_tenant,v_role,permission FROM unnest(v_permissions) AS grants(permission);
                    END IF;
                    -- Existing system role must retain its exact fixed permission set.
                    IF NOT EXISTS(SELECT 1 FROM public.tenant_roles
                        WHERE tenant_id=p_tenant AND id=v_role AND name='Institutional manager (system)')
                        OR (SELECT count(*) FROM public.role_permissions WHERE tenant_id=p_tenant AND role_id=v_role)<>cardinality(v_permissions)
                        OR EXISTS(SELECT 1 FROM public.role_permissions WHERE tenant_id=p_tenant AND role_id=v_role
                            AND NOT(permission=ANY(v_permissions))) THEN
                        RAISE EXCEPTION 'Reserved manager role configuration differs' USING ERRCODE='55000';
                    END IF;
                    IF v_old IS TRUE THEN RETURN p_target; END IF;
                    IF v_membership IS NULL THEN
                        INSERT INTO public.organization_memberships(tenant_id,user_id,active) VALUES(p_tenant,p_target,true);
                        v_created := true;
                    END IF;
                    INSERT INTO public.role_assignments(tenant_id,user_id,role_id,active)
                        VALUES(p_tenant,p_target,v_role,true)
                        ON CONFLICT(tenant_id,user_id,role_id) DO UPDATE SET active=true;
                END IF;
                INSERT INTO public.platform_manager_audit_events
                    (id,actor_id,tenant_id,target_id,old_active,new_active,membership_created)
                    VALUES(p_audit_id,v_actor,p_tenant,p_target,v_old,p_active,v_created);
                RETURN p_target;
            END;
            $manager_assignment$;
            REVOKE ALL ON FUNCTION public.bootstrap_platform_owner(text,text,uuid,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION public.set_platform_organization_manager(text,text,uuid,uuid,boolean,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Institutional manager assignments and audit cannot be safely downgraded.");
}
