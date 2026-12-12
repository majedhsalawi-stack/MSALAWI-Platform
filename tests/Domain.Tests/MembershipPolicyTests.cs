using MSALAWI.Domain.IdentityPerson.Access;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Domain.Tests;

public sealed class MembershipPolicyTests
{
    [Fact]
    public void Only_active_matching_membership_allows_tenant()
    {
        var user = UserAccount.Provision("https://issuer.example", "subject-1").Value!;
        var other = UserAccount.Provision("https://issuer.example", "subject-2").Value!;
        var tenant = TenantId.New();
        var membership = OrganizationMembership.Grant(user.Id, tenant).Value!;
        Assert.True(MembershipPolicy.AllowsTenant(user, membership, tenant));
        Assert.False(MembershipPolicy.AllowsTenant(user, membership, TenantId.New()));
        Assert.False(MembershipPolicy.AllowsTenant(other, membership, tenant));
        membership.Revoke();
        Assert.False(MembershipPolicy.AllowsTenant(user, membership, tenant));
    }

    [Fact]
    public void Suspended_account_is_denied()
    {
        var user = UserAccount.Provision("https://issuer.example", "subject-1").Value!;
        var tenant = TenantId.New();
        var membership = OrganizationMembership.Grant(user.Id, tenant).Value!;
        user.Suspend();
        Assert.False(MembershipPolicy.AllowsTenant(user, membership, tenant));
    }

    [Fact]
    public void Empty_identity_is_rejected()
    {
        Assert.False(UserAccount.Provision("", "subject").IsSuccess);
        Assert.False(OrganizationMembership.Grant(default, TenantId.New()).IsSuccess);
    }
}
