using MSALAWI.Application.Access;
using MSALAWI.Shared.Tenancy;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record OrganizationUnitSummary(Guid Id, Guid? ParentId, string Code,
    string NameAr, string NameEn, string UnitType, bool Active);

public sealed class OrganizationUnitDirectory(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<OrganizationUnitSummary>?> ListAsync(
        VerifiedIdentity identity, TenantId tenant, CancellationToken cancellationToken)
    {
        if (tenant.Value == Guid.Empty || string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject)) return null;

        await using var command = dataSource.CreateCommand("""
            WITH authorized AS (
                SELECT DISTINCT m.tenant_id
                FROM user_accounts u
                JOIN organization_memberships m ON m.user_id = u.id
                JOIN organizations o ON o.id = m.tenant_id AND o.active
                JOIN role_assignments a ON a.tenant_id = m.tenant_id AND a.user_id = m.user_id
                JOIN role_permissions p ON p.tenant_id = a.tenant_id AND p.role_id = a.role_id
                WHERE u.issuer = @issuer AND u.subject = @subject
                  AND m.tenant_id = @tenant AND NOT u.suspended AND m.active AND a.active
                  AND p.permission = 'organization.units.read'
            )
            SELECT x.id, x.parent_id, x.code, x.name_ar, x.name_en, x.unit_type, x.active
            FROM authorized a LEFT JOIN organization_units x ON x.tenant_id = a.tenant_id
            ORDER BY x.code, x.id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var units = new List<OrganizationUnitSummary>();
        do
        {
            if (!reader.IsDBNull(0))
                units.Add(new(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetBoolean(6)));
        } while (await reader.ReadAsync(cancellationToken));
        return units;
    }
}
