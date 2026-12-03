using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson.Access;

public sealed class OrganizationMembership
{
    private OrganizationMembership(EntityId userId, TenantId tenantId)
    {
        UserId = userId;
        TenantId = tenantId;
    }

    public EntityId UserId { get; }
    public TenantId TenantId { get; }
    public bool IsActive { get; private set; } = true;

    public static Result<OrganizationMembership> Grant(EntityId userId, TenantId tenantId)
    {
        if (userId.Value == Guid.Empty || tenantId.Value == Guid.Empty)
            return Result<OrganizationMembership>.Failure("identity.membership_identity_required");
        return Result<OrganizationMembership>.Success(new OrganizationMembership(userId, tenantId));
    }

    public void Revoke() => IsActive = false;
}
