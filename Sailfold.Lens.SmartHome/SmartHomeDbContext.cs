using Sailfold.Data;
using Sailfold.Lens.SmartHome.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sailfold.Lens.SmartHome;

/// <summary>The Smart Home Lens's own schema (ADR-0002, ADR-0023). The core tables are mapped only for references.</summary>
/// <param name="options">The context options.</param>
public class SmartHomeDbContext(DbContextOptions<SmartHomeDbContext> options) : DbContext(options)
{
    /// <summary>The PostgreSQL schema.</summary>
    public const string Schema = "smarthome";

    /// <summary>Home Assistant connections.</summary>
    public DbSet<SmartHomeConnection> Connections => Set<SmartHomeConnection>();

    /// <summary>Allowlisted entities.</summary>
    public DbSet<SmartHomeEntity> Entities => Set<SmartHomeEntity>();

    /// <summary>State history.</summary>
    public DbSet<SmartHomeStateChange> States => Set<SmartHomeStateChange>();

    /// <summary>Sync history.</summary>
    public DbSet<SmartHomeSyncRun> SyncRuns => Set<SmartHomeSyncRun>();

    /// <summary>The control log.</summary>
    public DbSet<SmartHomeControlEvent> ControlEvents => Set<SmartHomeControlEvent>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        // core tables belong to CoreDbContext's migrations; mapped here only for references.
        CoreModel.Configure(b, excludeFromMigrations: true);

        b.Entity<SmartHomeConnection>(e =>
        {
            e.ToTable("connection", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Origin).IsRequired().HasMaxLength(300);
            e.Property(x => x.TokenSecretId).HasMaxLength(100);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.HubTimeZone).HasMaxLength(100);
            e.Property(x => x.HubVersion).HasMaxLength(50);
            e.Property(x => x.ConnectedBy).IsRequired().HasMaxLength(400);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasOne<Household>()
                .WithMany()
                .HasForeignKey(x => x.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);
            // One live hub per household.
            e.HasIndex(x => x.HouseholdId)
                .IsUnique()
                .HasFilter($"\"Status\" <> '{SmartHomeConnection.Disconnected}'");
        });

        b.Entity<SmartHomeEntity>(e =>
        {
            e.ToTable("entity", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.ExternalId).IsRequired().HasMaxLength(255);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.Domain).IsRequired().HasMaxLength(50);
            e.Property(x => x.State).HasMaxLength(255);
            e.Property(x => x.Attributes).HasColumnType("jsonb");
            e.HasOne<SmartHomeConnection>()
                .WithMany()
                .HasForeignKey(x => x.ConnectionId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ConnectionId, x.ExternalId }).IsUnique();
        });

        b.Entity<SmartHomeStateChange>(e =>
        {
            e.ToTable("state_change", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.State).IsRequired().HasMaxLength(255);
            e.Property(x => x.Attributes).IsRequired().HasColumnType("jsonb");
            e.HasOne<SmartHomeEntity>()
                .WithMany()
                .HasForeignKey(x => x.EntityId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SmartHomeSyncRun>()
                .WithMany()
                .HasForeignKey(x => x.SyncRunId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EntityId, x.SourceUpdatedAt }).IsUnique();
        });

        b.Entity<SmartHomeControlEvent>(e =>
        {
            // No foreign keys: the log outlives the entity and the person it names.
            e.ToTable("control_event", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.ExternalId).IsRequired().HasMaxLength(255);
            e.Property(x => x.Action).IsRequired().HasMaxLength(20);
            e.Property(x => x.Outcome).IsRequired().HasMaxLength(20);
            e.Property(x => x.Detail).HasMaxLength(1000);
            e.HasIndex(x => new { x.HouseholdId, x.At });
        });

        b.Entity<SmartHomeSyncRun>(e =>
        {
            e.ToTable("sync_run", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Actor).IsRequired().HasMaxLength(400);
            e.Property(x => x.Outcome).IsRequired().HasMaxLength(20);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasOne<SmartHomeConnection>()
                .WithMany()
                .HasForeignKey(x => x.ConnectionId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ConnectionId, x.StartedAt });
        });
    }
}

/// <summary>Design-time factory for <c>dotnet ef</c>; never contains a real secret.</summary>
public sealed class SmartHomeDesignTimeFactory : IDesignTimeDbContextFactory<SmartHomeDbContext>
{
    /// <inheritdoc />
    public SmartHomeDbContext CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<SmartHomeDbContext>().UseSailfoldPostgres(
            DatabaseConfig.DesignTimeConnectionString(),
            SmartHomeDbContext.Schema
        );
        return new SmartHomeDbContext(o.Options);
    }
}
