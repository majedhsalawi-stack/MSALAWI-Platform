using MSALAWI.Application.Access;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record WorkforceChange(string Kind,int? Revision,string? Code=null,string? NameAr=null,string? NameEn=null,
    string? Grade=null,Guid? UnitId=null,Guid? JobTitleId=null,bool? Active=null,Guid? AssigneeId=null,bool? Assigned=null)
{
    public bool IsValid(bool create)
    {
        if (Kind=="assignment") return !create && Revision is >0 && Assigned is not null
            && Assigned.Value==(AssigneeId is not null) && AssigneeId!=Guid.Empty;
        return (create ? Revision is null && Active!=false : Revision is >0 && Active is not null)
            && !string.IsNullOrWhiteSpace(Code) && Code.Trim().Length<=80
            && (Kind switch
            {
                "title" => !string.IsNullOrWhiteSpace(NameAr) && NameAr.Trim().Length<=250
                    && !string.IsNullOrWhiteSpace(NameEn) && NameEn.Trim().Length<=250 && (Grade?.Trim().Length??0)<=40,
                "position" => UnitId is not null && UnitId!=Guid.Empty && JobTitleId is not null && JobTitleId!=Guid.Empty,
                _ => false
            });
    }
}

public sealed class OrganizationWorkforceManagement(NpgsqlDataSource dataSource)
{
    public async Task<string?> ReadAsync(VerifiedIdentity identity,Guid tenant,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT (public.read_organization_workforce(@issuer,@subject,@tenant)
                || jsonb_build_object('canManage',has_function_privilege(current_user,
                    'public.apply_organization_workforce(text,text,uuid,uuid,text,integer,text,text,text,text,uuid,uuid,boolean,uuid,boolean,uuid)','EXECUTE')))::text
            """);
        AddIdentity(cmd,identity,tenant);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<Guid?> ApplyAsync(VerifiedIdentity identity,Guid tenant,Guid id,WorkforceChange input,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT public.apply_organization_workforce(@issuer,@subject,@tenant,@id,@kind,@revision,@code,@ar,@en,
                @grade,@unit,@title,@active,@assignee,@assigned,@audit)
            """);
        AddIdentity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("kind",input.Kind);
        cmd.Parameters.AddWithValue("revision",NpgsqlDbType.Integer,(object?)input.Revision??DBNull.Value);
        cmd.Parameters.AddWithValue("code",NpgsqlDbType.Text,(object?)input.Code??DBNull.Value);
        cmd.Parameters.AddWithValue("ar",NpgsqlDbType.Text,(object?)input.NameAr??DBNull.Value);
        cmd.Parameters.AddWithValue("en",NpgsqlDbType.Text,(object?)input.NameEn??DBNull.Value);
        cmd.Parameters.AddWithValue("grade",NpgsqlDbType.Text,(object?)input.Grade??DBNull.Value);
        cmd.Parameters.AddWithValue("unit",NpgsqlDbType.Uuid,(object?)input.UnitId??DBNull.Value);
        cmd.Parameters.AddWithValue("title",NpgsqlDbType.Uuid,(object?)input.JobTitleId??DBNull.Value);
        cmd.Parameters.AddWithValue("active",NpgsqlDbType.Boolean,(object?)input.Active??DBNull.Value);
        cmd.Parameters.AddWithValue("assignee",NpgsqlDbType.Uuid,(object?)input.AssigneeId??DBNull.Value);
        cmd.Parameters.AddWithValue("assigned",NpgsqlDbType.Boolean,(object?)input.Assigned??DBNull.Value);
        cmd.Parameters.AddWithValue("audit",Guid.NewGuid());
        return await cmd.ExecuteScalarAsync(cancellationToken) is Guid result ? result : null;
    }

    private static void AddIdentity(NpgsqlCommand cmd,VerifiedIdentity identity,Guid tenant)
    {
        cmd.Parameters.AddWithValue("issuer",identity.Issuer);
        cmd.Parameters.AddWithValue("subject",identity.Subject);
        cmd.Parameters.AddWithValue("tenant",tenant);
    }
}
