using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record OrganizationStaffMember(Guid UserId, string Subject, bool Active, bool AccountSuspended,
    bool MembershipActive, bool CanChange);
public sealed record OrganizationStaffState(bool CanManage, IReadOnlyList<OrganizationStaffMember> Members);

public sealed class OrganizationStaffDirectory(NpgsqlDataSource dataSource)
{
    public async Task<OrganizationStaffState?> ListAsync(VerifiedIdentity identity, Guid tenantId,
        bool writesEnabled, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            WITH manager AS (
                SELECT u.id FROM public.user_accounts u
                JOIN public.organizations o ON o.id=@tenant AND o.active
                JOIN public.organization_memberships m ON m.tenant_id=o.id AND m.user_id=u.id AND m.active
                JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=m.user_id
                    AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended AND NOT u.platform_protected
                    AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
            ), staff AS (
                SELECT u.id,u.subject,a.active,u.suspended,m.active AS membership_active,
                    NOT u.platform_protected AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                    AND NOT EXISTS(SELECT 1 FROM public.role_assignments r WHERE r.tenant_id=@tenant
                        AND r.user_id=u.id AND r.role_id='a0120000-0000-4000-8000-000000000012' AND r.active) AS can_change
                FROM public.role_assignments a
                JOIN public.organization_memberships m ON m.tenant_id=a.tenant_id AND m.user_id=a.user_id
                JOIN public.user_accounts u ON u.id=a.user_id AND u.issuer=@issuer
                WHERE a.tenant_id=@tenant AND a.role_id='a0130000-0000-4000-8000-000000000013'
            )
            SELECT @enabled AND has_function_privilege(current_user,
                'public.set_organization_staff(text,text,uuid,uuid,boolean,uuid)','EXECUTE'),
                s.id,s.subject,s.active,s.suspended,s.membership_active,
                s.can_change AND s.id<>manager.id
            FROM manager LEFT JOIN staff s ON true
            ORDER BY s.subject,s.id
            """);
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("subject",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("enabled",writesEnabled);
        await using var reader=await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var canManage=reader.GetBoolean(0);
        var members=new List<OrganizationStaffMember>();
        do
        {
            if (!reader.IsDBNull(1))
                members.Add(new(reader.GetGuid(1),reader.GetString(2),reader.GetBoolean(3),reader.GetBoolean(4),
                    reader.GetBoolean(5),reader.GetBoolean(6)));
        } while (await reader.ReadAsync(cancellationToken));
        return new(canManage,members);
    }
}

public sealed class OrganizationStaffWriter(NpgsqlDataSource dataSource)
{
    public async Task<bool> SetAsync(VerifiedIdentity identity, Guid tenantId, Guid targetId, bool active,
        CancellationToken cancellationToken)
    {
        if (tenantId==Guid.Empty || targetId==Guid.Empty) throw new ArgumentException("Valid identifiers required.");
        await using var command=dataSource.CreateCommand(
            "SELECT public.set_organization_staff(@issuer,@actor,@tenant,@target,@active,@audit)");
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("actor",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("target",targetId);
        command.Parameters.AddWithValue("active",active);
        command.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }
}
