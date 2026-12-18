using MSALAWI.Domain.IdentityPerson.Access;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Application.Access;

public sealed record VerifiedIdentity(string Issuer, string Subject);
public interface IVerifiedIdentityContext
{
    VerifiedIdentity? GetIdentity();
}

public sealed record RoleGrant(TenantRole Role, RoleAssignment Assignment);
public sealed record AccessSnapshot(UserAccount Account, OrganizationMembership Membership, IReadOnlyList<RoleGrant> Grants);

public interface IAccessStore
{
    Task<AccessSnapshot?> FindAsync(VerifiedIdentity identity, TenantId tenant, CancellationToken cancellationToken);
}

public sealed class AccessResolver(IVerifiedIdentityContext identityContext, IAccessStore store)
{
    public async Task<bool> AllowsAsync(TenantId tenant, string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var identity = identityContext.GetIdentity();
        if (identity is null || tenant.Value == Guid.Empty ||
            string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject) ||
            string.IsNullOrWhiteSpace(permission))
            return false;

        var snapshot = await store.FindAsync(identity, tenant, cancellationToken);
        if (snapshot is null ||
            !string.Equals(snapshot.Account.Issuer, identity.Issuer, StringComparison.Ordinal) ||
            !string.Equals(snapshot.Account.Subject, identity.Subject, StringComparison.Ordinal))
            return false;

        return snapshot.Grants.Any(grant => PermissionPolicy.Allows(snapshot.Account,
            snapshot.Membership, tenant, grant.Role, grant.Assignment, permission));
    }
}
