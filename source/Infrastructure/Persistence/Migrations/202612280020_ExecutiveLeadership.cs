using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261228002000_ExecutiveLeadership")]
public sealed class ExecutiveLeadership : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Tenant-scoped, manager-only aggregates. No subjects, identities or individual records leave this function.
            CREATE FUNCTION public.read_organization_executive_summary(p_issuer text,p_subject text,p_tenant uuid,p_days integer)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $executive$
                WITH actor AS MATERIALIZED (
                    SELECT u.id FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    WHERE u.issuer=p_issuer AND u.subject=p_subject
                        AND public.workforce_candidate(p_issuer,p_tenant,u.id)
                        AND public.approval_is_manager(p_tenant,u.id)
                        AND p_days IN (7,30,90)
                ), bounds AS MATERIALIZED (
                    SELECT statement_timestamp() AS snapshot_at,
                        (statement_timestamp() AT TIME ZONE 'UTC')::date-(p_days-1) AS start_day
                    FROM actor
                ), positions AS MATERIALIZED (
                    SELECT public.approval_position_actor(p_issuer,p_tenant,p.id) AS incumbent
                    FROM bounds b JOIN public.positions p ON p.tenant_id=p_tenant AND p.active
                ), policies AS MATERIALIZED (
                    SELECT public.approval_stage_actor(p_issuer,p_tenant,p.id,'submit',b.snapshot_at) AS submitter,
                        public.approval_stage_actor(p_issuer,p_tenant,p.id,'review',b.snapshot_at) AS reviewer,
                        public.approval_stage_actor(p_issuer,p_tenant,p.id,'approve',b.snapshot_at) AS approver
                    FROM bounds b JOIN public.organization_approval_policies p ON p.tenant_id=p_tenant AND p.active
                ), readiness AS (
                    SELECT count(*) AS active_policies,count(*) FILTER(WHERE submitter IS NULL OR reviewer IS NULL OR approver IS NULL
                        OR submitter=reviewer OR submitter=approver OR reviewer=approver) AS blocked_policies FROM policies
                ), queue AS (
                    SELECT count(*) FILTER(WHERE r.state='submitted') AS awaiting_review,
                        count(*) FILTER(WHERE r.state='reviewed') AS awaiting_approval,
                        count(*) FILTER(WHERE CASE r.state WHEN 'submitted' THEN r.created_at WHEN 'reviewed' THEN r.reviewed_at END
                            <=b.snapshot_at-interval '24 hours') AS overdue
                    FROM bounds b JOIN public.organization_approval_requests r ON r.tenant_id=p_tenant
                    WHERE r.state IN ('submitted','reviewed')
                ), daily_events AS (
                    SELECT (e.occurred_at AT TIME ZONE 'UTC')::date AS day,
                        count(*) FILTER(WHERE e.action='submitted') AS submitted,
                        count(*) FILTER(WHERE e.action='reviewed') AS reviewed,
                        count(*) FILTER(WHERE e.action='approved') AS approved,
                        count(*) FILTER(WHERE e.action='returned') AS returned,
                        count(*) FILTER(WHERE e.action='rejected') AS rejected
                    FROM bounds b JOIN public.organization_approval_audit_events e ON e.tenant_id=p_tenant
                    WHERE e.occurred_at>=(b.start_day::timestamp AT TIME ZONE 'UTC')
                        AND e.occurred_at<=b.snapshot_at
                        AND e.action IN ('submitted','reviewed','approved','returned','rejected')
                    GROUP BY 1
                ), daily AS MATERIALIZED (
                    SELECT b.start_day+g.day_offset AS day,
                        COALESCE(e.submitted,0) AS submitted,COALESCE(e.reviewed,0) AS reviewed,
                        COALESCE(e.approved,0) AS approved,COALESCE(e.returned,0) AS returned,COALESCE(e.rejected,0) AS rejected
                    FROM bounds b CROSS JOIN generate_series(0,p_days-1) AS g(day_offset)
                    LEFT JOIN daily_events e ON e.day=b.start_day+g.day_offset
                ), durations AS (
                    SELECT extract(epoch FROM (CASE WHEN r.state='returned' THEN r.reviewed_at ELSE r.decided_at END - r.created_at))/3600.0 AS hours
                    FROM bounds b JOIN public.organization_approval_requests r ON r.tenant_id=p_tenant
                    WHERE r.state IN ('approved','returned','rejected')
                        AND (CASE WHEN r.state='returned' THEN r.reviewed_at ELSE r.decided_at END)>=(b.start_day::timestamp AT TIME ZONE 'UTC')
                        AND (CASE WHEN r.state='returned' THEN r.reviewed_at ELSE r.decided_at END)<=b.snapshot_at
                        AND (CASE WHEN r.state='returned' THEN r.reviewed_at ELSE r.decided_at END)>=r.created_at
                )
                SELECT jsonb_build_object('snapshotAt',b.snapshot_at,'periodDays',p_days,'startDate',b.start_day,'timeZone','UTC','thresholdHours',24,
                    'organization',jsonb_build_object(
                        'activeUnits',(SELECT count(*) FROM public.organization_units u WHERE u.tenant_id=p_tenant AND u.active),
                        'eligibleMembers',(SELECT count(*) FROM public.organization_memberships m WHERE m.tenant_id=p_tenant
                            AND public.workforce_candidate(p_issuer,p_tenant,m.user_id)),
                        'activePositions',(SELECT count(*) FROM positions),
                        'readyPositions',(SELECT count(*) FROM positions WHERE incumbent IS NOT NULL),
                        'unreadyPositions',(SELECT count(*) FROM positions WHERE incumbent IS NULL),
                        'activePolicies',rd.active_policies,'blockedPolicies',rd.blocked_policies),
                    'queue',jsonb_build_object('awaitingReview',q.awaiting_review,'awaitingApproval',q.awaiting_approval,'overdue',q.overdue),
                    'period',jsonb_build_object(
                        'submitted',(SELECT COALESCE(sum(submitted),0) FROM daily),
                        'reviewed',(SELECT COALESCE(sum(reviewed),0) FROM daily),
                        'approved',(SELECT COALESCE(sum(approved),0) FROM daily),
                        'returned',(SELECT COALESCE(sum(returned),0) FROM daily),
                        'rejected',(SELECT COALESCE(sum(rejected),0) FROM daily),
                        'closedSample',(SELECT count(*) FROM durations),
                        'medianClosureHours',(SELECT round((percentile_cont(0.5) WITHIN GROUP(ORDER BY hours))::numeric,1) FROM durations)),
                    'daily',(SELECT jsonb_agg(jsonb_build_object('date',day,'submitted',submitted,'reviewed',reviewed,'approved',approved,
                        'returned',returned,'rejected',rejected) ORDER BY day) FROM daily))
                FROM bounds b CROSS JOIN readiness rd CROSS JOIN queue q;
            $executive$;
            REVOKE ALL ON FUNCTION public.read_organization_executive_summary(text,text,uuid,integer) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.read_organization_executive_summary(text,text,uuid,integer);
        """);
}
