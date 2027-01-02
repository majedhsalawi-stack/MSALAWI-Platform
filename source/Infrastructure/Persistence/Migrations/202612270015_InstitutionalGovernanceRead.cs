using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001500_InstitutionalGovernanceRead")]
public sealed class InstitutionalGovernanceRead : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Read-only, bounded, tenant-scoped snapshot. Runtime is never granted SELECT on audit tables.
            CREATE FUNCTION public.read_organization_governance(p_issuer text,p_actor_subject text,
                p_tenant uuid,p_member uuid,p_member_offset integer,p_event_offset integer)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path=pg_catalog,pg_temp
            AS $governance$
                WITH actor AS MATERIALIZED (
                    SELECT u.id
                    FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    JOIN public.organization_memberships m ON m.tenant_id=o.id AND m.user_id=u.id AND m.active
                    JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=u.id
                        AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                    WHERE u.issuer=p_issuer AND u.subject=p_actor_subject AND NOT u.suspended AND NOT u.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                        AND p_member_offset BETWEEN 0 AND 10000 AND p_event_offset BETWEEN 0 AND 10000
                        AND (p_member IS NULL OR p_member<>'00000000-0000-0000-0000-000000000000')
                ), members AS MATERIALIZED (
                    SELECT u.id,u.subject,u.suspended,m.active AS membership_active
                    FROM actor
                    JOIN public.organization_memberships m ON m.tenant_id=p_tenant
                    JOIN public.user_accounts u ON u.id=m.user_id AND u.issuer=p_issuer
                    WHERE NOT u.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                        AND (p_member IS NULL OR u.id=p_member)
                ), member_page AS (
                    SELECT * FROM members ORDER BY id LIMIT 25 OFFSET p_member_offset
                ), events AS MATERIALIZED (
                    SELECT id,actor_id,target_id,occurred_at,'manager'::text AS role,old_active,new_active,membership_created
                        FROM public.platform_manager_audit_events WHERE tenant_id=p_tenant
                    UNION ALL
                    SELECT id,actor_id,target_id,occurred_at,'staff'::text AS role,old_active,new_active,membership_created
                        FROM public.organization_staff_audit_events WHERE tenant_id=p_tenant
                    UNION ALL
                    SELECT id,actor_id,target_id,occurred_at,profile AS role,old_active,new_active,membership_created
                        FROM public.organization_profile_audit_events WHERE tenant_id=p_tenant
                ), scoped_events AS MATERIALIZED (
                    SELECT e.id,e.occurred_at,e.role,e.old_active,e.new_active,e.membership_created,e.target_id,
                        CASE WHEN e.role='manager' THEN 'central' ELSE 'local' END AS actor_scope,
                        CASE WHEN e.role<>'manager' AND au.issuer=p_issuer AND NOT au.platform_protected
                            AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=au.id)
                            THEN e.actor_id END AS actor_id
                    FROM actor JOIN events e ON true
                    JOIN public.user_accounts target ON target.id=e.target_id AND target.issuer=p_issuer
                    JOIN public.user_accounts au ON au.id=e.actor_id
                    WHERE NOT target.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=target.id)
                        AND (p_member IS NULL OR e.target_id=p_member)
                ), event_page AS (
                    SELECT * FROM scoped_events ORDER BY occurred_at DESC,id DESC,role LIMIT 25 OFFSET p_event_offset
                )
                SELECT jsonb_build_object(
                    'snapshotAt',statement_timestamp(),
                    'memberOffset',p_member_offset,'eventOffset',p_event_offset,'pageSize',25,
                    'memberTotal',(SELECT count(*) FROM members),'eventTotal',(SELECT count(*) FROM scoped_events),
                    'members',COALESCE((
                        SELECT jsonb_agg(jsonb_build_object(
                            'userId',m.id,'subject',m.subject,'accountSuspended',m.suspended,
                            'membershipActive',m.membership_active,
                            'managerActive',NOT m.suspended AND m.membership_active AND EXISTS(
                                SELECT 1 FROM public.role_assignments a WHERE a.tenant_id=p_tenant AND a.user_id=m.id
                                    AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active),
                            'roles',COALESCE((
                                SELECT jsonb_agg(jsonb_build_object('roleId',r.id,'name',r.name,'active',a.active) ORDER BY r.id)
                                FROM public.role_assignments a
                                JOIN public.tenant_roles r ON r.tenant_id=a.tenant_id AND r.id=a.role_id
                                WHERE a.tenant_id=p_tenant AND a.user_id=m.id
                            ),'[]'::jsonb),
                            'effectivePermissions',COALESCE((
                                SELECT jsonb_agg(DISTINCT p.permission ORDER BY p.permission)
                                FROM public.role_assignments a
                                JOIN public.tenant_roles r ON r.tenant_id=a.tenant_id AND r.id=a.role_id
                                JOIN public.role_permissions p ON p.tenant_id=r.tenant_id AND p.role_id=r.id
                                WHERE a.tenant_id=p_tenant AND a.user_id=m.id AND a.active
                                    AND NOT m.suspended AND m.membership_active
                            ),'[]'::jsonb)
                        ) ORDER BY m.id) FROM member_page m
                    ),'[]'::jsonb),
                    'events',COALESCE((
                        SELECT jsonb_agg(jsonb_build_object('id',e.id,'occurredAt',e.occurred_at,
                            'role',e.role,'targetId',e.target_id,'actorScope',e.actor_scope,'actorId',e.actor_id,
                            'oldActive',e.old_active,'newActive',e.new_active,'membershipCreated',e.membership_created
                        ) ORDER BY e.occurred_at DESC,e.id DESC,e.role) FROM event_page e
                    ),'[]'::jsonb)
                ) FROM actor;
            $governance$;
            REVOKE ALL ON FUNCTION public.read_organization_governance(text,text,uuid,uuid,integer,integer) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION public.read_organization_governance(text,text,uuid,uuid,integer,integer);");
}
