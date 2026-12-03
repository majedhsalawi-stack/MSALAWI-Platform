using Microsoft.EntityFrameworkCore;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class MsalawiDbContext(DbContextOptions<MsalawiDbContext> options, ITenantContext tenantContext) : DbContext(options)
{
    public DbSet<Person> People => Set<Person>();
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
    }

    private void ValidateWrites()
    {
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
