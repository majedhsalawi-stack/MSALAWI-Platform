using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson.Access;

// Membership is a necessary condition, not a complete resource authorization decision.
public static class MembershipPolicy
{
    public static bool AllowsTenant(UserAccount account, OrganizationMembership membership, TenantId requestedTenant) =>
        requestedTenant.Value != Guid.Empty &&
        account.Status == AccountStatus.Active &&
        membership.IsActive &&
        membership.UserId == account.Id &&
        membership.TenantId == requestedTenant;
}
