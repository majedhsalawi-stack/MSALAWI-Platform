using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Application.Access;

public sealed class VerifiedPermissionService(IVerifiedIdentityContext identityContext, IPermissionLookup permissions)
{
    public async Task<bool> AllowsAsync(TenantId tenant, string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var identity = identityContext.GetIdentity();
        if (identity is null || tenant.Value == Guid.Empty ||
            string.IsNullOrWhiteSpace(identity.Issuer) ||
            string.IsNullOrWhiteSpace(identity.Subject) ||
            string.IsNullOrWhiteSpace(permission))
            return false;
        return await permissions.AllowsAsync(identity, tenant, permission, cancellationToken);
    }
}
