using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class PlatformOrganizationWriter(NpgsqlDataSource dataSource)
{
    public Task<Guid?> CreateAsync(VerifiedIdentity identity, string nameAr, string nameEn,
        CancellationToken cancellationToken) =>
        ExecuteAsync(identity, Guid.NewGuid(), nameAr, nameEn, true, cancellationToken);

    public async Task<bool> UpdateAsync(VerifiedIdentity identity, Guid id, string nameAr, string nameEn,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(identity, id, nameAr, nameEn, false, cancellationToken) is Guid;

    public async Task<bool> SetStatusAsync(VerifiedIdentity identity, Guid id, bool active,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return false;
        if (id == Guid.Empty) throw new ArgumentException("Valid organization identifier required.");
        await using var command = dataSource.CreateCommand(
            "SELECT public.set_platform_organization_status(@issuer,@subject,@id,@active,@audit)");
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("active", active);
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }

    private async Task<Guid?> ExecuteAsync(VerifiedIdentity identity, Guid id, string nameAr, string nameEn,
        bool create, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return null;
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn) ||
            nameAr.Trim().Length > 250 || nameEn.Trim().Length > 250)
            throw new ArgumentException("Valid organization identifier and both names are required, limited to 250 characters.");

        // The API supplies only verified issuer/subject. The database function checks the
        // live account/grant, locks it and commits the audit with the mutation.
        await using var command = dataSource.CreateCommand(create
            ? "SELECT public.create_platform_organization(@issuer,@subject,@id,@ar,@en,@audit)"
            : "SELECT public.update_platform_organization(@issuer,@subject,@id,@ar,@en,@audit)");
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("ar", nameAr.Trim());
        command.Parameters.AddWithValue("en", nameEn.Trim());
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid changed ? changed : null;
    }
}
