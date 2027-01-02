using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001000_OrganizationLifecycle")]
public sealed class OrganizationLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.organizations ADD COLUMN active boolean NOT NULL DEFAULT true;
            ALTER TABLE public.platform_permission_grants DROP CONSTRAINT platform_permission_grants_permission_check;
            ALTER TABLE public.platform_permission_grants ADD CONSTRAINT platform_permission_grants_permission_check
                CHECK (permission IN ('platform.organizations.read', 'platform.organizations.create',
                    'platform.organizations.update', 'platform.organizations.status'));
            ALTER TABLE public.platform_audit_events DROP CONSTRAINT platform_audit_events_action_check;
            ALTER TABLE public.platform_audit_events ADD CONSTRAINT platform_audit_events_action_check
                CHECK (action IN ('platform.organization.created', 'platform.organization.updated',
                    'platform.organization.status_changed'));
            ALTER TABLE public.platform_audit_events ADD COLUMN old_active boolean, ADD COLUMN new_active boolean;
            ALTER TABLE public.platform_audit_events ADD CONSTRAINT platform_audit_status_values_check CHECK (
                (action = 'platform.organization.status_changed' AND old_active IS NOT NULL
                    AND new_active IS NOT NULL AND old_active <> new_active)
                OR (action <> 'platform.organization.status_changed' AND old_active IS NULL AND new_active IS NULL));

            CREATE FUNCTION public.set_platform_organization_status(
                p_issuer text, p_subject text, p_id uuid, p_active boolean, p_audit_id uuid)
            RETURNS uuid
            LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $organization_status$
            DECLARE v_actor uuid; v_old_active boolean;
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_active IS NULL OR p_audit_id IS NULL THEN
                    RAISE EXCEPTION 'Invalid organization status request' USING ERRCODE = '22023';
                END IF;
                SELECT u.id INTO v_actor FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = p_issuer AND u.subject = p_subject AND NOT u.suspended
                    AND g.active AND g.permission = 'platform.organizations.status'
                FOR SHARE OF u, g;
                IF NOT FOUND THEN RETURN NULL; END IF;

                -- Share the tenant unit writer's transaction lock to serialize lifecycle
                -- changes with its authorization/mutation. No tenant writes are routed yet.
                PERFORM pg_advisory_xact_lock(hashtextextended(p_id::text, 0));
                SELECT active INTO v_old_active FROM public.organizations WHERE id = p_id FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                -- Idempotent desired-state requests do not create duplicate audit events.
                IF v_old_active = p_active THEN RETURN p_id; END IF;
                UPDATE public.organizations SET active = p_active WHERE id = p_id;
                INSERT INTO public.platform_audit_events
                    (id, actor_id, organization_id, action, occurred_at, old_active, new_active)
                VALUES (p_audit_id, v_actor, p_id, 'platform.organization.status_changed',
                    clock_timestamp(), v_old_active, p_active);
                RETURN p_id;
            END;
            $organization_status$;
            REVOKE ALL ON FUNCTION public.set_platform_organization_status(text,text,uuid,boolean,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Organization lifecycle and immutable audit cannot be safely downgraded. Restore a verified pre-migration backup instead.");
}
