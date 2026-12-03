using MSALAWI.Shared;

namespace MSALAWI.Domain.IdentityPerson.Access;

public enum AccountStatus { Active, Suspended }

public sealed class UserAccount
{
    private UserAccount(EntityId id, string issuer, string subject)
    {
        Id = id;
        Issuer = issuer;
        Subject = subject;
    }

    public EntityId Id { get; }
    public string Issuer { get; }
    public string Subject { get; }
    public AccountStatus Status { get; private set; } = AccountStatus.Active;

    // Issuer and subject must originate from a validated identity provider.
    public static Result<UserAccount> Provision(string issuer, string subject)
    {
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
            return Result<UserAccount>.Failure("identity.provider_identity_required");
        return Result<UserAccount>.Success(new UserAccount(EntityId.New(), issuer, subject));
    }

    public void Suspend() => Status = AccountStatus.Suspended;
}
