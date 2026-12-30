using Sailfold.Core.Configuration;
using System.Runtime.CompilerServices;
using Sailfold.Core.Auditing;
using Sailfold.Data;
using Sailfold.Lens.Bills;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Wellness;
using Sailfold.Lens.Wellness.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

/// <summary>
/// These tests run against a SCRATCH PostgreSQL database named by SAILFOLD_TEST_DB (a normal connection string).
/// Never point it at the real database: tests create people and grants, and the audit tables are append-only.
/// Without the variable, tests are skipped.
/// </summary>
public sealed class DbFactAttribute : FactAttribute
{
    public const string Variable = "SAILFOLD_TEST_DB";

    public DbFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to a scratch database connection string to run this test.";
    }
}

/// <summary>A <see cref="DbFactAttribute">DbFact</see> with data rows.</summary>
public sealed class DbTheoryAttribute : TheoryAttribute
{
    public DbTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DbFactAttribute.Variable)))
            Skip =
                $"Set {DbFactAttribute.Variable} to a scratch database connection string to run this test.";
    }
}

/// <summary>
/// One test class's services and its own migrated database, cloned by <see cref="ScratchDatabases">ScratchDatabases</see>.
/// Use it as <c>IClassFixture&lt;DbFixture&gt;</c>, so classes run in parallel without sharing data.
/// </summary>
public sealed class DbFixture : IDisposable
{
    /// <summary>The connection string of this class's database, or null when database tests are skipped.</summary>
    public string? ConnectionString { get; }
    public string DocumentRoot { get; } =
        Path.Combine(Path.GetTempPath(), "sf-tests-" + Guid.NewGuid().ToString("N"));
    public ServiceProvider? Services { get; }
    public Guid HouseholdId { get; private set; }

    public DbFixture()
    {
        var scratch = Environment.GetEnvironmentVariable(DbFactAttribute.Variable);
        if (scratch is null)
            return;
        EnsureScratchDatabase(scratch);
        ConnectionString = ScratchDatabases.Create(scratch, Migrate);
        Services = BuildServices(ConnectionString, DocumentRoot);

        using var core = Core();
        var hh = core.Households.FirstOrDefault()
            ?? core.Households.Add(new Household { Name = "Test household" }).Entity;
        core.SaveChanges();
        HouseholdId = hh.Id;
        Directory.CreateDirectory(Path.Combine(DocumentRoot, "Pending"));
        Directory.CreateDirectory(Path.Combine(DocumentRoot, "Processed"));
    }

