namespace MSALAWI.Shared.Auditing;

public interface IActorContext
{
    string RequireActorId();
}

public sealed class UnresolvedActorContext : IActorContext
{
    public string RequireActorId() => throw new UnauthorizedAccessException("Trusted actor identity is required.");
}
