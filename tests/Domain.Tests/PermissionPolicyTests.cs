using MSALAWI.Domain.IdentityPerson.Access;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Domain.Tests;

public sealed class PermissionPolicyTests
{
    [Fact]
    public void Permission_requires_matching_active_membership_and_assignment()
    {
        var user = UserAccount.Provision("https://issuer.example", "subject").Value!;
        var tenant = TenantId.New();
        var membership = OrganizationMembership.Grant(user.Id, tenant).Value!;
        var role = TenantRole.Create(tenant, "Reader", new[] { "people.read" }).Value!;
        var assignment = RoleAssignment.Grant(user, membership, role).Value!;
        Assert.True(PermissionPolicy.Allows(user, membership, tenant, role, assignment, "people.read"));
        Assert.False(PermissionPolicy.Allows(user, membership, tenant, role, assignment, "people.create"));
        Assert.False(PermissionPolicy.Allows(user, membership, TenantId.New(), role, assignment, "people.read"));
        assignment.Revoke();
        Assert.False(PermissionPolicy.Allows(user, membership, tenant, role, assignment, "people.read"));
    }

    [Fact]
    public void Revoked_membership_denies_existing_role()
    {
        var user = UserAccount.Provision("https://issuer.example", "subject").Value!;
        var tenant = TenantId.New();
        var membership = OrganizationMembership.Grant(user.Id, tenant).Value!;
        var role = TenantRole.Create(tenant, "Reader", new[] { "people.read" }).Value!;
        var assignment = RoleAssignment.Grant(user, membership, role).Value!;
        membership.Revoke();
        Assert.False(PermissionPolicy.Allows(user, membership, tenant, role, assignment, "people.read"));
        Assert.False(RoleAssignment.Grant(user, membership, role).IsSuccess);
    }

    [Fact]
    public void Wildcard_permission_is_rejected()
    {
        Assert.False(TenantRole.Create(TenantId.New(), "Admin", new[] { "*" }).IsSuccess);
    }
}
