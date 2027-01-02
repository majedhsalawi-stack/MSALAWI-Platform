using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
public sealed class MsalawiDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.0")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);
        modelBuilder.UseIdentityByDefaultColumns();

        modelBuilder.Entity("MSALAWI.Domain.IdentityPerson.Person", b =>
        {
            b.Property<Guid>("TenantId").ValueGeneratedNever().HasColumnType("uuid");
            b.Property<Guid>("Id").ValueGeneratedNever().HasColumnType("uuid");
            b.Property<string>("FullName").IsRequired().HasMaxLength(250).HasColumnType("character varying(250)");
            b.Property<string>("Email").HasMaxLength(320).HasColumnType("character varying(320)");
            b.HasKey("TenantId", "Id");
            b.HasIndex("TenantId", "Email");
            b.ToTable("people");
        });

        modelBuilder.Entity("MSALAWI.Shared.Auditing.AuditEvent", b =>
        {
            b.Property<Guid>("TenantId").HasColumnType("uuid");
            b.Property<Guid>("Id").ValueGeneratedNever().HasColumnType("uuid");
            b.Property<string>("Action").IsRequired().HasMaxLength(100).HasColumnType("character varying(100)");
            b.Property<string>("ResourceType").IsRequired().HasMaxLength(100).HasColumnType("character varying(100)");
            b.Property<string>("ResourceId").IsRequired().HasMaxLength(200).HasColumnType("character varying(200)");
            b.Property<string>("ActorId").IsRequired().HasMaxLength(200).HasColumnType("character varying(200)");
            b.Property<string>("CorrelationId").HasMaxLength(200).HasColumnType("character varying(200)");
            b.Property<DateTimeOffset>("OccurredAtUtc").HasColumnType("timestamp with time zone");
            b.HasKey("TenantId", "Id");
            b.HasIndex("TenantId", "OccurredAtUtc");
            b.ToTable("audit_events");
        });
    }
}
