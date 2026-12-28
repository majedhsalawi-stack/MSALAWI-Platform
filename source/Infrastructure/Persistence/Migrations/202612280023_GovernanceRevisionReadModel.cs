using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261228002300_GovernanceRevisionReadModel")]
public sealed class GovernanceRevisionReadModel : Migration
{
    // Same signature and existing opt-in read grant: no new privilege or write path.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION public.read_organization_governance_register(p_issuer text,p_subject text,p_tenant uuid,p_resource text,p_parent uuid,p_offset integer)
        RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
        DECLARE v_actor uuid; v_total bigint; v_rows jsonb; v_root uuid;
        BEGIN
            IF p_resource IS NULL OR p_offset IS NULL OR p_resource NOT IN ('bodies','meetings','resolutions','audit','lineage') OR p_offset NOT BETWEEN 0 AND 10000
                OR (p_resource IN ('meetings','resolutions','audit','lineage'))<>(p_parent IS NOT NULL) THEN RETURN NULL; END IF;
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
            ELSIF p_resource IN ('resolutions','lineage') THEN
                IF p_resource='resolutions' THEN
                    IF NOT EXISTS(SELECT 1 FROM public.organization_governance_meetings WHERE tenant_id=p_tenant AND id=p_parent) THEN RETURN NULL; END IF;
                ELSE
                    SELECT COALESCE(l.root_resolution_id,r.id) INTO v_root
                    FROM public.organization_governance_resolutions r
                    LEFT JOIN public.organization_governance_revision_links l ON l.tenant_id=r.tenant_id AND l.new_resolution_id=r.id
                    WHERE r.tenant_id=p_tenant AND r.id=p_parent;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                END IF;
                SELECT count(*) INTO v_total FROM public.organization_governance_resolutions r
                    LEFT JOIN public.organization_governance_revision_links l ON l.tenant_id=r.tenant_id AND l.new_resolution_id=r.id
                    WHERE r.tenant_id=p_tenant AND ((p_resource='resolutions' AND r.meeting_id=p_parent)
                        OR (p_resource='lineage' AND (r.id=v_root OR l.root_resolution_id=v_root)));
                SELECT jsonb_agg(to_jsonb(x)-'sort_version' ORDER BY x.sort_version,x.due_date,x.id) INTO v_rows FROM (
                    SELECT r.id,r.code,r.meeting_id,r.title,r.decision_text,r.responsible_unit_id,u.code AS unit_code,u.name_ar AS unit_ar,u.name_en AS unit_en,
                        r.due_date,r.progress,r.progress_note,r.revision,
                        s.new_resolution_id IS NULL AS is_current,
                        COALESCE(l.lineage_version,1) AS lineage_version,
                        COALESCE(l.root_resolution_id,r.id) AS root_resolution_id,
                        COALESCE(l.kind,'original') AS revision_kind,
                        l.external_authority_reference,l.reason,
                        COALESCE(l.recorded_at,r.created_at) AS recorded_at,
                        l.predecessor_id,p.code AS predecessor_code,s.new_resolution_id AS successor_id,n.code AS successor_code,
                        s.new_resolution_id IS NULL AND r.progress<100 AND r.due_date<(statement_timestamp() AT TIME ZONE 'UTC')::date AS overdue,
                        CASE WHEN p_resource='lineage' THEN COALESCE(l.lineage_version,1) ELSE 0 END AS sort_version
                    FROM public.organization_governance_resolutions r
                    JOIN public.organization_units u ON u.tenant_id=r.tenant_id AND u.id=r.responsible_unit_id
                    LEFT JOIN public.organization_governance_revision_links l ON l.tenant_id=r.tenant_id AND l.new_resolution_id=r.id
                    LEFT JOIN public.organization_governance_revision_links s ON s.tenant_id=r.tenant_id AND s.predecessor_id=r.id
                    LEFT JOIN public.organization_governance_resolutions p ON p.tenant_id=r.tenant_id AND p.id=l.predecessor_id
                    LEFT JOIN public.organization_governance_resolutions n ON n.tenant_id=r.tenant_id AND n.id=s.new_resolution_id
                    WHERE r.tenant_id=p_tenant AND ((p_resource='resolutions' AND r.meeting_id=p_parent)
                        OR (p_resource='lineage' AND (r.id=v_root OR l.root_resolution_id=v_root)))
                    ORDER BY sort_version,r.due_date,r.id LIMIT 25 OFFSET p_offset) x;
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
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION public.read_organization_governance_register(p_issuer text,p_subject text,p_tenant uuid,p_resource text,p_parent uuid,p_offset integer)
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
        """);
}
