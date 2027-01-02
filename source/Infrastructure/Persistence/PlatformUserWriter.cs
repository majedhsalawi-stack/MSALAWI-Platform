using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class PlatformUserWriter(NpgsqlDataSource dataSource)
{
    public static bool ValidSubject(string? subject) => subject is { Length: >= 1 and <= 255 }
        && subject.All(c => c is >= '!' and <= '~');

    public async Task<Guid?> RegisterAsync(VerifiedIdentity identity, string subject, CancellationToken cancellationToken)
    {
        if (!ValidSubject(subject)) throw new ArgumentException("An exact provider subject is required.");
        await using var command = dataSource.CreateCommand(
            "SELECT public.register_platform_user(@issuer,@actor,@id,@subject,@audit)");
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("actor", identity.Subject);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid id ? id : null;
    }

    public async Task<bool> SetStatusAsync(VerifiedIdentity identity, Guid id, bool suspended, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) throw new ArgumentException("Valid account identifier required.");
        await using var command = dataSource.CreateCommand(
            "SELECT public.set_platform_user_status(@issuer,@actor,@id,@suspended,@audit)");
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("actor", identity.Subject);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("suspended", suspended);
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }
}
