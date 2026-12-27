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

    [Theory]
    [InlineData(false, false, false, false, false, false, false)]
    [InlineData(false, false, false, false, false, false, true)]
    [InlineData(false, false, false, false, false, true, false)]
    [InlineData(false, false, false, false, false, true, true)]
    [InlineData(false, false, false, false, true, false, false)]
    [InlineData(false, false, false, false, true, false, true)]
    [InlineData(false, false, false, false, true, true, false)]
    [InlineData(false, false, false, false, true, true, true)]
    [InlineData(false, false, false, true, false, false, false)]
    [InlineData(false, false, false, true, false, false, true)]
    [InlineData(false, false, false, true, false, true, false)]
    [InlineData(false, false, false, true, false, true, true)]
    [InlineData(false, false, false, true, true, false, false)]
    [InlineData(false, false, false, true, true, false, true)]
    [InlineData(false, false, false, true, true, true, false)]
    [InlineData(false, false, false, true, true, true, true)]
    [InlineData(false, false, true, false, false, false, false)]
    [InlineData(false, false, true, false, false, false, true)]
    [InlineData(false, false, true, false, false, true, false)]
    [InlineData(false, false, true, false, false, true, true)]
    [InlineData(false, false, true, false, true, false, false)]
    [InlineData(false, false, true, false, true, false, true)]
    [InlineData(false, false, true, false, true, true, false)]
    [InlineData(false, false, true, false, true, true, true)]
    [InlineData(false, false, true, true, false, false, false)]
    [InlineData(false, false, true, true, false, false, true)]
    [InlineData(false, false, true, true, false, true, false)]
    [InlineData(false, false, true, true, false, true, true)]
    [InlineData(false, false, true, true, true, false, false)]
    [InlineData(false, false, true, true, true, false, true)]
    [InlineData(false, false, true, true, true, true, false)]
    [InlineData(false, false, true, true, true, true, true)]
    [InlineData(false, true, false, false, false, false, false)]
    [InlineData(false, true, false, false, false, false, true)]
    [InlineData(false, true, false, false, false, true, false)]
    [InlineData(false, true, false, false, false, true, true)]
    [InlineData(false, true, false, false, true, false, false)]
    [InlineData(false, true, false, false, true, false, true)]
    [InlineData(false, true, false, false, true, true, false)]
    [InlineData(false, true, false, false, true, true, true)]
    [InlineData(false, true, false, true, false, false, false)]
    [InlineData(false, true, false, true, false, false, true)]
    [InlineData(false, true, false, true, false, true, false)]
    [InlineData(false, true, false, true, false, true, true)]
    [InlineData(false, true, false, true, true, false, false)]
    [InlineData(false, true, false, true, true, false, true)]
    [InlineData(false, true, false, true, true, true, false)]
    [InlineData(false, true, false, true, true, true, true)]
    [InlineData(false, true, true, false, false, false, false)]
    [InlineData(false, true, true, false, false, false, true)]
    [InlineData(false, true, true, false, false, true, false)]
    [InlineData(false, true, true, false, false, true, true)]
    [InlineData(false, true, true, false, true, false, false)]
    [InlineData(false, true, true, false, true, false, true)]
    [InlineData(false, true, true, false, true, true, false)]
    [InlineData(false, true, true, false, true, true, true)]
    [InlineData(false, true, true, true, false, false, false)]
    [InlineData(false, true, true, true, false, false, true)]
    [InlineData(false, true, true, true, false, true, false)]
    [InlineData(false, true, true, true, false, true, true)]
    [InlineData(false, true, true, true, true, false, false)]
    [InlineData(false, true, true, true, true, false, true)]
    [InlineData(false, true, true, true, true, true, false)]
    [InlineData(false, true, true, true, true, true, true)]
    [InlineData(true, false, false, false, false, false, false)]
    [InlineData(true, false, false, false, false, false, true)]
    [InlineData(true, false, false, false, false, true, false)]
    [InlineData(true, false, false, false, false, true, true)]
    [InlineData(true, false, false, false, true, false, false)]
    [InlineData(true, false, false, false, true, false, true)]
    [InlineData(true, false, false, false, true, true, false)]
    [InlineData(true, false, false, false, true, true, true)]
    [InlineData(true, false, false, true, false, false, false)]
    [InlineData(true, false, false, true, false, false, true)]
    [InlineData(true, false, false, true, false, true, false)]
    [InlineData(true, false, false, true, false, true, true)]
    [InlineData(true, false, false, true, true, false, false)]
    [InlineData(true, false, false, true, true, false, true)]
    [InlineData(true, false, false, true, true, true, false)]
    [InlineData(true, false, false, true, true, true, true)]
    [InlineData(true, false, true, false, false, false, false)]
    [InlineData(true, false, true, false, false, false, true)]
    [InlineData(true, false, true, false, false, true, false)]
    [InlineData(true, false, true, false, false, true, true)]
    [InlineData(true, false, true, false, true, false, false)]
    [InlineData(true, false, true, false, true, false, true)]
    [InlineData(true, false, true, false, true, true, false)]
    [InlineData(true, false, true, false, true, true, true)]
    [InlineData(true, false, true, true, false, false, false)]
    [InlineData(true, false, true, true, false, false, true)]
    [InlineData(true, false, true, true, false, true, false)]
    [InlineData(true, false, true, true, false, true, true)]
    [InlineData(true, false, true, true, true, false, false)]
    [InlineData(true, false, true, true, true, false, true)]
    [InlineData(true, false, true, true, true, true, false)]
    [InlineData(true, false, true, true, true, true, true)]
    [InlineData(true, true, false, false, false, false, false)]
    [InlineData(true, true, false, false, false, false, true)]
    [InlineData(true, true, false, false, false, true, false)]
    [InlineData(true, true, false, false, false, true, true)]
    [InlineData(true, true, false, false, true, false, false)]
    [InlineData(true, true, false, false, true, false, true)]
    [InlineData(true, true, false, false, true, true, false)]
    [InlineData(true, true, false, false, true, true, true)]
    [InlineData(true, true, false, true, false, false, false)]
    [InlineData(true, true, false, true, false, false, true)]
    [InlineData(true, true, false, true, false, true, false)]
    [InlineData(true, true, false, true, false, true, true)]
    [InlineData(true, true, false, true, true, false, false)]
    [InlineData(true, true, false, true, true, false, true)]
    [InlineData(true, true, false, true, true, true, false)]
    [InlineData(true, true, false, true, true, true, true)]
    [InlineData(true, true, true, false, false, false, false)]
    [InlineData(true, true, true, false, false, false, true)]
    [InlineData(true, true, true, false, false, true, false)]
    [InlineData(true, true, true, false, false, true, true)]
    [InlineData(true, true, true, false, true, false, false)]
    [InlineData(true, true, true, false, true, false, true)]
    [InlineData(true, true, true, false, true, true, false)]
    [InlineData(true, true, true, false, true, true, true)]
    [InlineData(true, true, true, true, false, false, false)]
    [InlineData(true, true, true, true, false, false, true)]
    [InlineData(true, true, true, true, false, true, false)]
    [InlineData(true, true, true, true, false, true, true)]
    [InlineData(true, true, true, true, true, false, false)]
    [InlineData(true, true, true, true, true, false, true)]
    [InlineData(true, true, true, true, true, true, false)]
    [InlineData(true, true, true, true, true, true, true)]
    public async Task Registered_routes_and_authorization_match_fail_closed_configuration(bool auth, bool writes, bool userWrites, bool managerWrites, bool staffWrites, bool profileWrites, bool governanceRead)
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
            foreach (var route in ReadRoutes.Concat(writes ? WriteRoutes : []).Concat(userWrites ? UserWriteRoutes : []).Concat(managerWrites ? ManagerWriteRoutes : []).Concat(staffWrites ? StaffWriteRoutes : []).Concat(profileWrites ? ProfileWriteRoutes : []).Concat(governanceRead ? GovernanceReadRoutes : []))
            {
                var parts = route.Split(' ', 2);
                var path = parts[1].Replace("{tenantId:guid}", placeholder).Replace("{id:guid}", placeholder);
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
