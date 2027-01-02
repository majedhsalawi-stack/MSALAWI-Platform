using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record OrganizationRoleProfile(string Key, IReadOnlyList<string> Permissions);
public sealed record OrganizationProfileAssignment(Guid UserId, string Subject, string Profile, bool Active,
    bool AccountSuspended, bool MembershipActive, bool CanChange);
public sealed record OrganizationProfileState(bool CanManage, IReadOnlyList<OrganizationRoleProfile> Profiles,
    IReadOnlyList<OrganizationProfileAssignment> Assignments);

public sealed class OrganizationRoleProfileDirectory(NpgsqlDataSource dataSource)
{
    public static bool ValidProfile(string? value) => value is "structure" or "workforce";

    private static readonly IReadOnlyList<OrganizationRoleProfile> Catalog =
    [
        new("structure",["organization.read","organization.units.read"]),
        new("workforce",["organization.read","organization.job_titles.read","organization.positions.read"])
    ];

    public async Task<OrganizationProfileState?> ListAsync(VerifiedIdentity identity, Guid tenantId,
        bool writesEnabled, CancellationToken cancellationToken)
    {
        await using var command=dataSource.CreateCommand("""
            WITH manager AS (
                SELECT u.id FROM public.user_accounts u
                JOIN public.organizations o ON o.id=@tenant AND o.active
                JOIN public.organization_memberships m ON m.tenant_id=o.id AND m.user_id=u.id AND m.active
                JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=m.user_id
                    AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                WHERE u.issuer=@issuer AND u.subject=@subject AND NOT u.suspended AND NOT u.platform_protected
                    AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
            ), assigned AS (
                SELECT u.id,u.subject,CASE a.role_id
                    WHEN 'a0140000-0000-4000-8000-000000000014' THEN 'structure'
                    WHEN 'b0140000-0000-4000-8000-000000000014' THEN 'workforce' END AS profile,
                    a.active,u.suspended,m.active AS membership_active,
                    NOT u.platform_protected AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                    AND NOT EXISTS(SELECT 1 FROM public.role_assignments r WHERE r.tenant_id=@tenant
                        AND r.user_id=u.id AND r.role_id='a0120000-0000-4000-8000-000000000012' AND r.active) AS can_change
                FROM public.role_assignments a
                JOIN public.organization_memberships m ON m.tenant_id=a.tenant_id AND m.user_id=a.user_id
                JOIN public.user_accounts u ON u.id=a.user_id AND u.issuer=@issuer
                WHERE a.tenant_id=@tenant AND a.role_id IN ('a0140000-0000-4000-8000-000000000014',
                    'b0140000-0000-4000-8000-000000000014')
            )
            SELECT @enabled AND has_function_privilege(current_user,
                'public.set_organization_staff_profile(text,text,uuid,uuid,text,boolean,uuid)','EXECUTE'),
                s.id,s.subject,s.profile,s.active,s.suspended,s.membership_active,
                s.can_change AND s.id<>manager.id
            FROM manager LEFT JOIN assigned s ON true ORDER BY s.subject,s.id,s.profile
            """);
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("subject",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("enabled",writesEnabled);
        await using var reader=await command.ExecuteReaderAsync(cancellationToken);
        if(!await reader.ReadAsync(cancellationToken))return null;
        var canManage=reader.GetBoolean(0);
        var assignments=new List<OrganizationProfileAssignment>();
        do
        {
            if(!reader.IsDBNull(1))
                assignments.Add(new(reader.GetGuid(1),reader.GetString(2),reader.GetString(3),
                    reader.GetBoolean(4),reader.GetBoolean(5),reader.GetBoolean(6),reader.GetBoolean(7)));
        } while(await reader.ReadAsync(cancellationToken));
        return new(canManage,Catalog,assignments);
    }
}

public sealed class OrganizationRoleProfileWriter(NpgsqlDataSource dataSource)
{
    public async Task<bool> SetAsync(VerifiedIdentity identity, Guid tenantId, Guid targetId, string profile,
        bool active, CancellationToken cancellationToken)
    {
        if(tenantId==Guid.Empty || targetId==Guid.Empty || !OrganizationRoleProfileDirectory.ValidProfile(profile))
            throw new ArgumentException("Valid IDs and profile required.");
        await using var command=dataSource.CreateCommand(
            "SELECT public.set_organization_staff_profile(@issuer,@actor,@tenant,@target,@profile,@active,@audit)");
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("actor",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("target",targetId);
        command.Parameters.AddWithValue("profile",profile);
        command.Parameters.AddWithValue("active",active);
        command.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }
}
