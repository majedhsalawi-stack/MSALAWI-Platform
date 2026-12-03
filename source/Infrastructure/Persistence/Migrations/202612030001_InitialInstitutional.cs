using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261203000100_InitialInstitutional")]
public sealed class InitialInstitutional : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "people",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FullName = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_people", x => new { x.TenantId, x.Id }));
        migrationBuilder.CreateIndex("IX_people_TenantId_Email", "people", new[] { "TenantId", "Email" });

        migrationBuilder.CreateTable(
            name: "audit_events",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ResourceType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ResourceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ActorId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CorrelationId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_audit_events", x => new { x.TenantId, x.Id }));
        migrationBuilder.CreateIndex("IX_audit_events_TenantId_OccurredAtUtc", "audit_events", new[] { "TenantId", "OccurredAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("audit_events");
        migrationBuilder.DropTable("people");
    }
}
