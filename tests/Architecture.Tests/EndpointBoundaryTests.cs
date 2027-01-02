using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MSALAWI.Shared.Auditing;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Architecture.Tests;

public sealed class EndpointBoundaryTests
{
    private static readonly string[] ReadRoutes =
    [
        "GET /api/security/session",
        "GET /api/platform/organizations",
        "GET /api/platform/users",
        "GET /api/platform/organizations/{id:guid}/manager",
        "GET /api/organizations",
        "GET /api/organizations/{tenantId:guid}/staff",
        "GET /api/organizations/{tenantId:guid}/role-profiles",
        "GET /api/organizations/{tenantId:guid}/units",
        "GET /api/organizations/{tenantId:guid}/job-titles",
        "GET /api/organizations/{tenantId:guid}/positions",
        "GET /api/organizations/{tenantId:guid}/access"
    ];

    private static readonly string[] WriteRoutes =
    [
        "GET /api/platform/organizations/capabilities",
        "POST /api/platform/organizations",
        "PUT /api/platform/organizations/{id:guid}",
        "PUT /api/platform/organizations/{id:guid}/status"
    ];

    private static readonly string[] UserWriteRoutes =
    [
        "GET /api/platform/users/capabilities",
        "POST /api/platform/users",
        "PUT /api/platform/users/{id:guid}/status"
    ];

    private static readonly string[] ManagerWriteRoutes = ["PUT /api/platform/organizations/{id:guid}/manager"];

    private static readonly string[] StaffWriteRoutes = ["PUT /api/organizations/{tenantId:guid}/staff"];

    private static readonly string[] ProfileWriteRoutes = ["PUT /api/organizations/{tenantId:guid}/role-profiles"];

    private static readonly string[] GovernanceReadRoutes = ["GET /api/organizations/{tenantId:guid}/governance"];

    private static readonly string[] UnguardedRoutes = ["GET /health", "POST /api/people"];

    private static readonly string[] UnitManagementRoutes =
    [
        "GET /api/organizations/{tenantId:guid}/unit-management",
        "POST /api/organizations/{tenantId:guid}/unit-management",
        "PUT /api/organizations/{tenantId:guid}/unit-management/{unitId:guid}"
    ];

    private static readonly string[] WorkforceManagementRoutes =
    [
        "GET /api/organizations/{tenantId:guid}/workforce-management",
        "POST /api/organizations/{tenantId:guid}/workforce-management/job-titles",
        "PUT /api/organizations/{tenantId:guid}/workforce-management/job-titles/{id:guid}",
        "POST /api/organizations/{tenantId:guid}/workforce-management/positions",
        "PUT /api/organizations/{tenantId:guid}/workforce-management/positions/{id:guid}",
        "PUT /api/organizations/{tenantId:guid}/workforce-management/positions/{id:guid}/assignment"
    ];

    private static readonly string[] ApprovalWorkflowRoutes =
    [
        "GET /api/organizations/{tenantId:guid}/approval-workflow",
        "GET /api/organizations/{tenantId:guid}/approval-workflow/monitoring",
        "GET /api/organizations/{tenantId:guid}/executive-summary",
        "POST /api/organizations/{tenantId:guid}/approval-workflow/policies",
        "PUT /api/organizations/{tenantId:guid}/approval-workflow/policies/{id:guid}/status",
        "POST /api/organizations/{tenantId:guid}/approval-workflow/delegations",
        "PUT /api/organizations/{tenantId:guid}/approval-workflow/delegations/{id:guid}/revoke",
        "POST /api/organizations/{tenantId:guid}/approval-workflow/requests",
        "PUT /api/organizations/{tenantId:guid}/approval-workflow/requests/{id:guid}/decision"
    ];

    private static readonly string[] GovernanceRegisterRoutes =
    [
        "GET /api/organizations/{tenantId:guid}/governance-register",
        "POST /api/organizations/{tenantId:guid}/governance-register/bodies",
        "POST /api/organizations/{tenantId:guid}/governance-register/meetings",
        "POST /api/organizations/{tenantId:guid}/governance-register/resolutions",
        "PUT /api/organizations/{tenantId:guid}/governance-register/resolutions/{id:guid}/progress"
    ];

    public static IEnumerable<object[]> EndpointConfigurations()
    {
        for (var mask=0;mask<2048;mask++)
            yield return Enumerable.Range(0,11).Select(bit=>(object)((mask&(1<<bit))!=0)).ToArray();
    }

