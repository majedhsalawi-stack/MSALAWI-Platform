using Microsoft.EntityFrameworkCore;
using MSALAWI.Application.Access;
using MSALAWI.Application.Governance;
using System.Text.Json.Serialization;
using MSALAWI.Presentation.Api.Security;
using Npgsql;
using MSALAWI.Application;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Tenancy;
using MSALAWI.Shared.Auditing;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("MSALAWI");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Connection string 'MSALAWI' must be explicitly configured.");

builder.Services.AddDbContext<MsalawiDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<ITenantContext, UnresolvedTenantContext>();
builder.Services.AddScoped<IActorContext, UnresolvedActorContext>();
builder.Services.AddScoped<IPersonRepository, EfPersonRepository>();
builder.Services.AddScoped<CreatePersonHandler>();
builder.Services.AddProblemDetails();

var authenticationEnabled = builder.Configuration.GetValue<bool>("Authentication:Enabled");
var governanceRegisterEnabled = builder.Configuration.GetValue<bool>("Organization:GovernanceRegisterEnabled");
var governanceRevisionWritesEnabled = governanceRegisterEnabled &&
    builder.Configuration.GetValue<bool>("Organization:GovernanceRevisionWritesEnabled");
if (authenticationEnabled)
{
    builder.Services.AddInstitutionalAuthentication(builder.Configuration);
    builder.Services.AddSingleton<NpgsqlDataSource>(_ => NpgsqlDataSource.Create(connectionString));
    builder.Services.AddScoped<IPermissionLookup, PostgresPermissionLookup>();
    builder.Services.AddScoped<VerifiedPermissionService>();
    builder.Services.AddScoped<OrganizationDirectory>();
    builder.Services.AddScoped<PlatformOrganizationDirectory>();
    builder.Services.AddScoped<PlatformOrganizationWriter>();
    builder.Services.AddScoped<PlatformUserDirectory>();
    builder.Services.AddScoped<PlatformUserWriter>();
    builder.Services.AddScoped<PlatformManagerDirectory>();
    builder.Services.AddScoped<PlatformManagerWriter>();
    builder.Services.AddScoped<OrganizationStaffDirectory>();
    builder.Services.AddScoped<OrganizationStaffWriter>();
    builder.Services.AddScoped<OrganizationRoleProfileDirectory>();
    builder.Services.AddScoped<OrganizationRoleProfileWriter>();
    builder.Services.AddScoped<OrganizationGovernanceReader>();
    builder.Services.AddScoped<OrganizationUnitDirectory>();
    builder.Services.AddScoped<OrganizationUnitManagement>();
    builder.Services.AddScoped<OrganizationWorkforceManagement>();
    builder.Services.AddScoped<OrganizationApprovalWorkflow>();
    builder.Services.AddScoped<OrganizationGovernanceRegister>();
    if (governanceRevisionWritesEnabled)
        builder.Services.AddScoped<OrganizationGovernanceRevisionWriter>();
    builder.Services.AddScoped<JobTitleDirectory>();
    builder.Services.AddScoped<PositionDirectory>();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseHttpsRedirection();

if (authenticationEnabled)
{
    app.UseAuthentication();
    app.UseAuthorization();

    // Diagnostic endpoint only: no tenant data or write access.
    app.MapGet("/api/security/session", (IVerifiedIdentityContext identity) =>
        identity.GetIdentity() is not null
            ? Results.NoContent()
            : Results.Unauthorized())
        .RequireAuthorization();

    app.MapGet("/api/platform/organizations", async (
        IVerifiedIdentityContext identity, PlatformOrganizationDirectory directory,
        CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        var organizations = await directory.ListAsync(verified, cancellationToken);
        return organizations is null ? Results.Forbid() : Results.Ok(organizations);
    }).RequireAuthorization();

    // Explicit opt-in: authorization is also enforced by the database write procedures.
    if (builder.Configuration.GetValue<bool>("Platform:OrganizationWritesEnabled"))
    {
        app.MapGet("/api/platform/organizations/capabilities", async (
            IVerifiedIdentityContext identity, PlatformOrganizationDirectory directory,
            CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            var capabilities = await directory.GetCapabilitiesAsync(verified, cancellationToken);
            return capabilities is null ? Results.Forbid() : Results.Ok(capabilities);
        }).RequireAuthorization();

        app.MapPost("/api/platform/organizations", async (
            OrganizationNames names, IVerifiedIdentityContext identity, PlatformOrganizationWriter writer,
            CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (!names.IsValid()) return Results.BadRequest();
            var id = await writer.CreateAsync(verified, names.NameAr!, names.NameEn!, cancellationToken);
            return id is null ? Results.Forbid() : Results.Json(new { id }, statusCode: 201);
        }).RequireAuthorization();

        app.MapPut("/api/platform/organizations/{id:guid}", async (
            Guid id, OrganizationNames names, IVerifiedIdentityContext identity, PlatformOrganizationWriter writer,
            CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (id == Guid.Empty || !names.IsValid()) return Results.BadRequest();
            return await writer.UpdateAsync(verified, id, names.NameAr!, names.NameEn!, cancellationToken)
                ? Results.NoContent() : Results.Forbid();
        }).RequireAuthorization();

        app.MapPut("/api/platform/organizations/{id:guid}/status", async (
            Guid id, OrganizationStatus status, IVerifiedIdentityContext identity, PlatformOrganizationWriter writer,
            CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (id == Guid.Empty || status.Active is null) return Results.BadRequest();
            return await writer.SetStatusAsync(verified, id, status.Active.Value, cancellationToken)
                ? Results.NoContent() : Results.Forbid();
        }).RequireAuthorization();
    }

    app.MapGet("/api/platform/users", async (
        IVerifiedIdentityContext identity, PlatformUserDirectory directory, CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        var users = await directory.ListAsync(verified, cancellationToken);
        return users is null ? Results.Forbid() : Results.Ok(users);
    }).RequireAuthorization();

    if (builder.Configuration.GetValue<bool>("Platform:UserWritesEnabled"))
    {
        app.MapGet("/api/platform/users/capabilities", async (
            IVerifiedIdentityContext identity, PlatformUserDirectory directory, CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            var capabilities = await directory.GetCapabilitiesAsync(verified, cancellationToken);
            return capabilities is null ? Results.Forbid() : Results.Ok(capabilities);
        }).RequireAuthorization();

        app.MapPost("/api/platform/users", async (
            RegisterUser input, IVerifiedIdentityContext identity, PlatformUserWriter writer, CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (!PlatformUserWriter.ValidSubject(input.Subject)) return Results.BadRequest();
            var id = await writer.RegisterAsync(verified, input.Subject!, cancellationToken);
            return id is null ? Results.Forbid() : Results.Json(new { id }, statusCode: 201);
        }).RequireAuthorization();

        app.MapPut("/api/platform/users/{id:guid}/status", async (
            Guid id, UserStatus status, IVerifiedIdentityContext identity, PlatformUserWriter writer, CancellationToken cancellationToken) =>
        {
            var verified = identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (id == Guid.Empty || status.Suspended is null) return Results.BadRequest();
            return await writer.SetStatusAsync(verified, id, status.Suspended.Value, cancellationToken)
                ? Results.NoContent() : Results.Forbid();
        }).RequireAuthorization();
    }

    var managerWritesEnabled = builder.Configuration.GetValue<bool>("Platform:ManagerWritesEnabled");
    app.MapGet("/api/platform/organizations/{id:guid}/manager", async (
        Guid id, IVerifiedIdentityContext identity, PlatformManagerDirectory directory, CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (id==Guid.Empty) return Results.BadRequest();
        var state=await directory.GetAsync(verified,id,managerWritesEnabled,cancellationToken);
        return state is null ? Results.Forbid() : Results.Ok(state);
    }).RequireAuthorization();

    if (managerWritesEnabled)
    {
        app.MapPut("/api/platform/organizations/{id:guid}/manager", async (
            Guid id, ManagerAssignment assignment, IVerifiedIdentityContext identity, PlatformManagerWriter writer,
            CancellationToken cancellationToken) =>
        {
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (id==Guid.Empty || assignment.UserId is null || assignment.UserId==Guid.Empty || assignment.Active is null)
                return Results.BadRequest();
            return await writer.SetAsync(verified,id,assignment.UserId.Value,assignment.Active.Value,cancellationToken)
                ? Results.NoContent() : Results.Forbid();
        }).RequireAuthorization();
    }

    var staffWritesEnabled = builder.Configuration.GetValue<bool>("Organization:StaffWritesEnabled");
    app.MapGet("/api/organizations/{tenantId:guid}/staff", async (
        Guid tenantId, IVerifiedIdentityContext identity, OrganizationStaffDirectory directory, CancellationToken cancellationToken) =>
    {
        var verified=identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (tenantId==Guid.Empty) return Results.BadRequest();
        var state=await directory.ListAsync(verified,tenantId,staffWritesEnabled,cancellationToken);
        return state is null ? Results.Forbid() : Results.Ok(state);
    }).RequireAuthorization();

    if (staffWritesEnabled)
    {
        app.MapPut("/api/organizations/{tenantId:guid}/staff", async (
            Guid tenantId, StaffAssignment assignment, IVerifiedIdentityContext identity,
            OrganizationStaffWriter writer, CancellationToken cancellationToken) =>
        {
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (tenantId==Guid.Empty || assignment.UserId is null || assignment.UserId==Guid.Empty || assignment.Active is null)
                return Results.BadRequest();
            try
            {
                return await writer.SetAsync(verified,tenantId,assignment.UserId.Value,assignment.Active.Value,cancellationToken)
                    ? Results.NoContent() : Results.Forbid();
            }
            catch (PostgresException error) when (error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
    }

    var profileWritesEnabled = builder.Configuration.GetValue<bool>("Organization:ProfileWritesEnabled");
    app.MapGet("/api/organizations/{tenantId:guid}/role-profiles", async (
        Guid tenantId, IVerifiedIdentityContext identity, OrganizationRoleProfileDirectory directory, CancellationToken cancellationToken) =>
    {
        var verified=identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (tenantId==Guid.Empty) return Results.BadRequest();
        var state=await directory.ListAsync(verified,tenantId,profileWritesEnabled,cancellationToken);
        return state is null ? Results.Forbid() : Results.Ok(state);
    }).RequireAuthorization();

    if (profileWritesEnabled)
    {
        app.MapPut("/api/organizations/{tenantId:guid}/role-profiles", async (
            Guid tenantId, StaffProfileAssignment assignment, IVerifiedIdentityContext identity,
            OrganizationRoleProfileWriter writer, CancellationToken cancellationToken) =>
        {
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (tenantId==Guid.Empty || assignment.UserId is null || assignment.UserId==Guid.Empty ||
                assignment.Active is null || !OrganizationRoleProfileDirectory.ValidProfile(assignment.Profile))
                return Results.BadRequest();
            try
            {
                return await writer.SetAsync(verified,tenantId,assignment.UserId.Value,assignment.Profile!,
                    assignment.Active.Value,cancellationToken) ? Results.NoContent() : Results.Forbid();
            }
            catch (PostgresException error) when (error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
    }

    if (builder.Configuration.GetValue<bool>("Organization:GovernanceReadEnabled"))
    {
        app.MapGet("/api/organizations/{tenantId:guid}/governance", async (
            Guid tenantId, Guid? memberId, int? memberOffset, int? eventOffset, HttpContext http,
            IVerifiedIdentityContext identity, OrganizationGovernanceReader reader, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            var members=memberOffset??0;
            var events=eventOffset??0;
            if(tenantId==Guid.Empty || memberId==Guid.Empty || members is <0 or >10000 || events is <0 or >10000)
                return Results.BadRequest();
            try
            {
                var result=await reader.ReadAsync(verified,tenantId,memberId,members,events,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
    }

    if (builder.Configuration.GetValue<bool>("Organization:UnitManagementEnabled"))
    {
        app.MapGet("/api/organizations/{tenantId:guid}/unit-management", async (
            Guid tenantId,HttpContext http,IVerifiedIdentityContext identity,OrganizationUnitManagement manager,CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (tenantId==Guid.Empty) return Results.BadRequest();
            try
            {
                var result=await manager.ReadAsync(verified,tenantId,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/unit-management", (
            Guid tenantId,UnitManagementInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationUnitManagement manager,CancellationToken cancellationToken) =>
            SaveUnit(tenantId,Guid.NewGuid(),input,true,http,identity,manager,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/unit-management/{unitId:guid}", (
            Guid tenantId,Guid unitId,UnitManagementInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationUnitManagement manager,CancellationToken cancellationToken) =>
            SaveUnit(tenantId,unitId,input,false,http,identity,manager,cancellationToken)).RequireAuthorization();
    }

    if (builder.Configuration.GetValue<bool>("Organization:WorkforceManagementEnabled"))
    {
        app.MapGet("/api/organizations/{tenantId:guid}/workforce-management", async (
            Guid tenantId,HttpContext http,IVerifiedIdentityContext identity,OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (tenantId==Guid.Empty) return Results.BadRequest();
            try
            {
                var result=await manager.ReadAsync(verified,tenantId,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/workforce-management/job-titles", (
            Guid tenantId,WorkforceTitleInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
            SaveWorkforce(tenantId,Guid.NewGuid(),input.Change(),true,http,identity,manager,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/workforce-management/job-titles/{id:guid}", (
            Guid tenantId,Guid id,WorkforceTitleInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
            SaveWorkforce(tenantId,id,input.Change(),false,http,identity,manager,cancellationToken)).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/workforce-management/positions", (
            Guid tenantId,WorkforcePositionInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
            SaveWorkforce(tenantId,Guid.NewGuid(),input.Change(),true,http,identity,manager,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/workforce-management/positions/{id:guid}", (
            Guid tenantId,Guid id,WorkforcePositionInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
            SaveWorkforce(tenantId,id,input.Change(),false,http,identity,manager,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/workforce-management/positions/{id:guid}/assignment", (
            Guid tenantId,Guid id,WorkforceAssignmentInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationWorkforceManagement manager,CancellationToken cancellationToken) =>
            SaveWorkforce(tenantId,id,input.Change(),false,http,identity,manager,cancellationToken)).RequireAuthorization();
    }

    if (governanceRegisterEnabled)
    {
        app.MapGet("/api/organizations/{tenantId:guid}/governance-register",async(
            Guid tenantId,string? resource,Guid? parentId,int? offset,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationGovernanceRegister register,CancellationToken cancellationToken)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if(verified is null)return Results.Unauthorized();
            var target=resource??"bodies";var start=offset??0;
            if(tenantId==Guid.Empty||target is not ("bodies" or "meetings" or "resolutions" or "audit" or "lineage")
                ||start is <0 or >10000||parentId==Guid.Empty||(target!="bodies")!=(parentId is not null))return Results.BadRequest();
            try{
                var data=await register.ReadAsync(verified,tenantId,target,parentId,start,cancellationToken,governanceRevisionWritesEnabled);
                return data is null?Results.Forbid():Results.Content(data,"application/json");
            }catch(PostgresException error) when(error.SqlState=="42501"){return Results.Forbid();}
        }).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/governance-register/bodies",(
            Guid tenantId,GovernanceBodyInput input,HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRegister register,CancellationToken ct)=>
            SaveGovernanceRegister(tenantId,"body",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,register,ct)).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/governance-register/meetings",(
            Guid tenantId,GovernanceMeetingInput input,HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRegister register,CancellationToken ct)=>
            SaveGovernanceRegister(tenantId,"meeting",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,register,ct)).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/governance-register/resolutions",(
            Guid tenantId,GovernanceResolutionInput input,HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRegister register,CancellationToken ct)=>
            SaveGovernanceRegister(tenantId,"resolution",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,register,ct)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/governance-register/resolutions/{id:guid}/progress",(
            Guid tenantId,Guid id,GovernanceProgressInput input,HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRegister register,CancellationToken ct)=>
            SaveGovernanceRegister(tenantId,"progress",id,input.Revision,input,input.IsValid(),false,http,identity,register,ct)).RequireAuthorization();

        // An independent opt-in is required, in addition to the register itself.
        // Only the synthetic test host enables this candidate and its database grants.
        if (governanceRevisionWritesEnabled)
            app.MapPost("/api/organizations/{tenantId:guid}/governance-register/resolutions/{id:guid}/revisions",(
                Guid tenantId,Guid id,GovernanceRevisionHttpInput input,HttpContext http,IVerifiedIdentityContext identity,
                OrganizationGovernanceRevisionWriter writer,CancellationToken ct)=>
                CreateGovernanceRevision(tenantId,id,input,http,identity,writer,ct)).RequireAuthorization();
    }

    if (builder.Configuration.GetValue<bool>("Organization:ApprovalWorkflowEnabled"))
    {
        app.MapGet("/api/organizations/{tenantId:guid}/approval-workflow", async (
            Guid tenantId,HttpContext http,IVerifiedIdentityContext identity,OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            if (tenantId==Guid.Empty) return Results.BadRequest();
            try
            {
                var result=await workflow.ReadAsync(verified,tenantId,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
        app.MapGet("/api/organizations/{tenantId:guid}/approval-workflow/monitoring", async (
            Guid tenantId,string? scope,string? state,string? query,int? offset,HttpContext http,
            IVerifiedIdentityContext identity,OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            var requestedScope=scope??"all"; var requestedState=state??"all"; var requestedOffset=offset??0;
            if (tenantId==Guid.Empty || requestedScope is not ("all" or "actionable" or "mine")
                || requestedState is not ("all" or "submitted" or "reviewed" or "returned" or "approved" or "rejected")
                || requestedOffset is <0 or >10000 || (query?.Length??0)>160)
                return Results.BadRequest();
            try
            {
                var result=await workflow.MonitorAsync(verified,tenantId,requestedScope,requestedState,query,requestedOffset,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
        // Executive data is read-only and explicitly gated with the approval pilot.
        app.MapGet("/api/organizations/{tenantId:guid}/executive-summary", async (
            Guid tenantId,int? days,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var verified=identity.GetIdentity();
            if (verified is null) return Results.Unauthorized();
            var period=days??30;
            if (tenantId==Guid.Empty || period is not (7 or 30 or 90)) return Results.BadRequest();
            try
            {
                var result=await workflow.ExecutiveSummaryAsync(verified,tenantId,period,cancellationToken);
                return result is null ? Results.Forbid() : Results.Content(result,"application/json");
            }
            catch(PostgresException error) when(error.SqlState==PostgresErrorCodes.InsufficientPrivilege)
            {
                return Results.Forbid();
            }
        }).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/approval-workflow/policies", (
            Guid tenantId,ApprovalPolicyInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"create_policy",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,workflow,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/approval-workflow/policies/{id:guid}/status", (
            Guid tenantId,Guid id,ApprovalPolicyStatus input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"policy_status",id,input.Revision,input,input.Revision is >0 && input.Active is not null,false,http,identity,workflow,cancellationToken)).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/approval-workflow/delegations", (
            Guid tenantId,ApprovalDelegationInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"delegate",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,workflow,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/approval-workflow/delegations/{id:guid}/revoke", (
            Guid tenantId,Guid id,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"revoke",id,null,new { revoked=true },true,false,http,identity,workflow,cancellationToken)).RequireAuthorization();
        app.MapPost("/api/organizations/{tenantId:guid}/approval-workflow/requests", (
            Guid tenantId,ApprovalRequestInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"submit",Guid.NewGuid(),null,input,input.IsValid(),true,http,identity,workflow,cancellationToken)).RequireAuthorization();
        app.MapPut("/api/organizations/{tenantId:guid}/approval-workflow/requests/{id:guid}/decision", (
            Guid tenantId,Guid id,ApprovalDecisionInput input,HttpContext http,IVerifiedIdentityContext identity,
            OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken) =>
            SaveApproval(tenantId,"decide",id,input.Revision,input,input.IsValid(),false,http,identity,workflow,cancellationToken)).RequireAuthorization();
    }

    app.MapGet("/api/organizations", async (
        IVerifiedIdentityContext identity, OrganizationDirectory directory,
        CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        return Results.Ok(await directory.ListAsync(verified, cancellationToken));
    }).RequireAuthorization();

    app.MapGet("/api/organizations/{tenantId:guid}/units", async (
        Guid tenantId, IVerifiedIdentityContext identity, OrganizationUnitDirectory directory,
        CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (tenantId == Guid.Empty) return Results.BadRequest();
        var units = await directory.ListAsync(verified, TenantId.From(tenantId), cancellationToken);
        return units is null ? Results.Forbid() : Results.Ok(units);
    }).RequireAuthorization();

    app.MapGet("/api/organizations/{tenantId:guid}/job-titles", async (
        Guid tenantId, IVerifiedIdentityContext identity, JobTitleDirectory directory,
        CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (tenantId == Guid.Empty) return Results.BadRequest();
        var titles = await directory.ListAsync(verified, TenantId.From(tenantId), cancellationToken);
        return titles is null ? Results.Forbid() : Results.Ok(titles);
    }).RequireAuthorization();

    app.MapGet("/api/organizations/{tenantId:guid}/positions", async (
        Guid tenantId, IVerifiedIdentityContext identity, PositionDirectory directory,
        CancellationToken cancellationToken) =>
    {
        var verified = identity.GetIdentity();
        if (verified is null) return Results.Unauthorized();
        if (tenantId == Guid.Empty) return Results.BadRequest();
        var positions = await directory.ListAsync(verified, TenantId.From(tenantId), cancellationToken);
        return positions is null ? Results.Forbid() : Results.Ok(positions);
    }).RequireAuthorization();

    // A requested organization is never trusted without a live permission check.
    app.MapGet("/api/organizations/{tenantId:guid}/access", async (
        Guid tenantId, IVerifiedIdentityContext identity,
        VerifiedPermissionService permissions, CancellationToken cancellationToken) =>
    {
        if (identity.GetIdentity() is null) return Results.Unauthorized();
        if (tenantId == Guid.Empty) return Results.BadRequest();
        var allowed = await permissions.AllowsAsync(
            TenantId.From(tenantId), "organization.read", cancellationToken);
        return allowed ? Results.NoContent() : Results.Forbid();
    }).RequireAuthorization();
}

app.MapGet("/health", () => Results.Ok(new
{
    service = "MSALAWI.Presentation.Api",
    status = "Healthy",
    utc = DateTimeOffset.UtcNow
}));

// Security gate: People API remains unavailable until authentication,
// authorized tenant resolution, and tenant-scoped persistence are implemented.
// Do not re-enable this endpoint based on client-supplied tenant IDs.
app.MapPost("/api/people", () => Results.Problem(
    title: "People API is not enabled",
    detail: "Authentication and tenant isolation must be implemented first.",
    statusCode: StatusCodes.Status503ServiceUnavailable));

app.Run();

static async Task<IResult> SaveUnit(Guid tenant,Guid id,UnitManagementInput input,bool create,HttpContext http,
    IVerifiedIdentityContext identity,OrganizationUnitManagement manager,CancellationToken cancellationToken)
{
    http.Response.Headers.CacheControl="no-store";
    var verified=identity.GetIdentity();
    if (verified is null) return Results.Unauthorized();
    if (tenant==Guid.Empty || id==Guid.Empty || !input.HasValidFields()
        || (create ? input.Revision is not null || input.Active==false : input.Revision is null or <1 || input.Active is null))
        return Results.BadRequest();
    if (create) input=input with { Active=true };
    try
    {
        var result=await manager.ApplyAsync(verified,tenant,id,input,cancellationToken);
        if (result is null) return Results.Forbid();
        return create ? Results.Created($"/api/organizations/{tenant}/unit-management",new { id=result.Value }) : Results.NoContent();
    }
    catch(PostgresException error) when(error.SqlState is "42501" or "40001" or "23505" or "23514" or "23503" or "22023")
    {
        return error.SqlState switch
        {
            "42501" => Results.Forbid(),
            "40001" => Results.Conflict(new { error="unit_revision_conflict" }),
            "23505" => Results.Conflict(new { error="duplicate_unit_code" }),
            "23514" or "23503" => Results.Conflict(new { error="unit_hierarchy_or_dependency" }),
            _ => Results.BadRequest()
        };
    }
}

static async Task<IResult> SaveWorkforce(Guid tenant,Guid id,WorkforceChange input,bool create,HttpContext http,
    IVerifiedIdentityContext identity,OrganizationWorkforceManagement manager,CancellationToken cancellationToken)
{
    http.Response.Headers.CacheControl="no-store";
    var verified=identity.GetIdentity();
    if (verified is null) return Results.Unauthorized();
    if (tenant==Guid.Empty || id==Guid.Empty || !input.IsValid(create)) return Results.BadRequest();
    if (create) input=input with { Active=true };
    try
    {
        var result=await manager.ApplyAsync(verified,tenant,id,input,cancellationToken);
        if (result is null) return Results.Forbid();
        return create ? Results.Created($"/api/organizations/{tenant}/workforce-management",new { id=result.Value }) : Results.NoContent();
    }
    catch(PostgresException error) when(error.SqlState is "42501" or "40001" or "23505" or "23514" or "23503" or "22023")
    {
        return error.SqlState switch
        {
            "42501" => Results.Forbid(),
            "40001" => Results.Conflict(new { error="workforce_revision_conflict" }),
            "23505" => Results.Conflict(new { error="duplicate_workforce_code" }),
            "23514" or "23503" => Results.Conflict(new { error="workforce_dependency_conflict" }),
            _ => Results.BadRequest()
        };
    }
}

static async Task<IResult> SaveApproval(Guid tenant,string operation,Guid id,int? revision,object input,bool valid,bool create,
    HttpContext http,IVerifiedIdentityContext identity,OrganizationApprovalWorkflow workflow,CancellationToken cancellationToken)
{
    http.Response.Headers.CacheControl="no-store";
    var verified=identity.GetIdentity();
    if (verified is null) return Results.Unauthorized();
    if (!valid || tenant==Guid.Empty || id==Guid.Empty) return Results.BadRequest();
    try
    {
        var result=await workflow.ApplyAsync(verified,tenant,operation,id,revision,input,cancellationToken);
        if (result is null) return Results.Forbid();
        return create ? Results.Created($"/api/organizations/{tenant}/approval-workflow",new { id=result.Value }) : Results.NoContent();
    }
    catch(PostgresException error) when(error.SqlState is "42501" or "40001" or "23505" or "23514" or "23503" or "22023" or "22P02")
    {
        return error.SqlState switch
        {
            "42501" => Results.Forbid(),
            "40001" => Results.Conflict(new { error="approval_revision_or_state_conflict" }),
            "23505" => Results.Conflict(new { error="duplicate_policy_code" }),
            "23514" or "23503" => Results.Conflict(new { error="approval_responsibility_conflict" }),
            _ => Results.BadRequest()
        };
    }
}

static async Task<IResult> SaveGovernanceRegister(Guid tenant,string operation,Guid id,int? revision,object input,bool valid,bool create,
    HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRegister register,CancellationToken ct)
{
    http.Response.Headers.CacheControl="no-store";
    var verified=identity.GetIdentity();
    if(verified is null)return Results.Unauthorized();
    if(!valid||tenant==Guid.Empty||id==Guid.Empty)return Results.BadRequest();
    try{
        var result=await register.ApplyAsync(verified,tenant,operation,id,revision,input,ct);
        if(result is null)return Results.Forbid();
        return create?Results.Created($"/api/organizations/{tenant}/governance-register",new{id=result.Value}):Results.NoContent();
    }catch(PostgresException error) when(error.SqlState is "42501" or "40001" or "23505" or "23514" or "23503" or "22023" or "22P02" or "22007" or "22008"){
        return error.SqlState switch {
            "42501"=>Results.Forbid(),
            "40001" or "23505" or "23514" or "23503"=>Results.Conflict(new{error="governance_register_conflict"}),
            _=>Results.BadRequest()
        };
    }
}

static async Task<IResult> CreateGovernanceRevision(Guid tenant,Guid source,GovernanceRevisionHttpInput input,
    HttpContext http,IVerifiedIdentityContext identity,OrganizationGovernanceRevisionWriter writer,CancellationToken ct)
{
    http.Response.Headers.CacheControl="no-store";
    var verified=identity.GetIdentity();
    if(verified is null)return Results.Unauthorized();
    if(tenant==Guid.Empty||source==Guid.Empty||!input.IsValid())
        return Results.BadRequest(new{error="governance_revision_invalid"});

    var result=await writer.CreateAsync(verified,tenant,input.ToWriteInput(source),ct);
    return result.Status switch
    {
        GovernanceRevisionWriteStatus.Created when result.ResolutionId is Guid newId =>
            Results.Created($"/api/organizations/{tenant}/governance-register?resource=lineage&parentId={newId}",new{id=newId}),
        GovernanceRevisionWriteStatus.Denied => Results.Forbid(),
        GovernanceRevisionWriteStatus.Invalid => Results.BadRequest(new{error="governance_revision_invalid"}),
        GovernanceRevisionWriteStatus.Conflict => Results.Conflict(new{error="governance_revision_conflict"}),
        _ => Results.Problem(statusCode:500)
    };
}

// Exposes the entry point to WebApplicationFactory without changing authentication.
public partial class Program { }

internal sealed record OrganizationNames(string? NameAr, string? NameEn)
{
    public bool IsValid() => !string.IsNullOrWhiteSpace(NameAr) && !string.IsNullOrWhiteSpace(NameEn)
        && NameAr.Trim().Length <= 250 && NameEn.Trim().Length <= 250;
}

internal sealed record OrganizationStatus(bool? Active);

internal sealed record RegisterUser(string? Subject);
internal sealed record UserStatus(bool? Suspended);

internal sealed record ManagerAssignment(Guid? UserId, bool? Active);

internal sealed record StaffAssignment(Guid? UserId, bool? Active);

internal sealed record StaffProfileAssignment(Guid? UserId, string? Profile, bool? Active);

internal sealed record WorkforceTitleInput(string? Code,string? NameAr,string? NameEn,string? Grade,bool? Active,int? Revision)
{
    public WorkforceChange Change()=>new("title",Revision,Code,NameAr,NameEn,Grade,Active:Active);
}
internal sealed record WorkforcePositionInput(string? Code,Guid? UnitId,Guid? JobTitleId,bool? Active,int? Revision)
{
    public WorkforceChange Change()=>new("position",Revision,Code,UnitId:UnitId,JobTitleId:JobTitleId,Active:Active);
}
internal sealed record WorkforceAssignmentInput(Guid? AssigneeId,bool? Assigned,int? Revision)
{
    public WorkforceChange Change()=>new("assignment",Revision,AssigneeId:AssigneeId,Assigned:Assigned);
}

internal sealed record ApprovalPolicyInput(string? Code,string? NameAr,string? NameEn,Guid? RequesterPositionId,Guid? ReviewerPositionId,Guid? ApproverPositionId)
{
    public bool IsValid()=>!string.IsNullOrWhiteSpace(Code) && Code.Trim().Length<=80
        && !string.IsNullOrWhiteSpace(NameAr) && NameAr.Trim().Length<=250
        && !string.IsNullOrWhiteSpace(NameEn) && NameEn.Trim().Length<=250
        && RequesterPositionId is not null && RequesterPositionId!=Guid.Empty
        && ReviewerPositionId is not null && ReviewerPositionId!=Guid.Empty
        && ApproverPositionId is not null && ApproverPositionId!=Guid.Empty;
}
internal sealed record ApprovalPolicyStatus(bool? Active,int? Revision);
internal sealed record ApprovalDelegationInput(Guid? PolicyId,string? Stage,Guid? DelegateId,int? Hours)
{
    public bool IsValid()=>PolicyId is not null && PolicyId!=Guid.Empty && DelegateId is not null && DelegateId!=Guid.Empty
        && Stage is "review" or "approve" && Hours is >=1 and <=168;
}
internal sealed record ApprovalRequestInput(Guid? PolicyId,string? Subject,string? Details)
{
    public bool IsValid()=>PolicyId is not null && PolicyId!=Guid.Empty
        && !string.IsNullOrWhiteSpace(Subject) && Subject.Trim().Length<=160
        && !string.IsNullOrWhiteSpace(Details) && Details.Trim().Length<=1000;
}
internal sealed record ApprovalDecisionInput(string? Decision,string? Note,int? Revision)
{
    public bool IsValid()=>Revision is >0 && Decision is "reviewed" or "returned" or "approved" or "rejected"
        && (Note?.Trim().Length??0)<=500
        && (Decision is not ("returned" or "rejected") || (Note?.Trim().Length??0)>=3);
}

internal static class GovernanceFields
{
    public static bool Text(string? value,int max,int min=1)=>(value?.Trim().Length??0)>=min&&(value?.Trim().Length??0)<=max;
    public static bool Id(Guid? value)=>value is not null&&value!=Guid.Empty;
}
internal sealed record GovernanceBodyInput(string? Code,string? Kind,string? NameAr,string? NameEn)
{
    public bool IsValid()=>GovernanceFields.Text(Code,80)&&(Kind is "board" or "committee")&&GovernanceFields.Text(NameAr,250)&&GovernanceFields.Text(NameEn,250);
}
internal sealed record GovernanceMeetingInput(Guid? BodyId,string? Code,DateOnly? Date,string? Title,string? Summary)
{
    public bool IsValid()=>GovernanceFields.Id(BodyId)&&GovernanceFields.Text(Code,80)&&Date is not null
        &&GovernanceFields.Text(Title,160)&&GovernanceFields.Text(Summary,2000);
}
internal sealed record GovernanceResolutionInput(Guid? MeetingId,Guid? UnitId,string? Code,DateOnly? Date,string? Title,string? Summary)
{
    public bool IsValid()=>GovernanceFields.Id(MeetingId)&&GovernanceFields.Id(UnitId)&&GovernanceFields.Text(Code,80)&&Date is not null
        &&GovernanceFields.Text(Title,160)&&GovernanceFields.Text(Summary,2000);
}
internal sealed record GovernanceProgressInput(int? Revision,int? Progress,string? Note)
{
    public bool IsValid()=>Revision is >0&&Progress is >=1 and <=100&&GovernanceFields.Text(Note,500,3);
}

// Only proposed content and optimistic versions are accepted. IDs of the tenant
// and predecessor come from the route; the persisted actor comes from verified
// identity and live database membership. Confirmation is not legal approval.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GovernanceRevisionHttpInput(
    int? ExpectedLineageVersion,int? ExpectedRecordVersion,string? Kind,Guid? MeetingId,Guid? UnitId,
    DateOnly? Date,string? Code,string? Title,string? Summary,string? ExternalAuthorityReference,string? Reason,bool? Confirmed)
{
    public bool IsValid()=>Confirmed is true&&ExpectedLineageVersion is >0&&ExpectedRecordVersion is >0
        &&Kind is ("correction" or "supersession")&&GovernanceFields.Id(MeetingId)&&GovernanceFields.Id(UnitId)&&Date is not null
        &&GovernanceFields.Text(Code,80)&&GovernanceFields.Text(Title,160)&&GovernanceFields.Text(Summary,2000)
        &&GovernanceFields.Text(ExternalAuthorityReference,160,3)&&GovernanceFields.Text(Reason,500,3);

    public GovernanceRevisionWriteInput ToWriteInput(Guid source)=>new(source,ExpectedLineageVersion!.Value,ExpectedRecordVersion!.Value,
        Kind=="correction"?GovernanceRevisionKind.Correction:GovernanceRevisionKind.Supersession,MeetingId!.Value,UnitId!.Value,
        Date!.Value,Code,Title,Summary,ExternalAuthorityReference,Reason);
}
