using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261228002400_GovernanceRevisionPreparation")]
public sealed class GovernanceRevisionPreparation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Internal snapshots for the trusted application-layer revision policy.
        -- No default runtime grant, no public route, no direct table privilege.
        CREATE FUNCTION public.prepare_organization_governance_revision(
            p_issuer text,p_subject text,p_tenant uuid,p_source uuid,p_meeting uuid,p_unit uuid)
        RETURNS TABLE(actor_id uuid,recorded_at timestamptz,root_resolution_id uuid,source_id uuid,
            lineage_version integer,record_version integer,progress integer,is_current boolean,meeting_date date,unit_active boolean)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $prepare$
            SELECT u.id,statement_timestamp(),COALESCE(l.root_resolution_id,r.id),r.id,
                COALESCE(l.lineage_version,1),r.revision,r.progress,s.new_resolution_id IS NULL,m.meeting_date,d.active
            FROM public.user_accounts u
            JOIN public.organizations o ON o.id=p_tenant AND o.active
            JOIN public.organization_governance_resolutions r ON r.tenant_id=o.id AND r.id=p_source
            JOIN public.organization_governance_meetings m ON m.tenant_id=o.id AND m.id=p_meeting
            JOIN public.organization_units d ON d.tenant_id=o.id AND d.id=p_unit
            LEFT JOIN public.organization_governance_revision_links l ON l.tenant_id=o.id AND l.new_resolution_id=r.id
            LEFT JOIN public.organization_governance_revision_links s ON s.tenant_id=o.id AND s.predecessor_id=r.id
            WHERE u.issuer=p_issuer AND u.subject=p_subject
                AND public.workforce_candidate(p_issuer,o.id,u.id) AND public.approval_is_manager(o.id,u.id);
        $prepare$;
        REVOKE ALL ON FUNCTION public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid) FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid);
        """);
}
