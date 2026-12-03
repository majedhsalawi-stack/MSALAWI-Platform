using MSALAWI.Application.Access;
using MSALAWI.Domain.IdentityPerson.Access;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class AccessResolverTests
{
    private sealed record IdentityContext(VerifiedIdentity? Identity) : IVerifiedIdentityContext
    {
        public VerifiedIdentity? GetIdentity() => Identity;
    }

    private sealed record Store(AccessSnapshot? Snapshot) : IAccessStore
    {
        public Task<AccessSnapshot?> FindAsync(VerifiedIdentity identity, TenantId tenant, CancellationToken cancellationToken)
            => Task.FromResult(Snapshot);
    }

    [Fact]
    public async Task Access_requires_verified_identity_and_matching_grant()
    {
        var user = UserAccount.Provision("issuer", "subject").Value!;
        var tenant = TenantId.New();
        var membership = OrganizationMembership.Grant(user.Id, tenant).Value!;
        var role = TenantRole.Create(tenant, "Reader", new[] { "people.read" }).Value!;
        var assignment = RoleAssignment.Grant(user, membership, role).Value!;
        var store = new Store(new AccessSnapshot(user, membership, new[] { new RoleGrant(role, assignment) }));
        var resolver = new AccessResolver(new IdentityContext(new VerifiedIdentity("issuer", "subject")), store);
        Assert.True(await resolver.AllowsAsync(tenant, "people.read", default));
        Assert.False(await resolver.AllowsAsync(tenant, "people.create", default));
        Assert.False(await resolver.AllowsAsync(TenantId.New(), "people.read", default));
        Assert.False(await new AccessResolver(new IdentityContext(null), store).AllowsAsync(tenant, "people.read", default));
        Assert.False(await new AccessResolver(new IdentityContext(new VerifiedIdentity("other", "subject")), store).AllowsAsync(tenant, "people.read", default));
        membership.Revoke();
        Assert.False(await resolver.AllowsAsync(tenant, "people.read", default));
    }

    [Fact]
    public async Task Missing_account_denies_access()
    {
        var resolver = new AccessResolver(new IdentityContext(new VerifiedIdentity("issuer", "subject")), new Store(null));
        Assert.False(await resolver.AllowsAsync(TenantId.New(), "people.read", default));
    }
}
