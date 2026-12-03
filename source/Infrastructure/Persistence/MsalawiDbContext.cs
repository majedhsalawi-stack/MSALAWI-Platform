using Microsoft.EntityFrameworkCore;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared;
using MSALAWI.Shared.Auditing;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class MsalawiDbContext(DbContextOptions<MsalawiDbContext> options, ITenantContext tenantContext) : DbContext(options)
{
    public DbSet<Person> People => Set<Person>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public TenantId CurrentTenant => TenantId.From(tenantContext.RequireTenant().Value);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var person = modelBuilder.Entity<Person>();
        person.ToTable("people");
        person.HasKey(x => new { x.TenantId, x.Id });
        person.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new EntityId(value))
            .ValueGeneratedNever();
        person.Property(x => x.TenantId)
            .HasConversion(id => id.Value, value => new TenantId(value))
            .ValueGeneratedNever();
        person.Property(x => x.FullName).HasMaxLength(250).IsRequired();
        person.Property(x => x.Email).HasMaxLength(320);
        person.HasIndex(x => new { x.TenantId, x.Email });
        person.HasQueryFilter(x => x.TenantId == CurrentTenant);

        var audit = modelBuilder.Entity<AuditEvent>();
        audit.ToTable("audit_events");
        audit.HasKey(x => new { x.TenantId, x.Id });
        audit.Property(x => x.Id).ValueGeneratedNever();
        audit.Property(x => x.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        audit.Property(x => x.Action).HasMaxLength(100).IsRequired();
        audit.Property(x => x.ResourceType).HasMaxLength(100).IsRequired();
        audit.Property(x => x.ResourceId).HasMaxLength(200).IsRequired();
        audit.Property(x => x.ActorId).HasMaxLength(200).IsRequired();
        audit.Property(x => x.CorrelationId).HasMaxLength(200);
        audit.HasIndex(x => new { x.TenantId, x.OccurredAtUtc });
        audit.HasQueryFilter(x => x.TenantId == CurrentTenant);
    }

    private void ValidateWrites()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEvent>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Audit events are append-only.");
            if (entry.State == EntityState.Added && entry.Entity.TenantId != CurrentTenant)
                throw new UnauthorizedAccessException("Cross-tenant audit write denied.");
        }
        foreach (var entry in ChangeTracker.Entries<Person>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                if (entry.Entity.TenantId != CurrentTenant ||
                    (entry.State != EntityState.Added && entry.Property(x => x.TenantId).OriginalValue != CurrentTenant))
                    throw new UnauthorizedAccessException("Cross-tenant write denied.");
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