    [Theory]
    [MemberData(nameof(EndpointConfigurations))]
    public async Task Registered_routes_and_authorization_match_fail_closed_configuration(bool auth, bool writes, bool userWrites, bool managerWrites, bool staffWrites, bool profileWrites, bool governanceRead, bool unitManagement, bool workforceManagement, bool approvalWorkflow, bool governanceRegister)
    {
        using var factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            // Startup needs connection configuration but no request in this test can access the DB.
            builder.UseSetting("ConnectionStrings:MSALAWI", "Host=localhost;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Authentication:Enabled", auth.ToString());
            builder.UseSetting("Authentication:Authority", "https://issuer.example.invalid");
            builder.UseSetting("Authentication:Audience", "architecture-test");
            builder.UseSetting("Platform:OrganizationWritesEnabled", writes.ToString());
            builder.UseSetting("Platform:UserWritesEnabled", userWrites.ToString());
            builder.UseSetting("Platform:ManagerWritesEnabled", managerWrites.ToString());
            builder.UseSetting("Organization:StaffWritesEnabled", staffWrites.ToString());
            builder.UseSetting("Organization:ProfileWritesEnabled", profileWrites.ToString());
            builder.UseSetting("Organization:GovernanceReadEnabled", governanceRead.ToString());
            builder.UseSetting("Organization:UnitManagementEnabled", unitManagement.ToString());
            builder.UseSetting("Organization:WorkforceManagementEnabled", workforceManagement.ToString());
            builder.UseSetting("Organization:ApprovalWorkflowEnabled", approvalWorkflow.ToString());
            builder.UseSetting("Organization:GovernanceRegisterEnabled", governanceRegister.ToString());
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        // Confirm public health is harmless and the disabled People route cannot mutate data.
        using (var health = await client.GetAsync("/health"))
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using (var people = await client.PostAsync("/api/people", null))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, people.StatusCode);

        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
                (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                    .Select(method => (Key: method + " " + endpoint.RoutePattern.RawText, Endpoint: endpoint)))
            .ToArray();
        var expected = UnguardedRoutes.AsEnumerable();
        if (auth) expected = expected.Concat(ReadRoutes);
        if (auth && writes) expected = expected.Concat(WriteRoutes);
        if (auth && userWrites) expected = expected.Concat(UserWriteRoutes);
        if (auth && managerWrites) expected = expected.Concat(ManagerWriteRoutes);
        if (auth && staffWrites) expected = expected.Concat(StaffWriteRoutes);
        if (auth && profileWrites) expected = expected.Concat(ProfileWriteRoutes);
        if (auth && governanceRead) expected = expected.Concat(GovernanceReadRoutes);
        if (auth && unitManagement) expected = expected.Concat(UnitManagementRoutes);
        if (auth && workforceManagement) expected = expected.Concat(WorkforceManagementRoutes);
        if (auth && approvalWorkflow) expected = expected.Concat(ApprovalWorkflowRoutes);
        if (auth && governanceRegister) expected = expected.Concat(GovernanceRegisterRoutes);

        // An added route or method must receive intentional security review.
        Assert.Equal(expected.OrderBy(key => key, StringComparer.Ordinal).ToArray(),
            routes.Select(route => route.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray());

        foreach (var route in routes.Where(route => !UnguardedRoutes.Contains(route.Key)))
        {
            Assert.NotEmpty(route.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            Assert.Null(route.Endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        }

        if (auth)
        {
            var placeholder = Guid.NewGuid().ToString();
            foreach (var route in ReadRoutes.Concat(writes ? WriteRoutes : []).Concat(userWrites ? UserWriteRoutes : []).Concat(managerWrites ? ManagerWriteRoutes : []).Concat(staffWrites ? StaffWriteRoutes : []).Concat(profileWrites ? ProfileWriteRoutes : []).Concat(governanceRead ? GovernanceReadRoutes : []).Concat(unitManagement ? UnitManagementRoutes : []).Concat(workforceManagement ? WorkforceManagementRoutes : []).Concat(approvalWorkflow ? ApprovalWorkflowRoutes : []).Concat(governanceRegister ? GovernanceRegisterRoutes : []))
            {
                var parts = route.Split(' ', 2);
                var path = parts[1].Replace("{tenantId:guid}", placeholder).Replace("{id:guid}", placeholder).Replace("{unitId:guid}", placeholder);
                using var request = new HttpRequestMessage(new HttpMethod(parts[0]), path);
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        // No header or route parameter may create a trusted tenant or actor for People.
        using var scope = factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var actor = scope.ServiceProvider.GetRequiredService<IActorContext>();
        Assert.Throws<UnauthorizedAccessException>(() => tenant.RequireTenant());
        Assert.Throws<UnauthorizedAccessException>(() => actor.RequireActorId());
    }
}
