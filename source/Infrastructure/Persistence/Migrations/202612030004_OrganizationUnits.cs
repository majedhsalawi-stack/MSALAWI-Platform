using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261203000400_OrganizationUnits")]
public sealed class OrganizationUnits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE organization_units (
                tenant_id uuid NOT NULL REFERENCES organizations(id),
                id uuid NOT NULL CHECK (id <> '00000000-0000-0000-0000-000000000000'),
                parent_id uuid,
                code varchar(80) NOT NULL CHECK (length(trim(code)) > 0),
                name_ar varchar(250) NOT NULL CHECK (length(trim(name_ar)) > 0),
                name_en varchar(250) NOT NULL CHECK (length(trim(name_en)) > 0),
                unit_type varchar(80) NOT NULL CHECK (length(trim(unit_type)) > 0),
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (tenant_id, id),
                UNIQUE (tenant_id, code),
                FOREIGN KEY (tenant_id, parent_id) REFERENCES organization_units(tenant_id, id),
                CHECK (parent_id IS NULL OR parent_id <> id)
            );
            CREATE INDEX ix_organization_units_parent ON organization_units(tenant_id, parent_id);
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.Sql("DROP TABLE organization_units;");
}
