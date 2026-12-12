using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261203000600_JobTitlesAndPositions")]
public sealed class JobTitlesAndPositions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE job_titles (
                tenant_id uuid NOT NULL REFERENCES organizations(id),
                id uuid NOT NULL CHECK (id <> '00000000-0000-0000-0000-000000000000'),
                code varchar(80) NOT NULL CHECK (length(trim(code)) > 0),
                name_ar varchar(250) NOT NULL CHECK (length(trim(name_ar)) > 0),
                name_en varchar(250) NOT NULL CHECK (length(trim(name_en)) > 0),
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (tenant_id, id),
                UNIQUE (tenant_id, code)
            );
            CREATE TABLE positions (
                tenant_id uuid NOT NULL REFERENCES organizations(id),
                id uuid NOT NULL CHECK (id <> '00000000-0000-0000-0000-000000000000'),
                unit_id uuid NOT NULL,
                job_title_id uuid NOT NULL,
                code varchar(80) NOT NULL CHECK (length(trim(code)) > 0),
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (tenant_id, id),
                UNIQUE (tenant_id, code),
                FOREIGN KEY (tenant_id, unit_id) REFERENCES organization_units(tenant_id, id),
                FOREIGN KEY (tenant_id, job_title_id) REFERENCES job_titles(tenant_id, id)
            );
            CREATE INDEX ix_positions_unit ON positions(tenant_id, unit_id);
            CREATE INDEX ix_positions_job_title ON positions(tenant_id, job_title_id);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE positions; DROP TABLE job_titles;");
    }
}
