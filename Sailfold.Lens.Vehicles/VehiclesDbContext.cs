using Sailfold.Data;
using Sailfold.Lens.Vehicles.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sailfold.Lens.Vehicles;

/// <summary>The Vehicles Lens tables, in the <c>vehicles</c> schema.</summary>
/// <param name="options">The context options.</param>
public sealed class VehiclesDbContext(DbContextOptions<VehiclesDbContext> options)
    : DbContext(options)
{
    /// <summary>The database schema owned by this context.</summary>
    public const string Schema = "vehicles";

    /// <summary>Gets the vehicles.</summary>
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    /// <summary>Gets the driver associations.</summary>
    public DbSet<VehicleDriver> Drivers => Set<VehicleDriver>();

    /// <summary>Gets the odometer readings.</summary>
    public DbSet<OdometerReading> OdometerReadings => Set<OdometerReading>();

    /// <summary>Gets the service records.</summary>
    public DbSet<ServiceRecord> ServiceRecords => Set<ServiceRecord>();

    /// <summary>Gets the renewals.</summary>
    public DbSet<Renewal> Renewals => Set<Renewal>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        // core tables belong to CoreDbContext's migrations; mapped here only for references.
        CoreModel.Configure(b, excludeFromMigrations: true);

        b.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicle", Schema);
            e.HasKey(x => x.Id);
            Household(e.Property(x => x.HouseholdId));
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.NameKey).IsRequired().HasMaxLength(100);
            e.Property(x => x.Make).HasMaxLength(100);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.DistanceUnit).IsRequired().HasMaxLength(2);
            e.HasIndex(x => new { x.OwnerPersonId, x.NameKey }).IsUnique();
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.OwnerPersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<VehicleDriver>(e =>
        {
            e.ToTable("vehicle_driver", Schema);
            e.HasKey(x => new { x.VehicleId, x.PersonId });
            Household(e.Property(x => x.HouseholdId));
            e.HasIndex(x => x.PersonId);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.PersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OdometerReading>(e =>
        {
            Record(e, "odometer_reading");
            e.Property(x => x.Confidence).IsRequired().HasMaxLength(20);
            e.Property(x => x.CorrectionReason).HasMaxLength(500);
            e.HasIndex(x => new
                {
                    x.VehicleId,
                    x.ReadOn,
                    x.Value,
                })
                .IsUnique()
                .HasFilter("\"SupersededAt\" IS NULL");
            e.HasIndex(x => x.CorrectsId).IsUnique();
        });

        b.Entity<ServiceRecord>(e =>
        {
            Record(e, "service_record");
            e.Property(x => x.Category).IsRequired().HasMaxLength(30);
            e.Property(x => x.Description).IsRequired().HasMaxLength(500);
            e.Property(x => x.DescriptionKey).IsRequired().HasMaxLength(500);
            e.Property(x => x.Cost).HasPrecision(12, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Vendor).HasMaxLength(200);
            e.Property(x => x.NextDueBasis).HasMaxLength(20);
            e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasIndex(x => new
                {
                    x.VehicleId,
                    x.PerformedOn,
                    x.Category,
                    x.DescriptionKey,
                })
                .IsUnique()
                .HasFilter("\"VoidedAt\" IS NULL");
        });

        b.Entity<Renewal>(e =>
        {
            Record(e, "renewal");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ClosedAs).HasMaxLength(20);
            e.HasIndex(x => new
                {
                    x.VehicleId,
                    x.Kind,
                    x.DueOn,
                })
                .IsUnique()
                .HasFilter("\"ClosedAs\" IS DISTINCT FROM 'cancelled'");
        });
    }

    private static void Household(PropertyBuilder<Guid> property) =>
        property.ValueGeneratedOnAdd().HasDefaultValueSql("core.current_household_id()");

    private static void Record<T>(EntityTypeBuilder<T> e, string table)
        where T : VehicleRecord
    {
        e.ToTable(table, Schema);
        e.HasKey(x => x.Id);
        Household(e.Property(x => x.HouseholdId));
        e.Property(x => x.Source).IsRequired().HasMaxLength(20);
        e.HasOne<Vehicle>()
            .WithMany()
            .HasForeignKey(x => x.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Design-time factory for <c>dotnet ef</c>.</summary>
public sealed class VehiclesDesignTimeFactory : IDesignTimeDbContextFactory<VehiclesDbContext>
{
    /// <inheritdoc />
    public VehiclesDbContext CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<VehiclesDbContext>().UseSailfoldPostgres(
            DatabaseConfig.DesignTimeConnectionString(),
            VehiclesDbContext.Schema
        );
        return new VehiclesDbContext(o.Options);
    }
}
