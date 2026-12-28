using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261228002100_GovernanceDecisionRegister")]
public sealed class GovernanceDecisionRegister : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.organization_governance_bodies (
            tenant_id uuid NOT NULL REFERENCES public.organizations(id), id uuid NOT NULL,
            code varchar(80) NOT NULL CHECK(code ~ '^[A-Z0-9][A-Z0-9._-]{0,79}$'),
            kind text NOT NULL CHECK(kind IN ('board','committee')),
            name_ar varchar(250) NOT NULL CHECK(length(btrim(name_ar))>0),
            name_en varchar(250) NOT NULL CHECK(length(btrim(name_en))>0),
            created_at timestamptz NOT NULL,
            PRIMARY KEY(tenant_id,id), UNIQUE(tenant_id,code)
        );
        CREATE TABLE public.organization_governance_meetings (
            tenant_id uuid NOT NULL, id uuid NOT NULL, body_id uuid NOT NULL,
            reference varchar(80) NOT NULL CHECK(reference ~ '^[A-Z0-9][A-Z0-9._-]{0,79}$'),
            meeting_date date NOT NULL, title varchar(160) NOT NULL CHECK(length(btrim(title))>0),
            minutes_summary varchar(2000) NOT NULL CHECK(length(btrim(minutes_summary))>0),
            created_at timestamptz NOT NULL,
            PRIMARY KEY(tenant_id,id), UNIQUE(tenant_id,body_id,reference),
            FOREIGN KEY(tenant_id,body_id) REFERENCES public.organization_governance_bodies(tenant_id,id)
        );
        CREATE TABLE public.organization_governance_resolutions (
            tenant_id uuid NOT NULL, id uuid NOT NULL, meeting_id uuid NOT NULL,
            code varchar(80) NOT NULL CHECK(code ~ '^[A-Z0-9][A-Z0-9._-]{0,79}$'),
            title varchar(160) NOT NULL CHECK(length(btrim(title))>0),
            decision_text varchar(2000) NOT NULL CHECK(length(btrim(decision_text))>0),
            responsible_unit_id uuid NOT NULL, due_date date NOT NULL,
            progress integer NOT NULL DEFAULT 0 CHECK(progress BETWEEN 0 AND 100),
            progress_note varchar(500), revision integer NOT NULL DEFAULT 1 CHECK(revision>0),
            created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL,
            PRIMARY KEY(tenant_id,id), UNIQUE(tenant_id,meeting_id,code),
            FOREIGN KEY(tenant_id,meeting_id) REFERENCES public.organization_governance_meetings(tenant_id,id),
            FOREIGN KEY(tenant_id,responsible_unit_id) REFERENCES public.organization_units(tenant_id,id),
            CHECK(progress=0 OR (progress_note IS NOT NULL AND length(btrim(progress_note))>=3))
        );
        CREATE INDEX ix_governance_meetings_parent ON public.organization_governance_meetings(tenant_id,body_id,meeting_date DESC,id DESC);
        CREATE INDEX ix_governance_resolutions_parent ON public.organization_governance_resolutions(tenant_id,meeting_id,due_date,id);
        CREATE TABLE public.organization_governance_register_audit (
            id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES public.organizations(id),
            actor_id uuid NOT NULL REFERENCES public.user_accounts(id), occurred_at timestamptz NOT NULL,
            body_id uuid, meeting_id uuid, resolution_id uuid,
            action text NOT NULL CHECK(action IN ('body_recorded','meeting_recorded','resolution_recorded','progress_recorded')),
            before_state jsonb, after_state jsonb NOT NULL,
            CHECK(num_nonnulls(body_id,meeting_id,resolution_id)=1),
            CHECK((action='progress_recorded')=(before_state IS NOT NULL)),
            FOREIGN KEY(tenant_id,body_id) REFERENCES public.organization_governance_bodies(tenant_id,id),
            FOREIGN KEY(tenant_id,meeting_id) REFERENCES public.organization_governance_meetings(tenant_id,id),
            FOREIGN KEY(tenant_id,resolution_id) REFERENCES public.organization_governance_resolutions(tenant_id,id)
        );
        CREATE INDEX ix_governance_register_audit ON public.organization_governance_register_audit(tenant_id,occurred_at DESC,id DESC);
        CREATE TRIGGER governance_register_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON public.organization_governance_register_audit
            FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
        CREATE TRIGGER governance_body_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON public.organization_governance_bodies
            FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
        CREATE TRIGGER governance_meeting_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON public.organization_governance_meetings
            FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
        REVOKE ALL ON TABLE public.organization_governance_bodies,public.organization_governance_meetings,
            public.organization_governance_resolutions,public.organization_governance_register_audit FROM PUBLIC;

        -- Managers may record previously approved external minutes/decisions and track implementation.
        -- This does not cast a vote, sign minutes, or create legal approval.
        CREATE FUNCTION public.apply_organization_governance_register(p_issuer text,p_subject text,p_tenant uuid,p_operation text,
            p_id uuid,p_expected integer,p_data jsonb,p_audit uuid)
        RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $apply$
        DECLARE v_actor uuid; v_now timestamptz; v_code text; v_title text; v_kind text; v_ar text; v_en text; v_text text;
            v_parent uuid; v_date date; v_unit uuid; v_progress integer; v_note text; v_meeting_date date;
            v_body uuid; v_meeting uuid; v_resolution uuid; v_action text; v_before jsonb; v_after jsonb;
            v_record public.organization_governance_resolutions%ROWTYPE;
        BEGIN
            IF p_id IS NULL OR p_id='00000000-0000-0000-0000-000000000000' OR p_audit IS NULL OR p_data IS NULL
                OR p_operation IS NULL OR p_operation NOT IN ('body','meeting','resolution','progress') THEN
                RAISE EXCEPTION 'Invalid register request' USING ERRCODE='22023'; END IF;
            SELECT id INTO v_actor FROM public.user_accounts WHERE issuer=p_issuer AND subject=p_subject;
            IF NOT FOUND THEN RETURN NULL; END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
            PERFORM 1 FROM public.organizations WHERE id=p_tenant AND active FOR UPDATE;
            IF NOT FOUND THEN RETURN NULL; END IF;
            PERFORM 1 FROM public.user_accounts WHERE id=v_actor AND issuer=p_issuer AND subject=p_subject FOR UPDATE;
            IF NOT FOUND OR NOT public.workforce_candidate(p_issuer,p_tenant,v_actor)
                OR NOT public.approval_is_manager(p_tenant,v_actor) THEN RETURN NULL; END IF;
            v_now:=clock_timestamp();
            IF p_operation<>'progress' THEN
                v_code:=upper(btrim(p_data->>'code') COLLATE "C");
                IF p_expected IS NOT NULL OR v_code IS NULL OR v_code !~ '^[A-Z0-9][A-Z0-9._-]{0,79}$' THEN
                    RAISE EXCEPTION 'Invalid reference code' USING ERRCODE='22023'; END IF;
            END IF;
            IF p_operation='body' THEN
                v_kind:=p_data->>'kind'; v_ar:=btrim(p_data->>'nameAr'); v_en:=btrim(p_data->>'nameEn');
                IF v_kind IS NULL OR v_kind NOT IN ('board','committee') OR v_ar IS NULL OR length(v_ar) NOT BETWEEN 1 AND 250
                    OR v_en IS NULL OR length(v_en) NOT BETWEEN 1 AND 250 THEN RAISE EXCEPTION 'Invalid body' USING ERRCODE='22023'; END IF;
                INSERT INTO public.organization_governance_bodies(tenant_id,id,code,kind,name_ar,name_en,created_at)
                    VALUES(p_tenant,p_id,v_code,v_kind,v_ar,v_en,v_now);
                v_body:=p_id; v_action:='body_recorded'; v_after:=jsonb_build_object('code',v_code,'kind',v_kind,'nameAr',v_ar,'nameEn',v_en);
            ELSIF p_operation='meeting' THEN
                v_parent:=(p_data->>'bodyId')::uuid; v_date:=(p_data->>'date')::date;
                v_title:=btrim(p_data->>'title');v_text:=btrim(p_data->>'summary');
                IF v_parent IS NULL OR v_date IS NULL OR v_date>(v_now AT TIME ZONE 'UTC')::date OR v_date<date '1900-01-01'
                    OR v_title IS NULL OR length(v_title) NOT BETWEEN 1 AND 160 OR v_text IS NULL OR length(v_text) NOT BETWEEN 1 AND 2000
                    THEN RAISE EXCEPTION 'Invalid meeting' USING ERRCODE='22023'; END IF;
                IF NOT EXISTS(SELECT 1 FROM public.organization_governance_bodies WHERE tenant_id=p_tenant AND id=v_parent) THEN
                    RETURN NULL; END IF;
                INSERT INTO public.organization_governance_meetings(tenant_id,id,body_id,reference,meeting_date,title,minutes_summary,created_at)
                    VALUES(p_tenant,p_id,v_parent,v_code,v_date,v_title,v_text,v_now);
                v_meeting:=p_id; v_action:='meeting_recorded';v_after:=jsonb_build_object('reference',v_code,'bodyId',v_parent,'date',v_date,'title',v_title,'summary',v_text);
            ELSIF p_operation='resolution' THEN
                v_parent:=(p_data->>'meetingId')::uuid;v_unit:=(p_data->>'unitId')::uuid;v_date:=(p_data->>'date')::date;
                v_title:=btrim(p_data->>'title');v_text:=btrim(p_data->>'summary');
                IF v_parent IS NULL OR v_unit IS NULL OR v_date IS NULL OR v_date>date '9999-12-31'
                    OR v_title IS NULL OR length(v_title) NOT BETWEEN 1 AND 160 OR v_text IS NULL OR length(v_text) NOT BETWEEN 1 AND 2000
                    THEN RAISE EXCEPTION 'Invalid resolution' USING ERRCODE='22023'; END IF;
                SELECT meeting_date INTO v_meeting_date FROM public.organization_governance_meetings WHERE tenant_id=p_tenant AND id=v_parent;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF v_date<v_meeting_date OR NOT EXISTS(SELECT 1 FROM public.organization_units WHERE tenant_id=p_tenant AND id=v_unit AND active)
                    THEN RAISE EXCEPTION 'Invalid resolution responsibility or due date' USING ERRCODE='23514'; END IF;
                INSERT INTO public.organization_governance_resolutions(tenant_id,id,meeting_id,code,title,decision_text,responsible_unit_id,due_date,created_at,updated_at)
                    VALUES(p_tenant,p_id,v_parent,v_code,v_title,v_text,v_unit,v_date,v_now,v_now);
                v_resolution:=p_id;v_action:='resolution_recorded';
                v_after:=jsonb_build_object('code',v_code,'meetingId',v_parent,'title',v_title,'decision',v_text,'unitId',v_unit,'dueDate',v_date,'progress',0,'revision',1);
            ELSE
                v_progress:=(p_data->>'progress')::integer;v_note:=btrim(p_data->>'note');
                IF p_expected IS NULL OR v_progress IS NULL OR v_progress NOT BETWEEN 1 AND 100 OR v_note IS NULL OR length(v_note) NOT BETWEEN 3 AND 500
                    THEN RAISE EXCEPTION 'Invalid follow-up' USING ERRCODE='22023'; END IF;
                SELECT * INTO v_record FROM public.organization_governance_resolutions WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                IF v_record.revision<>p_expected OR v_progress<=v_record.progress OR v_record.progress=100
                    THEN RAISE EXCEPTION 'Stale or non-increasing progress' USING ERRCODE='40001'; END IF;
                UPDATE public.organization_governance_resolutions SET progress=v_progress,progress_note=v_note,revision=revision+1,updated_at=v_now
                    WHERE tenant_id=p_tenant AND id=p_id;
                v_resolution:=p_id;v_action:='progress_recorded';
                v_before:=jsonb_build_object('progress',v_record.progress,'note',v_record.progress_note,'revision',v_record.revision);
                v_after:=jsonb_build_object('progress',v_progress,'note',v_note,'revision',v_record.revision+1);
            END IF;
            INSERT INTO public.organization_governance_register_audit(id,tenant_id,actor_id,occurred_at,body_id,meeting_id,resolution_id,action,before_state,after_state)
                VALUES(p_audit,p_tenant,v_actor,v_now,v_body,v_meeting,v_resolution,v_action,v_before,v_after);
            RETURN p_id;
        END;
        $apply$;

        CREATE FUNCTION public.read_organization_governance_register(p_issuer text,p_subject text,p_tenant uuid,p_resource text,p_parent uuid,p_offset integer)
        RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
        DECLARE v_actor uuid; v_total bigint; v_rows jsonb;
        BEGIN
            IF p_resource IS NULL OR p_offset IS NULL OR p_resource NOT IN ('bodies','meetings','resolutions','audit') OR p_offset NOT BETWEEN 0 AND 10000
                OR (p_resource IN ('meetings','resolutions','audit'))<>(p_parent IS NOT NULL) THEN RETURN NULL; END IF;
            SELECT u.id INTO v_actor FROM public.user_accounts u JOIN public.organizations o ON o.id=p_tenant AND o.active
                WHERE u.issuer=p_issuer AND u.subject=p_subject AND public.workforce_candidate(p_issuer,p_tenant,u.id)
                AND public.approval_is_manager(p_tenant,u.id);
            IF NOT FOUND THEN RETURN NULL; END IF;
            IF p_resource='bodies' THEN
                SELECT count(*) INTO v_total FROM public.organization_governance_bodies WHERE tenant_id=p_tenant;
                SELECT jsonb_agg(to_jsonb(x) ORDER BY x.code,x.id) INTO v_rows FROM (
                    SELECT id,code,kind,name_ar,name_en FROM public.organization_governance_bodies WHERE tenant_id=p_tenant
                    ORDER BY code,id LIMIT 25 OFFSET p_offset) x;
            ELSIF p_resource='meetings' THEN
                IF NOT EXISTS(SELECT 1 FROM public.organization_governance_bodies WHERE tenant_id=p_tenant AND id=p_parent) THEN RETURN NULL; END IF;
                SELECT count(*) INTO v_total FROM public.organization_governance_meetings WHERE tenant_id=p_tenant AND body_id=p_parent;
                SELECT jsonb_agg(to_jsonb(x) ORDER BY x.meeting_date DESC,x.id DESC) INTO v_rows FROM (
                    SELECT id,reference,meeting_date,title,minutes_summary FROM public.organization_governance_meetings WHERE tenant_id=p_tenant AND body_id=p_parent
                    ORDER BY meeting_date DESC,id DESC LIMIT 25 OFFSET p_offset) x;
            ELSIF p_resource='resolutions' THEN
                IF NOT EXISTS(SELECT 1 FROM public.organization_governance_meetings WHERE tenant_id=p_tenant AND id=p_parent) THEN RETURN NULL; END IF;
                SELECT count(*) INTO v_total FROM public.organization_governance_resolutions WHERE tenant_id=p_tenant AND meeting_id=p_parent;
                SELECT jsonb_agg(to_jsonb(x) ORDER BY x.due_date,x.id) INTO v_rows FROM (
                    SELECT r.id,r.code,r.title,r.decision_text,r.responsible_unit_id,u.code AS unit_code,u.name_ar AS unit_ar,u.name_en AS unit_en,
                        r.due_date,r.progress,r.progress_note,r.revision,r.progress<100 AND r.due_date<(statement_timestamp() AT TIME ZONE 'UTC')::date AS overdue
                    FROM public.organization_governance_resolutions r JOIN public.organization_units u ON u.tenant_id=r.tenant_id AND u.id=r.responsible_unit_id
                    WHERE r.tenant_id=p_tenant AND r.meeting_id=p_parent ORDER BY r.due_date,r.id LIMIT 25 OFFSET p_offset) x;
            ELSIF p_resource='audit' THEN
                IF NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=p_tenant AND id=p_parent) THEN RETURN NULL; END IF;
                SELECT count(*) INTO v_total FROM public.organization_governance_register_audit WHERE tenant_id=p_tenant AND resolution_id=p_parent;
                SELECT jsonb_agg(to_jsonb(x) ORDER BY x.occurred_at DESC,x.id DESC) INTO v_rows FROM (
                    SELECT id,occurred_at,action,before_state,after_state FROM public.organization_governance_register_audit
                    WHERE tenant_id=p_tenant AND resolution_id=p_parent ORDER BY occurred_at DESC,id DESC LIMIT 25 OFFSET p_offset) x;
            ELSE RETURN NULL;
            END IF;
            RETURN jsonb_build_object('resource',p_resource,'total',v_total,'offset',p_offset,'pageSize',25,'rows',COALESCE(v_rows,'[]'::jsonb));
        END;
        $read$;
        REVOKE ALL ON FUNCTION public.read_organization_governance_register(text,text,uuid,text,uuid,integer),
            public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid) FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.read_organization_governance_register(text,text,uuid,text,uuid,integer);
        DROP FUNCTION public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid);
        DROP TABLE public.organization_governance_register_audit,public.organization_governance_resolutions,
            public.organization_governance_meetings,public.organization_governance_bodies;
        """);
}
