using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Auditing;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class PostgresPersistenceTests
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
        var options = new DbContextOptionsBuilder<MsalawiDbContext>().UseNpgsql(connection)
            // Temporary test-only exception until the initial model snapshot is generated.
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)).Options;
        var a = TenantId.New();
        var b = TenantId.New();
        var person = Person.Create(a, "Integration Person", null).Value!;
        await using (var db = new MsalawiDbContext(options, new TenantContext(a)))
        {
            // Explicit migration application on the disposable CI database.
            // Snapshot validation remains a separate gate until tooling is configured.
            await db.Database.MigrateAsync();
            Assert.Contains("20261203000100_InitialInstitutional", await db.Database.GetAppliedMigrationsAsync());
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
            db.AuditEvents.Remove(audit);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }
}
