using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Tenancy;
using Npgsql;

// This utility deliberately has no production mode or configurable database target.
static string LabSecret(string name)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (value is null || !Regex.IsMatch(value, "^[0-9a-f]{48}$"))
        throw new InvalidOperationException("A generated, 48-character hex lab secret is required: " + name);
    return value;
}

var adminSecret = LabSecret("MSALAWI_E2E_DB_PASSWORD");
var runtimeSecret = LabSecret("MSALAWI_E2E_RUNTIME_PASSWORD");
if (args.Length != 11)
    throw new InvalidOperationException("Pass the baseline and opt-in runtime privilege scripts.");
var connection = new NpgsqlConnectionStringBuilder
{
    Host = "127.0.0.1",
    Port = 55432,
    Database = "msalawi_identity_e2e",
    Username = "msalawi_migrator",
    Password = adminSecret,
    Pooling = false
}.ConnectionString;
var options = new DbContextOptionsBuilder<MsalawiDbContext>().UseNpgsql(connection).Options;
await using (var db = new MsalawiDbContext(options, new UnresolvedTenantContext()))
{
    if (db.Database.HasPendingModelChanges())
        throw new InvalidOperationException("Migration model changes are pending.");
    await db.Database.MigrateAsync();
    if (!(await db.Database.GetAppliedMigrationsAsync()).Contains("20261227001900_ApprovalMonitoring"))
        throw new InvalidOperationException("Expected institutional migrations are missing.");
}
await using var admin = new NpgsqlConnection(connection);
await admin.OpenAsync();
async Task Execute(string sql)
{
    await using var cmd = new NpgsqlCommand(sql, admin);
    await cmd.ExecuteNonQueryAsync();
}

