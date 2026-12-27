using MSALAWI.Application.Access;
using MSALAWI.Shared.Tenancy;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class PostgresPermissionLookup(NpgsqlDataSource dataSource) : IPermissionLookup
{
    public async Task<bool> AllowsAsync(VerifiedIdentity identity, TenantId tenant, string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenant.Value == Guid.Empty || string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject) || string.IsNullOrWhiteSpace(permission))
            return false;

        await using var command = dataSource.CreateCommand("""
            SELECT EXISTS (
                SELECT 1 FROM user_accounts u
                JOIN organization_memberships m ON m.user_id = u.id
                JOIN organizations o ON o.id = m.tenant_id AND o.active
                JOIN role_assignments a ON a.tenant_id = m.tenant_id AND a.user_id = m.user_id
                JOIN tenant_roles r ON r.tenant_id = a.tenant_id AND r.id = a.role_id
                JOIN role_permissions p ON p.tenant_id = r.tenant_id AND p.role_id = r.id
                WHERE u.issuer = @issuer AND u.subject = @subject
                  AND m.tenant_id = @tenant AND NOT u.suspended
                  AND m.active AND a.active AND p.permission = @permission
            )
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("permission", permission);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
