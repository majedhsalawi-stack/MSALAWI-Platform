using MSALAWI.Application.Access;
using Npgsql;
using NpgsqlTypes;

namespace MSALAWI.Infrastructure.Persistence;

public sealed record UnitManagementInput(Guid? ParentId,string? Code,string? NameAr,string? NameEn,string? UnitType,bool? Active,int? Revision)
{
    public bool HasValidFields() => !string.IsNullOrWhiteSpace(Code) && Code.Trim().Length<=80
        && !string.IsNullOrWhiteSpace(NameAr) && NameAr.Trim().Length<=250
        && !string.IsNullOrWhiteSpace(NameEn) && NameEn.Trim().Length<=250
        && UnitType is "administration" or "department" or "section" or "unit" or "branch" or "office" or "committee" or "division" or "team"
        && ParentId!=Guid.Empty;
}

public sealed class OrganizationUnitManagement(NpgsqlDataSource dataSource)
{
    public async Task<string?> ReadAsync(VerifiedIdentity identity,Guid tenant,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT (public.read_organization_unit_management(@issuer,@subject,@tenant)
                || jsonb_build_object('canManage',has_function_privilege(current_user,
                'public.apply_organization_unit(text,text,uuid,uuid,integer,uuid,text,text,text,text,boolean,uuid)','EXECUTE')))::text
            """);
        AddIdentity(cmd,identity,tenant);
        return await cmd.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<Guid?> ApplyAsync(VerifiedIdentity identity,Guid tenant,Guid id,UnitManagementInput input,CancellationToken cancellationToken)
    {
        await using var cmd=dataSource.CreateCommand("""
            SELECT public.apply_organization_unit(@issuer,@subject,@tenant,@id,@revision,@parent,@code,@ar,@en,@type,@active,@audit)
            """);
        AddIdentity(cmd,identity,tenant);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("revision",NpgsqlDbType.Integer,(object?)input.Revision??DBNull.Value);
        cmd.Parameters.AddWithValue("parent",NpgsqlDbType.Uuid,(object?)input.ParentId??DBNull.Value);
        cmd.Parameters.AddWithValue("code",NpgsqlDbType.Text,(object?)input.Code??DBNull.Value);
        cmd.Parameters.AddWithValue("ar",NpgsqlDbType.Text,(object?)input.NameAr??DBNull.Value);
        cmd.Parameters.AddWithValue("en",NpgsqlDbType.Text,(object?)input.NameEn??DBNull.Value);
        cmd.Parameters.AddWithValue("type",NpgsqlDbType.Text,(object?)input.UnitType??DBNull.Value);
        cmd.Parameters.AddWithValue("active",NpgsqlDbType.Boolean,(object?)input.Active??DBNull.Value);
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
