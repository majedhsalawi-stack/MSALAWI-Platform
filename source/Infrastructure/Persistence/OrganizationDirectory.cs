using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record OrganizationSummary(Guid Id, string NameAr, string NameEn);

public sealed class OrganizationDirectory(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<OrganizationSummary>> ListAsync(
        VerifiedIdentity identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject))
            return Array.Empty<OrganizationSummary>();

        await using var command = dataSource.CreateCommand("""
            SELECT DISTINCT o.id, o.name_ar, o.name_en
            FROM organizations o
            JOIN organization_memberships m ON m.tenant_id = o.id
            JOIN user_accounts u ON u.id = m.user_id
            JOIN role_assignments a ON a.tenant_id = m.tenant_id AND a.user_id = m.user_id
            JOIN role_permissions p ON p.tenant_id = a.tenant_id AND p.role_id = a.role_id
            WHERE u.issuer = @issuer AND u.subject = @subject
              AND o.active AND NOT u.suspended AND m.active AND a.active
              AND p.permission = 'organization.read'
            ORDER BY o.name_ar, o.id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var organizations = new List<OrganizationSummary>();
        while (await reader.ReadAsync(cancellationToken))
            organizations.Add(new OrganizationSummary(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
        return organizations;
    }
}
