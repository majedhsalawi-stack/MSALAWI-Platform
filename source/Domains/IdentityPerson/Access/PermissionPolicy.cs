using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson.Access;

public static class PermissionPolicy
{
    // Inputs must be loaded from trusted storage, not constructed from client claims.
    // Resource-specific restrictions must be evaluated separately.
    public static bool Allows(UserAccount user, OrganizationMembership membership,
        TenantId tenant, TenantRole role, RoleAssignment assignment, string permission) =>
        !string.IsNullOrWhiteSpace(permission) &&
        MembershipPolicy.AllowsTenant(user, membership, tenant) &&
        role.TenantId == tenant &&
        assignment.TenantId == tenant &&
        assignment.UserId == user.Id &&
        assignment.RoleId == role.Id &&
        assignment.IsActive &&
        role.Grants(permission);
}
