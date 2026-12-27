using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Bills;
using Sailfold.Lens.Bills.Interfaces;
using Sailfold.Lens.Bills.Models;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Bills.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>What the gateway registers and permits for bills. Pure, no database.</summary>
public sealed class RemoteBillSurfaceTests
{
    /// <summary>Read and write members may list stored history; nobody may run the live refresh remotely.</summary>
    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    public void Members_may_list_history_but_not_refresh_bills(string access)
    {
        Assert.True(GatewayPolicy.Allows(access, "list_bill_history"));
        Assert.False(GatewayPolicy.Allows(access, "get_all_bills"));
    }

    /// <summary>A sign-in that is not on the allow-list gets no bill tool.</summary>
    [Fact]
    public void An_unlisted_sign_in_may_not_list_history() =>
        Assert.False(GatewayPolicy.Allows(null, "list_bill_history"));

    /// <summary>The remote registration holds history only: no bill source, and so no provider login, and no live refresh.</summary>
    [Fact]
    public void Remote_registration_has_no_bill_source_or_refresh_and_checks_for_adults()
    {
        var services = new ServiceCollection().AddRemoteBillHistory("Host=localhost");

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IBillSource));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(BillsOrchestrator));
        Assert.Equal(
            typeof(AdultBillHistoryAccess),
            Assert.Single(services, d => d.ServiceType == typeof(IBillHistoryAccess))
                .ImplementationType
        );
    }
}

/// <summary>Who may read stored bill history remotely. Needs the scratch database.</summary>
public sealed class RemoteBillHistoryTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private BillHistoryTools Tools(NpgsqlDataSource dataSource) =>
        new(
            new BillHistory(dataSource),
            new AdultBillHistoryAccess(fx.Get<IDbContextFactory<CoreDbContext>>())
        );

    private async Task<(NpgsqlDataSource Database, string Utility)> StoreBillAsync()
    {
        var dataSource = NpgsqlDataSource.Create(fx.ConnectionString!);
        var history = new BillHistory(dataSource);
        await history.MigrateAsync();
        var utility = "Synthetic utility " + Guid.NewGuid().ToString("N")[..10];
        await history.ApplyAsync(
            utility,
            new BillReport
            {
                Name = utility,
                AmountDue = 12.34m,
                Success = true,
                FetchedAt = DateTime.UtcNow,
            }
        );
        return (dataSource, utility);
    }

    /// <summary>Any adult in the household sees the household's bills.</summary>
    [DbFact]
    public async Task An_adult_member_reads_history()
    {
        var (database, utility) = await StoreBillAsync();
        await using var dataSource = database;
        var adult = fx.NewPerson("Adult");

        using (DbFixture.As(adult.Login))
            Assert.Contains(utility, await Tools(dataSource).ListBillHistoryAsync(250));
    }

    /// <summary>A limit just outside 1 to 250 is refused with the bad value, the range and the next step.</summary>
    [DbTheory]
    [InlineData(0)]
    [InlineData(251)]
    public async Task A_limit_outside_the_range_is_refused(int limit)
    {
        var (database, utility) = await StoreBillAsync();
        await using var dataSource = database;
        var adult = fx.NewPerson("Adult");

        using (DbFixture.As(adult.Login))
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                Tools(dataSource).ListBillHistoryAsync(limit)
            );
            Assert.Contains("between 1 and 250", error.Message);
            Assert.Contains("Choose a limit in that range", error.Message);
            Assert.Contains($"{limit}", error.Message);
            Assert.DoesNotContain(utility, error.Message);
        }
    }

    /// <summary>A person with an active guardian is refused, told why, and the refusal is logged.</summary>
    [DbFact]
    public async Task A_child_is_refused_and_the_refusal_is_logged()
    {
        var (database, utility) = await StoreBillAsync();
        await using var dataSource = database;
        var adult = fx.NewPerson("Guardian");
        var child = fx.NewPerson("Child");
        await using (var core = fx.Core())
            await new HouseholdPeople(core).AddGuardianAsync(adult.Name, child.Name);

        using (DbFixture.As(child.Login))
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                Tools(dataSource).ListBillHistoryAsync(250)
            );
            Assert.Contains("adult household members", error.Message);
            Assert.Contains("ask an adult", error.Message);
            Assert.DoesNotContain(utility, error.Message);
        }

        await using var log = fx.Core();
        Assert.True(
            await log.AccessLog.AnyAsync(e =>
                e.Actor == child.Login
                && e.CallerPersonId == child.Id
                && e.Domain == "bills"
                && e.Outcome == "denied"
            )
        );
    }

    /// <summary>A sign-in linked to nobody is refused and told how to get linked.</summary>
    [DbFact]
    public async Task An_unknown_caller_is_refused()
    {
        var (database, utility) = await StoreBillAsync();
        await using var dataSource = database;

        using (DbFixture.As($"https://test.example/|test|{Guid.NewGuid():N}"))
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                Tools(dataSource).ListBillHistoryAsync(250)
            );
            Assert.Contains("not linked to a household person", error.Message);
            Assert.Contains("docs/operations.md", error.Message);
            Assert.DoesNotContain(utility, error.Message);
        }
    }

    /// <summary>A server whose database has no bills schema answers with an error that says how to fix it.</summary>
    [DbFact]
    public async Task A_missing_bills_table_is_reported_with_the_next_step()
    {
        // Dropping the shared schema would break other tests, so read the maintenance database, which never has it.
        var connection = new NpgsqlConnectionStringBuilder(fx.ConnectionString!)
        {
            Database = "postgres",
        };
        await using var dataSource = NpgsqlDataSource.Create(connection.ConnectionString);
        var tools = new BillHistoryTools(new BillHistory(dataSource), new HostBillHistoryAccess());

        var error = await Assert.ThrowsAsync<McpException>(() => tools.ListBillHistoryAsync());

        Assert.Contains("42P01", error.Message);
        Assert.Contains("--migrate", error.Message);
        Assert.Contains("install-gateway-service.ps1", error.Message);
    }
}
