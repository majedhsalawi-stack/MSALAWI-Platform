using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Tenancy;
using Npgsql;
using Xunit;

namespace MSALAWI.Application.Tests;

// Same test class as the persistence tests: no parallel migrations or role changes.
public sealed partial class PostgresPersistenceTests
{
    private const string TestIssuer = "https://issuer.example.invalid";
    private const string TestAudience = "msalawi-integration-api";

    [Fact]
    public async Task Signed_http_requests_enforce_live_permissions_using_restricted_database_login()
    {
        var adminConnection = Environment.GetEnvironmentVariable("MSALAWI_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnection))
        {
            if (Environment.GetEnvironmentVariable("CI") == "true")
                throw new InvalidOperationException("PostgreSQL test connection required in CI.");
            return;
        }

        var tenantA = TenantId.New();
        var tenantB = TenantId.New();
        var user = Guid.NewGuid();
        var tenantRole = Guid.NewGuid();
        var runtimeRole = "msalawi_http_" + Guid.NewGuid().ToString("N");
        var runtimePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var dbOptions = new DbContextOptionsBuilder<MsalawiDbContext>().UseNpgsql(adminConnection).Options;
        await using (var migration = new MsalawiDbContext(dbOptions, new TenantContext(tenantA)))
            await migration.Database.MigrateAsync();

        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, admin);
            command.Parameters.AddWithValue("a", tenantA.Value);
            command.Parameters.AddWithValue("b", tenantB.Value);
            command.Parameters.AddWithValue("u", user);
            command.Parameters.AddWithValue("r", tenantRole);
            command.Parameters.AddWithValue("issuer", TestIssuer);
            command.Parameters.AddWithValue("subject", user.ToString());
            await command.ExecuteNonQueryAsync();
        }

