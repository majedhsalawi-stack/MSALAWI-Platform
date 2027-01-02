using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001800_InstitutionalApprovalWorkflow")]
public sealed class InstitutionalApprovalWorkflow : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE public.organization_approval_policies (
                tenant_id uuid NOT NULL REFERENCES public.organizations(id), id uuid NOT NULL,
                code varchar(80) NOT NULL, name_ar varchar(250) NOT NULL, name_en varchar(250) NOT NULL,
                requester_position_id uuid NOT NULL, reviewer_position_id uuid NOT NULL, approver_position_id uuid NOT NULL,
                active boolean NOT NULL DEFAULT true, revision integer NOT NULL DEFAULT 1 CHECK(revision>0),
                PRIMARY KEY(tenant_id,id), UNIQUE(tenant_id,code),
                CHECK(requester_position_id<>reviewer_position_id AND requester_position_id<>approver_position_id
                    AND reviewer_position_id<>approver_position_id),
                FOREIGN KEY(tenant_id,requester_position_id) REFERENCES public.positions(tenant_id,id),
                FOREIGN KEY(tenant_id,reviewer_position_id) REFERENCES public.positions(tenant_id,id),
                FOREIGN KEY(tenant_id,approver_position_id) REFERENCES public.positions(tenant_id,id)
            );
            CREATE TABLE public.organization_approval_delegations (
                tenant_id uuid NOT NULL, id uuid NOT NULL, policy_id uuid NOT NULL,
                stage text NOT NULL CHECK(stage IN ('review','approve')),
                position_id uuid NOT NULL, position_revision integer NOT NULL CHECK(position_revision>0),
                principal_id uuid NOT NULL, delegate_id uuid NOT NULL,
                starts_at timestamptz NOT NULL, ends_at timestamptz NOT NULL, revoked_at timestamptz,
                PRIMARY KEY(tenant_id,id),
                CHECK(principal_id<>delegate_id AND ends_at>starts_at AND ends_at<=starts_at+interval '168 hours'),
                FOREIGN KEY(tenant_id,policy_id) REFERENCES public.organization_approval_policies(tenant_id,id),
                FOREIGN KEY(tenant_id,position_id) REFERENCES public.positions(tenant_id,id),
                FOREIGN KEY(tenant_id,principal_id) REFERENCES public.organization_memberships(tenant_id,user_id),
                FOREIGN KEY(tenant_id,delegate_id) REFERENCES public.organization_memberships(tenant_id,user_id)
            );
            CREATE INDEX ix_approval_delegation_slot ON public.organization_approval_delegations(tenant_id,policy_id,stage,ends_at);
            CREATE TABLE public.organization_approval_requests (
                tenant_id uuid NOT NULL, id uuid NOT NULL, policy_id uuid NOT NULL,
                subject varchar(160) NOT NULL, details varchar(1000) NOT NULL,
                state text NOT NULL CHECK(state IN ('submitted','reviewed','returned','approved','rejected')),
                revision integer NOT NULL DEFAULT 1 CHECK(revision>0),
                requester_id uuid NOT NULL, reviewer_id uuid, approver_id uuid,
                created_at timestamptz NOT NULL, reviewed_at timestamptz, decided_at timestamptz,
                review_note varchar(500), decision_note varchar(500),
                PRIMARY KEY(tenant_id,id),
                FOREIGN KEY(tenant_id,policy_id) REFERENCES public.organization_approval_policies(tenant_id,id),
                FOREIGN KEY(tenant_id,requester_id) REFERENCES public.organization_memberships(tenant_id,user_id),
                FOREIGN KEY(tenant_id,reviewer_id) REFERENCES public.organization_memberships(tenant_id,user_id),
                FOREIGN KEY(tenant_id,approver_id) REFERENCES public.organization_memberships(tenant_id,user_id),
                CHECK(reviewer_id IS NULL OR reviewer_id<>requester_id),
                CHECK(approver_id IS NULL OR (approver_id<>requester_id AND approver_id<>reviewer_id)),
                CHECK((reviewer_id IS NULL)=(reviewed_at IS NULL)),
                CHECK((approver_id IS NULL)=(decided_at IS NULL)),
                CHECK((state='submitted' AND reviewer_id IS NULL AND approver_id IS NULL)
                    OR (state IN ('reviewed','returned') AND reviewer_id IS NOT NULL AND approver_id IS NULL)
                    OR (state IN ('approved','rejected') AND reviewer_id IS NOT NULL AND approver_id IS NOT NULL)),
                CHECK(state<>'returned' OR (review_note IS NOT NULL AND length(btrim(review_note))>=3)),
                CHECK(state<>'rejected' OR (decision_note IS NOT NULL AND length(btrim(decision_note))>=3))
            );
            CREATE INDEX ix_approval_requests_tenant ON public.organization_approval_requests(tenant_id,created_at DESC,id DESC);
            CREATE TABLE public.organization_approval_audit_events (
                id uuid PRIMARY KEY, tenant_id uuid NOT NULL, policy_id uuid NOT NULL,
                request_id uuid, delegation_id uuid, actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                occurred_at timestamptz NOT NULL,
                action text NOT NULL CHECK(action IN ('policy_created','policy_status','delegated','revoked','submitted','reviewed','returned','approved','rejected')),
                before_state jsonb, after_state jsonb NOT NULL,
                CHECK(request_id IS NULL OR delegation_id IS NULL),
                FOREIGN KEY(tenant_id,policy_id) REFERENCES public.organization_approval_policies(tenant_id,id),
                FOREIGN KEY(tenant_id,request_id) REFERENCES public.organization_approval_requests(tenant_id,id),
                FOREIGN KEY(tenant_id,delegation_id) REFERENCES public.organization_approval_delegations(tenant_id,id)
            );
            CREATE INDEX ix_approval_audit_tenant ON public.organization_approval_audit_events(tenant_id,occurred_at DESC,id DESC);
            CREATE TRIGGER approval_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON public.organization_approval_audit_events
                FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON TABLE public.organization_approval_policies,public.organization_approval_delegations,
                public.organization_approval_requests,public.organization_approval_audit_events FROM PUBLIC;

            -- A workflow role never creates sign-in permissions. The incumbent must remain eligible.
            CREATE FUNCTION public.approval_position_actor(p_issuer text,p_tenant uuid,p_position uuid)
            RETURNS uuid LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $position$
                SELECT x.assignee_id FROM public.positions p JOIN public.organization_position_occupancies x
                    ON x.tenant_id=p.tenant_id AND x.position_id=p.id
                JOIN public.job_titles t ON t.tenant_id=p.tenant_id AND t.id=p.job_title_id AND t.active
                JOIN public.organization_units u ON u.tenant_id=p.tenant_id AND u.id=p.unit_id AND u.active
                WHERE p.tenant_id=p_tenant AND p.id=p_position AND p.active
                    AND public.workforce_candidate(p_issuer,p_tenant,x.assignee_id)
                    AND NOT EXISTS(WITH RECURSIVE ancestors(id,parent_id,active) AS (
                        SELECT u.id,u.parent_id,u.active
                        UNION SELECT n.id,n.parent_id,n.active FROM public.organization_units n
                        JOIN ancestors a ON n.id=a.parent_id WHERE n.tenant_id=p_tenant
                    ) SELECT 1 FROM ancestors WHERE NOT active);
            $position$;
            CREATE FUNCTION public.approval_stage_actor(p_issuer text,p_tenant uuid,p_policy uuid,p_stage text,p_now timestamptz)
            RETURNS uuid LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $stage$
                WITH current_position AS (
                    SELECT CASE p_stage WHEN 'submit' THEN requester_position_id WHEN 'review' THEN reviewer_position_id
                        WHEN 'approve' THEN approver_position_id END AS id
                    FROM public.organization_approval_policies WHERE tenant_id=p_tenant AND id=p_policy
                ), principal AS (
                    SELECT p.id,p.revision,public.approval_position_actor(p_issuer,p_tenant,p.id) AS actor
                    FROM current_position c JOIN public.positions p ON p.tenant_id=p_tenant AND p.id=c.id
                )
                SELECT CASE WHEN p_stage='submit' THEN p.actor ELSE COALESCE((
                    SELECT d.delegate_id FROM public.organization_approval_delegations d
                    WHERE d.tenant_id=p_tenant AND d.policy_id=p_policy AND d.stage=p_stage AND d.position_id=p.id
                        AND d.position_revision=p.revision AND d.principal_id=p.actor
                        AND d.revoked_at IS NULL AND d.starts_at<=p_now AND d.ends_at>p_now
                        AND public.workforce_candidate(p_issuer,p_tenant,d.delegate_id)
                    ORDER BY d.starts_at DESC,d.id DESC LIMIT 1
                ),p.actor) END FROM principal p;
            $stage$;
            CREATE FUNCTION public.approval_is_manager(p_tenant uuid,p_user uuid) RETURNS boolean
            LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $manager$
                SELECT EXISTS(SELECT 1 FROM public.role_assignments WHERE tenant_id=p_tenant AND user_id=p_user
                    AND role_id='a0120000-0000-4000-8000-000000000012' AND active);
            $manager$;
            REVOKE ALL ON FUNCTION public.approval_position_actor(text,uuid,uuid),
                public.approval_stage_actor(text,uuid,uuid,text,timestamptz),public.approval_is_manager(uuid,uuid) FROM PUBLIC;

            CREATE FUNCTION public.read_organization_approvals(p_issuer text,p_subject text,p_tenant uuid)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
                WITH actor AS MATERIALIZED (
                    SELECT u.id,public.approval_is_manager(p_tenant,u.id) AS manager FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    WHERE u.issuer=p_issuer AND u.subject=p_subject AND public.workforce_candidate(p_issuer,p_tenant,u.id)
                ), policy_roles AS MATERIALIZED (
                    SELECT p.*,public.approval_stage_actor(p_issuer,p_tenant,p.id,'submit',statement_timestamp()) AS submitter,
                        public.approval_stage_actor(p_issuer,p_tenant,p.id,'review',statement_timestamp()) AS reviewer,
                        public.approval_stage_actor(p_issuer,p_tenant,p.id,'approve',statement_timestamp()) AS approver
                    FROM public.organization_approval_policies p WHERE p.tenant_id=p_tenant
                ), scoped_requests AS (
                    SELECT r.*,p.code AS policy_code,p.name_ar AS policy_ar,p.name_en AS policy_en,
                        COALESCE(r.state='submitted' AND p.reviewer=a.id AND r.requester_id<>a.id,false) AS can_review,
                        COALESCE(r.state='reviewed' AND p.approver=a.id AND r.requester_id<>a.id AND r.reviewer_id<>a.id,false) AS can_approve
                    FROM actor a JOIN public.organization_approval_requests r ON r.tenant_id=p_tenant
                    JOIN policy_roles p ON p.id=r.policy_id
                    WHERE a.manager OR a.id IN (r.requester_id,r.reviewer_id,r.approver_id)
                        OR (r.state='submitted' AND p.reviewer=a.id AND r.requester_id<>a.id)
                        OR (r.state='reviewed' AND p.approver=a.id AND r.requester_id<>a.id AND r.reviewer_id<>a.id)
                ), request_page AS (
                    SELECT * FROM scoped_requests ORDER BY (can_review OR can_approve) DESC,created_at DESC,id DESC LIMIT 50
                ), recent AS (
                    SELECT * FROM public.organization_approval_audit_events WHERE tenant_id=p_tenant
                    ORDER BY occurred_at DESC,id DESC LIMIT 25
                ), delegation_page AS (
                    SELECT * FROM public.organization_approval_delegations WHERE tenant_id=p_tenant
                    ORDER BY starts_at DESC,id DESC LIMIT 50
                )
                SELECT jsonb_build_object('snapshotAt',statement_timestamp(),'isManager',a.manager,'requestLimit',50,'eventLimit',25,
                    'requestTotal',(SELECT count(*) FROM scoped_requests),
                    'policies',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',p.id,'code',p.code,'nameAr',p.name_ar,'nameEn',p.name_en,
                        'requesterPositionId',p.requester_position_id,'reviewerPositionId',p.reviewer_position_id,'approverPositionId',p.approver_position_id,
                        'active',p.active,'revision',p.revision,'ready',p.submitter IS NOT NULL AND p.reviewer IS NOT NULL AND p.approver IS NOT NULL
                            AND p.submitter<>p.reviewer AND p.submitter<>p.approver AND p.reviewer<>p.approver,
                        'canSubmit',COALESCE(p.active AND p.submitter=a.id AND p.reviewer IS NOT NULL AND p.approver IS NOT NULL
                            AND p.submitter<>p.reviewer AND p.submitter<>p.approver AND p.reviewer<>p.approver,false)) ORDER BY p.code,p.id)
                        FROM policy_roles p WHERE a.manager OR p.submitter=a.id),'[]'::jsonb),
                    'positions',CASE WHEN a.manager THEN COALESCE((SELECT jsonb_agg(jsonb_build_object('id',p.id,'code',p.code,
                        'assigneeId',public.approval_position_actor(p_issuer,p_tenant,p.id)) ORDER BY p.code,p.id)
                        FROM public.positions p WHERE p.tenant_id=p_tenant AND public.approval_position_actor(p_issuer,p_tenant,p.id) IS NOT NULL),'[]'::jsonb)
                        ELSE '[]'::jsonb END,
                    'candidates',CASE WHEN a.manager THEN COALESCE((SELECT jsonb_agg(jsonb_build_object('userId',u.id,'subject',u.subject) ORDER BY u.id)
                        FROM (SELECT u.id,u.subject FROM public.user_accounts u JOIN public.organization_memberships m ON m.user_id=u.id
                            WHERE m.tenant_id=p_tenant AND public.workforce_candidate(p_issuer,p_tenant,u.id) ORDER BY u.id LIMIT 100) u),'[]'::jsonb)
                        ELSE '[]'::jsonb END,
                    'requests',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',r.id,'policyId',r.policy_id,'policyCode',r.policy_code,
                        'policyNameAr',r.policy_ar,'policyNameEn',r.policy_en,'subject',r.subject,'details',r.details,'state',r.state,'revision',r.revision,
                        'createdAt',r.created_at,'reviewedAt',r.reviewed_at,'decidedAt',r.decided_at,'reviewNote',r.review_note,'decisionNote',r.decision_note,
                        'requesterId',public.workforce_visible_user(p_issuer,r.requester_id),'reviewerId',public.workforce_visible_user(p_issuer,r.reviewer_id),
                        'approverId',public.workforce_visible_user(p_issuer,r.approver_id),'canReview',r.can_review,'canApprove',r.can_approve)
                        ORDER BY (r.can_review OR r.can_approve) DESC,r.created_at DESC,r.id DESC) FROM request_page r),'[]'::jsonb),
                    'delegations',CASE WHEN a.manager THEN COALESCE((SELECT jsonb_agg(jsonb_build_object('id',d.id,'policyId',d.policy_id,'stage',d.stage,
                        'principalId',public.workforce_visible_user(p_issuer,d.principal_id),'delegateId',public.workforce_visible_user(p_issuer,d.delegate_id),
                        'startsAt',d.starts_at,'endsAt',d.ends_at,'revokedAt',d.revoked_at,
                        'effective',COALESCE(d.revoked_at IS NULL AND d.ends_at>statement_timestamp() AND
                            EXISTS(SELECT 1 FROM public.positions p WHERE p.tenant_id=p_tenant AND p.id=d.position_id AND p.revision=d.position_revision)
                            AND public.approval_position_actor(p_issuer,p_tenant,d.position_id)=d.principal_id
                            AND public.approval_stage_actor(p_issuer,p_tenant,d.policy_id,d.stage,statement_timestamp())=d.delegate_id,false))
                        ORDER BY d.starts_at DESC,d.id DESC) FROM delegation_page d),'[]'::jsonb) ELSE '[]'::jsonb END,
                    'events',CASE WHEN a.manager THEN COALESCE((SELECT jsonb_agg(jsonb_build_object('id',e.id,'policyId',e.policy_id,
                        'requestId',e.request_id,'delegationId',e.delegation_id,'actorId',public.workforce_visible_user(p_issuer,e.actor_id),
                        'occurredAt',e.occurred_at,'action',e.action,'before',e.before_state,'after',e.after_state)
                        ORDER BY e.occurred_at DESC,e.id DESC) FROM recent e),'[]'::jsonb) ELSE '[]'::jsonb END) FROM actor a;
            $read$;
            REVOKE ALL ON FUNCTION public.read_organization_approvals(text,text,uuid) FROM PUBLIC;

            CREATE FUNCTION public.apply_organization_approval(p_issuer text,p_subject text,p_tenant uuid,p_operation text,
                p_id uuid,p_expected integer,p_data jsonb,p_audit uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $apply$
            DECLARE v_actor uuid; v_target uuid; v_manager boolean; v_policy public.organization_approval_policies%ROWTYPE;
                v_request public.organization_approval_requests%ROWTYPE; v_delegation public.organization_approval_delegations%ROWTYPE;
                v_policy_id uuid; v_request_id uuid; v_delegation_id uuid; v_pos uuid; v_principal uuid; v_revision integer;
                v_submit uuid; v_review uuid; v_approve uuid; v_active boolean; v_hours integer; v_stage text;
                v_code text; v_ar text; v_en text; v_subject text; v_details text; v_note text; v_action text; v_decision text;
                v_before jsonb; v_after jsonb; v_now timestamptz;
            BEGIN
                IF p_tenant IS NULL OR p_id IS NULL OR p_id='00000000-0000-0000-0000-000000000000'
                    OR p_audit IS NULL OR p_data IS NULL OR p_operation IS NULL OR p_operation NOT IN
                        ('create_policy','policy_status','delegate','revoke','submit','decide') THEN
                    RAISE EXCEPTION 'Invalid approval request' USING ERRCODE='22023'; END IF;
                SELECT id INTO v_actor FROM public.user_accounts WHERE issuer=p_issuer AND subject=p_subject;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF p_operation='delegate' THEN v_target:=(p_data->>'delegateId')::uuid; END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
                PERFORM 1 FROM public.organizations WHERE id=p_tenant AND active FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                PERFORM id FROM public.user_accounts WHERE id=v_actor OR id=v_target ORDER BY id FOR UPDATE;
                IF NOT EXISTS(SELECT 1 FROM public.user_accounts WHERE id=v_actor AND issuer=p_issuer AND subject=p_subject)
                    OR NOT public.workforce_candidate(p_issuer,p_tenant,v_actor) THEN RETURN NULL; END IF;
                v_manager:=public.approval_is_manager(p_tenant,v_actor);
                IF p_operation IN ('create_policy','policy_status','delegate','revoke') AND NOT v_manager THEN RETURN NULL; END IF;
                v_now:=clock_timestamp();
                IF p_operation='create_policy' THEN
                    v_code:=upper(btrim(p_data->>'code') COLLATE "C");
                    v_ar:=btrim(p_data->>'nameAr'); v_en:=btrim(p_data->>'nameEn');
                    IF v_code IS NULL OR v_code !~ '^[A-Z0-9][A-Z0-9._-]{0,79}$' OR v_ar IS NULL OR length(v_ar) NOT BETWEEN 1 AND 250
                        OR v_en IS NULL OR length(v_en) NOT BETWEEN 1 AND 250 OR p_expected IS NOT NULL THEN
                        RAISE EXCEPTION 'Invalid policy fields' USING ERRCODE='22023'; END IF;
                    v_submit:=public.approval_position_actor(p_issuer,p_tenant,(p_data->>'requesterPositionId')::uuid);
                    v_review:=public.approval_position_actor(p_issuer,p_tenant,(p_data->>'reviewerPositionId')::uuid);
                    v_approve:=public.approval_position_actor(p_issuer,p_tenant,(p_data->>'approverPositionId')::uuid);
                    IF v_submit IS NULL OR v_review IS NULL OR v_approve IS NULL OR v_submit=v_review OR v_submit=v_approve OR v_review=v_approve THEN
                        RAISE EXCEPTION 'Three distinct eligible incumbents required' USING ERRCODE='23514'; END IF;
                    IF EXISTS(SELECT 1 FROM public.organization_approval_policies WHERE tenant_id=p_tenant AND upper(code COLLATE "C")=v_code) THEN
                        RAISE EXCEPTION 'Duplicate policy code' USING ERRCODE='23505'; END IF;
                    INSERT INTO public.organization_approval_policies(tenant_id,id,code,name_ar,name_en,requester_position_id,reviewer_position_id,approver_position_id)
                        VALUES(p_tenant,p_id,v_code,v_ar,v_en,(p_data->>'requesterPositionId')::uuid,
                            (p_data->>'reviewerPositionId')::uuid,(p_data->>'approverPositionId')::uuid);
                    v_policy_id:=p_id; v_action:='policy_created';
                    v_after:=jsonb_build_object('code',v_code,'active',true,'revision',1);
                ELSIF p_operation='policy_status' THEN
                    SELECT * INTO v_policy FROM public.organization_approval_policies WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    v_active:=(p_data->>'active')::boolean;
                    IF p_expected IS NULL OR v_active IS NULL THEN RAISE EXCEPTION 'Invalid status request' USING ERRCODE='22023'; END IF;
                    IF p_expected<>v_policy.revision THEN RAISE EXCEPTION 'Stale policy revision' USING ERRCODE='40001'; END IF;
                    IF v_active=v_policy.active THEN RETURN p_id; END IF;
                    IF v_active THEN
                        v_submit:=public.approval_stage_actor(p_issuer,p_tenant,p_id,'submit',v_now);
                        v_review:=public.approval_stage_actor(p_issuer,p_tenant,p_id,'review',v_now);
                        v_approve:=public.approval_stage_actor(p_issuer,p_tenant,p_id,'approve',v_now);
                        IF v_submit IS NULL OR v_review IS NULL OR v_approve IS NULL OR v_submit=v_review OR v_submit=v_approve OR v_review=v_approve THEN
                            RAISE EXCEPTION 'Policy responsibilities unavailable' USING ERRCODE='23514'; END IF;
                    END IF;
                    UPDATE public.organization_approval_policies SET active=v_active,revision=revision+1 WHERE tenant_id=p_tenant AND id=p_id;
                    v_policy_id:=p_id; v_action:='policy_status';
                    v_before:=jsonb_build_object('active',v_policy.active,'revision',v_policy.revision);
                    v_after:=jsonb_build_object('active',v_active,'revision',v_policy.revision+1);
                ELSIF p_operation='delegate' THEN
                    v_policy_id:=(p_data->>'policyId')::uuid; v_stage:=p_data->>'stage'; v_hours:=(p_data->>'hours')::integer;
                    IF v_stage IS NULL OR v_stage NOT IN ('review','approve') OR v_hours IS NULL OR v_hours NOT BETWEEN 1 AND 168
                        OR v_target IS NULL OR p_expected IS NOT NULL THEN RAISE EXCEPTION 'Invalid delegation fields' USING ERRCODE='22023'; END IF;
                    SELECT * INTO v_policy FROM public.organization_approval_policies WHERE tenant_id=p_tenant AND id=v_policy_id FOR UPDATE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    v_pos:=CASE v_stage WHEN 'review' THEN v_policy.reviewer_position_id ELSE v_policy.approver_position_id END;
                    v_principal:=public.approval_position_actor(p_issuer,p_tenant,v_pos);
                    SELECT revision INTO v_revision FROM public.positions WHERE tenant_id=p_tenant AND id=v_pos;
                    IF NOT public.workforce_candidate(p_issuer,p_tenant,v_target) THEN RETURN NULL; END IF;
                    IF v_principal IS NULL OR v_principal=v_target
                        OR v_target=public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'submit',v_now)
                        OR v_target=public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,CASE v_stage WHEN 'review' THEN 'approve' ELSE 'review' END,v_now)
                        OR EXISTS(SELECT 1 FROM public.organization_approval_delegations WHERE tenant_id=p_tenant AND policy_id=v_policy_id
                            AND stage=v_stage AND revoked_at IS NULL AND ends_at>v_now) THEN
                        RAISE EXCEPTION 'Conflicting or overlapping delegation' USING ERRCODE='23514'; END IF;
                    INSERT INTO public.organization_approval_delegations(tenant_id,id,policy_id,stage,position_id,position_revision,principal_id,delegate_id,starts_at,ends_at)
                        VALUES(p_tenant,p_id,v_policy_id,v_stage,v_pos,v_revision,v_principal,v_target,v_now,v_now+make_interval(hours=>v_hours));
                    v_delegation_id:=p_id; v_action:='delegated';
                    v_after:=jsonb_build_object('stage',v_stage,'endsAt',v_now+make_interval(hours=>v_hours),'revoked',false);
                ELSIF p_operation='revoke' THEN
                    SELECT * INTO v_delegation FROM public.organization_approval_delegations WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    IF v_delegation.revoked_at IS NOT NULL THEN RETURN p_id; END IF;
                    UPDATE public.organization_approval_delegations SET revoked_at=v_now WHERE tenant_id=p_tenant AND id=p_id;
                    v_policy_id:=v_delegation.policy_id; v_delegation_id:=p_id; v_action:='revoked';
                    v_before:=jsonb_build_object('stage',v_delegation.stage,'revoked',false);
                    v_after:=jsonb_build_object('stage',v_delegation.stage,'revoked',true);
                ELSIF p_operation='submit' THEN
                    v_policy_id:=(p_data->>'policyId')::uuid;
                    SELECT * INTO v_policy FROM public.organization_approval_policies WHERE tenant_id=p_tenant AND id=v_policy_id AND active FOR SHARE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    v_submit:=public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'submit',v_now);
                    v_review:=public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'review',v_now);
                    v_approve:=public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'approve',v_now);
                    IF v_submit IS DISTINCT FROM v_actor THEN RETURN NULL; END IF;
                    IF v_review IS NULL OR v_approve IS NULL OR v_submit=v_review OR v_submit=v_approve OR v_review=v_approve THEN
                        RAISE EXCEPTION 'Approval path unavailable' USING ERRCODE='23514'; END IF;
                    v_subject:=btrim(p_data->>'subject'); v_details:=btrim(p_data->>'details');
                    IF v_subject IS NULL OR length(v_subject) NOT BETWEEN 1 AND 160 OR v_details IS NULL OR length(v_details) NOT BETWEEN 1 AND 1000
                        OR p_expected IS NOT NULL THEN RAISE EXCEPTION 'Invalid administrative request' USING ERRCODE='22023'; END IF;
                    INSERT INTO public.organization_approval_requests(tenant_id,id,policy_id,subject,details,state,requester_id,created_at)
                        VALUES(p_tenant,p_id,v_policy_id,v_subject,v_details,'submitted',v_actor,v_now);
                    v_request_id:=p_id; v_action:='submitted'; v_after:=jsonb_build_object('state','submitted','revision',1);
                ELSE
                    SELECT * INTO v_request FROM public.organization_approval_requests WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    v_decision:=p_data->>'decision'; v_note:=NULLIF(btrim(p_data->>'note'),'');
                    IF v_decision IS NULL OR v_decision NOT IN ('reviewed','returned','approved','rejected') OR p_expected IS NULL
                        OR length(v_note)>500 OR (v_decision IN ('returned','rejected') AND (v_note IS NULL OR length(v_note)<3)) THEN
                        RAISE EXCEPTION 'Invalid decision fields' USING ERRCODE='22023'; END IF;
                    v_policy_id:=v_request.policy_id; v_request_id:=p_id;
                    -- No revision/state disclosure to someone who cannot act on this request.
                    IF v_decision IN ('reviewed','returned') THEN
                        IF public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'review',v_now) IS DISTINCT FROM v_actor
                            OR v_request.requester_id=v_actor THEN RETURN NULL; END IF;
                        IF v_request.revision<>p_expected OR v_request.state<>'submitted' THEN RAISE EXCEPTION 'Stale review' USING ERRCODE='40001'; END IF;
                        UPDATE public.organization_approval_requests SET state=v_decision,revision=revision+1,reviewer_id=v_actor,reviewed_at=v_now,review_note=v_note
                            WHERE tenant_id=p_tenant AND id=p_id;
                    ELSE
                        IF public.approval_stage_actor(p_issuer,p_tenant,v_policy_id,'approve',v_now) IS DISTINCT FROM v_actor
                            OR v_request.requester_id=v_actor OR v_request.reviewer_id=v_actor THEN RETURN NULL; END IF;
                        IF v_request.revision<>p_expected OR v_request.state<>'reviewed' THEN RAISE EXCEPTION 'Review required or stale approval' USING ERRCODE='40001'; END IF;
                        UPDATE public.organization_approval_requests SET state=v_decision,revision=revision+1,approver_id=v_actor,decided_at=v_now,decision_note=v_note
                            WHERE tenant_id=p_tenant AND id=p_id;
                    END IF;
                    v_action:=v_decision; v_before:=jsonb_build_object('state',v_request.state,'revision',v_request.revision);
                    v_after:=jsonb_build_object('state',v_decision,'revision',v_request.revision+1);
                END IF;
                INSERT INTO public.organization_approval_audit_events(id,tenant_id,policy_id,request_id,delegation_id,actor_id,occurred_at,action,before_state,after_state)
                    VALUES(p_audit,p_tenant,v_policy_id,v_request_id,v_delegation_id,v_actor,v_now,v_action,v_before,v_after);
                RETURN p_id;
            END;
            $apply$;
            REVOKE ALL ON FUNCTION public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a verified pre-migration backup to roll back institutional approvals and audit.");
}
