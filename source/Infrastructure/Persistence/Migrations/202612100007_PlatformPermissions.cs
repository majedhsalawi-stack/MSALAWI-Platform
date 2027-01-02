using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261210000700_PlatformPermissions")]
public sealed class PlatformPermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE platform_permission_grants (
                user_id uuid NOT NULL REFERENCES user_accounts(id),
                permission varchar(150) NOT NULL CHECK (permission IN ('platform.organizations.read')),
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (user_id, permission)
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE platform_permission_grants;");
    }
}
