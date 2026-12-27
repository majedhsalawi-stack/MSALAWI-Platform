using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record PlatformUserSummary(Guid Id, string Subject, bool Suspended, bool Protected);
public sealed record PlatformUserCapabilities(bool CanCreate, bool CanSetStatus);

public sealed class PlatformUserDirectory(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<PlatformUserSummary>?> ListAsync(VerifiedIdentity identity, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            WITH authorized AS (
                SELECT u.id FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id=u.id
                WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended
                    AND g.active AND g.permission='platform.users.read'
            )
            SELECT u.id,u.subject,u.suspended,
                (u.id=a.id OR u.platform_protected OR EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id))
            FROM authorized a LEFT JOIN public.user_accounts u ON u.issuer=@issuer
            ORDER BY u.subject,u.id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var users = new List<PlatformUserSummary>();
        do
        {
            if (!reader.IsDBNull(0))
                users.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
        } while (await reader.ReadAsync(cancellationToken));
        return users;
    }

    public async Task<PlatformUserCapabilities?> GetCapabilitiesAsync(VerifiedIdentity identity, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT bool_or(g.permission='platform.users.create')
                    AND has_function_privilege(current_user,'public.register_platform_user(text,text,uuid,text,uuid)','EXECUTE'),
                bool_or(g.permission='platform.users.status')
                    AND has_function_privilege(current_user,'public.set_platform_user_status(text,text,uuid,boolean,uuid)','EXECUTE')
            FROM public.user_accounts u JOIN public.platform_permission_grants g ON g.user_id=u.id
            WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended AND g.active
            HAVING bool_or(g.permission='platform.users.read')
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetBoolean(0),reader.GetBoolean(1)) : null;
    }
}
