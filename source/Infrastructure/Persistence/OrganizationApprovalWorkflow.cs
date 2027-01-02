using System.Text.Json;
using MSALAWI.Application.Access;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class OrganizationApprovalWorkflow(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<string?> ReadAsync(VerifiedIdentity identity,Guid tenant,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT (public.read_organization_approvals(@issuer,@subject,@tenant)
                || jsonb_build_object('canWrite',has_function_privilege(current_user,
                    'public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid)','EXECUTE')))::text
            """);
        AddIdentity(cmd,identity,tenant);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<string?> MonitorAsync(VerifiedIdentity identity,Guid tenant,string scope,string state,string? query,int offset,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT (public.read_organization_approval_monitoring(@issuer,@subject,@tenant,@scope,@state,@query,@offset)
                || jsonb_build_object('canWrite',has_function_privilege(current_user,
                    'public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid)','EXECUTE')))::text
            """);
        AddIdentity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("scope",scope);
        cmd.Parameters.AddWithValue("state",state);
        cmd.Parameters.AddWithValue("query",NpgsqlDbType.Text,(object?)query??DBNull.Value);
        cmd.Parameters.AddWithValue("offset",offset);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<string?> ExecutiveSummaryAsync(VerifiedIdentity identity,Guid tenant,int days,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT public.read_organization_executive_summary(@issuer,@subject,@tenant,@days)::text
            """);
        AddIdentity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("days",days);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<Guid?> ApplyAsync(VerifiedIdentity identity,Guid tenant,string operation,Guid id,int? revision,object input,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT public.apply_organization_approval(@issuer,@subject,@tenant,@operation,@id,@revision,@data,@audit)
            """);
        AddIdentity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("operation",operation);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("revision",NpgsqlDbType.Integer,(object?)revision??DBNull.Value);
        cmd.Parameters.AddWithValue("data",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(input,JsonOptions));
        cmd.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await cmd.ExecuteScalarAsync(cancellationToken) is Guid result?result:null;
    }

    private static void AddIdentity(NpgsqlCommand cmd,VerifiedIdentity identity,Guid tenant)
    {
        cmd.Parameters.AddWithValue("issuer",identity.Issuer);
        cmd.Parameters.AddWithValue("subject",identity.Subject);
        cmd.Parameters.AddWithValue("tenant",tenant);
    }
}
