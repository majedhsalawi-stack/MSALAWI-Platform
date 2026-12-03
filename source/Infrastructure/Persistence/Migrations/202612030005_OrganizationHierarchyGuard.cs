using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261203000500_OrganizationHierarchyGuard")]
public sealed class OrganizationHierarchyGuard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION guard_organization_hierarchy() RETURNS trigger
            LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF NEW.tenant_id <> OLD.tenant_id OR NEW.id <> OLD.id THEN
                        RAISE EXCEPTION 'Organization unit identity is immutable' USING ERRCODE = '23514';
                    END IF;
                END IF;
                -- Serialize hierarchy changes within each organization.
                PERFORM pg_advisory_xact_lock(hashtextextended(NEW.tenant_id::text, 0));
                IF NEW.parent_id IS NOT NULL AND EXISTS (
                    WITH RECURSIVE ancestors(id, parent_id) AS (
                        SELECT id, parent_id FROM organization_units
                        WHERE tenant_id = NEW.tenant_id AND id = NEW.parent_id
                        UNION
                        SELECT u.id, u.parent_id FROM organization_units u
                        JOIN ancestors a ON u.id = a.parent_id
                        WHERE u.tenant_id = NEW.tenant_id
                    )
                    SELECT 1 FROM ancestors WHERE id = NEW.id
                ) THEN
                    RAISE EXCEPTION 'Organization hierarchy cycle' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER organization_hierarchy_guard
            BEFORE INSERT OR UPDATE ON organization_units
            FOR EACH ROW EXECUTE FUNCTION guard_organization_hierarchy();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.Sql("""
            DROP TRIGGER organization_hierarchy_guard ON organization_units;
            DROP FUNCTION guard_organization_hierarchy();
            """);
}
