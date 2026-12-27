using MSALAWI.Application.Access;
using MSALAWI.Shared.Tenancy;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record CreateOrganizationUnit(Guid? ParentId, string Code,
    string NameAr, string NameEn, string UnitType);

public sealed record UpdateOrganizationUnit(Guid? ParentId, string Code,
    string NameAr, string NameEn, string UnitType, bool Active);

public sealed class OrganizationUnitWriter(NpgsqlDataSource dataSource)
{
    public async Task<Guid?> CreateAsync(VerifiedIdentity identity, TenantId tenant,
        CreateOrganizationUnit input, CancellationToken cancellationToken)
    {
        if (tenant.Value == Guid.Empty || string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject)) return null;
        static string Validate(string value, int max)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max)
                throw new ArgumentException("Invalid organization unit field.");
            return value.Trim();
        }
        var code = Validate(input.Code, 80);
        var nameAr = Validate(input.NameAr, 250);
        var nameEn = Validate(input.NameEn, 250);
        var type = Validate(input.UnitType, 80);
        var id = Guid.NewGuid();
        await using var db = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        await using (var guard = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(CAST(@tenant AS text), 0))", db, tx))
        {
            guard.Parameters.AddWithValue("tenant", tenant.Value);
            await guard.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var command = new NpgsqlCommand("""
            WITH actor AS (
                SELECT u.id FROM user_accounts u
                JOIN organization_memberships m ON m.user_id = u.id
                JOIN organizations o ON o.id = m.tenant_id AND o.active
                JOIN role_assignments a ON a.tenant_id = m.tenant_id AND a.user_id = m.user_id
                JOIN role_permissions p ON p.tenant_id = a.tenant_id AND p.role_id = a.role_id
                WHERE u.issuer = @issuer AND u.subject = @subject AND m.tenant_id = @tenant
                  AND NOT u.suspended AND m.active AND a.active
                  AND p.permission = 'organization.units.create'
                LIMIT 1
            ), created AS (
                INSERT INTO organization_units (tenant_id,id,parent_id,code,name_ar,name_en,unit_type)
                SELECT @tenant,@id,@parent,@code,@ar,@en,@type FROM actor
                RETURNING id
            )
            INSERT INTO audit_events ("TenantId","Id","Action","ResourceType","ResourceId","ActorId","OccurredAtUtc")
            SELECT @tenant,@audit,'organization.unit.created','organization_unit',created.id::text,
                   actor.id::text,now() FROM created CROSS JOIN actor
            RETURNING "ResourceId"
            """, db, tx);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        command.Parameters.AddWithValue("parent", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)input.ParentId ?? DBNull.Value);
        command.Parameters.AddWithValue("code", code);
        command.Parameters.AddWithValue("ar", nameAr);
        command.Parameters.AddWithValue("en", nameEn);
        command.Parameters.AddWithValue("type", type);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return result is string ? id : null;
    }

    public async Task<bool> UpdateAsync(VerifiedIdentity identity, TenantId tenant, Guid id,
        UpdateOrganizationUnit input, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || tenant.Value == Guid.Empty || string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject)) return false;
        static string Validate(string value, int max)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max)
                throw new ArgumentException("Invalid organization unit field.");
            return value.Trim();
        }
        var code = Validate(input.Code, 80);
        var nameAr = Validate(input.NameAr, 250);
        var nameEn = Validate(input.NameEn, 250);
        var type = Validate(input.UnitType, 80);
        await using var db = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        await using (var guard = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(CAST(@tenant AS text), 0))", db, tx))
        {
            guard.Parameters.AddWithValue("tenant", tenant.Value);
            await guard.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var command = new NpgsqlCommand("""
            WITH actor AS (
                SELECT u.id FROM user_accounts u
                JOIN organization_memberships m ON m.user_id = u.id
                JOIN organizations o ON o.id = m.tenant_id AND o.active
                JOIN role_assignments a ON a.tenant_id = m.tenant_id AND a.user_id = m.user_id
                JOIN role_permissions p ON p.tenant_id = a.tenant_id AND p.role_id = a.role_id
                WHERE u.issuer = @issuer AND u.subject = @subject AND m.tenant_id = @tenant
                  AND NOT u.suspended AND m.active AND a.active
                  AND p.permission = 'organization.units.update'
                LIMIT 1
            ), changed AS (
                UPDATE organization_units
                SET parent_id=@parent, code=@code, name_ar=@ar, name_en=@en,
                    unit_type=@type, active=@active
                WHERE tenant_id=@tenant AND id=@id AND EXISTS (SELECT 1 FROM actor)
                RETURNING id
            )
            INSERT INTO audit_events ("TenantId","Id","Action","ResourceType","ResourceId","ActorId","OccurredAtUtc")
            SELECT @tenant,@audit,'organization.unit.updated','organization_unit',changed.id::text,
                   actor.id::text,now() FROM changed CROSS JOIN actor
            RETURNING "ResourceId"
            """, db, tx);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        command.Parameters.AddWithValue("parent", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)input.ParentId ?? DBNull.Value);
        command.Parameters.AddWithValue("code", code);
        command.Parameters.AddWithValue("ar", nameAr);
        command.Parameters.AddWithValue("en", nameEn);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("active", input.Active);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return result is string;
    }
}
