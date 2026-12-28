using MSALAWI.Application.Governance;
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
                INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES
                    (@a,@r,'organization.read'),(@a,@r,'organization.units.read'),
                    (@a,@r,'organization.job_titles.read'),(@a,@r,'organization.positions.read');
                INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES (@a,@u,@r);
                INSERT INTO platform_permission_grants (user_id,permission) VALUES
                    (@u,'platform.organizations.read'),(@u,'platform.organizations.create'),
                    (@u,'platform.organizations.update'),(@u,'platform.organizations.status'),
                    (@u,'platform.users.read'),(@u,'platform.users.create'),(@u,'platform.users.status'),
                    (@u,'platform.managers.read'),(@u,'platform.managers.manage');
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
            foreach (var (method, path) in new[] { (HttpMethod.Post, platform), (HttpMethod.Put, $"{platform}/{tenantA.Value}"), (HttpMethod.Put, $"{platform}/{tenantA.Value}/status") })
            {
                using var request = new HttpRequestMessage(method, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
                request.Content = JsonContent.Create(new { nameAr = "اختبار", nameEn = "HTTP gated" });
                using var response = await client.SendAsync(request);
                Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            }

            await Expect(HttpStatusCode.OK, "/api/platform/users", valid);
            await Expect(HttpStatusCode.Forbidden, "/api/platform/users", Token(Guid.NewGuid().ToString()));
            using (var disabledUserWrite = new HttpRequestMessage(HttpMethod.Post, "/api/platform/users"))
            {
                disabledUserWrite.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
                disabledUserWrite.Content = JsonContent.Create(new { subject = "disabled-route" });
                using var response = await client.SendAsync(disabledUserWrite);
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

            // Default runtime grant cannot call the audited mutation procedures either.
            await using (var deniedFunction = new NpgsqlCommand(
                "SELECT public.create_platform_organization('x','y',gen_random_uuid(),'a','b',gen_random_uuid())", runtime))
            {
                var denied = await Assert.ThrowsAsync<PostgresException>(() => deniedFunction.ExecuteScalarAsync());
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            }

            // Explicit pilot-only opt-in grants execution, never direct table mutation.
            var writeScript = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "runtime-platform-writes.sql"));
            await Execute(writeScript.Replace("msalawi_runtime", runtimeRole, StringComparison.Ordinal));
            await Execute("UPDATE user_accounts SET suspended=false WHERE id=@u");
            using var writable = factory.WithWebHostBuilder(builder =>
                {
                builder.UseSetting("Platform:OrganizationWritesEnabled", "true");
                builder.UseSetting("Platform:UserWritesEnabled", "true");
                builder.UseSetting("Platform:ManagerWritesEnabled", "true");
                builder.UseSetting("Organization:StaffWritesEnabled", "true");
                builder.UseSetting("Organization:ProfileWritesEnabled", "true");
                builder.UseSetting("Organization:GovernanceReadEnabled", "true");
                builder.UseSetting("Organization:UnitManagementEnabled", "true");
                builder.UseSetting("Organization:WorkforceManagementEnabled", "true");
                builder.UseSetting("Organization:ApprovalWorkflowEnabled", "true");
                builder.UseSetting("Organization:GovernanceRegisterEnabled", "true");
            });
            using var writeClient = writable.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
            async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, string ar = "اختبار", string en = "HTTP Created")
            {
                using var request = new HttpRequestMessage(method, path);
                if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (method != HttpMethod.Get) request.Content = JsonContent.Create(new { nameAr = ar, nameEn = en });
                return await writeClient.SendAsync(request);
            }
            async Task AssertStatus(HttpStatusCode expected, HttpMethod method, string path, string? token,
                string ar = "اختبار", string en = "HTTP Created")
            {
                using var response = await Send(method, path, token, ar, en);
                Assert.Equal(expected, response.StatusCode);
            }

            await AssertStatus(HttpStatusCode.Unauthorized, HttpMethod.Post, platform, null);
            await AssertStatus(HttpStatusCode.Forbidden, HttpMethod.Post, platform, Token(Guid.NewGuid().ToString()));
            await AssertStatus(HttpStatusCode.BadRequest, HttpMethod.Post, platform, valid, " ", "Invalid");
            await AssertStatus(HttpStatusCode.BadRequest, HttpMethod.Post, platform, valid, "Valid", new string('x',251));
            using (var capabilities = await Send(HttpMethod.Get, platform + "/capabilities", valid))
            {
                Assert.Equal(HttpStatusCode.OK, capabilities.StatusCode);
                using var json = JsonDocument.Parse(await capabilities.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.GetProperty("canCreate").GetBoolean());
                Assert.True(json.RootElement.GetProperty("canUpdate").GetBoolean());
                Assert.True(json.RootElement.GetProperty("canSetStatus").GetBoolean());
            }
            var userScript = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "runtime-platform-users.sql"));
            await Execute(userScript.Replace("msalawi_runtime", runtimeRole, StringComparison.Ordinal));
            const string users = "/api/platform/users";
            async Task<HttpResponseMessage> UserRequest(HttpMethod method, string path, string? token, object? body = null)
            {
                using var request = new HttpRequestMessage(method,path);
                if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token);
                if (body is not null) request.Content = JsonContent.Create(body);
                return await writeClient.SendAsync(request);
            }
            async Task UserExpect(HttpStatusCode expected, HttpMethod method, string path, string? token, object? body = null)
            {
                using var response = await UserRequest(method,path,token,body);
                Assert.Equal(expected,response.StatusCode);
            }
            var newSubject = Guid.NewGuid().ToString();
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Post,users,null,new { subject=newSubject });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,users,Token(newSubject),new { subject=newSubject });
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Post,users,valid,new { subject=" invalid " });
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.users.create'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,users,valid,new { subject=newSubject });
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.users.create'");
            Guid target;
            using (var registered = await UserRequest(HttpMethod.Post,users,valid,new { subject=newSubject }))
            {
                Assert.Equal(HttpStatusCode.Created,registered.StatusCode);
                using var json = JsonDocument.Parse(await registered.Content.ReadAsStringAsync());
                target=json.RootElement.GetProperty("id").GetGuid();
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,users,valid,new { subject=newSubject });
            using (var listed=await UserRequest(HttpMethod.Get,users,valid))
            {
                Assert.Equal(HttpStatusCode.OK,listed.StatusCode);
                using var json=JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
                var account=json.RootElement.EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==target);
                Assert.True(account.GetProperty("suspended").GetBoolean());
                Assert.False(account.GetProperty("protected").GetBoolean());
            }
            var targetPath=$"{users}/{target}/status";
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,$"{users}/{user}/status",valid,new { suspended=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,targetPath,Token(newSubject),new { suspended=false });
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,targetPath,valid,new { missing=true });
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.users.status'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,targetPath,valid,new { suspended=false });
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.users.status'");
            // No privilege or membership is created by registration or global activation.
            await using (var check = new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM public.platform_permission_grants WHERE user_id=@target)
                     + (SELECT count(*) FROM public.organization_memberships WHERE user_id=@target)
                """,admin))
            {
                check.Parameters.AddWithValue("target",target);
                Assert.Equal(0L,(long)(await check.ExecuteScalarAsync())!);
            }
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,targetPath,valid,new { suspended=false });
            var targetToken=Token(newSubject);
            await Expect(HttpStatusCode.Forbidden,accessA,targetToken);
            // Migration-owner fixture only: tenant membership API is not exposed.
            await Execute($"INSERT INTO organization_memberships (tenant_id,user_id) VALUES (@a,'{target}'); INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES (@a,'{target}',@r)");
            await Expect(HttpStatusCode.NoContent,accessA,targetToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,targetPath,valid,new { suspended=true });
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,targetPath,valid,new { suspended=true });
            foreach (var resource in new[] { "access","units","job-titles","positions" })
                await Expect(HttpStatusCode.Forbidden,$"/api/organizations/{tenantA.Value}/{resource}",targetToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,targetPath,valid,new { suspended=false });
            await Expect(HttpStatusCode.NoContent,accessA,targetToken);
            await Expect(HttpStatusCode.Forbidden,accessB,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,users,targetToken);
            // Forced journal failure must leave both the account and its access unchanged.
            await Execute("""
                CREATE FUNCTION test_http_reject_user_audit() RETURNS trigger LANGUAGE plpgsql AS $user_audit$
                BEGIN RAISE EXCEPTION 'Injected user audit failure' USING ERRCODE='55000'; END;
                $user_audit$;
                CREATE TRIGGER test_http_user_audit_failure BEFORE INSERT ON public.platform_user_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_user_audit();
                """);
            try
            {
                await using var userSource=NpgsqlDataSource.Create(runtimeConnection);
                var isolatedWriter=new PlatformUserWriter(userSource);
                var isolatedActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,user.ToString());
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    isolatedWriter.SetStatusAsync(isolatedActor,target,true,default))).SqlState);
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    isolatedWriter.RegisterAsync(isolatedActor,Guid.NewGuid().ToString(),default))).SqlState);
                await Expect(HttpStatusCode.NoContent,accessA,targetToken);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_user_audit_failure ON public.platform_user_audit_events; DROP FUNCTION test_http_reject_user_audit();");
            }
            await using (var check = new NpgsqlCommand("""
                SELECT action,old_suspended,new_suspended FROM public.platform_user_audit_events
                WHERE target_id=@target AND actor_id=@actor ORDER BY occurred_at
                """,admin))
            {
                check.Parameters.AddWithValue("target",target);check.Parameters.AddWithValue("actor",user);
                await using var rows=await check.ExecuteReaderAsync();
                Assert.True(await rows.ReadAsync());Assert.Equal("platform.user.registered",rows.GetString(0));
                Assert.True(rows.IsDBNull(1));Assert.True(rows.GetBoolean(2));
                foreach (var next in new[]{false,true,false})
                {
                    Assert.True(await rows.ReadAsync());Assert.Equal("platform.user.status_changed",rows.GetString(0));
                    Assert.Equal(!next,rows.GetBoolean(1));Assert.Equal(next,rows.GetBoolean(2));
                }
                Assert.False(await rows.ReadAsync());
            }
            await using (var bootstrap = new NpgsqlCommand(
                "SELECT public.bootstrap_platform_owner('https://example.invalid','forbidden',gen_random_uuid(),gen_random_uuid())",runtime))
            {
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>bootstrap.ExecuteScalarAsync())).SqlState);
            }
            // Manager assignment: separate feature flag, grant, and restricted DB execution.
            var managerPath=$"{platform}/{tenantB.Value}/manager";
            using (var disabledManager = new HttpRequestMessage(HttpMethod.Put,managerPath))
            {
                disabledManager.Headers.Authorization=new AuthenticationHeaderValue("Bearer",valid);
                disabledManager.Content=JsonContent.Create(new { userId=target,active=true });
                using var response=await client.SendAsync(disabledManager);
                Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed});
            }
            using (var readOnly = await client.GetAsync(managerPath))
                Assert.Equal(HttpStatusCode.Unauthorized,readOnly.StatusCode);
            var managerScript=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-platform-managers.sql"));
            await Execute(managerScript.Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,managerPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,targetToken,new { userId=target,active=true });
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,managerPath,valid,new { userId=target });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=user,active=true });
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.managers.manage'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=target,active=true });
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.managers.manage'");
            await Execute("UPDATE organizations SET active=false WHERE id=@b");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=target,active=true });
            await Execute("UPDATE organizations SET active=true WHERE id=@b");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,managerPath,valid,new { userId=target,active=true });
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,managerPath,valid,new { userId=target,active=true });
            await Expect(HttpStatusCode.NoContent,accessA,targetToken);
            await Expect(HttpStatusCode.NoContent,accessB,targetToken);
            foreach (var resource in new[]{"units","job-titles","positions"})
                await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/{resource}",targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,users,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,targetToken,new { userId=target,active=false });
            using (var response=await UserRequest(HttpMethod.Get,managerPath,valid))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.GetProperty("occupied").GetBoolean());
                Assert.True(json.RootElement.GetProperty("canManage").GetBoolean());
                Assert.Equal(target,json.RootElement.GetProperty("userId").GetGuid());
            }
            var secondCandidate=Guid.NewGuid();
            await Execute($"INSERT INTO user_accounts(id,issuer,subject) VALUES ('{secondCandidate}',@issuer,'{secondCandidate}')");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=secondCandidate,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=secondCandidate,active=false });
            // Delegation is limited to the live designated manager, exact account ID and one fixed role.
            var staffPath=$"/api/organizations/{tenantB.Value}/staff";
            var staffPathA=$"/api/organizations/{tenantA.Value}/staff";
            var staffId=Guid.NewGuid();
            var staffToken=Token(staffId.ToString());
            var wrongIssuerStaff=Guid.NewGuid();
            await Execute($"INSERT INTO user_accounts(id,issuer,subject) VALUES ('{staffId}',@issuer,'{staffId}'),('{wrongIssuerStaff}','https://other.example.invalid','{wrongIssuerStaff}'); INSERT INTO organization_memberships(tenant_id,user_id) VALUES (@a,'{staffId}'); INSERT INTO role_assignments(tenant_id,user_id,role_id) VALUES (@a,'{staffId}',@r)");
            using (var disabledStaff = new HttpRequestMessage(HttpMethod.Put,staffPath))
            {
                disabledStaff.Headers.Authorization=new AuthenticationHeaderValue("Bearer",targetToken);
                disabledStaff.Content=JsonContent.Create(new { userId=staffId,active=true });
                using var response=await client.SendAsync(disabledStaff);
                Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed});
            }
            using (var view=await UserRequest(HttpMethod.Get,staffPath,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,view.StatusCode);
                using var json=JsonDocument.Parse(await view.Content.ReadAsStringAsync());
                Assert.False(json.RootElement.GetProperty("canManage").GetBoolean());
                Assert.Empty(json.RootElement.GetProperty("members").EnumerateArray());
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            var staffScript=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-staff.sql"));
            await Execute(staffScript.Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,staffPath,null);
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Put,staffPath,null,new { userId=staffId,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,staffToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPathA,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPathA,targetToken,new { userId=staffId,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,valid,new { userId=staffId,active=true });
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,staffPath,targetToken,new { userId=staffId });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=target,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=user,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=wrongIssuerStaff,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=Guid.NewGuid(),active=true });
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{staffId}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{staffId}'");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            using (var view=await UserRequest(HttpMethod.Get,staffPath,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,view.StatusCode);
                using var json=JsonDocument.Parse(await view.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.GetProperty("canManage").GetBoolean());
                var staffRow=Assert.Single(json.RootElement.GetProperty("members").EnumerateArray());
                Assert.Equal(staffId,staffRow.GetProperty("userId").GetGuid());
                Assert.True(staffRow.GetProperty("active").GetBoolean());
            }
            await Expect(HttpStatusCode.NoContent,accessB,staffToken);
            await Expect(HttpStatusCode.NoContent,accessA,staffToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,staffToken,new { userId=secondCandidate,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,staffToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=false });
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=false });
            await Expect(HttpStatusCode.Forbidden,accessB,staffToken);
            await Expect(HttpStatusCode.NoContent,accessA,staffToken);
            await Execute($"UPDATE organization_memberships SET active=false WHERE tenant_id=@b AND user_id='{staffId}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await Execute($"UPDATE organization_memberships SET active=true WHERE tenant_id=@b AND user_id='{staffId}'");
            await Execute("UPDATE organizations SET active=false WHERE id=@b");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await Execute("UPDATE organizations SET active=true WHERE id=@b");
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{target}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{target}'");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await Expect(HttpStatusCode.NoContent,accessB,staffToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=false });
            await using(var staffJournal=new NpgsqlCommand("""
                SELECT old_active,new_active,membership_created FROM public.organization_staff_audit_events
                WHERE tenant_id=@tenant AND actor_id=@actor AND target_id=@target ORDER BY occurred_at
                """,admin))
            {
                staffJournal.Parameters.AddWithValue("tenant",tenantB.Value);
                staffJournal.Parameters.AddWithValue("actor",target);
                staffJournal.Parameters.AddWithValue("target",staffId);
                await using var reader=await staffJournal.ExecuteReaderAsync();
                for(var i=0;i<4;i++)
                {
                    Assert.True(await reader.ReadAsync());
                    if(i==0)Assert.True(reader.IsDBNull(0));else Assert.Equal(i%2==1,reader.GetBoolean(0));
                    Assert.Equal(i%2==0,reader.GetBoolean(1));
                    Assert.Equal(i==0,reader.GetBoolean(2));
                }
                Assert.False(await reader.ReadAsync());
            }
            // Failed audit append must roll back the new membership and role assignment.
            await Execute("""
                CREATE FUNCTION test_http_reject_staff_audit() RETURNS trigger LANGUAGE plpgsql AS $staff_audit$
                BEGIN RAISE EXCEPTION 'Injected staff audit failure' USING ERRCODE='55000'; END;
                $staff_audit$;
                CREATE TRIGGER test_http_staff_audit_failure BEFORE INSERT ON organization_staff_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_staff_audit();
                """);
            try
            {
                await using var staffSource=NpgsqlDataSource.Create(runtimeConnection);
                var staffWriter=new OrganizationStaffWriter(staffSource);
                var staffActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    staffWriter.SetAsync(staffActor,tenantB.Value,secondCandidate,true,default))).SqlState);
                await using var check=new NpgsqlCommand("SELECT count(*) FROM public.organization_memberships WHERE tenant_id=@tenant AND user_id=@target",admin);
                check.Parameters.AddWithValue("tenant",tenantB.Value);check.Parameters.AddWithValue("target",secondCandidate);
                Assert.Equal(0L,(long)(await check.ExecuteScalarAsync())!);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_staff_audit_failure ON organization_staff_audit_events; DROP FUNCTION test_http_reject_staff_audit();");
            }
            // Governance reads: default off, independent EXECUTE grant, no direct journal reads.
            var governancePath=$"/api/organizations/{tenantB.Value}/governance";
            var governancePathA=$"/api/organizations/{tenantA.Value}/governance";
            using (var disabledGovernance=new HttpRequestMessage(HttpMethod.Get,governancePath))
            {
                disabledGovernance.Headers.Authorization=new AuthenticationHeaderValue("Bearer",targetToken);
                using var response=await client.SendAsync(disabledGovernance);
                Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed});
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,targetToken);
            var governanceScript=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-governance.sql"));
            await Execute(governanceScript.Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,governancePath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,staffToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePathA,targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,governancePath+"?memberOffset=-1",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,governancePath+"?eventOffset=10001",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,governancePath+"?memberId="+Guid.Empty,targetToken);
            using (var noMutation=await UserRequest(HttpMethod.Put,governancePath,targetToken,new {active=true}))
                Assert.Contains(noMutation.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed});
            async Task<JsonDocument> GovernanceSnapshot(string query="")
            {
                using var response=await UserRequest(HttpMethod.Get,governancePath+query,targetToken);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            // Filtered snapshot does not expose central or foreign-issuer accounts.
            using (var protectedView=await GovernanceSnapshot("?memberId="+user))
            {
                Assert.Empty(protectedView.RootElement.GetProperty("members").EnumerateArray());
                Assert.Empty(protectedView.RootElement.GetProperty("events").EnumerateArray());
            }
            using (var foreignView=await GovernanceSnapshot("?memberId="+wrongIssuerStaff))
            {
                Assert.Empty(foreignView.RootElement.GetProperty("members").EnumerateArray());
                Assert.Empty(foreignView.RootElement.GetProperty("events").EnumerateArray());
            }
            using (var managerView=await GovernanceSnapshot("?memberId="+target))
            {
                var managerRow=Assert.Single(managerView.RootElement.GetProperty("members").EnumerateArray());
                Assert.True(managerRow.GetProperty("managerActive").GetBoolean());
                var managerEvent=Assert.Single(managerView.RootElement.GetProperty("events").EnumerateArray());
                Assert.Equal("manager",managerEvent.GetProperty("role").GetString());
                Assert.Equal("central",managerEvent.GetProperty("actorScope").GetString());
                Assert.Equal(JsonValueKind.Null,managerEvent.GetProperty("actorId").ValueKind);
            }
            using (var revokedView=await GovernanceSnapshot("?memberId="+staffId))
            {
                var memberRow=Assert.Single(revokedView.RootElement.GetProperty("members").EnumerateArray());
                Assert.Equal(staffId,memberRow.GetProperty("userId").GetGuid());
                Assert.True(memberRow.GetProperty("membershipActive").GetBoolean());
                Assert.Empty(memberRow.GetProperty("effectivePermissions").EnumerateArray());
                var oldRole=Assert.Single(memberRow.GetProperty("roles").EnumerateArray());
                Assert.False(oldRole.GetProperty("active").GetBoolean());
                var history=revokedView.RootElement.GetProperty("events").EnumerateArray().ToArray();
                Assert.Collection(history,
                    e=>{Assert.Equal("staff",e.GetProperty("role").GetString());Assert.False(e.GetProperty("newActive").GetBoolean());},
                    e=>Assert.True(e.GetProperty("newActive").GetBoolean()),
                    e=>Assert.False(e.GetProperty("newActive").GetBoolean()),
                    e=>{Assert.True(e.GetProperty("newActive").GetBoolean());Assert.Equal(JsonValueKind.Null,e.GetProperty("oldActive").ValueKind);});
                Assert.All(history,e=>{Assert.Equal(staffId,e.GetProperty("targetId").GetGuid());Assert.Equal(target,e.GetProperty("actorId").GetGuid());});
            }
            using (var eventPage=await GovernanceSnapshot("?memberId="+target+"&eventOffset=1"))
            {
                Assert.Equal(1,eventPage.RootElement.GetProperty("eventTotal").GetInt32());
                Assert.Empty(eventPage.RootElement.GetProperty("events").EnumerateArray());
            }
            foreach(var auditTable in new[]{"platform_manager_audit_events","organization_staff_audit_events","organization_profile_audit_events"})
            {
                await using var directRead=new NpgsqlCommand("SELECT count(*) FROM public."+auditTable,runtime);
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>directRead.ExecuteScalarAsync())).SqlState);
            }
            // Specialized profiles: the explicit catalog grants only the selected read capabilities.
            var profilePath=$"/api/organizations/{tenantB.Value}/role-profiles";
            var profilePathA=$"/api/organizations/{tenantA.Value}/role-profiles";
            var profileId=Guid.NewGuid();
            var profileToken=Token(profileId.ToString());
            await Execute($"INSERT INTO user_accounts(id,issuer,subject) VALUES ('{profileId}',@issuer,'{profileId}'); INSERT INTO organization_memberships(tenant_id,user_id) VALUES (@a,'{profileId}'); INSERT INTO role_assignments(tenant_id,user_id,role_id) VALUES (@a,'{profileId}',@r)");
            using (var disabledProfile=new HttpRequestMessage(HttpMethod.Put,profilePath))
            {
                disabledProfile.Headers.Authorization=new AuthenticationHeaderValue("Bearer",targetToken);
                disabledProfile.Content=JsonContent.Create(new {userId=profileId,profile="structure",active=true});
                using var response=await client.SendAsync(disabledProfile);
                Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed});
            }
            using (var profileView=await UserRequest(HttpMethod.Get,profilePath,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,profileView.StatusCode);
                using var json=JsonDocument.Parse(await profileView.Content.ReadAsStringAsync());
                Assert.False(json.RootElement.GetProperty("canManage").GetBoolean());
                Assert.Empty(json.RootElement.GetProperty("assignments").EnumerateArray());
                var catalog=json.RootElement.GetProperty("profiles").EnumerateArray().ToArray();
                Assert.Collection(catalog,
                    row=>{
                        Assert.Equal("structure",row.GetProperty("key").GetString());
                        Assert.Collection(row.GetProperty("permissions").EnumerateArray(),
                            x=>Assert.Equal("organization.read",x.GetString()),
                            x=>Assert.Equal("organization.units.read",x.GetString()));
                    },
                    row=>{
                        Assert.Equal("workforce",row.GetProperty("key").GetString());
                        Assert.Collection(row.GetProperty("permissions").EnumerateArray(),
                            x=>Assert.Equal("organization.read",x.GetString()),
                            x=>Assert.Equal("organization.job_titles.read",x.GetString()),
                            x=>Assert.Equal("organization.positions.read",x.GetString()));
                    });
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=true});
            var profileScript=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-profiles.sql"));
            await Execute(profileScript.Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,profilePath,null);
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Put,profilePath,null,new {userId=profileId,profile="structure",active=true});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,profilePath,profileToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,profilePathA,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePathA,targetToken,new {userId=profileId,profile="structure",active=true});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,valid,new {userId=profileId,profile="structure",active=true});
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="platform.owner",active=true});
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,active=true});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=target,profile="structure",active=true});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=user,profile="structure",active=true});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=wrongIssuerStaff,profile="structure",active=true});
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{profileId}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=true});
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{profileId}'");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=true});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=true});
            await Expect(HttpStatusCode.NoContent,accessB,profileToken);
            await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/units",profileToken);
            await Expect(HttpStatusCode.Forbidden,$"/api/organizations/{tenantB.Value}/job-titles",profileToken);
            await Expect(HttpStatusCode.Forbidden,$"/api/organizations/{tenantB.Value}/positions",profileToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,profileToken,new {userId=secondCandidate,profile="workforce",active=true});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=true});
            await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/job-titles",profileToken);
            await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/positions",profileToken);
            using (var effectiveView=await GovernanceSnapshot("?memberId="+profileId))
            {
                var row=Assert.Single(effectiveView.RootElement.GetProperty("members").EnumerateArray());
                var permissions=row.GetProperty("effectivePermissions").EnumerateArray().Select(x=>x.GetString()).ToArray();
                Assert.Equal(new[]{"organization.job_titles.read","organization.positions.read","organization.read","organization.units.read"},permissions);
                Assert.False(row.GetProperty("accountSuspended").GetBoolean());
                Assert.True(row.GetProperty("membershipActive").GetBoolean());
            }
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{profileId}'");
            using (var suspendedView=await GovernanceSnapshot("?memberId="+profileId))
            {
                var row=Assert.Single(suspendedView.RootElement.GetProperty("members").EnumerateArray());
                Assert.True(row.GetProperty("accountSuspended").GetBoolean());
                Assert.Empty(row.GetProperty("effectivePermissions").EnumerateArray());
            }
            await Expect(HttpStatusCode.Forbidden,accessB,profileToken);
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{profileId}'");
            await Execute($"UPDATE organization_memberships SET active=false WHERE tenant_id=@b AND user_id='{profileId}'");
            using (var inactiveView=await GovernanceSnapshot("?memberId="+profileId))
            {
                var row=Assert.Single(inactiveView.RootElement.GetProperty("members").EnumerateArray());
                Assert.False(row.GetProperty("membershipActive").GetBoolean());
                Assert.Empty(row.GetProperty("effectivePermissions").EnumerateArray());
            }
            await Expect(HttpStatusCode.Forbidden,accessB,profileToken);
            await Execute($"UPDATE organization_memberships SET active=true WHERE tenant_id=@b AND user_id='{profileId}'");
            using (var profileView=await UserRequest(HttpMethod.Get,profilePath,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,profileView.StatusCode);
                using var json=JsonDocument.Parse(await profileView.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.GetProperty("canManage").GetBoolean());
                var assignments=json.RootElement.GetProperty("assignments").EnumerateArray().ToArray();
                Assert.Collection(assignments,
                    row=>{Assert.Equal("structure",row.GetProperty("profile").GetString());Assert.Equal(profileId,row.GetProperty("userId").GetGuid());Assert.True(row.GetProperty("active").GetBoolean());},
                    row=>{Assert.Equal("workforce",row.GetProperty("profile").GetString());Assert.Equal(profileId,row.GetProperty("userId").GetGuid());Assert.True(row.GetProperty("active").GetBoolean());});
            }
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=false});
            using (var partialView=await GovernanceSnapshot("?memberId="+profileId))
            {
                var row=Assert.Single(partialView.RootElement.GetProperty("members").EnumerateArray());
                var permissions=row.GetProperty("effectivePermissions").EnumerateArray().Select(x=>x.GetString()).ToArray();
                Assert.Equal(new[]{"organization.job_titles.read","organization.positions.read","organization.read"},permissions);
            }
            await Expect(HttpStatusCode.Forbidden,$"/api/organizations/{tenantB.Value}/units",profileToken);
            await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/job-titles",profileToken);
            await Expect(HttpStatusCode.OK,$"/api/organizations/{tenantB.Value}/positions",profileToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=false});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=false});
            await Expect(HttpStatusCode.Forbidden,accessB,profileToken);
            await Expect(HttpStatusCode.NoContent,accessA,profileToken);
            // Refuse reactivation of an independently disabled membership and an inactive institution.
            await Execute($"UPDATE organization_memberships SET active=false WHERE tenant_id=@b AND user_id='{profileId}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=true});
            await Execute($"UPDATE organization_memberships SET active=true WHERE tenant_id=@b AND user_id='{profileId}'");
            await Execute("UPDATE organizations SET active=false WHERE id=@b");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,profilePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=true});
            await Execute("UPDATE organizations SET active=true WHERE id=@b");
            // Misconfigured reserved profile is rejected rather than propagating extra permissions.
            await Execute("INSERT INTO role_permissions(tenant_id,role_id,permission) VALUES (@b,'a0140000-0000-4000-8000-000000000014','organization.positions.read')");
            await using (var restrictedProfileSource=NpgsqlDataSource.Create(runtimeConnection))
            {
                var profileWriter=new OrganizationRoleProfileWriter(restrictedProfileSource);
                var profileActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    profileWriter.SetAsync(profileActor,tenantB.Value,profileId,"structure",true,default))).SqlState);
            }
            await Execute("DELETE FROM role_permissions WHERE tenant_id=@b AND role_id='a0140000-0000-4000-8000-000000000014' AND permission='organization.positions.read'");
            await Expect(HttpStatusCode.Forbidden,accessB,profileToken);
            await using(var profileJournal=new NpgsqlCommand("""
                SELECT profile,old_active,new_active,membership_created FROM public.organization_profile_audit_events
                WHERE tenant_id=@tenant AND actor_id=@actor AND target_id=@target ORDER BY occurred_at
                """,admin))
            {
                profileJournal.Parameters.AddWithValue("tenant",tenantB.Value);
                profileJournal.Parameters.AddWithValue("actor",target);
                profileJournal.Parameters.AddWithValue("target",profileId);
                await using var reader=await profileJournal.ExecuteReaderAsync();
                for(var i=0;i<4;i++)
                {
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(i%2==0?"structure":"workforce",reader.GetString(0));
                    if(i<2)Assert.True(reader.IsDBNull(1));else Assert.True(reader.GetBoolean(1));
                    Assert.Equal(i<2,reader.GetBoolean(2));
                    Assert.Equal(i==0,reader.GetBoolean(3));
                }
                Assert.False(await reader.ReadAsync());
            }
            await Execute("""
                CREATE FUNCTION test_http_reject_profile_audit() RETURNS trigger LANGUAGE plpgsql AS $profile_audit$
                BEGIN RAISE EXCEPTION 'Injected profile audit failure' USING ERRCODE='55000'; END;
                $profile_audit$;
                CREATE TRIGGER test_http_profile_audit_failure BEFORE INSERT ON organization_profile_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_profile_audit();
                """);
            try
            {
                await using var profileSource=NpgsqlDataSource.Create(runtimeConnection);
                var profileWriter=new OrganizationRoleProfileWriter(profileSource);
                var profileActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    profileWriter.SetAsync(profileActor,tenantB.Value,secondCandidate,"workforce",true,default))).SqlState);
                await using var check=new NpgsqlCommand("SELECT count(*) FROM public.organization_memberships WHERE tenant_id=@tenant AND user_id=@target",admin);
                check.Parameters.AddWithValue("tenant",tenantB.Value);check.Parameters.AddWithValue("target",secondCandidate);
                Assert.Equal(0L,(long)(await check.ExecuteScalarAsync())!);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_profile_audit_failure ON organization_profile_audit_events; DROP FUNCTION test_http_reject_profile_audit();");
            }
            using (var finalView=await GovernanceSnapshot("?memberId="+profileId))
            {
                var row=Assert.Single(finalView.RootElement.GetProperty("members").EnumerateArray());
                Assert.Empty(row.GetProperty("effectivePermissions").EnumerateArray());
                Assert.Equal(4,finalView.RootElement.GetProperty("eventTotal").GetInt32());
            }
            // Page the tenant report; unrelated accounts never enter the member or history result.
            await Execute("""
                WITH candidates AS (SELECT gen_random_uuid() AS id FROM generate_series(1,28)),
                added AS (INSERT INTO user_accounts(id,issuer,subject)
                    SELECT id,@issuer,'gov-paging-'||id::text FROM candidates RETURNING id)
                INSERT INTO organization_memberships(tenant_id,user_id) SELECT @b,id FROM added
                """);
            using (var firstPage=await GovernanceSnapshot())
            using (var secondPage=await GovernanceSnapshot("?memberOffset=25"))
            {
                var firstMembers=firstPage.RootElement.GetProperty("members");
                var secondMembers=secondPage.RootElement.GetProperty("members");
                var total=firstPage.RootElement.GetProperty("memberTotal").GetInt32();
                Assert.True(total>25);
                Assert.Equal(total,secondPage.RootElement.GetProperty("memberTotal").GetInt32());
                Assert.Equal(25,firstMembers.GetArrayLength());
                Assert.Equal(total-25,secondMembers.GetArrayLength());
                Assert.Empty(firstMembers.EnumerateArray().Select(x=>x.GetProperty("userId").GetGuid())
                    .Intersect(secondMembers.EnumerateArray().Select(x=>x.GetProperty("userId").GetGuid())));
            }
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{target}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,targetToken);
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{target}'");
            await Execute("UPDATE organizations SET active=false WHERE id=@b");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,targetToken);
            await Execute("UPDATE organizations SET active=true WHERE id=@b");
            // Unit management requires separate opt-in, live local authority and a matching revision.
            var unitPath=$"/api/organizations/{tenantB.Value}/unit-management";
            await Expect(HttpStatusCode.NotFound,unitPath,targetToken);
            object UnitBody(string code,Guid? parent=null,int? revision=null,bool active=true,string name="Managed unit") =>
                new { parentId=parent,code,nameAr="وحدة تجريبية",nameEn=name,unitType="department",active,revision };
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,unitPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,unitPath,targetToken,UnitBody("HTTP-ROOT"));
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-unit-management.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,unitPath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,unitPath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,unitPath,staffToken,UnitBody("DENIED"));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/unit-management",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Post,unitPath,targetToken,UnitBody("invalid code!"));
            async Task<Guid> CreateUnit(string code,Guid? parent=null)
            {
                using var response=await UserRequest(HttpMethod.Post,unitPath,targetToken,UnitBody(code,parent));
                Assert.Equal(HttpStatusCode.Created,response.StatusCode);
                using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return body.RootElement.GetProperty("id").GetGuid();
            }
            var rootUnit=await CreateUnit("HTTP-ROOT");
            var childUnit=await CreateUnit("HTTP-CHILD",rootUnit);
            var foreignUnit=Guid.NewGuid();
            await Execute($"INSERT INTO organization_units(tenant_id,id,code,name_ar,name_en,unit_type) VALUES (@a,'{foreignUnit}','FOREIGN-UNIT','وحدة','Foreign unit','department')");
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,unitPath,targetToken,UnitBody("http-root"));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,unitPath,targetToken,UnitBody("BAD-PARENT",foreignUnit));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+rootUnit,targetToken,UnitBody("HTTP-ROOT",childUnit,1));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",childUnit,1));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+rootUnit,targetToken,UnitBody("HTTP-ROOT",null,1,false));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,1,true,"Renamed child"));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,1,true,"Stale"));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,2,true,"Renamed child"));
            var testJob=Guid.NewGuid();var testPosition=Guid.NewGuid();
            await Execute($"INSERT INTO job_titles(tenant_id,id,code,name_ar,name_en) VALUES (@b,'{testJob}','HTTP-JOB','وظيفة','Test job'); INSERT INTO positions(tenant_id,id,unit_id,job_title_id,code) VALUES (@b,'{testPosition}','{childUnit}','{testJob}','HTTP-POSITION')");
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,2,false,"Renamed child"));
            await Execute($"UPDATE positions SET active=false WHERE tenant_id=@b AND id='{testPosition}'");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,2,false,"Renamed child"));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,unitPath+"/"+rootUnit,targetToken,UnitBody("HTTP-ROOT",null,1,false));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+childUnit,targetToken,UnitBody("HTTP-CHILD",rootUnit,3,true,"Renamed child"));
            using(var response=await UserRequest(HttpMethod.Get,unitPath,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                using var view=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.True(view.RootElement.GetProperty("canManage").GetBoolean());
                var units=view.RootElement.GetProperty("units").EnumerateArray().ToArray();
                var child=Assert.Single(units,x=>x.GetProperty("id").GetGuid()==childUnit);
                Assert.Equal(3,child.GetProperty("revision").GetInt32());
                Assert.Equal(rootUnit,child.GetProperty("parentId").GetGuid());
                Assert.False(child.GetProperty("active").GetBoolean());
                Assert.DoesNotContain(units,x=>x.GetProperty("id").GetGuid()==foreignUnit);
                var events=view.RootElement.GetProperty("events").EnumerateArray().ToArray();
                Assert.Equal(5,events.Length);
                Assert.All(events,e=>Assert.Equal(target,e.GetProperty("actorId").GetGuid()));
                Assert.Equal(2,events.Count(e=>e.GetProperty("before").ValueKind==JsonValueKind.Null));
            }
            await Execute("""
                CREATE FUNCTION test_http_reject_unit_audit() RETURNS trigger LANGUAGE plpgsql AS $unit_audit$
                BEGIN RAISE EXCEPTION 'Injected unit audit failure' USING ERRCODE='55000'; END;
                $unit_audit$;
                CREATE TRIGGER test_http_unit_audit_failure BEFORE INSERT ON organization_unit_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_unit_audit();
                """);
            try
            {
                await using var unitSource=NpgsqlDataSource.Create(runtimeConnection);
                var unitManager=new OrganizationUnitManagement(unitSource);
                var unitActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                var rollbackId=Guid.NewGuid();
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>unitManager.ApplyAsync(unitActor,tenantB.Value,rollbackId,
                    new UnitManagementInput(null,"HTTP-ROLLBACK","وحدة","Rollback","department",true,null),default))).SqlState);
                await using var check=new NpgsqlCommand($"SELECT count(*) FROM public.organization_units WHERE id='{rollbackId}'",admin);
                Assert.Equal(0L,(long)(await check.ExecuteScalarAsync())!);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_unit_audit_failure ON organization_unit_audit_events; DROP FUNCTION test_http_reject_unit_audit();");
            }
            await using(var denied=new NpgsqlCommand("SELECT count(*) FROM public.organization_unit_audit_events",runtime))
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteScalarAsync())).SqlState);
            await using(var denied=new NpgsqlCommand("UPDATE public.organization_units SET active=true",runtime))
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteNonQueryAsync())).SqlState);
            // Workforce management has its own opt-in; assignment and access are independent.
            var wfPath=$"/api/organizations/{tenantB.Value}/workforce-management";
            var wfTitles=wfPath+"/job-titles";var wfPositions=wfPath+"/positions";
            object TitleBody(int? revision=null,bool active=true,string grade="G5",string code="HTTP-WF-TITLE") =>
                new {code,nameAr="مسمى اختباري",nameEn="HTTP workforce title",grade,revision,active};
            object PositionBody(Guid unit,Guid title,int? revision=null,bool active=true,string code="HTTP-WF-POS") =>
                new {code,unitId=unit,jobTitleId=title,revision,active};
            object AssignmentBody(int revision,Guid? assignee) => new {revision,assigneeId=assignee,assigned=assignee is not null};
            await Expect(HttpStatusCode.NotFound,wfPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,wfPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,wfTitles,targetToken,TitleBody());
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-workforce.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,wfPath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,wfPath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,wfTitles,staffToken,TitleBody());
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/workforce-management",targetToken);
            async Task<Guid> CreateWorkforce(string path,object body)
            {
                using var response=await UserRequest(HttpMethod.Post,path,targetToken,body);
                Assert.Equal(HttpStatusCode.Created,response.StatusCode);
                using var result=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return result.RootElement.GetProperty("id").GetGuid();
            }
            async Task<JsonDocument> WorkforceView()
            {
                using var response=await UserRequest(HttpMethod.Get,wfPath,targetToken);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            var wfUnit=await CreateUnit("HTTP-WF-UNIT");
            var wfTitle=await CreateWorkforce(wfTitles,TitleBody());
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,wfTitles,targetToken,TitleBody(code:"http-wf-title"));
            // Two writes with the same revision: exactly one succeeds.
            var titleUpdates=await Task.WhenAll(UserRequest(HttpMethod.Put,wfTitles+"/"+wfTitle,targetToken,TitleBody(1,grade:"G6")),
                UserRequest(HttpMethod.Put,wfTitles+"/"+wfTitle,targetToken,TitleBody(1,grade:"G7")));
            foreach(var update in titleUpdates)update.Dispose();
            Assert.Single(titleUpdates,x=>x.StatusCode==HttpStatusCode.NoContent);
            Assert.Single(titleUpdates,x=>x.StatusCode==HttpStatusCode.Conflict);
            string wfGrade;
            using(var view=await WorkforceView())
            {
                var row=Assert.Single(view.RootElement.GetProperty("titles").EnumerateArray(),x=>x.GetProperty("id").GetGuid()==wfTitle);
                Assert.Equal(2,row.GetProperty("revision").GetInt32());
                wfGrade=row.GetProperty("grade").GetString()!;
                Assert.Contains(wfGrade,new[]{"G6","G7"});
                Assert.True(view.RootElement.GetProperty("canManage").GetBoolean());
            }
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,wfPositions,targetToken,PositionBody(foreignUnit,wfTitle));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,wfPositions,targetToken,PositionBody(rootUnit,wfTitle));
            var wfPosition=await CreateWorkforce(wfPositions,PositionBody(wfUnit,wfTitle));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,wfPositions,targetToken,PositionBody(wfUnit,wfTitle,code:"http-wf-pos"));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,wfTitles+"/"+wfTitle,targetToken,TitleBody(2,false,wfGrade));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,unitPath+"/"+wfUnit,targetToken,UnitBody("HTTP-WF-UNIT",null,1,false));
            var wfAssignment=wfPositions+"/"+wfPosition+"/assignment";
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,wfAssignment,targetToken,new {revision=1});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(1,user));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(1,staffId));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=staffId,active=true});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(1,staffId));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(1,null));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(2,target));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,wfPositions+"/"+wfPosition,targetToken,PositionBody(wfUnit,wfTitle,2,false));
            using(var view=await WorkforceView())
            {
                var row=Assert.Single(view.RootElement.GetProperty("positions").EnumerateArray(),x=>x.GetProperty("id").GetGuid()==wfPosition);
                Assert.Equal("occupied",row.GetProperty("occupancy").GetString());
                Assert.Equal(staffId,row.GetProperty("assigneeId").GetGuid());
                Assert.Equal(2,row.GetProperty("revision").GetInt32());
            }
            using(var ordinary=await UserRequest(HttpMethod.Get,$"/api/organizations/{tenantB.Value}/positions",staffToken))
            {
                Assert.Equal(HttpStatusCode.OK,ordinary.StatusCode);
                using var body=JsonDocument.Parse(await ordinary.Content.ReadAsStringAsync());
                var row=Assert.Single(body.RootElement.EnumerateArray(),x=>x.GetProperty("id").GetGuid()==wfPosition);
                Assert.False(row.TryGetProperty("assigneeId",out _));
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,wfPath,staffToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=staffId,active=false});
            await Expect(HttpStatusCode.Forbidden,accessB,staffToken);
            using(var view=await WorkforceView())
            {
                var row=Assert.Single(view.RootElement.GetProperty("positions").EnumerateArray(),x=>x.GetProperty("id").GetGuid()==wfPosition);
                Assert.Equal("review",row.GetProperty("occupancy").GetString());
                Assert.True(row.GetProperty("assigned").GetBoolean());
            }
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(2,null));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(3,null)); // idempotent release
            await Execute("""
                CREATE FUNCTION test_http_reject_workforce_audit() RETURNS trigger LANGUAGE plpgsql AS $wf_audit$
                BEGIN RAISE EXCEPTION 'Injected workforce audit failure' USING ERRCODE='55000'; END;
                $wf_audit$;
                CREATE TRIGGER test_http_workforce_audit_failure BEFORE INSERT ON organization_workforce_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_workforce_audit();
                """);
            try
            {
                await using var wfSource=NpgsqlDataSource.Create(runtimeConnection);
                var wfWriter=new OrganizationWorkforceManagement(wfSource);
                var wfActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>wfWriter.ApplyAsync(wfActor,tenantB.Value,wfPosition,
                    new WorkforceChange("assignment",3,AssigneeId:target,Assigned:true),default))).SqlState);
                using var view=await WorkforceView();
                var row=Assert.Single(view.RootElement.GetProperty("positions").EnumerateArray(),x=>x.GetProperty("id").GetGuid()==wfPosition);
                Assert.Equal("vacant",row.GetProperty("occupancy").GetString());
                Assert.Equal(3,row.GetProperty("revision").GetInt32());
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_workforce_audit_failure ON organization_workforce_audit_events; DROP FUNCTION test_http_reject_workforce_audit();");
            }
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+wfPosition,targetToken,PositionBody(wfUnit,wfTitle,3,false));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfTitles+"/"+wfTitle,targetToken,TitleBody(2,false,wfGrade));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,wfPositions+"/"+wfPosition,targetToken,PositionBody(wfUnit,wfTitle,4,true));
            using(var view=await WorkforceView())
            {
                var rows=view.RootElement.GetProperty("events").EnumerateArray().ToArray();
                Assert.Equal(7,rows.Length);
                Assert.Single(rows,x=>x.GetProperty("action").GetString()=="assigned");
                Assert.Single(rows,x=>x.GetProperty("action").GetString()=="released");
                Assert.Equal(2,rows.Count(x=>x.GetProperty("before").ValueKind==JsonValueKind.Null));
                Assert.All(rows,x=>Assert.Equal(target,x.GetProperty("actorId").GetGuid()));
            }
            await using(var denied=new NpgsqlCommand("SELECT count(*) FROM public.organization_position_occupancies",runtime))
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteScalarAsync())).SqlState);
            await using(var denied=new NpgsqlCommand("SELECT count(*) FROM public.organization_workforce_audit_events",runtime))
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteScalarAsync())).SqlState);
            await using(var denied=new NpgsqlCommand("UPDATE public.positions SET active=false",runtime))
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteNonQueryAsync())).SqlState);
            await Assert.ThrowsAsync<PostgresException>(()=>Execute("DELETE FROM public.organization_workforce_audit_events WHERE false"));
            // Approval policy, scoped time-limited delegation and three different actual actors.
            var apPath=$"/api/organizations/{tenantB.Value}/approval-workflow";
            var executivePath=$"/api/organizations/{tenantB.Value}/executive-summary";
            var apPolicies=apPath+"/policies"; var apRequests=apPath+"/requests"; var apDelegations=apPath+"/delegations";
            await Expect(HttpStatusCode.NotFound,apPath,targetToken);
            await Expect(HttpStatusCode.NotFound,apPath+"/monitoring",targetToken);
            await Expect(HttpStatusCode.NotFound,executivePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,apPath+"/monitoring",targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,executivePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,apPath,targetToken);
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-organization-approvals.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,apPath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,apPath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/approval-workflow",targetToken);
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,executivePath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,executivePath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/executive-summary",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,executivePath+"?days=8",targetToken);
            async Task<JsonDocument> ExecutiveView(string query="")
            {
                using var response=await UserRequest(HttpMethod.Get,executivePath+query,targetToken);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                var json=await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain("requesterId",json,StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("assigneeId",json,StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("HTTP administrative request",json,StringComparison.Ordinal);
                return JsonDocument.Parse(json);
            }
            using(var view=await ExecutiveView("?days=7"))
            {
                var root=view.RootElement;
                Assert.Equal(7,root.GetProperty("daily").GetArrayLength());
                Assert.Equal(0,root.GetProperty("period").GetProperty("closedSample").GetInt32());
                Assert.Equal(JsonValueKind.Null,root.GetProperty("period").GetProperty("medianClosureHours").ValueKind);
            }
            var apDelegate=Guid.NewGuid();
            await Execute($"INSERT INTO user_accounts(id,issuer,subject) VALUES ('{apDelegate}',@issuer,'{apDelegate}')");
            var apDelegateToken=Token(apDelegate.ToString());
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=staffId,active=true});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=apDelegate,active=true});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=true});
            var apTitle=await CreateWorkforce(wfTitles,TitleBody(code:"HTTP-AP-TITLE"));
            var apRequesterPosition=await CreateWorkforce(wfPositions,PositionBody(wfUnit,apTitle,code:"HTTP-AP-REQUEST"));
            var apReviewerPosition=await CreateWorkforce(wfPositions,PositionBody(wfUnit,apTitle,code:"HTTP-AP-REVIEW"));
            var apApproverPosition=await CreateWorkforce(wfPositions,PositionBody(wfUnit,apTitle,code:"HTTP-AP-APPROVE"));
            foreach(var pair in new[]{(apRequesterPosition,target),(apReviewerPosition,staffId),(apApproverPosition,profileId)})
                await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+pair.Item1+"/assignment",targetToken,AssignmentBody(1,pair.Item2));
            object PolicyBody(Guid reviewer,string code="HTTP-AP-POLICY")=>new {code,nameAr="مسار تجريبي",nameEn="Approval policy",
                requesterPositionId=apRequesterPosition,reviewerPositionId=reviewer,approverPositionId=apApproverPosition};
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,apPolicies,staffToken,PolicyBody(apReviewerPosition));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,apPolicies,targetToken,PolicyBody(apRequesterPosition));
            var apPolicy=await CreateWorkforce(apPolicies,PolicyBody(apReviewerPosition));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,apPolicies,targetToken,PolicyBody(apReviewerPosition,"http-ap-policy"));
            object DelegationBody(Guid member,int hours=1)=>new {policyId=apPolicy,stage="review",delegateId=member,hours};
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Post,apDelegations,targetToken,DelegationBody(apDelegate,169));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,apDelegations,targetToken,DelegationBody(user));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,apDelegations,targetToken,DelegationBody(target));
            var apDelegation=await CreateWorkforce(apDelegations,DelegationBody(apDelegate));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,apDelegations,targetToken,DelegationBody(apDelegate));
            object RequestBody(string subject="HTTP administrative request")=>new {policyId=apPolicy,subject,details="Synthetic process only"};
            object DecisionBody(string decision,int revision,string note="")=>new {decision,revision,note};
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,apRequests,staffToken,RequestBody());
            var apRequest=await CreateWorkforce(apRequests,RequestBody());
            var apDecision=apRequests+"/"+apRequest+"/decision";
            var monitorPath=apPath+"/monitoring";
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,monitorPath,valid);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,monitorPath+"?offset=-1",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,monitorPath+"?scope=privileged",targetToken);
            await Execute($"UPDATE organization_approval_requests SET created_at=clock_timestamp()-interval '25 hours' WHERE id='{apRequest}'");
            async Task<JsonDocument> MonitorView(string token,string query="")
            {
                using var response=await UserRequest(HttpMethod.Get,monitorPath+query,token);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            using(var view=await MonitorView(apDelegateToken,"?scope=actionable&state=submitted&query=HTTP%20administrative"))
            {
                var row=Assert.Single(view.RootElement.GetProperty("rows").EnumerateArray());
                Assert.Equal(apRequest,row.GetProperty("id").GetGuid());
                Assert.True(row.GetProperty("overdue").GetBoolean());
                Assert.True(row.GetProperty("canReview").GetBoolean());
                Assert.True(row.GetProperty("ageHours").GetInt32()>=25);
                Assert.Equal(1,view.RootElement.GetProperty("metrics").GetProperty("actionable").GetInt32());
                Assert.Equal(24,view.RootElement.GetProperty("thresholdHours").GetInt32());
            }
            using(var view=await MonitorView(staffToken))
            {
                Assert.Empty(view.RootElement.GetProperty("rows").EnumerateArray());
                Assert.Equal(0,view.RootElement.GetProperty("metrics").GetProperty("visibleTotal").GetInt32());
            }
            using(var view=await MonitorView(targetToken,"?scope=mine"))
            {
                Assert.Equal(1,view.RootElement.GetProperty("filteredTotal").GetInt32());
                Assert.Equal(1,view.RootElement.GetProperty("metrics").GetProperty("overdue").GetInt32());
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,executivePath,staffToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,executivePath,apDelegateToken);
            using(var view=await ExecutiveView("?days=7"))
            {
                var root=view.RootElement;
                Assert.Equal(1,root.GetProperty("queue").GetProperty("awaitingReview").GetInt32());
                Assert.Equal(1,root.GetProperty("queue").GetProperty("overdue").GetInt32());
                Assert.Equal(1,root.GetProperty("period").GetProperty("submitted").GetInt32());
                Assert.Equal(1,root.GetProperty("organization").GetProperty("activePolicies").GetInt32());
                Assert.Equal(0,root.GetProperty("organization").GetProperty("blockedPolicies").GetInt32());
                Assert.Equal("UTC",root.GetProperty("timeZone").GetString());
            }
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,apDecision,targetToken,DecisionBody("reviewed",1));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,apDecision,staffToken,DecisionBody("reviewed",1));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,apDecision,profileToken,DecisionBody("approved",1));
            async Task<JsonDocument> ApprovalView(string token)
            {
                using var response=await UserRequest(HttpMethod.Get,apPath,token);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            using(var view=await ApprovalView(apDelegateToken))
            {
                Assert.False(view.RootElement.GetProperty("isManager").GetBoolean());
                Assert.Empty(view.RootElement.GetProperty("positions").EnumerateArray());
                Assert.Empty(view.RootElement.GetProperty("events").EnumerateArray());
                var row=Assert.Single(view.RootElement.GetProperty("requests").EnumerateArray());
                Assert.True(row.GetProperty("canReview").GetBoolean());
            }
            using(var view=await ApprovalView(staffToken))
                Assert.Empty(view.RootElement.GetProperty("requests").EnumerateArray());
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,apDecision,apDelegateToken,DecisionBody("reviewed",1,"Reviewed"));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,apDecision,apDelegateToken,DecisionBody("reviewed",1));
            // Even if the reviewer later occupies the approval position, the same actor cannot approve.
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+apApproverPosition+"/assignment",targetToken,AssignmentBody(2,null));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+apApproverPosition+"/assignment",targetToken,AssignmentBody(3,apDelegate));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,apDecision,apDelegateToken,DecisionBody("approved",2));
            using(var view=await ExecutiveView())
                Assert.Equal(1,view.RootElement.GetProperty("organization").GetProperty("blockedPolicies").GetInt32());
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+apApproverPosition+"/assignment",targetToken,AssignmentBody(4,null));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,wfPositions+"/"+apApproverPosition+"/assignment",targetToken,AssignmentBody(5,profileId));
            var apDecisions=await Task.WhenAll(UserRequest(HttpMethod.Put,apDecision,profileToken,DecisionBody("approved",2,"Approved A")),
                UserRequest(HttpMethod.Put,apDecision,profileToken,DecisionBody("approved",2,"Approved B")));
            Assert.Single(apDecisions,x=>x.StatusCode==HttpStatusCode.NoContent);
            Assert.Single(apDecisions,x=>x.StatusCode==HttpStatusCode.Conflict);
            foreach(var response in apDecisions)response.Dispose();
            using(var view=await ApprovalView(targetToken))
            {
                var row=Assert.Single(view.RootElement.GetProperty("requests").EnumerateArray());
                Assert.Equal("approved",row.GetProperty("state").GetString());
                Assert.Equal(3,row.GetProperty("revision").GetInt32());
                Assert.Equal(target,row.GetProperty("requesterId").GetGuid());
                Assert.Equal(apDelegate,row.GetProperty("reviewerId").GetGuid());
                Assert.Equal(profileId,row.GetProperty("approverId").GetGuid());
            }
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,apDelegations+"/"+apDelegation+"/revoke",targetToken);
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,apDelegations+"/"+apDelegation+"/revoke",targetToken);
            var expiredDelegation=await CreateWorkforce(apDelegations,DelegationBody(apDelegate));
            // Synthetic clock fixture: the expired grant remains in the ledger but cannot act.
            await Execute($"UPDATE organization_approval_delegations SET starts_at=clock_timestamp()-interval '2 hours',ends_at=clock_timestamp()-interval '1 hour' WHERE id='{expiredDelegation}'");
            var returnedRequest=await CreateWorkforce(apRequests,RequestBody("HTTP returned request"));
            var returnedDecision=apRequests+"/"+returnedRequest+"/decision";
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,returnedDecision,apDelegateToken,DecisionBody("reviewed",1));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,apPolicies+"/"+apPolicy+"/status",targetToken,new {active=false,revision=1});
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,apRequests,targetToken,RequestBody("Denied after stop"));
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,returnedDecision,staffToken,DecisionBody("returned",1));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,returnedDecision,staffToken,DecisionBody("returned",1,"Missing administrative information"));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,returnedDecision,profileToken,DecisionBody("approved",2));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,apPolicies+"/"+apPolicy+"/status",targetToken,new {active=true,revision=2});
            await Execute("""
                CREATE FUNCTION test_http_reject_approval_audit() RETURNS trigger LANGUAGE plpgsql AS $ap_audit$
                BEGIN RAISE EXCEPTION 'Injected approval audit failure' USING ERRCODE='55000'; END;
                $ap_audit$;
                CREATE TRIGGER test_http_approval_audit_failure BEFORE INSERT ON organization_approval_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_approval_audit();
                """);
            try
            {
                await using var apSource=NpgsqlDataSource.Create(runtimeConnection);
                var apWorkflow=new OrganizationApprovalWorkflow(apSource);
                var apActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
                var apRollback=Guid.NewGuid();
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>apWorkflow.ApplyAsync(apActor,tenantB.Value,"submit",
                    apRollback,null,RequestBody("Rollback request"),default))).SqlState);
                using var view=await ApprovalView(targetToken);
                Assert.DoesNotContain(view.RootElement.GetProperty("requests").EnumerateArray(),r=>r.GetProperty("id").GetGuid()==apRollback);
                Assert.Equal(11,view.RootElement.GetProperty("events").GetArrayLength());
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_approval_audit_failure ON organization_approval_audit_events; DROP FUNCTION test_http_reject_approval_audit();");
            }
            // Executive counts come from journal events, not direct table fixtures or a paginated queue.
            using(var view=await ExecutiveView("?days=90"))
            {
                var root=view.RootElement; var period=root.GetProperty("period");
                Assert.Equal(90,root.GetProperty("daily").GetArrayLength());
                Assert.Equal(2,period.GetProperty("submitted").GetInt32());
                Assert.Equal(1,period.GetProperty("approved").GetInt32());
                Assert.Equal(1,period.GetProperty("returned").GetInt32());
                Assert.Equal(2,period.GetProperty("closedSample").GetInt32());
                Assert.True(period.GetProperty("medianClosureHours").GetDouble()>=12.5);
                var daily=root.GetProperty("daily").EnumerateArray().ToArray();
                Assert.Equal(2,daily.Sum(x=>x.GetProperty("submitted").GetInt32()));
                Assert.Equal(1,daily.Sum(x=>x.GetProperty("approved").GetInt32()));
                Assert.Equal(1,daily.Sum(x=>x.GetProperty("returned").GetInt32()));
                Assert.Equal(0,root.GetProperty("queue").GetProperty("overdue").GetInt32());
            }
            // The governance register records already-approved external minutes, not a vote or legal approval.
            var regPath=$"/api/organizations/{tenantB.Value}/governance-register";
            await Expect(HttpStatusCode.NotFound,regPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,regPath,targetToken);
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-governance-register.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,regPath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,regPath,staffToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,regPath,valid);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/governance-register",targetToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,regPath+"?resource=meetings",targetToken);
            object BodyRecord(string code="HTTP-BOARD")=>new{code,kind="board",nameAr="مجلس تجريبي",nameEn="Synthetic board"};
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,regPath+"/bodies",staffToken,BodyRecord());
            var regBody=await CreateWorkforce(regPath+"/bodies",BodyRecord());
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,regPath+"/bodies",targetToken,BodyRecord("http-board"));
            var today=DateOnly.FromDateTime(DateTime.UtcNow);
            object MeetingRecord(Guid parent)=>new{bodyId=parent,code="HTTP-MINUTES-01",date=today,title="Recorded meeting",summary="External approved minutes reference"};
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,regPath+"/meetings",targetToken,MeetingRecord(Guid.NewGuid()));
            var regMeeting=await CreateWorkforce(regPath+"/meetings",MeetingRecord(regBody));
            object ResolutionRecord(Guid unit,DateOnly due)=>new{meetingId=regMeeting,unitId=unit,code="HTTP-RES-01",date=due,title="Recorded resolution",summary="Synthetic follow-up responsibility"};
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,regPath+"/resolutions",targetToken,ResolutionRecord(wfUnit,today.AddDays(-1)));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Post,regPath+"/resolutions",targetToken,ResolutionRecord(Guid.NewGuid(),today));
            var regResolution=await CreateWorkforce(regPath+"/resolutions",ResolutionRecord(wfUnit,today));
            var progressPath=regPath+"/resolutions/"+regResolution+"/progress";
            object ProgressRecord(int revision,int progress,string note="Implementation evidence")=>new{revision,progress,note};
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,progressPath,staffToken,ProgressRecord(1,50));
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Put,progressPath,targetToken,ProgressRecord(1,50,""));
            var progressResults=await Task.WhenAll(UserRequest(HttpMethod.Put,progressPath,targetToken,ProgressRecord(1,50)),
                UserRequest(HttpMethod.Put,progressPath,targetToken,ProgressRecord(1,50)));
            Assert.Single(progressResults,x=>x.StatusCode==HttpStatusCode.NoContent);
            Assert.Single(progressResults,x=>x.StatusCode==HttpStatusCode.Conflict);
            foreach(var response in progressResults)response.Dispose();
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,progressPath,targetToken,ProgressRecord(2,25));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,progressPath,targetToken,ProgressRecord(2,100));
            await UserExpect(HttpStatusCode.Conflict,HttpMethod.Put,progressPath,targetToken,ProgressRecord(3,100));
            using(var response=await UserRequest(HttpMethod.Get,regPath+"?resource=resolutions&parentId="+regMeeting,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var row=Assert.Single(json.RootElement.GetProperty("rows").EnumerateArray());
                Assert.Equal(regResolution,row.GetProperty("id").GetGuid());
                Assert.Equal(100,row.GetProperty("progress").GetInt32());
                Assert.Equal(3,row.GetProperty("revision").GetInt32());
                Assert.False(row.GetProperty("overdue").GetBoolean());
            }
            using(var response=await UserRequest(HttpMethod.Get,regPath+"?resource=audit&parentId="+regResolution,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var rows=json.RootElement.GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal(3,rows.Length);
                Assert.Equal(50,rows[0].GetProperty("before_state").GetProperty("progress").GetInt32());
                Assert.Equal(100,rows[0].GetProperty("after_state").GetProperty("progress").GetInt32());
            }
            // Exercise the internal writer with a real restricted login. Only this
            // disposable integration test grants the candidate revision routines.
            await using var revisionSource=NpgsqlDataSource.Create(runtimeConnection);
            var revisionWriter=new OrganizationGovernanceRevisionWriter(revisionSource);
            var revisionIdentity=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject);
            var revisionInput=new GovernanceRevisionWriteInput(regResolution,1,3,GovernanceRevisionKind.Correction,
                regMeeting,wfUnit,today," http-res-02 ","Corrected synthetic resolution","Synthetic revised record",
                "HTTP-EXTERNAL-02","Synthetic reference correction");

            // Separate route configuration, default-disabled register host, and real
            // signed tokens; database privileges are independently granted below.
            using var revisionHost=writable.WithWebHostBuilder(builder=>
                builder.UseSetting("Organization:GovernanceRevisionWritesEnabled","true"));
            using var revisionClient=revisionHost.CreateClient(new WebApplicationFactoryClientOptions
                {BaseAddress=new Uri("https://localhost"),AllowAutoRedirect=false});
            string RevisionPath(Guid id,Guid? tenant=null)=>
                $"/api/organizations/{tenant??tenantB.Value}/governance-register/resolutions/{id}/revisions";
            Dictionary<string,object?> RevisionBody(GovernanceRevisionWriteInput input,bool? confirmed=true)=>new()
            {
                ["expectedLineageVersion"]=input.ExpectedLineageVersion,["expectedRecordVersion"]=input.ExpectedRecordVersion,
                ["kind"]=input.Kind==GovernanceRevisionKind.Correction?"correction":"supersession",
                ["meetingId"]=input.MeetingId,["unitId"]=input.ResponsibleUnitId,["date"]=input.DueDate,
                ["code"]=input.Code,["title"]=input.Title,["summary"]=input.DecisionText,
                ["externalAuthorityReference"]=input.ExternalAuthorityReference,["reason"]=input.Reason,["confirmed"]=confirmed
            };
            async Task<HttpResponseMessage> RevisionRequest(HttpMethod method,string path,string? token,object? body=null,HttpClient? host=null)
            {
                using var request=new HttpRequestMessage(method,path);
                if(token is not null)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                if(body is not null)request.Content=JsonContent.Create(body);
                return await (host??revisionClient).SendAsync(request);
            }
            async Task RevisionExpect(HttpStatusCode expected,string path,string? token,object body,HttpClient? host=null)
            {
                using var response=await RevisionRequest(HttpMethod.Post,path,token,body,host);
                Assert.Equal(expected,response.StatusCode);
            }
            async Task RevisionCapability(bool expected,HttpClient? host=null,string? path=null)
            {
                using var response=await RevisionRequest(HttpMethod.Get,path??regPath+"?resource=resolutions&parentId="+regMeeting,targetToken,null,host);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal(expected,json.RootElement.GetProperty("canRevise").GetBoolean());
            }
            using(var isolatedHost=factory.WithWebHostBuilder(builder=>
                builder.UseSetting("Organization:GovernanceRevisionWritesEnabled","true")))
            using(var isolatedClient=isolatedHost.CreateClient(new WebApplicationFactoryClientOptions
                {BaseAddress=new Uri("https://localhost"),AllowAutoRedirect=false}))
                await RevisionExpect(HttpStatusCode.NotFound,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput),isolatedClient);
            await RevisionCapability(false,writeClient);
            await RevisionCapability(false);
            await RevisionExpect(HttpStatusCode.NotFound,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput),writeClient);
            await RevisionExpect(HttpStatusCode.Unauthorized,RevisionPath(regResolution),null,RevisionBody(revisionInput));
            await RevisionExpect(HttpStatusCode.Unauthorized,RevisionPath(regResolution),Token(newSubject,key:wrongKey),RevisionBody(revisionInput));
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput));

            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput,default)).Status);
            // A preparation grant alone never permits persistence.
            await Execute($"GRANT EXECUTE ON FUNCTION public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid) TO {runtimeRole}");
            await RevisionCapability(false);
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput));
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput,default)).Status);
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-governance-revision-writes.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            await RevisionCapability(true);
            await RevisionCapability(false,writeClient);
            await RevisionExpect(HttpStatusCode.NotFound,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput),writeClient);
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regResolution),staffToken,RevisionBody(revisionInput));
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regResolution,tenantA.Value),targetToken,RevisionBody(revisionInput));
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(Guid.NewGuid()),targetToken,RevisionBody(revisionInput));
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput with {MeetingId=Guid.NewGuid()}));
            await RevisionExpect(HttpStatusCode.BadRequest,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput,false));
            var unconfirmedBody=RevisionBody(revisionInput);unconfirmedBody.Remove("confirmed");
            await RevisionExpect(HttpStatusCode.BadRequest,RevisionPath(regResolution),targetToken,unconfirmedBody);
            var forgedBody=RevisionBody(revisionInput);forgedBody["actorId"]=target;forgedBody["tenantId"]=tenantA.Value;
            await RevisionExpect(HttpStatusCode.BadRequest,RevisionPath(regResolution),targetToken,forgedBody);
            await RevisionExpect(HttpStatusCode.BadRequest,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput with {Reason=" "}));
            await RevisionExpect(HttpStatusCode.BadRequest,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput with {DueDate=today.AddDays(-1)}));
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,staffId.ToString()),tenantB.Value,revisionInput,default)).Status);
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantA.Value,revisionInput,default)).Status);
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput with {MeetingId=Guid.NewGuid()},default)).Status);
            var missingReason=await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput with {Reason=" "},default);
            Assert.Equal(GovernanceRevisionWriteStatus.Invalid,missingReason.Status);
            Assert.Equal<GovernanceRevisionFailure?>(GovernanceRevisionFailure.InvalidContent,missingReason.Failure);
            var invalidDate=await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput with {DueDate=today.AddDays(-1)},default);
            Assert.Equal(GovernanceRevisionWriteStatus.Invalid,invalidDate.Status);
            Assert.Equal<GovernanceRevisionFailure?>(GovernanceRevisionFailure.InvalidDates,invalidDate.Failure);
            var revisionRace=await Task.WhenAll(
                revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput,default),
                revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revisionInput,default));
            var createdRevision=Assert.Single(revisionRace,x=>x.Status==GovernanceRevisionWriteStatus.Created);
            Assert.Single(revisionRace,x=>x.Status==GovernanceRevisionWriteStatus.Conflict);
            var regCorrected=Assert.IsType<Guid>(createdRevision.ResolutionId);
            await UserExpect(HttpStatusCode.NotFound,HttpMethod.Post,regPath+"/resolutions/"+regResolution+"/revisions",targetToken,new { probe=true });
            var lineagePath=regPath+"?resource=lineage&parentId="+regResolution;
            await UserExpect(HttpStatusCode.Unauthorized,HttpMethod.Get,lineagePath,null);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,lineagePath,staffToken);
            await UserExpect(HttpStatusCode.BadRequest,HttpMethod.Get,regPath+"?resource=lineage",targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,regPath+"?resource=lineage&parentId="+Guid.NewGuid(),targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,$"/api/organizations/{tenantA.Value}/governance-register?resource=lineage&parentId={regResolution}",targetToken);
            foreach(var anchor in new[]{regResolution,regCorrected})
            {
                using var response=await UserRequest(HttpMethod.Get,regPath+"?resource=lineage&parentId="+anchor,targetToken);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore??false);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var root=json.RootElement;var rows=root.GetProperty("rows").EnumerateArray().ToArray();
                Assert.False(root.GetProperty("canWrite").GetBoolean());
                Assert.Equal(2,root.GetProperty("total").GetInt32());
                Assert.Equal(2,rows.Length);
                Assert.Equal(regResolution,rows[0].GetProperty("id").GetGuid());
                Assert.Equal(regCorrected,rows[1].GetProperty("id").GetGuid());
                Assert.False(rows[0].GetProperty("is_current").GetBoolean());
                Assert.True(rows[1].GetProperty("is_current").GetBoolean());
                Assert.Equal(100,rows[0].GetProperty("progress").GetInt32());
                Assert.Equal(0,rows[1].GetProperty("progress").GetInt32());
                Assert.Equal("correction",rows[1].GetProperty("revision_kind").GetString());
                Assert.Equal("HTTP-EXTERNAL-02",rows[1].GetProperty("external_authority_reference").GetString());
                Assert.Equal("Synthetic reference correction",rows[1].GetProperty("reason").GetString());
                Assert.False(rows[1].TryGetProperty("actor_id",out _));
            }
            using(var response=await UserRequest(HttpMethod.Get,regPath+"?resource=resolutions&parentId="+regMeeting,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var rows=json.RootElement.GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal(2,rows.Length);
                Assert.Single(rows,x=>x.GetProperty("is_current").GetBoolean());
                Assert.False(rows.Single(x=>x.GetProperty("id").GetGuid()==regResolution).GetProperty("overdue").GetBoolean());
            }
            var supersedingInput=revisionInput with {SourceRecordId=regCorrected,ExpectedLineageVersion=2,ExpectedRecordVersion=1,
                Kind=GovernanceRevisionKind.Supersession,Code="HTTP-RES-03",ExternalAuthorityReference="HTTP-EXTERNAL-03",Reason="Synthetic supersession"};
            // The new endpoint goes through real JWT validation and the writer.
            // Requests using a historical predecessor conflict, even with valid grants.
            await RevisionExpect(HttpStatusCode.Conflict,RevisionPath(regResolution),targetToken,RevisionBody(revisionInput));
            var supersessionRace=await Task.WhenAll(
                RevisionRequest(HttpMethod.Post,RevisionPath(regCorrected),targetToken,RevisionBody(supersedingInput)),
                RevisionRequest(HttpMethod.Post,RevisionPath(regCorrected),targetToken,RevisionBody(supersedingInput)));
            var superseding=Assert.Single(supersessionRace,x=>x.StatusCode==HttpStatusCode.Created);
            var supersessionConflict=Assert.Single(supersessionRace,x=>x.StatusCode==HttpStatusCode.Conflict);
            Assert.True(superseding.Headers.CacheControl?.NoStore??false);
            Assert.True(supersessionConflict.Headers.CacheControl?.NoStore??false);
            Guid regFinal;
            using(var created=JsonDocument.Parse(await superseding.Content.ReadAsStringAsync()))
            {
                regFinal=created.RootElement.GetProperty("id").GetGuid();
                Assert.Equal(1,created.RootElement.EnumerateObject().Count());
            }
            using(var conflict=JsonDocument.Parse(await supersessionConflict.Content.ReadAsStringAsync()))
                Assert.Equal("governance_revision_conflict",conflict.RootElement.GetProperty("error").GetString());
            Assert.Equal(regPath+"?resource=lineage&parentId="+regFinal,superseding.Headers.Location?.ToString());
            foreach(var response in supersessionRace)response.Dispose();
            await RevisionCapability(false,path:regPath+"?resource=lineage&parentId="+regFinal);
            using(var response=await UserRequest(HttpMethod.Get,regPath+"?resource=lineage&parentId="+regFinal,targetToken))
            {
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var rows=json.RootElement.GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal(3,rows.Length);
                Assert.Equal(regFinal,rows[2].GetProperty("id").GetGuid());
                Assert.True(rows[2].GetProperty("is_current").GetBoolean());
                Assert.Equal("supersession",rows[2].GetProperty("revision_kind").GetString());
            }
            var revokedRevisionInput=supersedingInput with {SourceRecordId=regFinal,ExpectedLineageVersion=3,ExpectedRecordVersion=1,Code="HTTP-RES-04"};
            await Execute($"REVOKE EXECUTE ON FUNCTION public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid) FROM {runtimeRole}");
            await RevisionCapability(false);
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regFinal),targetToken,RevisionBody(revokedRevisionInput));
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revokedRevisionInput,default)).Status);
            await Execute((await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"runtime-governance-revision-writes.sql")))
                .Replace("msalawi_runtime",runtimeRole,StringComparison.Ordinal));
            foreach(var table in new[]{"organization_governance_bodies","organization_governance_meetings","organization_governance_resolutions","organization_governance_register_audit","organization_governance_revision_links"})
            {
                await using var denied=new NpgsqlCommand("SELECT count(*) FROM public."+table,runtime);
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteScalarAsync())).SqlState);
            }
            await Assert.ThrowsAsync<PostgresException>(()=>Execute("DELETE FROM public.organization_governance_register_audit WHERE false"));
            await Assert.ThrowsAsync<PostgresException>(()=>Execute("UPDATE public.organization_governance_meetings SET title='Changed' WHERE false"));
            // Pagination and literal search are exercised with synthetic aged queue fixtures.
            using(var view=await MonitorView(targetToken,"?state=approved"))
            {
                var row=Assert.Single(view.RootElement.GetProperty("rows").EnumerateArray());
                Assert.Equal(apRequest,row.GetProperty("id").GetGuid());
                Assert.False(row.GetProperty("overdue").GetBoolean());
                Assert.Equal(JsonValueKind.Null,row.GetProperty("ageHours").ValueKind);
            }
            await Execute($"""
                INSERT INTO public.organization_approval_requests(tenant_id,id,policy_id,subject,details,state,requester_id,created_at)
                SELECT @b,gen_random_uuid(),'{apPolicy}','Monitor fixture '||n,'Synthetic pagination fixture','submitted','{target}',
                    clock_timestamp()-make_interval(hours=>26+n)
                FROM generate_series(1,30) n
                """);
            using(var first=await MonitorView(staffToken,"?scope=actionable&state=submitted&query=Monitor%20fixture"))
            using(var second=await MonitorView(staffToken,"?scope=actionable&state=submitted&query=Monitor%20fixture&offset=25"))
            {
                var firstRows=first.RootElement.GetProperty("rows").EnumerateArray().ToArray();
                var secondRows=second.RootElement.GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal(30,first.RootElement.GetProperty("filteredTotal").GetInt32());
                Assert.Equal(25,firstRows.Length);
                Assert.Equal(5,secondRows.Length);
                Assert.Empty(firstRows.Select(x=>x.GetProperty("id").GetGuid()).Intersect(secondRows.Select(x=>x.GetProperty("id").GetGuid())));
                Assert.All(firstRows,x=>Assert.True(x.GetProperty("overdue").GetBoolean()));
                Assert.Equal(30,first.RootElement.GetProperty("metrics").GetProperty("actionable").GetInt32());
            }
            using(var literal=await MonitorView(staffToken,"?query=%25"))
                Assert.Empty(literal.RootElement.GetProperty("rows").EnumerateArray());
            foreach(var table in new[]{"organization_approval_policies","organization_approval_delegations","organization_approval_requests","organization_approval_audit_events"})
            {
                await using var denied=new NpgsqlCommand("SELECT count(*) FROM public."+table,runtime);
                Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteScalarAsync())).SqlState);
            }
            await Assert.ThrowsAsync<PostgresException>(()=>Execute("DELETE FROM public.organization_approval_audit_events WHERE false"));
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=staffId,active=false});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,staffPath,targetToken,new {userId=apDelegate,active=false});
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="workforce",active=false});
            // Revocation remains available even when the organization is inactive.
            await Execute("UPDATE organizations SET active=false WHERE id=@b");
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,managerPath,valid,new { userId=target,active=false });
            await UserExpect(HttpStatusCode.NoContent,HttpMethod.Put,managerPath,valid,new { userId=target,active=false });
            await Execute("UPDATE organizations SET active=true WHERE id=@b");
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regFinal),targetToken,RevisionBody(revokedRevisionInput));
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revokedRevisionInput,default)).Status);
            await Expect(HttpStatusCode.Forbidden,accessB,targetToken);
            await Expect(HttpStatusCode.NoContent,accessA,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,staffPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,staffPath,targetToken,new { userId=staffId,active=true });
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,profilePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,governancePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,apPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,monitorPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,executivePath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,regPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Post,apRequests,targetToken,RequestBody());
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,wfPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,wfAssignment,targetToken,AssignmentBody(4,target));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Get,unitPath,targetToken);
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,unitPath+"/"+rootUnit,targetToken,UnitBody("HTTP-ROOT",null,2,true));
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,profilePath,targetToken,new {userId=profileId,profile="structure",active=true});
            await using(var journal=new NpgsqlCommand("""
                SELECT old_active,new_active,membership_created FROM public.platform_manager_audit_events
                WHERE tenant_id=@tenant AND actor_id=@actor AND target_id=@target ORDER BY occurred_at
                """,admin))
            {
                journal.Parameters.AddWithValue("tenant",tenantB.Value);
                journal.Parameters.AddWithValue("actor",user);journal.Parameters.AddWithValue("target",target);
                await using var reader=await journal.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());Assert.True(reader.IsDBNull(0));
                Assert.True(reader.GetBoolean(1));Assert.True(reader.GetBoolean(2));
                Assert.True(await reader.ReadAsync());Assert.True(reader.GetBoolean(0));
                Assert.False(reader.GetBoolean(1));Assert.False(reader.GetBoolean(2));
                Assert.False(await reader.ReadAsync());
            }
            await Execute($"UPDATE organization_memberships SET active=false WHERE tenant_id=@b AND user_id='{target}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=target,active=true });
            await Execute($"UPDATE organization_memberships SET active=true WHERE tenant_id=@b AND user_id='{target}'");
            await Execute($"UPDATE user_accounts SET suspended=true WHERE id='{secondCandidate}'");
            await UserExpect(HttpStatusCode.Forbidden,HttpMethod.Put,managerPath,valid,new { userId=secondCandidate,active=true });
            await Execute($"UPDATE user_accounts SET suspended=false WHERE id='{secondCandidate}'");
            // Failure to append the journal must roll back the membership and role assignment.
            await Execute("""
                CREATE FUNCTION test_http_reject_manager_audit() RETURNS trigger LANGUAGE plpgsql AS $manager_audit$
                BEGIN RAISE EXCEPTION 'Injected manager audit failure' USING ERRCODE='55000'; END;
                $manager_audit$;
                CREATE TRIGGER test_http_manager_audit_failure BEFORE INSERT ON platform_manager_audit_events
                    FOR EACH ROW EXECUTE FUNCTION test_http_reject_manager_audit();
                """);
            try
            {
                await using var managerSource=NpgsqlDataSource.Create(runtimeConnection);
                var managerWriter=new PlatformManagerWriter(managerSource);
                var managerActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,user.ToString());
                Assert.Equal("55000",(await Assert.ThrowsAsync<PostgresException>(()=>
                    managerWriter.SetAsync(managerActor,tenantB.Value,secondCandidate,true,default))).SqlState);
                await using var check=new NpgsqlCommand("SELECT count(*) FROM public.organization_memberships WHERE tenant_id=@tenant AND user_id=@target",admin);
                check.Parameters.AddWithValue("tenant",tenantB.Value);check.Parameters.AddWithValue("target",secondCandidate);
                Assert.Equal(0L,(long)(await check.ExecuteScalarAsync())!);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_manager_audit_failure ON platform_manager_audit_events; DROP FUNCTION test_http_reject_manager_audit();");
            }
            // Competing appointments are serialized; exactly one may win.
            await using (var raceSource=NpgsqlDataSource.Create(runtimeConnection))
            {
                var raceWriter=new PlatformManagerWriter(raceSource);
                var raceActor=new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,user.ToString());
                var results=await Task.WhenAll(
                    raceWriter.SetAsync(raceActor,tenantB.Value,target,true,default),
                    raceWriter.SetAsync(raceActor,tenantB.Value,secondCandidate,true,default)).WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Single(results, x=>x);
                var winner=results[0]?target:secondCandidate;
                Assert.True(await raceWriter.SetAsync(raceActor,tenantB.Value,winner,false,default));
            }
            // Disable the actual member's tenant with the same already-issued JWT.
            var statusPath = $"{platform}/{tenantA.Value}/status";
            async Task SetStatus(HttpStatusCode expected, string? token, object body, string? path = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Put, path ?? statusPath);
                if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Content = JsonContent.Create(body);
                using var response = await writeClient.SendAsync(request);
                Assert.Equal(expected, response.StatusCode);
            }
            await SetStatus(HttpStatusCode.Unauthorized, null, new { active = false });
            await SetStatus(HttpStatusCode.Forbidden, Token(Guid.NewGuid().ToString()), new { active = false });
            await SetStatus(HttpStatusCode.BadRequest, valid, new { missing = true });
            await SetStatus(HttpStatusCode.BadRequest, valid, new { active = (bool?)null });
            await SetStatus(HttpStatusCode.Forbidden, valid, new { active = false }, $"{platform}/{Guid.NewGuid()}/status");
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.organizations.status'");
            await SetStatus(HttpStatusCode.Forbidden, valid, new { active = false });
            using (var capabilities = await Send(HttpMethod.Get, platform + "/capabilities", valid))
            {
                using var json = JsonDocument.Parse(await capabilities.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.GetProperty("canUpdate").GetBoolean());
                Assert.False(json.RootElement.GetProperty("canSetStatus").GetBoolean());
            }
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.organizations.status'");
            await Execute("UPDATE user_accounts SET suspended=true WHERE id=@u");
            await SetStatus(HttpStatusCode.Forbidden, valid, new { active = false });
            await Execute("UPDATE user_accounts SET suspended=false WHERE id=@u");
            foreach (var resource in new[] { "units", "job-titles", "positions" })
                await Expect(HttpStatusCode.OK, $"/api/organizations/{tenantA.Value}/{resource}", valid);
            await SetStatus(HttpStatusCode.NoContent, valid, new { active = false });
            await SetStatus(HttpStatusCode.NoContent, valid, new { active = false }); // idempotent
            await Expect(HttpStatusCode.NoContent, session, valid); // identity remains valid
            foreach (var resource in new[] { "units", "job-titles", "positions", "access" })
                await Expect(HttpStatusCode.Forbidden, $"/api/organizations/{tenantA.Value}/{resource}", valid);
            using (var list = await Send(HttpMethod.Get, "/api/organizations", valid))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
                Assert.Empty(json.RootElement.EnumerateArray());
            }
            using (var list = await Send(HttpMethod.Get, platform, valid))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
                var own = json.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == tenantA.Value);
                Assert.False(own.GetProperty("active").GetBoolean());
            }
            await SetStatus(HttpStatusCode.NoContent, valid, new { active = true });
            await Expect(HttpStatusCode.NoContent, accessA, valid);
            await Expect(HttpStatusCode.Forbidden, accessB, valid);
            foreach (var resource in new[] { "units", "job-titles", "positions" })
                await Expect(HttpStatusCode.OK, $"/api/organizations/{tenantA.Value}/{resource}", valid);
            await using (var lifecycle = new NpgsqlCommand("""
                SELECT old_active,new_active FROM public.platform_audit_events
                WHERE organization_id=@org AND actor_id=@actor AND action='platform.organization.status_changed'
                ORDER BY occurred_at
                """, admin))
            {
                lifecycle.Parameters.AddWithValue("org", tenantA.Value);
                lifecycle.Parameters.AddWithValue("actor", user);
                await using var reader = await lifecycle.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.True(reader.GetBoolean(0)); Assert.False(reader.GetBoolean(1));
                Assert.True(await reader.ReadAsync());
                Assert.False(reader.GetBoolean(0)); Assert.True(reader.GetBoolean(1));
                Assert.False(await reader.ReadAsync());
            }
            Guid organizationId;
            using (var created = await Send(HttpMethod.Post, platform, valid, "  مؤسسة اختبار  ", "  HTTP Created  "))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                organizationId = json.RootElement.GetProperty("id").GetGuid();
            }
            var organizationPath = platform + "/" + organizationId;
            await AssertStatus(HttpStatusCode.Forbidden, HttpMethod.Put, platform + "/" + Guid.NewGuid(), valid);
            await AssertStatus(HttpStatusCode.NoContent, HttpMethod.Put, organizationPath, valid, "مؤسسة محدثة", "HTTP Updated");
            await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.organizations.update'");
            await AssertStatus(HttpStatusCode.Forbidden, HttpMethod.Put, organizationPath, valid, "لا", "Denied");
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.organizations.update'");
            await Execute("UPDATE user_accounts SET suspended=true WHERE id=@u");
            await AssertStatus(HttpStatusCode.Forbidden, HttpMethod.Post, platform, valid);
            await AssertStatus(HttpStatusCode.Forbidden, HttpMethod.Put, organizationPath, valid);
            await Execute("UPDATE user_accounts SET suspended=false WHERE id=@u");

            // Direct writes/forged audit rows remain denied even after execute is enabled.
            foreach (var statement in new[]
            {
                "INSERT INTO public.organizations (id,name_ar,name_en) VALUES (gen_random_uuid(),'x','x')",
                "UPDATE public.organizations SET name_en='denied' WHERE false",
                "UPDATE public.organizations SET active=false WHERE false",
                "UPDATE public.user_accounts SET suspended=true WHERE false",
                "UPDATE public.role_assignments SET active=true WHERE false",
                "UPDATE public.organization_memberships SET active=true WHERE false",
                "DELETE FROM public.platform_manager_audit_events WHERE false",
                "DELETE FROM public.organization_staff_audit_events WHERE false",
                "DELETE FROM public.organization_profile_audit_events WHERE false",
                "DELETE FROM public.platform_user_audit_events WHERE false",
                "DELETE FROM public.organizations WHERE false",
                "INSERT INTO public.platform_audit_events (id,actor_id,organization_id,action) SELECT gen_random_uuid(),id,id,'platform.organization.created' FROM public.user_accounts WHERE false",
                "UPDATE public.platform_permission_grants SET active=true WHERE false"
            })
            {
                await using var command = new NpgsqlCommand(statement, runtime);
                var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            }

            await using (var audit = new NpgsqlCommand("""
                SELECT action, old_name_en, new_name_en FROM public.platform_audit_events
                WHERE organization_id=@org AND actor_id=@actor ORDER BY occurred_at
                """, admin))
            {
                audit.Parameters.AddWithValue("org", organizationId);
                audit.Parameters.AddWithValue("actor", user);
                await using var reader = await audit.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal("platform.organization.created", reader.GetString(0));
                Assert.True(reader.IsDBNull(1));
                Assert.Equal("HTTP Created", reader.GetString(2));
                Assert.True(await reader.ReadAsync());
                Assert.Equal("platform.organization.updated", reader.GetString(0));
                Assert.Equal("HTTP Created", reader.GetString(1));
                Assert.Equal("HTTP Updated", reader.GetString(2));
                Assert.False(await reader.ReadAsync());
            }

            await using var source = NpgsqlDataSource.Create(runtimeConnection);
            var writer = new PlatformOrganizationWriter(source);
            var actor = new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer, user.ToString());

            async Task<bool> WaitForBlocked(int count)
            {
                for (var attempt = 0; attempt < 80; attempt++)
                {
                    await using var check = new NpgsqlCommand("""
                        SELECT count(*) FROM pg_stat_activity
                        WHERE usename=@role AND cardinality(pg_blocking_pids(pid)) > 0
                        """, admin);
                    check.Parameters.AddWithValue("role", runtimeRole);
                    if ((long)(await check.ExecuteScalarAsync())! >= count) return true;
                    await Task.Delay(100);
                }
                return false;
            }

            // A revocation already holding the permission row must win over a waiting mutation.
            await using (var blocker = new NpgsqlConnection(adminConnection))
            {
                await blocker.OpenAsync();
                await using var transaction = await blocker.BeginTransactionAsync();
                await using (var revoke = new NpgsqlCommand("""
                    UPDATE public.platform_permission_grants SET active=false
                    WHERE user_id=@u AND permission='platform.organizations.create'
                    """, blocker, transaction))
                {
                    revoke.Parameters.AddWithValue("u", user);
                    await revoke.ExecuteNonQueryAsync();
                }
                var pending = writer.CreateAsync(actor, "اختبار التزامن", "Denied after revoke", default);
                var blocked = await WaitForBlocked(1);
                await transaction.CommitAsync();
                Assert.Null(await pending.WaitAsync(TimeSpan.FromSeconds(15)));
                Assert.True(blocked);
            }
            await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.organizations.create'");

            // Force two concurrent updates to wait for the same organization lock.
            // Each audit row must carry exactly the preceding committed name.
            await using (var blocker = new NpgsqlConnection(adminConnection))
            {
                await blocker.OpenAsync();
                await using var transaction = await blocker.BeginTransactionAsync();
                await using (var rowLock = new NpgsqlCommand(
                    "SELECT id FROM public.organizations WHERE id=@org FOR UPDATE", blocker, transaction))
                {
                    rowLock.Parameters.AddWithValue("org", organizationId);
                    await rowLock.ExecuteScalarAsync();
                }
                var first = writer.UpdateAsync(actor, organizationId, "متزامن أ", "Concurrent A", default);
                var second = writer.UpdateAsync(actor, organizationId, "متزامن ب", "Concurrent B", default);
                var blocked = await WaitForBlocked(2);
                await transaction.CommitAsync();
                var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(15));
                Assert.All(results, result => Assert.True(result));
                Assert.True(blocked);
            }
            await using (var chain = new NpgsqlCommand("""
                SELECT old_name_en,new_name_en FROM public.platform_audit_events
                WHERE organization_id=@org AND new_name_en IN ('Concurrent A','Concurrent B')
                ORDER BY occurred_at
                """, admin))
            {
                chain.Parameters.AddWithValue("org", organizationId);
                await using var reader = await chain.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal("HTTP Updated", reader.GetString(0));
                var firstName = reader.GetString(1);
                Assert.True(await reader.ReadAsync());
                Assert.Equal(firstName, reader.GetString(0));
                Assert.NotEqual(firstName, reader.GetString(1));
                var lastName = reader.GetString(1);
                Assert.False(await reader.ReadAsync());
                await reader.CloseAsync();
                await using var finalName = new NpgsqlCommand("SELECT name_en FROM public.organizations WHERE id=@org", admin);
                finalName.Parameters.AddWithValue("org", organizationId);
                Assert.Equal(lastName, (string?)await finalName.ExecuteScalarAsync());
            }

            // A forced audit failure must roll back the actual restricted-login mutations.
            await Execute("""
                CREATE FUNCTION test_http_reject_audit() RETURNS trigger LANGUAGE plpgsql AS $http_audit$
                BEGIN
                    IF NEW.new_name_en = 'HTTP Rollback' OR NEW.action = 'platform.organization.status_changed' THEN
                        RAISE EXCEPTION 'Injected audit failure' USING ERRCODE = '55000';
                    END IF;
                    RETURN NEW;
                END;
                $http_audit$;
                CREATE TRIGGER test_http_audit_failure BEFORE INSERT ON public.platform_audit_events
                FOR EACH ROW EXECUTE FUNCTION test_http_reject_audit();
                """);
            try
            {
                Assert.Equal("55000", (await Assert.ThrowsAsync<PostgresException>(() =>
                    writer.CreateAsync(actor, "تراجع", "HTTP Rollback", default))).SqlState);
                Assert.Equal("55000", (await Assert.ThrowsAsync<PostgresException>(() =>
                    writer.UpdateAsync(actor, organizationId, "تراجع", "HTTP Rollback", default))).SqlState);
                Assert.Equal("55000", (await Assert.ThrowsAsync<PostgresException>(() =>
                    writer.SetStatusAsync(actor, tenantA.Value, false, default))).SqlState);
                await Expect(HttpStatusCode.NoContent, accessA, valid);
                await using var check = new NpgsqlCommand(
                    "SELECT count(*) FROM public.organizations WHERE name_en IN ('HTTP Rollback','Denied after revoke')", admin);
                Assert.Equal(0L, (long)(await check.ExecuteScalarAsync())!);
            }
            finally
            {
                await Execute("DROP TRIGGER test_http_audit_failure ON public.platform_audit_events; DROP FUNCTION test_http_reject_audit();");
            }

            // Reapplying baseline must close execution again without changing the records.
            await Execute(privilegeScript.Replace("msalawi_runtime", runtimeRole, StringComparison.Ordinal));
            await RevisionExpect(HttpStatusCode.Forbidden,RevisionPath(regFinal),targetToken,RevisionBody(revokedRevisionInput));
            Assert.Equal(GovernanceRevisionWriteStatus.Denied,
                (await revisionWriter.CreateAsync(revisionIdentity,tenantB.Value,revokedRevisionInput,default)).Status);
            await using (var revisionPrivileges=new NpgsqlCommand("""
                SELECT NOT has_function_privilege(current_user,'public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid)','EXECUTE')
                    AND NOT has_function_privilege(current_user,'public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)','EXECUTE')
                """,runtime))
                Assert.True(await revisionPrivileges.ExecuteScalarAsync() is true);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() =>
                writer.CreateAsync(actor, "اختبار", "Denied after reset", default))).SqlState);
            var userWriter = new PlatformUserWriter(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                userWriter.SetStatusAsync(actor,target,true,default))).SqlState);
            var apReaderAfterReset=new OrganizationApprovalWorkflow(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                apReaderAfterReset.ReadAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),tenantB.Value,default))).SqlState);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                apReaderAfterReset.MonitorAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),tenantB.Value,"all","all",null,0,default))).SqlState);
            var wfReaderAfterReset=new OrganizationWorkforceManagement(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                wfReaderAfterReset.ReadAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),tenantB.Value,default))).SqlState);
            var governanceReaderAfterReset=new OrganizationGovernanceReader(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                governanceReaderAfterReset.ReadAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),
                    tenantB.Value,null,0,0,default))).SqlState);
            var profileWriterAfterReset=new OrganizationRoleProfileWriter(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                profileWriterAfterReset.SetAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),
                    tenantB.Value,profileId,"structure",true,default))).SqlState);
            var staffWriterAfterReset=new OrganizationStaffWriter(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                staffWriterAfterReset.SetAsync(new MSALAWI.Application.Access.VerifiedIdentity(TestIssuer,newSubject),
                    tenantB.Value,staffId,true,default))).SqlState);
            var managerWriterAfterReset=new PlatformManagerWriter(source);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,(await Assert.ThrowsAsync<PostgresException>(()=>
                managerWriterAfterReset.SetAsync(actor,tenantB.Value,target,true,default))).SqlState);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() =>
                writer.SetStatusAsync(actor, tenantA.Value, false, default))).SqlState);

        }
        finally
        {
            // Runtime connections and the test host have been disposed before cleanup.
            await Execute($"DROP OWNED BY {runtimeRole}; DROP ROLE {runtimeRole};");
        }
    }
}
