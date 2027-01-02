using System.Text.Json;
using MSALAWI.Application.Access;
using MSALAWI.Application.Governance;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

// Opt-in persistence candidate. The API independently requires its explicit configuration gate.
// The database independently rechecks authority and versions under its locks;
// the preparation snapshot is never treated as an authorization token.
public sealed class OrganizationGovernanceRevisionWriter(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GovernanceRevisionWriteResult> CreateAsync(VerifiedIdentity identity, Guid tenant,
        GovernanceRevisionWriteInput input, CancellationToken cancellationToken)
    {
        if (tenant == Guid.Empty || string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return new(GovernanceRevisionWriteStatus.Denied);
        if (input.SourceRecordId == Guid.Empty || input.MeetingId == Guid.Empty || input.ResponsibleUnitId == Guid.Empty)
            return new(GovernanceRevisionWriteStatus.Invalid, Failure: GovernanceRevisionFailure.InvalidRequest);

        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted,cancellationToken);
            GovernanceRevisionContext context;
            GovernanceResolutionSnapshot source;
            GovernanceMeetingSnapshot meeting;
            GovernanceUnitSnapshot unit;
            await using (var prepare = new NpgsqlCommand("""
                SELECT actor_id,recorded_at,root_resolution_id,source_id,lineage_version,record_version,progress,is_current,meeting_date,unit_active
                FROM public.prepare_organization_governance_revision(@issuer,@subject,@tenant,@source,@meeting,@unit)
                """,connection,transaction))
            {
                BindIdentity(prepare,identity,tenant);
                prepare.Parameters.AddWithValue("source",input.SourceRecordId);
                prepare.Parameters.AddWithValue("meeting",input.MeetingId);
                prepare.Parameters.AddWithValue("unit",input.ResponsibleUnitId);
                await using var reader = await prepare.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken)) return new(GovernanceRevisionWriteStatus.Denied);
                context = new GovernanceRevisionContext(tenant,reader.GetGuid(0),
                    new DateTimeOffset(reader.GetFieldValue<DateTime>(1)));
                source = new GovernanceResolutionSnapshot(tenant,reader.GetGuid(2),reader.GetGuid(3),
                    reader.GetInt32(4),reader.GetInt32(5),reader.GetInt32(6),reader.GetBoolean(7));
                meeting = new GovernanceMeetingSnapshot(tenant,input.MeetingId,reader.GetFieldValue<DateOnly>(8));
                unit = new GovernanceUnitSnapshot(tenant,input.ResponsibleUnitId,reader.GetBoolean(9));
                if (await reader.ReadAsync(cancellationToken))
                    throw new InvalidOperationException("Governance preparation returned multiple snapshots.");
            }

            var request = new GovernanceRevisionRequest(Guid.NewGuid(),input.SourceRecordId,
                input.ExpectedLineageVersion,input.ExpectedRecordVersion,input.Kind,input.MeetingId,
                input.ResponsibleUnitId,input.DueDate,input.Code,input.Title,input.DecisionText,
                input.ExternalAuthorityReference,input.Reason);
            var result = GovernanceRevisionPolicy.Evaluate(context,source,meeting,unit,request);
            if (!result.Accepted || result.Plan is not { } plan)
                return new(result.Failure == GovernanceRevisionFailure.StaleRecord
                    ? GovernanceRevisionWriteStatus.Conflict : GovernanceRevisionWriteStatus.Invalid, Failure:result.Failure);

            await using var apply = new NpgsqlCommand("""
                SELECT public.apply_organization_governance_revision(@issuer,@subject,@tenant,@predecessor,@new_id,
                    @lineage,@record_version,@kind,@data,@audit)
                """,connection,transaction);
            BindIdentity(apply,identity,tenant);
            apply.Parameters.AddWithValue("predecessor",plan.PreviousRecordId);
            apply.Parameters.AddWithValue("new_id",plan.NewRecordId);
            apply.Parameters.AddWithValue("lineage",plan.LineageVersion-1);
            apply.Parameters.AddWithValue("record_version",plan.ExpectedPreviousRecordVersion);
            apply.Parameters.AddWithValue("kind",plan.Kind==GovernanceRevisionKind.Correction?"correction":"supersession");
            apply.Parameters.AddWithValue("data",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(new
            {
                code=plan.Code,meetingId=plan.MeetingId,unitId=plan.ResponsibleUnitId,date=plan.DueDate,
                title=plan.Title,summary=plan.DecisionText,externalAuthorityReference=plan.ExternalAuthorityReference,reason=plan.Reason
            },JsonOptions));
            apply.Parameters.AddWithValue("audit",Guid.NewGuid());
            var persisted = await apply.ExecuteScalarAsync(cancellationToken);
            if (persisted is null or DBNull) return new(GovernanceRevisionWriteStatus.Denied);
            if (persisted is not Guid created || created!=plan.NewRecordId)
                throw new InvalidOperationException("Unexpected governance revision persistence result.");
            await transaction.CommitAsync(cancellationToken);
            return new(GovernanceRevisionWriteStatus.Created,created);
        }
        catch (PostgresException error) when (error.SqlState=="42501")
        {
            return new(GovernanceRevisionWriteStatus.Denied);
        }
        catch (PostgresException error) when (error.SqlState is "40001" or "23505" or "23514")
        {
            return new(GovernanceRevisionWriteStatus.Conflict);
        }
        catch (PostgresException error) when (error.SqlState=="22023")
        {
            return new(GovernanceRevisionWriteStatus.Invalid);
        }
    }

    private static void BindIdentity(NpgsqlCommand command,VerifiedIdentity identity,Guid tenant)
    {
        command.Parameters.AddWithValue("issuer",identity.Issuer);
        command.Parameters.AddWithValue("subject",identity.Subject);
        command.Parameters.AddWithValue("tenant",tenant);
    }
}
