using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record PlatformManagerState(Guid? UserId, string? Subject, bool Occupied, bool CanManage);

public sealed class PlatformManagerDirectory(NpgsqlDataSource dataSource)
{
    public async Task<PlatformManagerState?> GetAsync(VerifiedIdentity identity, Guid tenantId,
        bool writesEnabled, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            WITH authenticated AS (
                SELECT u.id FROM public.user_accounts u
                JOIN public.platform_permission_grants g ON g.user_id=u.id
                WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended
                    AND g.permission='platform.managers.read' AND g.active
            )
            SELECT CASE WHEN target.issuer=@issuer THEN target.id END,
                CASE WHEN target.issuer=@issuer THEN target.subject END,
                a.user_id IS NOT NULL,
                @enabled AND has_function_privilege(current_user,
                    'public.set_platform_organization_manager(text,text,uuid,uuid,boolean,uuid)','EXECUTE')
                    AND EXISTS(SELECT 1 FROM public.platform_permission_grants g
                        WHERE g.user_id=actor.id AND g.permission='platform.managers.manage' AND g.active)
            FROM authenticated actor JOIN public.organizations o ON o.id=@tenant
            LEFT JOIN public.role_assignments a ON a.tenant_id=o.id AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
            LEFT JOIN public.user_accounts target ON target.id=a.user_id
            """);
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("subject",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("enabled",writesEnabled);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.IsDBNull(0)?null:reader.GetGuid(0),reader.IsDBNull(1)?null:reader.GetString(1),
                reader.GetBoolean(2),reader.GetBoolean(3))
            : null;
    }
}

public sealed class PlatformManagerWriter(NpgsqlDataSource dataSource)
{
    public async Task<bool> SetAsync(VerifiedIdentity identity, Guid tenantId, Guid targetId, bool active,
        CancellationToken cancellationToken)
    {
        if (tenantId==Guid.Empty || targetId==Guid.Empty) throw new ArgumentException("Valid identifiers required.");
        await using var command = dataSource.CreateCommand(
            "SELECT public.set_platform_organization_manager(@issuer,@actor,@tenant,@target,@active,@audit)");
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("actor",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("target",targetId);
        command.Parameters.AddWithValue("active",active);
        command.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }
}
