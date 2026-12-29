using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sailfold.Lens.Finance;

/// <summary>The Finance Lens's tables in the <c>finance</c> schema, with read mappings of the shared tables they refer to.</summary>
public class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    /// <summary>The database schema that holds the Finance tables.</summary>
    public const string Schema = "finance";

    /// <summary>The household.</summary>
    public DbSet<Household> Households => Set<Household>();
    /// <summary>The people, pets and household that records are about.</summary>
    public DbSet<DataSubject> DataSubjects => Set<DataSubject>();
    /// <summary>Linked Plaid Items.</summary>
    public DbSet<PlaidItem> PlaidItems => Set<PlaidItem>();
    /// <summary>Bank and investment accounts.</summary>
    public DbSet<FinanceAccount> Accounts => Set<FinanceAccount>();
    /// <summary>Transaction versions.</summary>
    public DbSet<FinanceTransaction> Transactions => Set<FinanceTransaction>();

    /// <summary>Positions from the latest successful investment holdings snapshots.</summary>
    public DbSet<InvestmentHolding> Holdings => Set<InvestmentHolding>();

    /// <summary>Reviewed, user-supplied credit-report snapshots.</summary>
    public DbSet<CreditReport> CreditReports => Set<CreditReport>();

    /// <summary>Persistent liabilities grouped across reviewed snapshots.</summary>
    public DbSet<Liability> Liabilities => Set<Liability>();

    /// <summary>Reported account observations, including unresolved matches.</summary>
    public DbSet<LiabilityObservation> LiabilityObservations => Set<LiabilityObservation>();

    /// <summary>A person's decisions about recurring charges.</summary>
    public DbSet<RecurringDecision> RecurringDecisions => Set<RecurringDecision>();

    /// <summary>Transaction sync runs.</summary>
    public DbSet<IngestRun> IngestRuns => Set<IngestRun>();
    /// <summary>The history of changes to Finance records.</summary>
    public DbSet<FinanceChangeLogEntry> ChangeLog => Set<FinanceChangeLogEntry>();

    internal async Task<PlaidItem?> LockPlaidItemAsync(Guid itemId, CancellationToken ct)
    {
        var rows = await PlaidItems
            .FromSql($"""SELECT * FROM finance.plaid_item WHERE id = {itemId} FOR UPDATE""")
            .ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    /// <summary><inheritdoc/></summary>
    protected override void OnModelCreating(ModelBuilder b)
    {
        // core tables belong to CoreDbContext's migrations; mapped here only for references.
        CoreModel.Configure(b, excludeFromMigrations: true);

        b.Entity<PlaidItem>(e =>
        {
            e.ToTable("plaid_item", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.ItemId).IsRequired().HasMaxLength(100);
            e.Property(x => x.AccessTokenSecretId).IsRequired().HasMaxLength(100);
            e.Property(x => x.InstitutionName).IsRequired().HasMaxLength(200);
            e.Property(x => x.Status)
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue(PlaidItem.Active);
            e.Property(x => x.Cursor).HasMaxLength(2000);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ItemId).IsUnique();
        });

        b.Entity<FinanceAccount>(e =>
        {
            e.ToTable("account", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.PlaidAccountId).IsRequired().HasMaxLength(100);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.OfficialName).HasMaxLength(200);
            e.Property(x => x.Mask).HasMaxLength(20);
            e.Property(x => x.Type).IsRequired().HasMaxLength(50);
            e.Property(x => x.Subtype).HasMaxLength(50);
            e.Property(x => x.CurrentBalance).HasColumnType("numeric(18,2)");
            e.Property(x => x.AvailableBalance).HasColumnType("numeric(18,2)");
            e.Property(x => x.IsoCurrencyCode).HasMaxLength(10);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PlaidItem>()
                .WithMany()
                .HasForeignKey(x => x.PlaidItemId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.PlaidAccountId).IsUnique();
        });

        b.Entity<InvestmentHolding>(e =>
        {
            e.ToTable("investment_holding", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.PlaidSecurityId).IsRequired().HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Ticker).HasMaxLength(50);
            e.Property(x => x.SecurityType).HasMaxLength(50);
            e.Property(x => x.Quantity).HasColumnType("numeric(28,10)");
            e.Property(x => x.Price).HasColumnType("numeric(28,10)");
            e.Property(x => x.MarketValue).HasColumnType("numeric(18,2)");
            e.Property(x => x.IsoCurrencyCode).HasMaxLength(10);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinanceAccount>()
                .WithMany()
                .HasForeignKey(x => x.FinanceAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.FinanceAccountId, x.PlaidSecurityId }).IsUnique();
        });

        b.Entity<FinanceTransaction>(e =>
        {
            e.ToTable("transaction", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.PlaidTransactionId).IsRequired().HasMaxLength(100);
            e.Property(x => x.Amount).IsRequired().HasColumnType("numeric(18,2)");
            e.Property(x => x.IsoCurrencyCode).HasMaxLength(10);
            e.Property(x => x.MerchantName).HasMaxLength(200);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.CategoryPrimary).HasMaxLength(100);
            e.Property(x => x.CategoryDetailed).HasMaxLength(100);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinanceAccount>()
                .WithMany()
                .HasForeignKey(x => x.FinanceAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<IngestRun>()
                .WithMany()
                .HasForeignKey(x => x.IngestRunId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PlaidTransactionId, x.Version }).IsUnique();
            e.HasIndex(x => new
            {
                x.FinanceAccountId,
                x.IsCurrent,
                x.Date,
            });
        });

        b.Entity<CreditReport>(e =>
        {
            e.ToTable("credit_report", Schema);
            e.HasAlternateKey(x => new
            {
                x.Id,
                x.SubjectId,
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Bureau).IsRequired().HasMaxLength(20);
            e.Property(x => x.ContentHash).IsRequired().HasMaxLength(64);
            e.Property(x => x.SourcePdfSha256).HasMaxLength(64);
            e.Property(x => x.ExtractedPages).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.StructuredSections).IsRequired().HasColumnType("jsonb");
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SubjectId, x.ContentHash }).IsUnique();
            e.HasIndex(x => new { x.SubjectId, x.ReportDate });
        });

        b.Entity<Liability>(e =>
        {
            e.ToTable("liability", Schema);
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new
            {
                x.Id,
                x.SubjectId,
            });
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LiabilityObservation>(e =>
        {
            e.ToTable("liability_observation", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.CreditorKey).HasMaxLength(200);
            e.Property(x => x.Values)
                .HasColumnType("jsonb")
                .HasConversion(
                    values => JsonSerializer.Serialize(values, (JsonSerializerOptions?)null),
                    json =>
                        JsonSerializer.Deserialize<ReportedLiability>(
                            json,
                            (JsonSerializerOptions?)null
                        )!
                );
            e.HasOne(x => x.Report)
                .WithMany()
                .HasForeignKey(x => new
                {
                    x.CreditReportId,
                    x.SubjectId,
                })
                .HasPrincipalKey(x => new
                {
                    x.Id,
                    x.SubjectId,
                })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Liability>()
                .WithMany()
                .HasForeignKey(x => new
                {
                    x.LiabilityId,
                    x.SubjectId,
                })
                .HasPrincipalKey(x => new
                {
                    x.Id,
                    x.SubjectId,
                })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.SubjectId);
            e.HasIndex(x => new { x.CreditReportId, x.SourcePosition }).IsUnique();
            e.HasIndex(x => new { x.CreditReportId, x.LiabilityId }).IsUnique();
        });

        b.Entity<RecurringDecision>(e =>
        {
            e.ToTable("recurring_decision", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.SeriesId).IsRequired().HasMaxLength(32);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.Property(x => x.Cadence).HasMaxLength(20);
            e.Property(x => x.MergedIntoSeriesId).HasMaxLength(32);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SubjectId, x.SeriesId }).IsUnique();
        });

        b.Entity<IngestRun>(e =>
        {
            e.ToTable("ingest_run", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Outcome).IsRequired().HasMaxLength(20);
            e.Property(x => x.Warnings).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.Actor).IsRequired().HasMaxLength(400);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PlaidItem>()
                .WithMany()
                .HasForeignKey(x => x.PlaidItemId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PlaidItemId, x.StartedAt });
        });

        b.Entity<FinanceChangeLogEntry>(e =>
        {
            e.ToTable("change_log", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).IsRequired().HasMaxLength(20);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(50);
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.Property(x => x.Actor).IsRequired().HasMaxLength(400);
            e.Property(x => x.Origin).IsRequired().HasMaxLength(20);
            e.Property(x => x.RequestId).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.At);
        });
        DatabaseNaming.Apply(b);
    }
}

/// <summary>Builds a <see cref="FinanceDbContext">FinanceDbContext</see> for the EF Core command-line tools.</summary>
public class FinanceDesignTimeFactory : IDesignTimeDbContextFactory<FinanceDbContext>
{
    /// <summary><inheritdoc/></summary>
    public FinanceDbContext CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<FinanceDbContext>().UseSailfoldPostgres(
            DatabaseConfig.DesignTimeConnectionString(),
            FinanceDbContext.Schema
        );
        return new FinanceDbContext(o.Options);
    }
}
