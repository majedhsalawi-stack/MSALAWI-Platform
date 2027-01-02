using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261203000200_IdentityStorage")]
public sealed class IdentityStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE organizations (
                id uuid PRIMARY KEY CHECK (id <> '00000000-0000-0000-0000-000000000000'),
                name_ar varchar(250) NOT NULL,
                name_en varchar(250) NOT NULL
            );
            CREATE TABLE user_accounts (
                id uuid PRIMARY KEY,
                issuer varchar(500) NOT NULL,
                subject varchar(500) NOT NULL,
                suspended boolean NOT NULL DEFAULT false,
                UNIQUE (issuer, subject)
            );
            CREATE TABLE organization_memberships (
                tenant_id uuid NOT NULL REFERENCES organizations(id),
                user_id uuid NOT NULL REFERENCES user_accounts(id),
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (tenant_id, user_id)
            );
            CREATE TABLE tenant_roles (
                tenant_id uuid NOT NULL REFERENCES organizations(id),
                id uuid NOT NULL,
                name varchar(150) NOT NULL,
                PRIMARY KEY (tenant_id, id),
                UNIQUE (tenant_id, name)
            );
            CREATE TABLE role_permissions (
                tenant_id uuid NOT NULL,
                role_id uuid NOT NULL,
                permission varchar(150) NOT NULL CHECK (length(trim(permission)) > 0 AND position('*' in permission) = 0),
                PRIMARY KEY (tenant_id, role_id, permission),
                FOREIGN KEY (tenant_id, role_id) REFERENCES tenant_roles(tenant_id, id)
            );
            CREATE TABLE role_assignments (
                tenant_id uuid NOT NULL,
                user_id uuid NOT NULL,
                role_id uuid NOT NULL,
                active boolean NOT NULL DEFAULT true,
                PRIMARY KEY (tenant_id, user_id, role_id),
                FOREIGN KEY (tenant_id, user_id) REFERENCES organization_memberships(tenant_id, user_id),
                FOREIGN KEY (tenant_id, role_id) REFERENCES tenant_roles(tenant_id, id)
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TABLE role_assignments;
            DROP TABLE role_permissions;
            DROP TABLE tenant_roles;
            DROP TABLE organization_memberships;
            DROP TABLE user_accounts;
            DROP TABLE organizations;
            """);
    }
}
