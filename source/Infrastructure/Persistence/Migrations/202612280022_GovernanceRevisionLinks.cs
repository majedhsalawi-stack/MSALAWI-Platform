using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261228002200_GovernanceRevisionLinks")]
public sealed class GovernanceRevisionLinks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Owner-only persistence candidate. No runtime grant or API route in 22B.2.
        CREATE TABLE public.organization_governance_revision_links (
            tenant_id uuid NOT NULL, new_resolution_id uuid NOT NULL,
            predecessor_id uuid NOT NULL, root_resolution_id uuid NOT NULL,
            lineage_version integer NOT NULL CHECK(lineage_version >= 2),
            predecessor_version integer NOT NULL CHECK(predecessor_version >= 1),
            prior_progress integer NOT NULL CHECK(prior_progress BETWEEN 0 AND 100),
            kind text NOT NULL CHECK(kind IN ('correction','supersession')),
            external_authority_reference varchar(160) NOT NULL CHECK(length(btrim(external_authority_reference)) BETWEEN 3 AND 160),
            reason varchar(500) NOT NULL CHECK(length(btrim(reason)) BETWEEN 3 AND 500),
            actor_id uuid NOT NULL REFERENCES public.user_accounts(id), recorded_at timestamptz NOT NULL,
            PRIMARY KEY(tenant_id,new_resolution_id),
            UNIQUE(tenant_id,predecessor_id),
            UNIQUE(tenant_id,root_resolution_id,lineage_version),
            FOREIGN KEY(tenant_id,new_resolution_id) REFERENCES public.organization_governance_resolutions(tenant_id,id),
            FOREIGN KEY(tenant_id,predecessor_id) REFERENCES public.organization_governance_resolutions(tenant_id,id),
            FOREIGN KEY(tenant_id,root_resolution_id) REFERENCES public.organization_governance_resolutions(tenant_id,id),
            CHECK(new_resolution_id<>predecessor_id AND new_resolution_id<>root_resolution_id),
            CHECK((lineage_version=2)=(predecessor_id=root_resolution_id))
        );
        REVOKE ALL ON TABLE public.organization_governance_revision_links FROM PUBLIC;
        CREATE TRIGGER governance_revision_link_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
            ON public.organization_governance_revision_links FOR EACH STATEMENT
            EXECUTE FUNCTION public.reject_audit_mutation();

        CREATE FUNCTION public.protect_governance_resolution_history() RETURNS trigger
            LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $protect$
        BEGIN
            IF (NEW.tenant_id,NEW.id,NEW.meeting_id,NEW.code,NEW.title,NEW.decision_text,NEW.responsible_unit_id,NEW.due_date,NEW.created_at)
                IS DISTINCT FROM
               (OLD.tenant_id,OLD.id,OLD.meeting_id,OLD.code,OLD.title,OLD.decision_text,OLD.responsible_unit_id,OLD.due_date,OLD.created_at)
            THEN RAISE EXCEPTION 'Recorded governance content is immutable' USING ERRCODE='55000'; END IF;
            IF EXISTS(SELECT 1 FROM public.organization_governance_revision_links
                WHERE tenant_id=OLD.tenant_id AND predecessor_id=OLD.id) THEN
                RAISE EXCEPTION 'Historical governance record cannot be updated' USING ERRCODE='40001';
            END IF;
            RETURN NEW;
        END;
        $protect$;
        REVOKE ALL ON FUNCTION public.protect_governance_resolution_history() FROM PUBLIC;
        CREATE TRIGGER governance_resolution_history BEFORE UPDATE ON public.organization_governance_resolutions
            FOR EACH ROW EXECUTE FUNCTION public.protect_governance_resolution_history();
        CREATE TRIGGER governance_resolution_no_delete BEFORE DELETE OR TRUNCATE ON public.organization_governance_resolutions
            FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();

        -- Existing register writer already validates active meeting/unit, input lengths,
        -- unique code, contemporaneous manager authority and atomic audit insertion.
        -- Both paths acquire the same tenant advisory lock and organization/user locks.
        CREATE FUNCTION public.apply_organization_governance_revision(p_issuer text,p_subject text,p_tenant uuid,
            p_predecessor uuid,p_new uuid,p_expected_lineage integer,p_expected_record integer,
            p_kind text,p_data jsonb,p_audit uuid) RETURNS uuid
            LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $revise$
        DECLARE v_actor uuid; v_root uuid; v_lineage integer; v_code text; v_authority text; v_reason text; v_created uuid;
            v_previous public.organization_governance_resolutions%ROWTYPE; v_recorded_at timestamptz;
        BEGIN
            IF p_tenant IS NULL OR p_predecessor IS NULL OR p_new IS NULL OR p_audit IS NULL
                OR p_tenant='00000000-0000-0000-0000-000000000000'
                OR p_predecessor='00000000-0000-0000-0000-000000000000'
                OR p_new='00000000-0000-0000-0000-000000000000' OR p_new=p_predecessor
                OR p_expected_lineage IS NULL OR p_expected_lineage<1
                OR p_expected_record IS NULL OR p_expected_record<1
                OR p_kind IS NULL OR p_kind NOT IN ('correction','supersession')
                OR jsonb_typeof(p_data) IS DISTINCT FROM 'object'
            THEN RAISE EXCEPTION 'Invalid governance revision request' USING ERRCODE='22023'; END IF;

            SELECT id INTO v_actor FROM public.user_accounts WHERE issuer=p_issuer AND subject=p_subject;
            IF NOT FOUND THEN RETURN NULL; END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
            PERFORM 1 FROM public.organizations WHERE id=p_tenant AND active FOR UPDATE;
            IF NOT FOUND THEN RETURN NULL; END IF;
            PERFORM 1 FROM public.user_accounts WHERE id=v_actor AND issuer=p_issuer AND subject=p_subject FOR UPDATE;
            IF NOT FOUND OR NOT public.workforce_candidate(p_issuer,p_tenant,v_actor)
                OR NOT public.approval_is_manager(p_tenant,v_actor) THEN RETURN NULL; END IF;
            SELECT * INTO v_previous FROM public.organization_governance_resolutions
                WHERE tenant_id=p_tenant AND id=p_predecessor FOR UPDATE;
            IF NOT FOUND THEN RETURN NULL; END IF;
            IF EXISTS(SELECT 1 FROM public.organization_governance_revision_links
                WHERE tenant_id=p_tenant AND predecessor_id=p_predecessor) THEN
                RAISE EXCEPTION 'Governance predecessor is not current' USING ERRCODE='40001'; END IF;
            SELECT root_resolution_id,lineage_version INTO v_root,v_lineage
                FROM public.organization_governance_revision_links WHERE tenant_id=p_tenant AND new_resolution_id=p_predecessor;
            IF NOT FOUND THEN v_root:=p_predecessor; v_lineage:=1; END IF;
            IF v_lineage<>p_expected_lineage OR v_previous.revision<>p_expected_record OR v_lineage=2147483647 THEN
                RAISE EXCEPTION 'Stale governance revision' USING ERRCODE='40001'; END IF;
            IF p_new=v_root OR EXISTS(SELECT 1 FROM public.organization_governance_resolutions
                WHERE tenant_id=p_tenant AND id=p_new) THEN
                RAISE EXCEPTION 'Governance revision identifier is already used' USING ERRCODE='23505'; END IF;

            v_code:=btrim(p_data->>'code');
            v_authority:=btrim(p_data->>'externalAuthorityReference',chr(32)||chr(9)||chr(10)||chr(13));
            v_reason:=btrim(p_data->>'reason',chr(32)||chr(9)||chr(10)||chr(13));
            IF jsonb_typeof(p_data->'code') IS DISTINCT FROM 'string'
                OR v_code IS NULL OR v_code COLLATE "C" !~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$'
                OR jsonb_typeof(p_data->'externalAuthorityReference') IS DISTINCT FROM 'string'
                OR v_authority IS NULL OR length(v_authority) NOT BETWEEN 3 AND 160
                OR v_authority ~ '[[:cntrl:]]'
                OR jsonb_typeof(p_data->'reason') IS DISTINCT FROM 'string'
                OR v_reason IS NULL OR length(v_reason) NOT BETWEEN 3 AND 500
                OR translate(v_reason,chr(9)||chr(10)||chr(13),'') ~ '[[:cntrl:]]'
            THEN RAISE EXCEPTION 'Invalid governance revision reference or reason' USING ERRCODE='22023'; END IF;

            -- This insert and its original-format audit event are in the same
            -- transaction as the immutable correction/supersession link. The
            -- original's progress is never copied to the new resolution.
            v_created:=public.apply_organization_governance_register(p_issuer,p_subject,p_tenant,
                'resolution',p_new,NULL,p_data,p_audit);
            IF v_created IS NULL THEN RETURN NULL; END IF;
            IF v_created IS DISTINCT FROM p_new THEN
                RAISE EXCEPTION 'Unexpected revision identifier' USING ERRCODE='55000'; END IF;
            SELECT created_at INTO STRICT v_recorded_at FROM public.organization_governance_resolutions
                WHERE tenant_id=p_tenant AND id=p_new;
            INSERT INTO public.organization_governance_revision_links(tenant_id,new_resolution_id,predecessor_id,root_resolution_id,
                lineage_version,predecessor_version,prior_progress,kind,external_authority_reference,reason,actor_id,recorded_at)
            VALUES(p_tenant,p_new,p_predecessor,v_root,v_lineage+1,v_previous.revision,v_previous.progress,
                p_kind,v_authority,v_reason,v_actor,v_recorded_at);
            RETURN p_new;
        END;
        $revise$;
        REVOKE ALL ON FUNCTION public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)
            FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $preserve$
        BEGIN
            IF EXISTS(SELECT 1 FROM public.organization_governance_revision_links) THEN
                RAISE EXCEPTION 'Cannot downgrade recorded governance revision history' USING ERRCODE='55000';
            END IF;
        END;
        $preserve$;
        DROP FUNCTION public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid);
        DROP TRIGGER governance_resolution_no_delete ON public.organization_governance_resolutions;
        DROP TRIGGER governance_resolution_history ON public.organization_governance_resolutions;
        DROP FUNCTION public.protect_governance_resolution_history();
        DROP TABLE public.organization_governance_revision_links;
        """);
}
