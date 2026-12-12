using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Application.Access;

// Implementations must evaluate current account, membership and role state.
public interface IPermissionLookup
{
    Task<bool> AllowsAsync(VerifiedIdentity identity, TenantId tenant, string permission, CancellationToken cancellationToken);
}
