using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261212000800_PlatformOrganizationManagement")]
public sealed class PlatformOrganizationManagement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE platform_permission_grants DROP CONSTRAINT platform_permission_grants_permission_check;
            ALTER TABLE platform_permission_grants ADD CONSTRAINT platform_permission_grants_permission_check
                CHECK (permission IN ('platform.organizations.read', 'platform.organizations.create', 'platform.organizations.update'));
            CREATE TABLE platform_audit_events (
                id uuid PRIMARY KEY,
                actor_id uuid NOT NULL REFERENCES user_accounts(id),
                organization_id uuid NOT NULL REFERENCES organizations(id),
                action varchar(100) NOT NULL CHECK (action IN ('platform.organization.created', 'platform.organization.updated')),
                occurred_at timestamptz NOT NULL DEFAULT now()
            );
            CREATE INDEX ix_platform_audit_organization ON platform_audit_events(organization_id, occurred_at);
            CREATE TRIGGER platform_audit_no_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON platform_audit_events
                FOR EACH STATEMENT EXECUTE FUNCTION reject_audit_mutation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE platform_permission_grants DROP CONSTRAINT platform_permission_grants_permission_check;
            ALTER TABLE platform_permission_grants ADD CONSTRAINT platform_permission_grants_permission_check
                CHECK (permission IN ('platform.organizations.read'));
            DROP TABLE platform_audit_events;
            """);
    }
}
