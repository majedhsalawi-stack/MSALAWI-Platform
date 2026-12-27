using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record PlatformOrganizationSummary(Guid Id, string NameAr, string NameEn, bool Active);
public sealed record PlatformOrganizationCapabilities(bool CanCreate, bool CanUpdate, bool CanSetStatus);

public sealed class PlatformOrganizationDirectory(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<PlatformOrganizationSummary>?> ListAsync(
        VerifiedIdentity identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return null;
        await using var command = dataSource.CreateCommand("""
            WITH authorized AS (
                SELECT u.id FROM user_accounts u
                JOIN platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = @issuer AND u.subject = @subject
                  AND NOT u.suspended AND g.active
                  AND g.permission = 'platform.organizations.read'
            )
            SELECT o.id, o.name_ar, o.name_en, o.active
            FROM authorized a LEFT JOIN organizations o ON true
            ORDER BY o.name_ar, o.id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var organizations = new List<PlatformOrganizationSummary>();
        do
        {
            if (!reader.IsDBNull(0))
                organizations.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3)));
        } while (await reader.ReadAsync(cancellationToken));
        return organizations;
    }

    // UI affordances only; the write procedures always re-check the live grant.
    public async Task<PlatformOrganizationCapabilities?> GetCapabilitiesAsync(
        VerifiedIdentity identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return null;
        await using var command = dataSource.CreateCommand("""
            SELECT bool_or(g.permission = 'platform.organizations.create')
                    AND has_function_privilege(current_user, 'public.create_platform_organization(text,text,uuid,text,text,uuid)', 'EXECUTE'),
                bool_or(g.permission = 'platform.organizations.update')
                    AND has_function_privilege(current_user, 'public.update_platform_organization(text,text,uuid,text,text,uuid)', 'EXECUTE'),
                bool_or(g.permission = 'platform.organizations.status')
                    AND has_function_privilege(current_user, 'public.set_platform_organization_status(text,text,uuid,boolean,uuid)', 'EXECUTE')
            FROM user_accounts u JOIN platform_permission_grants g ON g.user_id = u.id
            WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended AND g.active
            HAVING bool_or(g.permission = 'platform.organizations.read')
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new PlatformOrganizationCapabilities(reader.GetBoolean(0), reader.GetBoolean(1), reader.GetBoolean(2)) : null;
    }
}
