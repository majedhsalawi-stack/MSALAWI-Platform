using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261218000900_PlatformWriteBoundary")]
public sealed class PlatformWriteBoundary : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.platform_audit_events
                ADD COLUMN old_name_ar varchar(250),
                ADD COLUMN old_name_en varchar(250),
                ADD COLUMN new_name_ar varchar(250),
                ADD COLUMN new_name_en varchar(250);

            CREATE FUNCTION public.create_platform_organization(
                p_issuer text, p_subject text, p_id uuid, p_name_ar text, p_name_en text, p_audit_id uuid)
            RETURNS uuid
            LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $platform_create$
            DECLARE v_actor uuid;
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_audit_id IS NULL OR p_name_ar IS NULL OR p_name_en IS NULL
                   OR length(btrim(p_name_ar)) NOT BETWEEN 1 AND 250
                   OR length(btrim(p_name_en)) NOT BETWEEN 1 AND 250 THEN
                    RAISE EXCEPTION 'Invalid organization names or identifier' USING ERRCODE = '22023';
                END IF;
                -- Hold the account and grant stable until the mutation and audit commit.
                SELECT u.id INTO v_actor
                FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = p_issuer AND u.subject = p_subject
                    AND NOT u.suspended AND g.active
                    AND g.permission = 'platform.organizations.create'
                FOR SHARE OF u, g;
                IF NOT FOUND THEN RETURN NULL; END IF;

                INSERT INTO public.organizations (id, name_ar, name_en)
                VALUES (p_id, btrim(p_name_ar), btrim(p_name_en));
                INSERT INTO public.platform_audit_events
                    (id, actor_id, organization_id, action, occurred_at, new_name_ar, new_name_en)
                VALUES (p_audit_id, v_actor, p_id, 'platform.organization.created',
                    clock_timestamp(), btrim(p_name_ar), btrim(p_name_en));
                RETURN p_id;
            END;
            $platform_create$;

            CREATE FUNCTION public.update_platform_organization(
                p_issuer text, p_subject text, p_id uuid, p_name_ar text, p_name_en text, p_audit_id uuid)
            RETURNS uuid
            LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $platform_update$
            DECLARE v_actor uuid; v_old_ar text; v_old_en text;
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_audit_id IS NULL OR p_name_ar IS NULL OR p_name_en IS NULL
                   OR length(btrim(p_name_ar)) NOT BETWEEN 1 AND 250
                   OR length(btrim(p_name_en)) NOT BETWEEN 1 AND 250 THEN
                    RAISE EXCEPTION 'Invalid organization names or identifier' USING ERRCODE = '22023';
                END IF;
                SELECT u.id INTO v_actor
                FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = p_issuer AND u.subject = p_subject
                    AND NOT u.suspended AND g.active
                    AND g.permission = 'platform.organizations.update'
                FOR SHARE OF u, g;
                IF NOT FOUND THEN RETURN NULL; END IF;

                -- Serializes concurrent updates and captures the exact previous committed values.
                SELECT name_ar, name_en INTO v_old_ar, v_old_en
                FROM public.organizations WHERE id = p_id FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                UPDATE public.organizations
                SET name_ar = btrim(p_name_ar), name_en = btrim(p_name_en) WHERE id = p_id;
                INSERT INTO public.platform_audit_events
                    (id, actor_id, organization_id, action, occurred_at, old_name_ar, old_name_en, new_name_ar, new_name_en)
                VALUES (p_audit_id, v_actor, p_id, 'platform.organization.updated',
                    clock_timestamp(), v_old_ar, v_old_en, btrim(p_name_ar), btrim(p_name_en));
                RETURN p_id;
            END;
            $platform_update$;

            -- No PUBLIC execution window: migration DDL and ACL changes are transactional.
            REVOKE ALL ON FUNCTION public.create_platform_organization(text,text,uuid,text,text,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION public.update_platform_organization(text,text,uuid,text,text,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION public.update_platform_organization(text,text,uuid,text,text,uuid);
            DROP FUNCTION public.create_platform_organization(text,text,uuid,text,text,uuid);
            ALTER TABLE public.platform_audit_events
                DROP COLUMN old_name_ar, DROP COLUMN old_name_en,
                DROP COLUMN new_name_ar, DROP COLUMN new_name_en;
            """);
    }
}
