using Sailfold.Lens.Wellness.Models;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Wellness;

/// <summary>
/// The Digital Wellness Lens's tables in the <c>wellness</c> schema (ADR-0021). The schema and its row-level security are written by
/// hand in the migrations, so the tables are excluded from EF Core's model diff.
/// </summary>
/// <param name="options">The context options.</param>
public sealed class WellnessDbContext(DbContextOptions<WellnessDbContext> options) : DbContext(options)
{
    /// <summary>The PostgreSQL schema.</summary>
    public const string Schema = "wellness";

    /// <summary>Gets the registered devices.</summary>
    public DbSet<UsageDevice> Devices => Set<UsageDevice>();

    /// <summary>Gets the per-day totals.</summary>
    public DbSet<UsageDay> Days => Set<UsageDay>();

    /// <summary>Gets the per-app daily totals.</summary>
    public DbSet<AppUsage> Apps => Set<AppUsage>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UsageDevice>(e =>
        {
            e.ToTable("usage_device", Schema, t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
        });
        modelBuilder.Entity<UsageDay>(e =>
        {
            e.ToTable("usage_day", Schema, t => t.ExcludeFromMigrations());
            // Orders a new device ahead of its days when both are saved together.
            e.HasOne<UsageDevice>().WithMany().HasForeignKey(x => x.DeviceId);
            e.HasKey(x => new { x.DeviceId, x.Date });
            e.HasMany(x => x.Apps).WithOne().HasForeignKey(x => new { x.DeviceId, x.Date });
        });
        modelBuilder.Entity<AppUsage>(e =>
        {
            e.ToTable("usage_app", Schema, t => t.ExcludeFromMigrations());
            e.HasKey(x => new
            {
                x.DeviceId,
                x.Date,
                x.Package,
            });
        });
        DatabaseNaming.Apply(modelBuilder);
    }
}
