using System.Text.Json;
using MSALAWI.Application.Access;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class OrganizationGovernanceRegister(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<string?> ReadAsync(VerifiedIdentity identity,Guid tenant,string resource,Guid? parent,int offset,CancellationToken cancellationToken,bool revisionWritesEnabled=false)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT (public.read_organization_governance_register(@issuer,@subject,@tenant,@resource,@parent,@offset)
                || jsonb_build_object('canWrite',@resource <> 'lineage' AND has_function_privilege(current_user,
                    'public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid)','EXECUTE'),
                    'canRevise', CASE WHEN @revision_enabled AND @resource='resolutions' THEN
                        has_function_privilege(current_user,'public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid)','EXECUTE')
                        AND has_function_privilege(current_user,'public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)','EXECUTE')
                    ELSE false END))::text
            """);
        Identity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("resource",resource);
        cmd.Parameters.AddWithValue("parent",NpgsqlDbType.Uuid,(object?)parent??DBNull.Value);
        cmd.Parameters.AddWithValue("offset",offset);
        cmd.Parameters.AddWithValue("revision_enabled",revisionWritesEnabled);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<Guid?> ApplyAsync(VerifiedIdentity identity,Guid tenant,string operation,Guid id,int? revision,object input,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT public.apply_organization_governance_register(@issuer,@subject,@tenant,@operation,@id,@revision,@data,@audit)
            """);
        Identity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("operation",operation);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("revision",NpgsqlDbType.Integer,(object?)revision??DBNull.Value);
        cmd.Parameters.AddWithValue("data",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(input,JsonOptions));
        cmd.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await cmd.ExecuteScalarAsync(cancellationToken) is Guid result?result:null;
    }

    private static void Identity(NpgsqlCommand cmd,VerifiedIdentity identity,Guid tenant)
    {
        cmd.Parameters.AddWithValue("issuer",identity.Issuer);
        cmd.Parameters.AddWithValue("subject",identity.Subject);
        cmd.Parameters.AddWithValue("tenant",tenant);
    }
}
