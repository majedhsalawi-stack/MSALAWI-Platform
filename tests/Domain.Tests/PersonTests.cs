using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Domain.Tests;

public sealed class PersonTests
{
    [Fact]
    public void Create_requires_a_full_name()
    {
        var result = Person.Create(TenantId.New(), " ", "person@example.org");
        Assert.False(result.IsSuccess);
        Assert.Equal("person.full_name_required", result.Error);
    }

    [Fact]
    public void Create_normalizes_input_and_preserves_tenant()
    {
        var tenant = TenantId.New();
        var result = Person.Create(tenant, "  Test Person  ", "  person@example.org  ");
        Assert.True(result.IsSuccess);
        Assert.Equal(tenant, result.Value!.TenantId);
        Assert.Equal("Test Person", result.Value.FullName);
        Assert.Equal("person@example.org", result.Value.Email);
    }

    [Fact]
    public void Create_rejects_empty_tenant()
    {
        Assert.False(Person.Create(default, "Test Person", null).IsSuccess);
    }

    [Fact]
    public void Unresolved_context_denies_access()
    {
        Assert.Throws<UnauthorizedAccessException>(() => new UnresolvedTenantContext().RequireTenant());
    }
}
