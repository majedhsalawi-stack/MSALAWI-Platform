using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001400_InstitutionalRoleProfiles")]
public sealed class InstitutionalRoleProfiles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE public.organization_profile_audit_events (
                id uuid PRIMARY KEY,
                actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                tenant_id uuid NOT NULL REFERENCES public.organizations(id),
                target_id uuid NOT NULL REFERENCES public.user_accounts(id),
                occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
                profile text NOT NULL CHECK (profile IN ('structure','workforce')),
                old_active boolean,
                new_active boolean NOT NULL,
                membership_created boolean NOT NULL,
                CHECK (actor_id <> target_id),
                CHECK ((old_active IS NULL AND new_active) OR (old_active IS NOT NULL AND old_active <> new_active)),
                CHECK (NOT membership_created OR (old_active IS NULL AND new_active))
            );
            CREATE INDEX ix_profile_audit_tenant ON public.organization_profile_audit_events(tenant_id,occurred_at);
            CREATE TRIGGER organization_profile_audit_no_mutation BEFORE UPDATE OR DELETE OR TRUNCATE
                ON public.organization_profile_audit_events FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON TABLE public.organization_profile_audit_events FROM PUBLIC;

            -- No arbitrary role or permission parameter. A designated live manager may
            -- delegate one of two fixed, least-privilege reader profiles in their own institution.
            CREATE FUNCTION public.set_organization_staff_profile(p_issuer text, p_actor_subject text,
                p_tenant uuid, p_target uuid, p_profile text, p_active boolean, p_audit_id uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $staff_profile$
            DECLARE
                v_actor uuid; v_org_active boolean; v_target_suspended boolean; v_target_protected boolean;
                v_membership boolean; v_old boolean; v_created boolean := false; v_role_new boolean;
                v_manager constant uuid := 'a0120000-0000-4000-8000-000000000012';
                v_role uuid; v_name text; v_permissions text[];
            BEGIN
                -- Explicit fixed catalog: the caller may choose a profile but never a permission or role ID.
                CASE p_profile
                    WHEN 'structure' THEN
                        v_role := 'a0140000-0000-4000-8000-000000000014';
                        v_name := 'Organization structure reader (system)';
                        v_permissions := ARRAY['organization.read','organization.units.read'];
                    WHEN 'workforce' THEN
                        v_role := 'b0140000-0000-4000-8000-000000000014';
                        v_name := 'Organization job directory reader (system)';
                        v_permissions := ARRAY['organization.read','organization.job_titles.read','organization.positions.read'];
                    ELSE RETURN NULL;
                END CASE;
                IF p_tenant IS NULL OR p_tenant='00000000-0000-0000-0000-000000000000'
                   OR p_target IS NULL OR p_target='00000000-0000-0000-0000-000000000000'
                   OR p_active IS NULL OR p_audit_id IS NULL THEN
                    RAISE EXCEPTION 'Invalid staff profile assignment' USING ERRCODE='22023';
                END IF;
                SELECT id INTO v_actor FROM public.user_accounts
                    WHERE issuer=p_issuer AND subject=p_actor_subject;
                IF NOT FOUND OR v_actor=p_target THEN RETURN NULL; END IF;
                -- Share the tenant lifecycle lock with central manager appointment/revocation.
                PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
                SELECT active INTO v_org_active FROM public.organizations WHERE id=p_tenant FOR UPDATE;
                IF NOT FOUND OR NOT v_org_active THEN RETURN NULL; END IF;
                -- Stable order also avoids opposite cross-tenant actor/target lock ordering.
                PERFORM id FROM public.user_accounts WHERE id IN (v_actor,p_target) ORDER BY id FOR UPDATE;
                -- Re-evaluate verified identity, current membership and designation after locks.
                PERFORM 1 FROM public.user_accounts u
                    JOIN public.organization_memberships m ON m.user_id=u.id AND m.tenant_id=p_tenant AND m.active
                    JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=m.user_id
                        AND a.role_id=v_manager AND a.active
                    WHERE u.id=v_actor AND u.issuer=p_issuer AND u.subject=p_actor_subject
                        AND NOT u.suspended AND NOT u.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                    FOR SHARE OF m,a;
                IF NOT FOUND THEN RETURN NULL; END IF;
                SELECT suspended,platform_protected INTO v_target_suspended,v_target_protected
                    FROM public.user_accounts WHERE id=p_target AND issuer=p_issuer;
                IF NOT FOUND OR v_target_protected OR EXISTS(
                    SELECT 1 FROM public.platform_permission_grants WHERE user_id=p_target)
                    OR EXISTS(SELECT 1 FROM public.role_assignments
                        WHERE tenant_id=p_tenant AND user_id=p_target AND role_id=v_manager AND active)
                    THEN RETURN NULL; END IF;
                SELECT active INTO v_old FROM public.role_assignments
                    WHERE tenant_id=p_tenant AND user_id=p_target AND role_id=v_role FOR UPDATE;
                IF NOT p_active THEN
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    IF NOT v_old THEN RETURN p_target; END IF;
                    UPDATE public.role_assignments SET active=false
                        WHERE tenant_id=p_tenant AND user_id=p_target AND role_id=v_role;
                ELSE
                    IF v_target_suspended THEN RETURN NULL; END IF;
                    SELECT active INTO v_membership FROM public.organization_memberships
                        WHERE tenant_id=p_tenant AND user_id=p_target FOR UPDATE;
                    -- A local manager cannot reactivate an independently disabled membership.
                    IF FOUND AND NOT v_membership THEN RETURN NULL; END IF;
                    INSERT INTO public.tenant_roles(tenant_id,id,name)
                        VALUES(p_tenant,v_role,v_name)
                        ON CONFLICT(tenant_id,id) DO NOTHING;
                    v_role_new := FOUND;
                    IF v_role_new THEN
                        INSERT INTO public.role_permissions(tenant_id,role_id,permission)
                            SELECT p_tenant,v_role,permission FROM unnest(v_permissions) AS grants(permission);
                    END IF;
                    IF NOT EXISTS(SELECT 1 FROM public.tenant_roles
                        WHERE tenant_id=p_tenant AND id=v_role AND name=v_name)
                        OR (SELECT count(*) FROM public.role_permissions WHERE tenant_id=p_tenant AND role_id=v_role)<>cardinality(v_permissions)
                        OR EXISTS(SELECT 1 FROM public.role_permissions WHERE tenant_id=p_tenant AND role_id=v_role
                            AND NOT(permission=ANY(v_permissions))) THEN
                        RAISE EXCEPTION 'Reserved profile role configuration differs' USING ERRCODE='55000';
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
                INSERT INTO public.organization_profile_audit_events
                    (id,actor_id,tenant_id,target_id,profile,old_active,new_active,membership_created)
                    VALUES(p_audit_id,v_actor,p_tenant,p_target,p_profile,v_old,p_active,v_created);
                RETURN p_target;
            END;
            $staff_profile$;
            REVOKE ALL ON FUNCTION public.set_organization_staff_profile(text,text,uuid,uuid,text,boolean,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Institutional role profiles and audit cannot be safely downgraded.");
}
