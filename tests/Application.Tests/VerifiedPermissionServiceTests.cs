using MSALAWI.Application.Access;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class VerifiedPermissionServiceTests
{
    private sealed record IdentityContext(VerifiedIdentity? Identity) : IVerifiedIdentityContext
    {
        public VerifiedIdentity? GetIdentity() => Identity;
    }

    private sealed class Lookup : IPermissionLookup
    {
        public int Calls { get; private set; }
        public VerifiedIdentity? Identity { get; private set; }
        public Task<bool> AllowsAsync(VerifiedIdentity identity, TenantId tenant, string permission, CancellationToken cancellationToken)
        {
            Calls++;
            Identity = identity;
            return Task.FromResult(permission == "people.read");
        }
    }

    [Fact]
    public async Task Unauthenticated_requests_never_reach_permission_store()
    {
        var lookup = new Lookup();
        var service = new VerifiedPermissionService(new IdentityContext(null), lookup);
        Assert.False(await service.AllowsAsync(TenantId.New(), "people.read", default));
        Assert.Equal(0, lookup.Calls);
    }

    [Fact]
    public async Task Verified_identity_is_forwarded_and_store_decision_is_respected()
    {
        var lookup = new Lookup();
        var identity = new VerifiedIdentity("issuer", "subject");
        var service = new VerifiedPermissionService(new IdentityContext(identity), lookup);
        var tenant = TenantId.New();
        Assert.True(await service.AllowsAsync(tenant, "people.read", default));
        Assert.False(await service.AllowsAsync(tenant, "people.create", default));
        Assert.Equal(identity, lookup.Identity);
        Assert.False(await service.AllowsAsync(default, "people.read", default));
        Assert.Equal(2, lookup.Calls);
    }
}
