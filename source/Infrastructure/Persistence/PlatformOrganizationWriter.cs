using MSALAWI.Application.Access;
using Npgsql;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class PlatformOrganizationWriter(NpgsqlDataSource dataSource)
{
    public async Task<Guid?> CreateAsync(VerifiedIdentity identity, string nameAr, string nameEn,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return null;
        if (string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn) ||
            nameAr.Trim().Length > 250 || nameEn.Trim().Length > 250)
            throw new ArgumentException("Both organization names are required and limited to 250 characters.");
        var id = Guid.NewGuid();
        await using var command = dataSource.CreateCommand("""
            WITH actor AS (
                SELECT u.id FROM user_accounts u
                JOIN platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = @issuer AND u.subject = @subject
                  AND NOT u.suspended AND g.active
                  AND g.permission = 'platform.organizations.create'
            ), created AS (
                INSERT INTO organizations (id, name_ar, name_en)
                SELECT @id, @ar, @en FROM actor RETURNING id
            )
            INSERT INTO platform_audit_events (id, actor_id, organization_id, action)
            SELECT @audit, actor.id, created.id, 'platform.organization.created'
            FROM created CROSS JOIN actor RETURNING organization_id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("ar", nameAr.Trim());
        command.Parameters.AddWithValue("en", nameEn.Trim());
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid created ? created : null;
    }

    public async Task<bool> UpdateAsync(VerifiedIdentity identity, Guid id, string nameAr, string nameEn,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return false;
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn) ||
            nameAr.Trim().Length > 250 || nameEn.Trim().Length > 250)
            throw new ArgumentException("Valid organization identifier and both names are required.");
        await using var command = dataSource.CreateCommand("""
            WITH actor AS (
                SELECT u.id FROM user_accounts u
                JOIN platform_permission_grants g ON g.user_id = u.id
                WHERE u.issuer = @issuer AND u.subject = @subject
                  AND NOT u.suspended AND g.active
                  AND g.permission = 'platform.organizations.update'
            ), changed AS (
                UPDATE organizations SET name_ar=@ar, name_en=@en
                FROM actor WHERE organizations.id=@id RETURNING organizations.id
            )
            INSERT INTO platform_audit_events (id, actor_id, organization_id, action)
            SELECT @audit, actor.id, changed.id, 'platform.organization.updated'
            FROM changed CROSS JOIN actor RETURNING organization_id
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("ar", nameAr.Trim());
        command.Parameters.AddWithValue("en", nameEn.Trim());
        command.Parameters.AddWithValue("audit", Guid.NewGuid());
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }
}
