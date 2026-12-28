using Microsoft.EntityFrameworkCore;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Auditing;
using MSALAWI.Shared.Tenancy;
using Xunit;
using Npgsql;
using MSALAWI.Application.Access;

namespace MSALAWI.Application.Tests;

public sealed partial class PostgresPersistenceTests
{
    private sealed record TenantContext(TenantId Tenant) : ITenantContext
    {
        public TenantId RequireTenant() => Tenant;
    }

    private sealed class ActorContext : IActorContext
    {
        public string RequireActorId() => "integration-test-actor";
    }

    [Fact]
    public async Task People_and_audit_are_persisted_and_tenant_scoped()
    {
        var connection = Environment.GetEnvironmentVariable("MSALAWI_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection))
        {
            if (Environment.GetEnvironmentVariable("CI") == "true")
                throw new InvalidOperationException("PostgreSQL test connection required in CI.");
            return;
        }
        var options = new DbContextOptionsBuilder<MsalawiDbContext>().UseNpgsql(connection).Options;
        var a = TenantId.New();
        var b = TenantId.New();
        var person = Person.Create(a, "Integration Person", null).Value!;
        await using (var db = new MsalawiDbContext(options, new TenantContext(a)))
        {
            // Explicit migration application on the disposable CI database.
            Assert.False(db.Database.HasPendingModelChanges());
            await db.Database.MigrateAsync();
            Assert.Contains("20261203000100_InitialInstitutional", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261203000200_IdentityStorage", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261203000600_JobTitlesAndPositions", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261210000700_PlatformPermissions", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261212000800_PlatformOrganizationManagement", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261218000900_PlatformWriteBoundary", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001000_OrganizationLifecycle", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001100_PlatformAccountLifecycle", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001200_InstitutionalManagerAssignment", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001300_InstitutionalStaffDelegation", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001400_InstitutionalRoleProfiles", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001500_InstitutionalGovernanceRead", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001600_OrganizationUnitManagement", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001700_OrganizationWorkforceManagement", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001800_InstitutionalApprovalWorkflow", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261227001900_ApprovalMonitoring", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261228002000_ExecutiveLeadership", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261228002100_GovernanceDecisionRegister", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261228002200_GovernanceRevisionLinks", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261228002300_GovernanceRevisionReadModel", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261228002400_GovernanceRevisionPreparation", await db.Database.GetAppliedMigrationsAsync());
            await VerifyIdentityConstraints(connection);
            await VerifyRuntimePrivileges(connection);
            await VerifyGovernanceRevisionPersistence(connection);
            Assert.Contains("20261203000300_AuditAppendOnly", await db.Database.GetAppliedMigrationsAsync());
            await new EfPersonRepository(db, new ActorContext()).AddAsync(person, default);
        }
        await using (var db = new MsalawiDbContext(options, new TenantContext(b)))
        {
            var repository = new EfPersonRepository(db, new ActorContext());
            Assert.Null(await repository.GetAsync(person.Id, default));
            Assert.Empty(await db.People.ToListAsync());
            Assert.Empty(await db.AuditEvents.ToListAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => repository.AddAsync(person, default));
        }
        await using (var db = new MsalawiDbContext(options, new TenantContext(a)))
        {
            Assert.NotNull(await new EfPersonRepository(db, new ActorContext()).GetAsync(person.Id, default));
            var audit = await db.AuditEvents.SingleAsync();
            Assert.Equal(person.Id.ToString(), audit.ResourceId);
            Assert.Equal("integration-test-actor", audit.ActorId);
            await using var sql = new NpgsqlConnection(connection);
            await sql.OpenAsync();
            await using var command = new NpgsqlCommand("DELETE FROM audit_events WHERE \"TenantId\" = @tenant", sql);
            command.Parameters.AddWithValue("tenant", a.Value);
            var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("55000", denied.SqlState);
            db.AuditEvents.Remove(audit);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    private static async Task VerifyRuntimePrivileges(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db, transaction);
            await command.ExecuteNonQueryAsync();
        }
        await Execute("CREATE ROLE msalawi_runtime NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT");
        await Execute("""
            GRANT USAGE ON SCHEMA public TO msalawi_runtime;
            GRANT SELECT, INSERT ON public.people, public.audit_events TO msalawi_runtime;
            GRANT SELECT ON public.organizations, public.user_accounts,
                public.organization_memberships, public.tenant_roles,
                public.role_permissions, public.role_assignments TO msalawi_runtime;
            GRANT SELECT ON public.organization_units, public.job_titles, public.positions TO msalawi_runtime;
            GRANT SELECT ON public.platform_permission_grants TO msalawi_runtime;
            SET LOCAL ROLE msalawi_runtime;
            """);
        await using var check = new NpgsqlCommand("""
            SELECT has_table_privilege(current_user, 'public.audit_events', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.audit_events', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.audit_events', 'DELETE')
                AND NOT has_table_privilege(current_user, 'public.audit_events', 'TRUNCATE')
                AND has_table_privilege(current_user, 'public.people', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.role_assignments', 'INSERT')
                AND has_table_privilege(current_user, 'public.organization_units', 'SELECT')
                AND has_table_privilege(current_user, 'public.job_titles', 'SELECT')
                AND has_table_privilege(current_user, 'public.positions', 'SELECT')
                AND NOT has_table_privilege(current_user, 'public.organization_units', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.job_titles', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.job_titles', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.job_titles', 'DELETE')
                AND NOT has_table_privilege(current_user, 'public.positions', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.positions', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.positions', 'DELETE')
                AND has_table_privilege(current_user, 'public.platform_permission_grants', 'SELECT')
                AND NOT has_table_privilege(current_user, 'public.platform_permission_grants', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.platform_permission_grants', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.platform_permission_grants', 'DELETE')
                AND NOT has_table_privilege(current_user, 'public.organization_governance_revision_links', 'SELECT')
                AND NOT has_table_privilege(current_user, 'public.organization_governance_revision_links', 'INSERT')
                AND NOT has_table_privilege(current_user, 'public.organization_governance_revision_links', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'public.organization_governance_revision_links', 'DELETE')
                AND NOT has_function_privilege(current_user, 'public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid)', 'EXECUTE')
                AND NOT has_function_privilege(current_user, 'public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid)', 'EXECUTE')
            """, db, transaction);
        Assert.True(await check.ExecuteScalarAsync() is true);
        await Execute("SAVEPOINT denied_write");
        var denied = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("DELETE FROM public.audit_events WHERE false"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        await Execute("ROLLBACK TO SAVEPOINT denied_write");
        await Execute("SELECT id FROM public.job_titles LIMIT 1");
        await Execute("SELECT id FROM public.positions LIMIT 1");
        foreach (var statement in new[] {
            "UPDATE public.job_titles SET active=false WHERE false",
            "DELETE FROM public.positions WHERE false",
            "UPDATE public.organization_units SET active=false WHERE false" })
        {
            await Execute("SAVEPOINT denied_directory_write");
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => Execute(statement));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, rejected.SqlState);
            await Execute("ROLLBACK TO SAVEPOINT denied_directory_write");
            await Execute("RELEASE SAVEPOINT denied_directory_write");
        }
        await transaction.RollbackAsync();
    }

