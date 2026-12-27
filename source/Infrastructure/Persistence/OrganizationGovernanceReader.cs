using MSALAWI.Application.Access;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class OrganizationGovernanceReader(NpgsqlDataSource dataSource)
{
    public async Task<string?> ReadAsync(VerifiedIdentity identity,Guid tenantId,Guid? memberId,
        int memberOffset,int eventOffset,CancellationToken cancellationToken)
    {
        if(tenantId==Guid.Empty || memberId==Guid.Empty ||
            memberOffset is <0 or >10000 || eventOffset is <0 or >10000)
            throw new ArgumentException("Valid organization, member and page offsets required.");
        await using var command=dataSource.CreateCommand(
            "SELECT public.read_organization_governance(@issuer,@actor,@tenant,@member,@memberOffset,@eventOffset)::text");
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("actor",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenantId);
        command.Parameters.AddWithValue("member",NpgsqlDbType.Uuid,(object?)memberId??DBNull.Value);
        command.Parameters.AddWithValue("memberOffset",memberOffset);
        command.Parameters.AddWithValue("eventOffset",eventOffset);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }
}