        // Unique, disposable login. No superuser, owner, or bypass-RLS credentials in the API.
        await Execute($"CREATE ROLE {runtimeRole} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD '{runtimePassword}'");
        try
        {
            var privilegeScript = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "runtime-privileges.sql"));
            await Execute(privilegeScript.Replace("msalawi_runtime", runtimeRole, StringComparison.Ordinal));
            var runtimeConnection = new NpgsqlConnectionStringBuilder(adminConnection)
            {
                Username = runtimeRole,
                Password = runtimePassword,
                Pooling = false
            }.ConnectionString;

            await Execute("""
                INSERT INTO organizations (id,name_ar,name_en) VALUES (@a,'جهة أ','HTTP A'),(@b,'جهة ب','HTTP B');
                INSERT INTO user_accounts (id,issuer,subject) VALUES (@u,@issuer,@subject);
                INSERT INTO organization_memberships (tenant_id,user_id) VALUES (@a,@u);
                INSERT INTO tenant_roles (tenant_id,id,name) VALUES (@a,@r,'HTTP Reader');
                INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.read');
                INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES (@a,@u,@r);
                INSERT INTO platform_permission_grants (user_id,permission) VALUES
                    (@u,'platform.organizations.read'),(@u,'platform.organizations.create'),(@u,'platform.organizations.update');
                """);

            using var rsa = RSA.Create(2048);
            using var wrongRsa = RSA.Create(2048);
            var signingKey = new RsaSecurityKey(rsa) { KeyId = "http-test-key" };
            var verificationKey = new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = signingKey.KeyId };
            var wrongKey = new RsaSecurityKey(wrongRsa) { KeyId = signingKey.KeyId };
            var metadata = new OpenIdConnectConfiguration { Issuer = TestIssuer };
            metadata.SigningKeys.Add(verificationKey);

            // Override ONLY discovery metadata in the test host. Real JWT bearer
            // signature/issuer/audience/lifetime checks and endpoint code still run.
            using var factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting("ConnectionStrings:MSALAWI", runtimeConnection);
                builder.UseSetting("Authentication:Enabled", "true");
                builder.UseSetting("Authentication:Authority", TestIssuer);
                builder.UseSetting("Authentication:Audience", TestAudience);
                builder.UseSetting("Platform:OrganizationWritesEnabled", "false");
                builder.ConfigureTestServices(services =>
                    services.PostConfigure<JwtBearerOptions>("InstitutionalBearer", options =>
                        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata)));
            });
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

            var now = DateTime.UtcNow;
            string Token(string? subject, string issuer = TestIssuer, string audience = TestAudience,
                SecurityKey? key = null, bool expired = false, bool unsigned = false,
                bool missingExpiry = false, bool future = false)
            {
                var claims = new List<Claim> { new("role", "SuperAdmin") };
                if (subject is not null) claims.Add(new Claim("sub", subject));
                var token = new JwtSecurityToken(issuer, audience, claims,
                    notBefore: expired ? now.AddMinutes(-20) : future ? now.AddMinutes(10) : now.AddMinutes(-2),
                    expires: missingExpiry ? null : expired ? now.AddMinutes(-10) : now.AddMinutes(20),
                    signingCredentials: unsigned ? null : new SigningCredentials(key ?? signingKey, SecurityAlgorithms.RsaSha256));
                return new JwtSecurityTokenHandler().WriteToken(token);
            }

            async Task Expect(HttpStatusCode expected, string path, string? token = null, HttpMethod? method = null)
            {
                using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
                if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (method is not null && method != HttpMethod.Get)
                    request.Content = JsonContent.Create(new { nameAr = "اختبار", nameEn = "HTTP gated" });
                using var response = await client.SendAsync(request);
                Assert.Equal(expected, response.StatusCode);
            }

            const string session = "/api/security/session";
            const string platform = "/api/platform/organizations";
            var accessA = $"/api/organizations/{tenantA.Value}/access";
            var accessB = $"/api/organizations/{tenantB.Value}/access";
            var valid = Token(user.ToString());
            await Expect(HttpStatusCode.Unauthorized, session);
            foreach (var invalid in new[]
            {
                "not-a-token",
                Token(user.ToString(), key: wrongKey),
                Token(user.ToString(), issuer: "https://wrong.example.invalid"),
                Token(user.ToString(), audience: "wrong-audience"),
                Token(user.ToString(), expired: true),
                Token(user.ToString(), unsigned: true),
                Token(user.ToString(), missingExpiry: true),
                Token(user.ToString(), future: true),
                Token(null),
                Token("")
            })
                await Expect(HttpStatusCode.Unauthorized, session, invalid);

            await Expect(HttpStatusCode.NoContent, session, valid);
            await Expect(HttpStatusCode.NoContent, accessA, valid);
            await Expect(HttpStatusCode.Forbidden, accessB, valid);
            await Expect(HttpStatusCode.Forbidden, $"/api/organizations/{tenantB.Value}/units", valid);
            await Expect(HttpStatusCode.Forbidden, platform, Token(Guid.NewGuid().ToString()));
            await Expect(HttpStatusCode.OK, platform, valid);

            using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/organizations"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var organization = Assert.Single(json.RootElement.EnumerateArray());
                Assert.Equal(tenantA.Value, organization.GetProperty("id").GetGuid());
            }

            // Even a signed token with write grants cannot reach disabled routes.
            foreach (var (method, path) in new[] { (HttpMethod.Post, platform), (HttpMethod.Put, $"{platform}/{tenantA.Value}") })
            {
                using var request = new HttpRequestMessage(method, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
                request.Content = JsonContent.Create(new { nameAr = "اختبار", nameEn = "HTTP gated" });
                using var response = await client.SendAsync(request);
                Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            }

            // Reuse the exact same token; permissions are checked in the database every time.
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u");
            await Expect(HttpStatusCode.Forbidden, platform, valid);
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u");
            await Execute("UPDATE role_assignments SET active=false WHERE user_id=@u");
            await Expect(HttpStatusCode.Forbidden, accessA, valid);
            await Execute("UPDATE role_assignments SET active=true WHERE user_id=@u");
            await Execute("UPDATE user_accounts SET suspended=true WHERE id=@u");
            await Expect(HttpStatusCode.Forbidden, platform, valid);
            await Expect(HttpStatusCode.Forbidden, accessA, valid);

            await using var runtime = new NpgsqlConnection(runtimeConnection);
            await runtime.OpenAsync();
            foreach (var statement in new[]
            {
                "UPDATE public.organizations SET name_en='denied' WHERE false",
                "DELETE FROM public.platform_audit_events WHERE false",
                "INSERT INTO public.platform_permission_grants (user_id,permission) SELECT id,'platform.organizations.read' FROM public.user_accounts WHERE false"
            })
            {
                await using var command = new NpgsqlCommand(statement, runtime);
                var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            }
        }
        finally
        {
            // Runtime connections and the test host have been disposed before cleanup.
            await Execute($"DROP OWNED BY {runtimeRole}; DROP ROLE {runtimeRole};");
        }
    }
}
