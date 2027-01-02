using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001900_ApprovalMonitoring")]
public sealed class ApprovalMonitoring : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE INDEX ix_approval_requests_pending ON public.organization_approval_requests(tenant_id,state,created_at,reviewed_at)
                WHERE state IN ('submitted','reviewed');

            -- Live operational indicators and paginated queue. 24 hours is an informational
            -- aging threshold, not a legal SLA or an automated decision.
            CREATE FUNCTION public.read_organization_approval_monitoring(p_issuer text,p_subject text,p_tenant uuid,
                p_scope text,p_state text,p_query text,p_offset integer)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $monitor$
                WITH actor AS MATERIALIZED (
                    SELECT u.id,public.approval_is_manager(p_tenant,u.id) AS manager FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    WHERE u.issuer=p_issuer AND u.subject=p_subject AND public.workforce_candidate(p_issuer,p_tenant,u.id)
                        AND p_scope IN ('all','actionable','mine') AND p_state IN ('all','submitted','reviewed','returned','approved','rejected')
                        AND p_offset BETWEEN 0 AND 10000 AND (p_query IS NULL OR length(p_query)<=160)
                ), policy_roles AS MATERIALIZED (
                    SELECT p.id,p.code,public.approval_stage_actor(p_issuer,p_tenant,p.id,'review',statement_timestamp()) AS reviewer,
                        public.approval_stage_actor(p_issuer,p_tenant,p.id,'approve',statement_timestamp()) AS approver
                    FROM public.organization_approval_policies p WHERE p.tenant_id=p_tenant
                ), visible AS MATERIALIZED (
                    SELECT r.id,r.policy_id,p.code AS policy_code,r.subject,r.details,r.state,r.revision,r.created_at,
                        r.review_note,r.decision_note,r.requester_id=a.id AS mine,
                        COALESCE(r.state='submitted' AND p.reviewer=a.id AND r.requester_id<>a.id,false) AS can_review,
                        COALESCE(r.state='reviewed' AND p.approver=a.id AND r.requester_id<>a.id AND r.reviewer_id<>a.id,false) AS can_approve,
                        CASE r.state WHEN 'submitted' THEN r.created_at WHEN 'reviewed' THEN r.reviewed_at END AS stage_started
                    FROM actor a JOIN public.organization_approval_requests r ON r.tenant_id=p_tenant
                    JOIN policy_roles p ON p.id=r.policy_id
                    WHERE a.manager OR a.id IN (r.requester_id,r.reviewer_id,r.approver_id)
                        OR (r.state='submitted' AND p.reviewer=a.id AND r.requester_id<>a.id)
                        OR (r.state='reviewed' AND p.approver=a.id AND r.requester_id<>a.id AND r.reviewer_id<>a.id)
                ), aged AS MATERIALIZED (
                    SELECT v.*,COALESCE(v.stage_started<=statement_timestamp()-interval '24 hours',false) AS overdue,
                        CASE WHEN v.stage_started IS NOT NULL THEN greatest(0,floor(extract(epoch FROM (statement_timestamp()-v.stage_started))/3600)) END AS age_hours
                    FROM visible v
                ), filtered AS MATERIALIZED (
                    SELECT * FROM aged WHERE (p_scope='all' OR (p_scope='actionable' AND (can_review OR can_approve)) OR (p_scope='mine' AND mine))
                        AND (p_state='all' OR state=p_state)
                        AND (p_query IS NULL OR btrim(p_query)='' OR strpos(lower(subject),lower(btrim(p_query)))>0
                            OR strpos(lower(policy_code),lower(btrim(p_query)))>0)
                ), page AS (
                    SELECT * FROM filtered ORDER BY (can_review OR can_approve) DESC,overdue DESC,stage_started ASC NULLS LAST,created_at DESC,id DESC
                        LIMIT 25 OFFSET p_offset
                )
                SELECT jsonb_build_object('snapshotAt',statement_timestamp(),'isManager',a.manager,'pageSize',25,'offset',p_offset,
                    'thresholdHours',24,'filteredTotal',(SELECT count(*) FROM filtered),
                    'metrics',(SELECT jsonb_build_object('visibleTotal',count(*),'awaitingReview',count(*) FILTER(WHERE state='submitted'),
                        'awaitingApproval',count(*) FILTER(WHERE state='reviewed'),'approved',count(*) FILTER(WHERE state='approved'),
                        'returned',count(*) FILTER(WHERE state='returned'),'rejected',count(*) FILTER(WHERE state='rejected'),
                        'overdue',count(*) FILTER(WHERE overdue),'actionable',count(*) FILTER(WHERE can_review OR can_approve)) FROM aged),
                    'rows',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',r.id,'policyCode',r.policy_code,'subject',r.subject,'details',r.details,
                        'state',r.state,'revision',r.revision,'createdAt',r.created_at,'stageStartedAt',r.stage_started,'ageHours',r.age_hours,'overdue',r.overdue,
                        'canReview',r.can_review,'canApprove',r.can_approve,'reviewNote',r.review_note,'decisionNote',r.decision_note)
                        ORDER BY (r.can_review OR r.can_approve) DESC,r.overdue DESC,r.stage_started ASC NULLS LAST,r.created_at DESC,r.id DESC)
                        FROM page r),'[]'::jsonb)) FROM actor a;
            $monitor$;
            REVOKE ALL ON FUNCTION public.read_organization_approval_monitoring(text,text,uuid,text,text,text,integer) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.read_organization_approval_monitoring(text,text,uuid,text,text,text,integer);
        DROP INDEX public.ix_approval_requests_pending;
        """);
}
