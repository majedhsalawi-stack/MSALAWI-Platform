using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Domain.IdentityPerson.Access;

public sealed class TenantRole
{
    private readonly HashSet<string> _permissions;
    private TenantRole(TenantId tenant, string name, IEnumerable<string> permissions)
    {
        Id = EntityId.New();
        TenantId = tenant;
        Name = name;
        _permissions = new HashSet<string>(permissions, StringComparer.Ordinal);
    }

    public EntityId Id { get; }
    public TenantId TenantId { get; }
    public string Name { get; }

    public static Result<TenantRole> Create(TenantId tenant, string name, IEnumerable<string> permissions)
    {
        if (tenant.Value == Guid.Empty || string.IsNullOrWhiteSpace(name))
            return Result<TenantRole>.Failure("access.role_identity_required");
        var codes = permissions.ToArray();
        if (codes.Any(code => string.IsNullOrWhiteSpace(code) || code.Contains('*')))
            return Result<TenantRole>.Failure("access.invalid_permission");
        return Result<TenantRole>.Success(new TenantRole(tenant, name.Trim(), codes));
    }

    public bool Grants(string permission) => _permissions.Contains(permission);
}
