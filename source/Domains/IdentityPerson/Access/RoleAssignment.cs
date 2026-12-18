using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson.Access;

public sealed class RoleAssignment
{
    private RoleAssignment(EntityId user, TenantRole role)
    {
        UserId = user;
        RoleId = role.Id;
        TenantId = role.TenantId;
    }

    public EntityId UserId { get; }
    public EntityId RoleId { get; }
    public TenantId TenantId { get; }
    public bool IsActive { get; private set; } = true;

    public static Result<RoleAssignment> Grant(UserAccount user, OrganizationMembership membership, TenantRole role)
    {
        if (!MembershipPolicy.AllowsTenant(user, membership, role.TenantId))
            return Result<RoleAssignment>.Failure("access.active_membership_required");
        return Result<RoleAssignment>.Success(new RoleAssignment(user.Id, role));
    }

    public void Revoke() => IsActive = false;
}
