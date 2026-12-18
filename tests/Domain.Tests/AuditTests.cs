using MSALAWI.Shared.Auditing;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Domain.Tests;

public sealed class AuditTests
{
    [Fact]
    public void Audit_records_tenant_and_actor()
    {
        var tenant = TenantId.New();
        var entry = AuditEvent.Record(tenant, "person.created", "person", "123", "actor-1");
        Assert.Equal(tenant, entry.TenantId);
        Assert.Equal("actor-1", entry.ActorId);
        Assert.NotEqual(Guid.Empty, entry.Id);
    }

    [Fact]
    public void Audit_rejects_missing_actor()
    {
        Assert.Throws<ArgumentException>(() => AuditEvent.Record(TenantId.New(), "create", "person", "123", " "));
    }

    [Fact]
    public void Unresolved_actor_denies_access()
    {
        Assert.Throws<UnauthorizedAccessException>(() => new UnresolvedActorContext().RequireActorId());
    }
}