    private static async Task VerifyIdentityConstraints(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var user = Guid.NewGuid();
        var role = Guid.NewGuid();
        async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            command.Parameters.AddWithValue("a", a);
            command.Parameters.AddWithValue("b", b);
            command.Parameters.AddWithValue("u", user);
            command.Parameters.AddWithValue("r", role);
            await command.ExecuteNonQueryAsync();
        }
        await Execute("INSERT INTO organizations (id,name_ar,name_en) VALUES (@a,'أ','A'),(@b,'ب','B')");
        await Execute("INSERT INTO organization_units (tenant_id,id,code,name_ar,name_en,unit_type) VALUES (@a,@r,'HQ','الإدارة','Head Office','department')");
        var invalidParent = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO organization_units (tenant_id,id,parent_id,code,name_ar,name_en,unit_type) VALUES (@b,@u,@r,'BR','فرع','Branch','branch')"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, invalidParent.SqlState);
        await Execute("INSERT INTO organization_units (tenant_id,id,parent_id,code,name_ar,name_en,unit_type) VALUES (@a,@u,@r,'BR','فرع','Branch','branch')");
        var cycle = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("UPDATE organization_units SET parent_id=@u WHERE tenant_id=@a AND id=@r"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, cycle.SqlState);
        await Execute("DELETE FROM organization_units WHERE tenant_id=@a AND id=@u");
        await Execute("INSERT INTO organization_units (tenant_id,id,code,name_ar,name_en,unit_type) VALUES (@b,@r,'HQ','الإدارة','Head Office','department')");
        await Execute("INSERT INTO job_titles (tenant_id,id,code,name_ar,name_en) VALUES (@a,@u,'DIRECTOR','مدير','Director')");
        await Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@a,@u,@r,@u,'P01')");
        var foreignTitle = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@b,@u,@r,@u,'P01')"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, foreignTitle.SqlState);
        await Execute("INSERT INTO job_titles (tenant_id,id,code,name_ar,name_en) VALUES (@b,@r,'DIRECTOR','مدير','Director')");
        var foreignUnit = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@b,@u,@u,@r,'P01')"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, foreignUnit.SqlState);
        await Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@b,@u,@r,@r,'P01')");
        var duplicateTitleCode = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO job_titles (tenant_id,id,code,name_ar,name_en) VALUES (@a,@r,'DIRECTOR','مدير','Director')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicateTitleCode.SqlState);
        var duplicatePositionCode = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@a,@r,@r,@u,'P01')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicatePositionCode.SqlState);
        await Execute("INSERT INTO positions (tenant_id,id,unit_id,job_title_id,code) VALUES (@a,@r,@r,@u,'P02')");
        await Execute("INSERT INTO user_accounts (id,issuer,subject) VALUES (@u,'test-issuer',CAST(@u AS text))");
        await Execute("INSERT INTO platform_permission_grants (user_id,permission) VALUES (@u,'platform.organizations.read')");
        await Execute("INSERT INTO platform_permission_grants (user_id,permission) VALUES (@u,'platform.organizations.create'),(@u,'platform.organizations.update')");
        await Execute("INSERT INTO platform_audit_events (id,actor_id,organization_id,action) VALUES (@r,@u,@a,'platform.organization.created')");
        var immutablePlatformAudit = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("DELETE FROM platform_audit_events WHERE id=@r"));
        Assert.Equal("55000", immutablePlatformAudit.SqlState);
        var invalidPlatformPermission = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO platform_permission_grants (user_id,permission) VALUES (@u,'*')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, invalidPlatformPermission.SqlState);
        var missingPlatformUser = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO platform_permission_grants (user_id,permission) VALUES (@r,'platform.organizations.read')"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, missingPlatformUser.SqlState);
        await Execute("INSERT INTO organization_memberships (tenant_id,user_id) VALUES (@a,@u),(@b,@u)");
        await Execute("INSERT INTO tenant_roles (tenant_id,id,name) VALUES (@a,@r,'Reader')");
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'people.read')");
        await Execute("INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES (@a,@u,@r)");
        var crossTenant = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO role_assignments (tenant_id,user_id,role_id) VALUES (@b,@u,@r)"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, crossTenant.SqlState);
        var wildcard = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'*')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, wildcard.SqlState);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute("INSERT INTO user_accounts (id,issuer,subject) VALUES (@r,'test-issuer',CAST(@u AS text))"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        await using var dataSource = NpgsqlDataSource.Create(connection);
        var lookup = new PostgresPermissionLookup(dataSource);
        var identity = new VerifiedIdentity("test-issuer", user.ToString());
        var platformWriter = new PlatformOrganizationWriter(dataSource);
        Assert.Null(await platformWriter.CreateAsync(new VerifiedIdentity("wrong-issuer", user.ToString()), "اختبار", "Test", default));
        await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.organizations.create'");
        Assert.Null(await platformWriter.CreateAsync(identity, "اختبار", "Test", default));
        await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.organizations.create'");
        var newOrganization = await platformWriter.CreateAsync(identity, "مؤسسة اختبار", "Test organization", default);
        Assert.NotNull(newOrganization);
        await using (var platformAudit = new NpgsqlCommand("""
            SELECT count(*) FROM platform_audit_events
            WHERE organization_id=@org AND actor_id=@actor AND action='platform.organization.created'
            """, db))
        {
            platformAudit.Parameters.AddWithValue("org", newOrganization.Value);
            platformAudit.Parameters.AddWithValue("actor", user);
            Assert.Equal(1L, (long)(await platformAudit.ExecuteScalarAsync())!);
        }
        Assert.False(await platformWriter.UpdateAsync(new VerifiedIdentity("wrong-issuer", user.ToString()), newOrganization.Value, "تعديل", "Changed", default));
        await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u AND permission='platform.organizations.update'");
        Assert.False(await platformWriter.UpdateAsync(identity, newOrganization.Value, "تعديل", "Changed", default));
        await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u AND permission='platform.organizations.update'");
        Assert.False(await platformWriter.UpdateAsync(identity, Guid.NewGuid(), "تعديل", "Changed", default));
        Assert.True(await platformWriter.UpdateAsync(identity, newOrganization.Value, "مؤسسة محدثة", "Updated organization", default));
        await using (var updateAudit = new NpgsqlCommand("""
            SELECT count(*) FROM platform_audit_events
            WHERE organization_id=@org AND actor_id=@actor AND action='platform.organization.updated'
            """, db))
        {
            updateAudit.Parameters.AddWithValue("org", newOrganization.Value);
            updateAudit.Parameters.AddWithValue("actor", user);
            Assert.Equal(1L, (long)(await updateAudit.ExecuteScalarAsync())!);
        }
        // Force an audit insert failure and verify both writes are rolled back.
        await Execute("""
            CREATE FUNCTION test_reject_platform_audit() RETURNS trigger LANGUAGE plpgsql AS $audit$
            BEGIN RAISE EXCEPTION 'Injected platform audit failure' USING ERRCODE = '55000'; END;
            $audit$;
            CREATE TRIGGER test_platform_audit_failure BEFORE INSERT ON platform_audit_events
            FOR EACH ROW EXECUTE FUNCTION test_reject_platform_audit();
            """);
        try
        {
            var failedCreate = await Assert.ThrowsAsync<PostgresException>(() =>
                platformWriter.CreateAsync(identity, "اختبار التراجع", "Rollback test organization", default));
            Assert.Equal("55000", failedCreate.SqlState);
            var failedUpdate = await Assert.ThrowsAsync<PostgresException>(() =>
                platformWriter.UpdateAsync(identity, newOrganization.Value, "اختبار التراجع", "Rollback test organization", default));
            Assert.Equal("55000", failedUpdate.SqlState);
            await using var rollbackCheck = new NpgsqlCommand(
                "SELECT count(*) FROM organizations WHERE name_en='Rollback test organization'", db);
            Assert.Equal(0L, (long)(await rollbackCheck.ExecuteScalarAsync())!);
        }
        finally
        {
            await Execute("DROP TRIGGER test_platform_audit_failure ON platform_audit_events; DROP FUNCTION test_reject_platform_audit();");
        }
        var platformDirectory = new PlatformOrganizationDirectory(dataSource);
        var platformOrganizations = (await platformDirectory.ListAsync(identity, default))!;
        Assert.Contains(platformOrganizations, x => x.Id == a);
        Assert.Contains(platformOrganizations, x => x.Id == b);
        Assert.Contains(platformOrganizations, x => x.Id == newOrganization.Value && x.NameEn == "Updated organization");
        Assert.Null(await platformDirectory.ListAsync(new VerifiedIdentity("wrong-issuer", user.ToString()), default));
        await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u");
        Assert.Null(await platformDirectory.ListAsync(identity, default));
        await Execute("UPDATE platform_permission_grants SET active=true WHERE user_id=@u");
        await Execute("UPDATE user_accounts SET suspended=true WHERE id=@u");
        Assert.Null(await platformDirectory.ListAsync(identity, default));
        await Execute("UPDATE user_accounts SET suspended=false WHERE id=@u");
        await Execute("UPDATE platform_permission_grants SET active=false WHERE user_id=@u");
        Assert.True(await lookup.AllowsAsync(identity, TenantId.From(a), "people.read", default));
        Assert.False(await lookup.AllowsAsync(identity, TenantId.From(b), "people.read", default));
        Assert.False(await lookup.AllowsAsync(identity, TenantId.From(a), "people.create", default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.read')");
        var directory = new OrganizationDirectory(dataSource);
        var organization = Assert.Single(await directory.ListAsync(identity, default));
        Assert.Equal(a, organization.Id);
        Assert.Equal("A", organization.NameEn);
        var units = new OrganizationUnitDirectory(dataSource);
        Assert.Null(await units.ListAsync(identity, TenantId.From(a), default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.units.read')");
        var unit = Assert.Single((await units.ListAsync(identity, TenantId.From(a), default))!);
        Assert.Equal("HQ", unit.Code);
        Assert.Null(await units.ListAsync(identity, TenantId.From(b), default));
        var titles = new JobTitleDirectory(dataSource);
        Assert.Null(await titles.ListAsync(identity, TenantId.From(a), default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.job_titles.read')");
        var title = Assert.Single((await titles.ListAsync(identity, TenantId.From(a), default))!);
        Assert.Equal(user, title.Id);
        Assert.Equal("Director", title.NameEn);
        Assert.Equal("مدير", title.NameAr);
        Assert.Null(await titles.ListAsync(identity, TenantId.From(b), default));
        var positions = new PositionDirectory(dataSource);
        Assert.Null(await positions.ListAsync(identity, TenantId.From(a), default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.positions.read')");
        var positionList = (await positions.ListAsync(identity, TenantId.From(a), default))!;
        Assert.Equal(2, positionList.Count);
        Assert.All(positionList, p => Assert.Equal("Director", p.TitleEn));
        Assert.Null(await positions.ListAsync(identity, TenantId.From(b), default));
        var writer = new OrganizationUnitWriter(dataSource);
        var input = new CreateOrganizationUnit(role, "OPS", "العمليات", "Operations", "department");
        Assert.Null(await writer.CreateAsync(identity, TenantId.From(a), input, default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.units.create')");
        Assert.Null(await writer.CreateAsync(identity, TenantId.From(b), input, default));
        var created = await writer.CreateAsync(identity, TenantId.From(a), input, default);
        Assert.NotNull(created);
        Assert.Contains((await units.ListAsync(identity, TenantId.From(a), default))!,
            x => x.Id == created.Value && x.ParentId == role && x.Code == "OPS");
        await using (var audit = new NpgsqlCommand("""
            SELECT count(*) FROM audit_events
            WHERE "TenantId"=@tenant AND "ResourceId"=@resource
              AND "ActorId"=@actor AND "Action"='organization.unit.created'
            """, db))
        {
            audit.Parameters.AddWithValue("tenant", a);
            audit.Parameters.AddWithValue("resource", created.Value.ToString());
            audit.Parameters.AddWithValue("actor", user.ToString());
            Assert.Equal(1L, (long)(await audit.ExecuteScalarAsync())!);
        }
        var duplicateUnit = await Assert.ThrowsAsync<PostgresException>(() =>
            writer.CreateAsync(identity, TenantId.From(a), input, default));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicateUnit.SqlState);
        // Force audit insertion to fail and verify that the unit is not persisted.
        await Execute("""
            CREATE FUNCTION test_reject_unit_audit() RETURNS trigger LANGUAGE plpgsql AS $audit_test$
            BEGIN
                IF NEW."Action" = 'organization.unit.created' THEN
                    RAISE EXCEPTION 'Injected audit failure' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $audit_test$;
            CREATE TRIGGER test_reject_unit_audit BEFORE INSERT ON audit_events
                FOR EACH ROW EXECUTE FUNCTION test_reject_unit_audit();
            """);
        try
        {
            var auditFailure = await Assert.ThrowsAsync<PostgresException>(() =>
                writer.CreateAsync(identity, TenantId.From(a), input with { Code = "ROLLBACK" }, default));
            Assert.Equal(PostgresErrorCodes.CheckViolation, auditFailure.SqlState);
            Assert.DoesNotContain((await units.ListAsync(identity, TenantId.From(a), default))!,
                x => x.Code == "ROLLBACK");
        }
        finally
        {
            await Execute("DROP TRIGGER test_reject_unit_audit ON audit_events; DROP FUNCTION test_reject_unit_audit();");
        }
        var update = new UpdateOrganizationUnit(null, "OPS", "العمليات", "Operations", "department", false);
        Assert.False(await writer.UpdateAsync(identity, TenantId.From(a), created.Value, update, default));
        await Execute("INSERT INTO role_permissions (tenant_id,role_id,permission) VALUES (@a,@r,'organization.units.update')");
        Assert.False(await writer.UpdateAsync(identity, TenantId.From(b), created.Value, update, default));
        Assert.False(await writer.UpdateAsync(identity, TenantId.From(a), Guid.NewGuid(), update, default));
        var cycleUpdate = await Assert.ThrowsAsync<PostgresException>(() =>
            writer.UpdateAsync(identity, TenantId.From(a), role,
                new UpdateOrganizationUnit(created.Value, "HQ", "الإدارة", "Head Office", "department", true), default));
        Assert.Equal(PostgresErrorCodes.CheckViolation, cycleUpdate.SqlState);
        Assert.True(await writer.UpdateAsync(identity, TenantId.From(a), created.Value, update, default));
        var updated = Assert.Single((await units.ListAsync(identity, TenantId.From(a), default))!,
            x => x.Id == created.Value);
        Assert.Null(updated.ParentId);
        Assert.False(updated.Active);
        await using (var auditUpdate = new NpgsqlCommand("""
            SELECT count(*) FROM audit_events
            WHERE "TenantId"=@tenant AND "ResourceId"=@resource
              AND "ActorId"=@actor AND "Action"='organization.unit.updated'
            """, db))
        {
            auditUpdate.Parameters.AddWithValue("tenant", a);
            auditUpdate.Parameters.AddWithValue("resource", created.Value.ToString());
            auditUpdate.Parameters.AddWithValue("actor", user.ToString());
            Assert.Equal(1L, (long)(await auditUpdate.ExecuteScalarAsync())!);
        }
        // Internal tenant unit writes must also fail for disabled organizations.
        // They remain unexposed and the runtime login has no direct unit write grants.
        await Execute("UPDATE organizations SET active=false WHERE id=@a");
        Assert.False(await lookup.AllowsAsync(identity, TenantId.From(a), "people.read", default));
        Assert.Null(await writer.CreateAsync(identity, TenantId.From(a), input with { Code = "INACTIVE" }, default));
        Assert.False(await writer.UpdateAsync(identity, TenantId.From(a), created.Value, update with { Active = true }, default));
        await Execute("UPDATE organizations SET active=true WHERE id=@a");
        Assert.True(await lookup.AllowsAsync(identity, TenantId.From(a), "people.read", default));
        Assert.False(Assert.Single((await units.ListAsync(identity, TenantId.From(a), default))!,
            x => x.Id == created.Value).Active);
        await Execute("UPDATE role_assignments SET active=false WHERE tenant_id=@a AND user_id=@u AND role_id=@r");
        Assert.Null(await positions.ListAsync(identity, TenantId.From(a), default));
        Assert.Null(await titles.ListAsync(identity, TenantId.From(a), default));
        Assert.False(await lookup.AllowsAsync(identity, TenantId.From(a), "people.read", default));
        Assert.Empty(await directory.ListAsync(identity, default));
        Assert.Null(await units.ListAsync(identity, TenantId.From(a), default));
        Assert.Null(await writer.CreateAsync(identity, TenantId.From(a), input with { Code = "REVOKED" }, default));
        Assert.False(await writer.UpdateAsync(identity, TenantId.From(a), created.Value, update with { Active = true }, default));
    }
}
