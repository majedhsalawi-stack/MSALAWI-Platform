using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001100_PlatformAccountLifecycle")]
public sealed class PlatformAccountLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.platform_permission_grants DROP CONSTRAINT platform_permission_grants_permission_check;
            ALTER TABLE public.platform_permission_grants ADD CONSTRAINT platform_permission_grants_permission_check
                CHECK (permission IN ('platform.organizations.read', 'platform.organizations.create',
                    'platform.organizations.update', 'platform.organizations.status',
                    'platform.users.read', 'platform.users.create', 'platform.users.status'));

            ALTER TABLE public.user_accounts ADD COLUMN platform_protected boolean NOT NULL DEFAULT false;
            CREATE TABLE public.platform_user_audit_events (
                id uuid PRIMARY KEY,
                actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                target_id uuid NOT NULL REFERENCES public.user_accounts(id),
                action varchar(100) NOT NULL,
                occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
                old_suspended boolean,
                new_suspended boolean NOT NULL,
                CONSTRAINT platform_user_audit_values CHECK (
                    (action = 'platform.owner.bootstrapped' AND actor_id = target_id AND old_suspended IS NULL AND NOT new_suspended)
                    OR (action = 'platform.user.registered' AND actor_id <> target_id AND old_suspended IS NULL AND new_suspended)
                    OR (action = 'platform.user.status_changed' AND actor_id <> target_id AND old_suspended IS NOT NULL AND old_suspended <> new_suspended))
            );
            CREATE UNIQUE INDEX ix_platform_single_owner_bootstrap ON public.platform_user_audit_events(action)
                WHERE action = 'platform.owner.bootstrapped';
            CREATE INDEX ix_platform_user_audit_target ON public.platform_user_audit_events(target_id, occurred_at);
            CREATE TRIGGER platform_user_audit_no_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON public.platform_user_audit_events
                FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON TABLE public.platform_user_audit_events FROM PUBLIC;

            -- Offline, migration-owner-only. The operator must independently verify the issuer and subject.
            CREATE FUNCTION public.bootstrap_platform_owner(p_issuer text, p_subject text, p_id uuid, p_audit_id uuid)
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
                        'platform.organizations.status', 'platform.users.read', 'platform.users.create', 'platform.users.status'
                    ]) AS grants(permission);
                INSERT INTO public.platform_user_audit_events(id,actor_id,target_id,action,new_suspended)
                    VALUES (p_audit_id,p_id,p_id,'platform.owner.bootstrapped',false);
                RETURN p_id;
            END;
            $bootstrap_owner$;

            CREATE FUNCTION public.register_platform_user(p_issuer text, p_actor_subject text, p_id uuid,
                p_subject text, p_audit_id uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $register_user$
            DECLARE v_actor uuid;
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_audit_id IS NULL OR p_subject IS NULL OR p_subject COLLATE "C" !~ '^[!-~]{1,255}$' THEN
                    RAISE EXCEPTION 'Invalid subject or identifier' USING ERRCODE = '22023';
                END IF;
                SELECT u.id INTO v_actor FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id=u.id
                WHERE u.issuer=p_issuer AND u.subject=p_actor_subject AND NOT u.suspended
                    AND g.active AND g.permission='platform.users.create'
                FOR SHARE OF u, g;
                IF NOT FOUND THEN RETURN NULL; END IF;
                -- Same verified issuer as the actor. No password, grant or membership is created.
                INSERT INTO public.user_accounts(id,issuer,subject,suspended) VALUES(p_id,p_issuer,p_subject,true)
                ON CONFLICT (issuer,subject) DO NOTHING;
                IF NOT FOUND THEN RETURN NULL; END IF;
                INSERT INTO public.platform_user_audit_events(id,actor_id,target_id,action,new_suspended)
                    VALUES(p_audit_id,v_actor,p_id,'platform.user.registered',true);
                RETURN p_id;
            END;
            $register_user$;

            CREATE FUNCTION public.set_platform_user_status(p_issuer text, p_actor_subject text, p_id uuid,
                p_suspended boolean, p_audit_id uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            AS $user_status$
            DECLARE v_actor uuid; v_old boolean;
            BEGIN
                IF p_id IS NULL OR p_id = '00000000-0000-0000-0000-000000000000'
                   OR p_suspended IS NULL OR p_audit_id IS NULL THEN
                    RAISE EXCEPTION 'Invalid user status' USING ERRCODE = '22023';
                END IF;
                SELECT u.id INTO v_actor FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id=u.id
                WHERE u.issuer=p_issuer AND u.subject=p_actor_subject AND NOT u.suspended
                    AND g.active AND g.permission='platform.users.status'
                FOR SHARE OF u, g;
                IF NOT FOUND OR p_id = v_actor THEN RETURN NULL; END IF;
                -- Protect central operators even if their grants are inactive.
                SELECT u.suspended INTO v_old FROM public.user_accounts u
                WHERE u.id=p_id AND u.issuer=p_issuer AND NOT u.platform_protected
                    AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                FOR UPDATE OF u;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF EXISTS(SELECT 1 FROM public.platform_permission_grants WHERE user_id=p_id)
                   OR EXISTS(SELECT 1 FROM public.platform_user_audit_events
                       WHERE target_id=p_id AND action='platform.owner.bootstrapped') THEN RETURN NULL; END IF;
                IF v_old=p_suspended THEN RETURN p_id; END IF;
                UPDATE public.user_accounts SET suspended=p_suspended WHERE id=p_id;
                INSERT INTO public.platform_user_audit_events(id,actor_id,target_id,action,old_suspended,new_suspended)
                    VALUES(p_audit_id,v_actor,p_id,'platform.user.status_changed',v_old,p_suspended);
                RETURN p_id;
            END;
            $user_status$;

            REVOKE ALL ON FUNCTION public.bootstrap_platform_owner(text,text,uuid,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION public.register_platform_user(text,text,uuid,text,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION public.set_platform_user_status(text,text,uuid,boolean,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Account identity and immutable audit cannot be safely downgraded.");
}
