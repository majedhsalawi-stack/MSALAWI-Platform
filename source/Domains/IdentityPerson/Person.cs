using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson;

public sealed class Person
{
    private Person() { }
    private Person(EntityId id, TenantId tenantId, string fullName, string? email)
    {
        Id = id;
        TenantId = tenantId;
        FullName = fullName;
        Email = email;
    }

    public EntityId Id { get; private set; }
    public TenantId TenantId { get; private set; }
    public string FullName { get; private set; } = null!;
    public string? Email { get; private set; }

    public static Result<Person> Create(TenantId tenantId, string fullName, string? email)
    {
        if (tenantId.Value == Guid.Empty)
            return Result<Person>.Failure("person.tenant_required");
        if (string.IsNullOrWhiteSpace(fullName))
            return Result<Person>.Failure("person.full_name_required");
        if (fullName.Trim().Length > 250)
            return Result<Person>.Failure("person.full_name_too_long");
        if (email?.Trim().Length > 320)
            return Result<Person>.Failure("person.email_too_long");
        return Result<Person>.Success(new Person(EntityId.New(), tenantId, fullName.Trim(),
            string.IsNullOrWhiteSpace(email) ? null : email.Trim()));
    }
}
