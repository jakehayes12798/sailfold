using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Sailfold.Data;
using Sailfold.Lens.Bills.Models;

namespace Sailfold.Lens.Bills;

/// <summary>
/// The Bills Lens's table in the <c>bills</c> schema. <see cref="Services.BillHistory">BillHistory</see> reads and writes it with
/// its own SQL; this context owns its shape and migrations.
/// </summary>
/// <param name="options">The context options.</param>
public sealed class BillsDbContext(DbContextOptions<BillsDbContext> options) : DbContext(options)
{
    /// <summary>The PostgreSQL schema.</summary>
    public const string Schema = "bills";

    /// <summary>Gets the stored bills.</summary>
    public DbSet<BillObservation> Observations => Set<BillObservation>();

    /// <summary>Points options at a database, keeping the migration history in the <c>bills</c> schema.</summary>
    /// <param name="options">The options to configure.</param>
    /// <param name="database">The data source to connect with.</param>
    /// <returns>The same options, for chaining.</returns>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, NpgsqlDataSource database) =>
        options.UseNpgsql(database, o => o.MigrationsHistoryTable("__ef_migrations_history", Schema));

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BillObservation>(e =>
        {
            e.ToTable("observations", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            // A bill with no due date is still one bill, so two missing dates count as equal.
            e.HasIndex(x => new { x.Source, x.Amount, x.DueDate }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.UpdatedAt, x.Id }).IsDescending();
            e.HasIndex(x => new { x.Source, x.UpdatedAt, x.Id }).IsDescending(false, true, true);
        });
        DatabaseNaming.Apply(modelBuilder);
    }
}

/// <summary>Creates the context for <c>dotnet ef</c>.</summary>
public sealed class BillsDesignTimeFactory : IDesignTimeDbContextFactory<BillsDbContext>
{
    /// <summary>Creates a context on the design-time connection.</summary>
    /// <param name="args">The tool's arguments, which are not used.</param>
    /// <returns>The context.</returns>
    public BillsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<BillsDbContext>();
        options.UseSailfoldPostgres(DatabaseConfig.DesignTimeConnectionString(), BillsDbContext.Schema);
        return new BillsDbContext(options.Options);
    }
}