// Hex-only input above makes the generated password safe in this CREATE ROLE literal.
// No existing login or grants are reused.
await Execute($"CREATE ROLE msalawi_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD '{runtimeSecret}'");
await Execute(await File.ReadAllTextAsync(args[0]));
// This provisioner is hard-wired to the disposable synthetic lab.
await Execute(await File.ReadAllTextAsync(args[1]));
await Execute(await File.ReadAllTextAsync(args[2]));
await Execute(await File.ReadAllTextAsync(args[3]));
await Execute(await File.ReadAllTextAsync(args[4]));
await Execute(await File.ReadAllTextAsync(args[5]));
await Execute(await File.ReadAllTextAsync(args[6]));
await Execute(await File.ReadAllTextAsync(args[7]));
await Execute(await File.ReadAllTextAsync(args[8]));
await Execute(await File.ReadAllTextAsync(args[9]));
await Execute(await File.ReadAllTextAsync(args[10]));
await Execute("""
    BEGIN;
    INSERT INTO organizations (id,name_ar,name_en) VALUES
        ('11111111-1111-4111-8111-111111111111','جمعية اختبار أ','Pilot Association A'),
        ('22222222-2222-4222-8222-222222222222','جمعية اختبار ب','Pilot Association B');
    SELECT public.bootstrap_platform_owner('https://identity.msalawi.test:8443/realms/msalawi-e2e',
        '33333333-3333-4333-8333-333333333333','33333333-3333-4333-8333-333333333333',gen_random_uuid());
    INSERT INTO user_accounts (id,issuer,subject) VALUES
        ('44444444-4444-4444-8444-444444444444','https://identity.msalawi.test:8443/realms/msalawi-e2e','44444444-4444-4444-8444-444444444444');
    INSERT INTO organization_memberships (tenant_id,user_id) VALUES
        ('11111111-1111-4111-8111-111111111111','44444444-4444-4444-8444-444444444444');
    INSERT INTO tenant_roles (tenant_id,id,name) VALUES
        ('11111111-1111-4111-8111-111111111111','55555555-5555-4555-8555-555555555555','Pilot Reader');
    INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES
        ('11111111-1111-4111-8111-111111111111','55555555-5555-4555-8555-555555555555','organization.read'),
        ('11111111-1111-4111-8111-111111111111','55555555-5555-4555-8555-555555555555','organization.units.read'),
        ('11111111-1111-4111-8111-111111111111','55555555-5555-4555-8555-555555555555','organization.job_titles.read'),
        ('11111111-1111-4111-8111-111111111111','55555555-5555-4555-8555-555555555555','organization.positions.read');
    INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES
        ('11111111-1111-4111-8111-111111111111','44444444-4444-4444-8444-444444444444','55555555-5555-4555-8555-555555555555');
    INSERT INTO organization_units (tenant_id,id,code,name_ar,name_en,unit_type) VALUES
        ('11111111-1111-4111-8111-111111111111','66666666-6666-4666-8666-666666666666','PILOT-A-OPS','عمليات أ','Pilot Operations A','department'),
        ('22222222-2222-4222-8222-222222222222','66666666-6666-4666-8666-666666666666','PILOT-B-OPS','عمليات ب','Pilot Operations B','department');
    INSERT INTO job_titles (tenant_id,id,code,name_ar,name_en) VALUES
        ('11111111-1111-4111-8111-111111111111','77777777-7777-4777-8777-777777777777','PILOT-A-DIRECTOR','مدير أ','Pilot Director A');
    INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES
        ('11111111-1111-4111-8111-111111111111','88888888-8888-4888-8888-888888888888','66666666-6666-4666-8666-666666666666','77777777-7777-4777-8777-777777777777','PILOT-A-01');
    -- Synthetic-only workflow actors and vacant positions. Roles are granted/revoked by the real browser lab.
    INSERT INTO public.user_accounts(id,issuer,subject) VALUES
        ('a1800000-0000-4000-8000-000000000001','https://identity.msalawi.test:8443/realms/msalawi-e2e','a1800000-0000-4000-8000-000000000001'),
        ('a1800000-0000-4000-8000-000000000002','https://identity.msalawi.test:8443/realms/msalawi-e2e','a1800000-0000-4000-8000-000000000002'),
        ('a1800000-0000-4000-8000-000000000003','https://identity.msalawi.test:8443/realms/msalawi-e2e','a1800000-0000-4000-8000-000000000003');
    INSERT INTO public.job_titles(tenant_id,id,code,name_ar,name_en) VALUES
        ('22222222-2222-4222-8222-222222222222','a1800000-0000-4000-8000-000000000010','PILOT-AP-TITLE','مسؤول اعتماد تجريبي','Pilot approval responsibility');
    INSERT INTO public.positions(tenant_id,id,unit_id,job_title_id,code) VALUES
        ('22222222-2222-4222-8222-222222222222','a1800000-0000-4000-8000-000000000011','66666666-6666-4666-8666-666666666666','a1800000-0000-4000-8000-000000000010','PILOT-AP-REQUESTER'),
        ('22222222-2222-4222-8222-222222222222','a1800000-0000-4000-8000-000000000012','66666666-6666-4666-8666-666666666666','a1800000-0000-4000-8000-000000000010','PILOT-AP-REVIEWER'),
        ('22222222-2222-4222-8222-222222222222','a1800000-0000-4000-8000-000000000013','66666666-6666-4666-8666-666666666666','a1800000-0000-4000-8000-000000000010','PILOT-AP-APPROVER');
    COMMIT;
    """);
try
{
    await Execute("SELECT public.bootstrap_platform_owner('https://identity.msalawi.test:8443/realms/msalawi-e2e','second-owner',gen_random_uuid(),gen_random_uuid())");
    throw new InvalidOperationException("Second bootstrap unexpectedly succeeded.");
}
catch (PostgresException error) when (error.SqlState == "55000")
{
    Console.WriteLine("First-owner bootstrap succeeded once; second bootstrap rejected.");
}
Console.WriteLine("Synthetic institutional database migrated; restricted runtime role and fixtures are ready.");