    private static ServiceProvider BuildServices(string connectionString, string documentRoot)
    {
        var services = new ServiceCollection();
        services.AddHealthLens(
            connectionString,
            documentRoot,
            attachmentRoot: Path.Combine(documentRoot, "attachments")
        );
        services.AddSingleton<HealthTools>();
        var plaidConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sailfold:Plaid:ClientIdSecretId"] = "test-id",
                    ["Sailfold:Plaid:ClientSecretSecretId"] = "test-secret",
                    ["Sailfold:Plaid:TokenProjectId"] = "test-project",
                    ["Sailfold:Plaid:PublicUrl"] = "https://gateway.test.example",
                    ["Gateway:PublicUrl"] = "https://gateway.test.example",
                }
            )
            .Build();
        services.AddFinanceLens(connectionString, plaidConfig);
        // No call ever reaches Plaid or Secrets Manager in tests: later registrations replace the real source and token store.
        services.AddSingleton<FakeFinanceSource>();
        services.AddSingleton<IFinanceSource>(sp => sp.GetRequiredService<FakeFinanceSource>());
        services.AddSingleton<FakeTokenStore>();
        services.AddKeyedSingleton<ISecretStore>(
            FinanceServiceCollectionExtensions.PlaidTokenStoreKey,
            (sp, _) => sp.GetRequiredService<FakeTokenStore>()
        );
        services.AddSingleton<FinanceTools>();
        services.AddSingleton<RecurringTools>();
        services.AddPetsLens(connectionString, documentRoot);
        services.AddSingleton<PetsTools>();
        // Migrations and setup checks only; the Smart Home tests build their own services against a fake hub.
        services.AddSmartHomeLens(connectionString, new ConfigurationBuilder().Build());
        services.AddVehiclesLens(connectionString);
        services.AddRemoteBillHistory(connectionString);
        services.AddWellnessLens(connectionString);
        services.AddSingleton<WellnessTools>();
        return services.BuildServiceProvider();
    }

    /// <summary>Applies every lens's migrations to the template database.</summary>
    private static void Migrate(string connectionString)
    {
        using var services = BuildServices(connectionString, Path.GetTempPath());
        using var core = services
            .GetRequiredService<IDbContextFactory<CoreDbContext>>()
            .CreateDbContext();
        core.Database.Migrate();
        using var health = services
            .GetRequiredService<IDbContextFactory<HealthDbContext>>()
            .CreateDbContext();
        health.Database.Migrate();
        using var finance = services
            .GetRequiredService<IDbContextFactory<FinanceDbContext>>()
            .CreateDbContext();
        finance.Database.Migrate();
        using var pets = services
            .GetRequiredService<IDbContextFactory<PetsDbContext>>()
            .CreateDbContext();
        pets.Database.Migrate();
        using var smartHome = services
            .GetRequiredService<IDbContextFactory<SmartHomeDbContext>>()
            .CreateDbContext();
        smartHome.Database.Migrate();
        using var vehicles = services
            .GetRequiredService<IDbContextFactory<VehiclesDbContext>>()
            .CreateDbContext();
        vehicles.Database.Migrate();
        using var wellness = services
            .GetRequiredService<IDbContextFactory<WellnessDbContext>>()
            .CreateDbContext();
        wellness.Database.Migrate();
        using var bills = services
            .GetRequiredService<IDbContextFactory<BillsDbContext>>()
            .CreateDbContext();
        bills.Database.Migrate();
    }

    public T Get<T>()
        where T : notnull => Services!.GetRequiredService<T>();

    public CoreDbContext Core() => Get<IDbContextFactory<CoreDbContext>>().CreateDbContext();

    /// <summary>
    /// A core database factory whose first save lets another writer finish just before it, so a concurrency refusal
    /// happens every time instead of by luck.
    /// </summary>
    /// <param name="otherWriter">What the other caller does between this caller's read and save.</param>
    /// <returns>The factory.</returns>
    public IDbContextFactory<CoreDbContext> CoreAfter(Func<Task> otherWriter) =>
        new RacingCoreFactory(
            new DbContextOptionsBuilder<CoreDbContext>(Get<DbContextOptions<CoreDbContext>>())
                .AddInterceptors(new BeforeFirstSave(otherWriter))
                .Options
        );

    private sealed class RacingCoreFactory(DbContextOptions<CoreDbContext> options) : IDbContextFactory<CoreDbContext>
    {
        public CoreDbContext CreateDbContext() => new(options);
    }

    private sealed class BeforeFirstSave(Func<Task> otherWriter) : SaveChangesInterceptor
    {
        private Func<Task>? pending = otherWriter;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Exchange(ref pending, null) is { } write)
                await write();
            return result;
        }
    }

    public FinanceDbContext Finance() =>
        Get<IDbContextFactory<FinanceDbContext>>().CreateDbContext();

    public HealthDbContext Health() => Get<IDbContextFactory<HealthDbContext>>().CreateDbContext();

    public PetsDbContext Pets() => Get<IDbContextFactory<PetsDbContext>>().CreateDbContext();

    /// <summary>Builds a provider that can be saved repeatedly in a reusable scratch household.</summary>
    internal Sailfold.Lens.Health.Models.Provider NewHealthProvider(string label) =>
        new() { Name = label + " " + Guid.NewGuid().ToString("N") };

    /// <summary>
    /// Refuses a connection string whose database is not clearly a scratch one. These tests create people, providers and grants and the audit
    /// tables are append-only, so running them against the real database leaves junk behind that cannot be cleaned up.
    /// </summary>
    /// <param name="connectionString">The connection string named by <see cref="DbFactAttribute.Variable">SAILFOLD_TEST_DB</see>.</param>
    /// <exception cref="InvalidOperationException">The database name does not contain "test".</exception>
    internal static void EnsureScratchDatabase(string connectionString)
    {
        var database = new Npgsql.NpgsqlConnectionStringBuilder(connectionString).Database;
        if (database is null || !database.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"{DbFactAttribute.Variable} points at the database '{database ?? "(none)"}', which is not clearly a scratch database: its name must contain 'test'. Running these tests there would leave synthetic people and providers in it. Next step: run scripts/create-test-database.ps1 -Run, or point {DbFactAttribute.Variable} at a database such as 'sailfold_test'."
            );
    }

    /// <summary>Creates a person and a login for them; returns both.</summary>
    public (Guid Id, string Login, string Name) NewPerson(string prefix = "P")
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        using var core = Core();
        var s = new DataSubject
        {
            Kind = DataSubjectKind.Person,
            DisplayName = $"{prefix}-{tag}",
        };
        core.DataSubjects.Add(s);
        var login = $"https://test.example/|test|{tag}";
        core.PersonAccounts.Add(
            new PersonAccount
            {
                Login = login,
                PersonId = s.Id,
            }
        );
        core.SaveChanges();
        return (s.Id, login, s.DisplayName);
    }

    /// <summary>Saves one person as another's guardian.</summary>
    /// <param name="guardian">The adult.</param>
    /// <param name="child">The child.</param>
    /// <param name="startsOn">The first day it applies; left out, the model's own default.</param>
    /// <param name="endsOn">The last day it applies, or null while it is open-ended.</param>
    /// <returns>The saved guardianship.</returns>
    public Guardianship AddGuardianship(Guid guardian, Guid child, DateOnly startsOn = default, DateOnly? endsOn = null)
    {
        var guardianship = new Guardianship { GuardianId = guardian, ChildId = child, StartsOn = startsOn, EndsOn = endsOn };
        using var core = Core();
        core.Guardianships.Add(guardianship);
        core.SaveChanges();
        return guardianship;
    }

    public static IDisposable As(string login) =>
        AuditContext.Begin(login, "test", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Services?.Dispose();
        if (ConnectionString is not null)
            ScratchDatabases.Drop(ConnectionString);
        try
        {
            if (Directory.Exists(DocumentRoot))
                Directory.Delete(DocumentRoot, true);
        }
        catch
        { /* best effort */
        }
    }
}
