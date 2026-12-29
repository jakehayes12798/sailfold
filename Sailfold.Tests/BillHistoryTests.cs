using Microsoft.EntityFrameworkCore;
using Sailfold.Lens.Bills;
using Sailfold.Lens.Bills.Models;
using Sailfold.Lens.Bills.Services;
using Npgsql;

namespace Sailfold.Tests;

public class BillHistoryTests
{
    /// <summary>Migration deletes the demonstration source's saved bills and keeps every other source's.</summary>
    [DbFact]
    public async Task MigrationRemovesOnlyTheDemonstrationSourcesBills()
    {
        await using var dataSource = NpgsqlDataSource.Create(
            Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!
        );
        var history = new BillHistory(dataSource);
        await history.MigrateAsync();
        var kept = Guid.NewGuid().ToString();
        BillReport Bill() => new() { Name = "Synthetic utility", AmountDue = 42.50m, Success = true };
        await history.ApplyAsync("ExampleBillSource", Bill());
        await history.ApplyAsync(kept, Bill());

        await history.MigrateAsync();

        Assert.Empty(await history.ReadAsync(10, "ExampleBillSource"));
        Assert.Single(await history.ReadAsync(10, kept));
    }

    [DbFact]
    public async Task RepeatedFetchesAreIdempotentAndOutageReturnsLatestStoredBill()
    {
        await using var dataSource = NpgsqlDataSource.Create(
            Environment.GetEnvironmentVariable(DbFactAttribute.Variable)!
        );
        var history = new BillHistory(dataSource);
        await history.MigrateAsync();
        await history.MigrateAsync();
        var options = new DbContextOptionsBuilder<BillsDbContext>();
        BillsDbContext.Configure(options, dataSource);
        await using (var context = new BillsDbContext(options.Options))
        {
            Assert.NotEmpty(await context.Database.GetAppliedMigrationsAsync());
            // Reverting must refuse rather than drop a table that may hold history from an earlier release.
            var refused = await Assert.ThrowsAsync<NotSupportedException>(() => context.Database.MigrateAsync("0"));
            Assert.Contains("bills.observations", refused.Message, StringComparison.Ordinal);
            Assert.False(context.Database.HasPendingModelChanges(), "The bills model changed without a migration. Next step: add one with dotnet ef migrations add.");
        }
        var source = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;
        BillReport Bill(decimal amount, DateTime fetched) =>
            new()
            {
                Name = "Synthetic utility",
                AmountDue = amount,
                FetchedAt = fetched,
                Success = true,
            };
        await Task.WhenAll(
            history.ApplyAsync(source, Bill(25m, now)),
            history.ApplyAsync(source, Bill(25m, now))
        );
        await history.ApplyAsync(source, Bill(29m, now.AddMinutes(1)));
        var unavailable = new BillReport { Message = "Synthetic outage" };
        var fallback = await history.ApplyAsync(source, unavailable);
        Assert.False(fallback.Success);
        Assert.True(fallback.IsCached);
        Assert.Equal(29m, fallback.AmountDue);
        Assert.Equal("Synthetic outage", fallback.Message);
        Assert.Equal(
            new[] { 29m, 25m },
            (await history.ReadAsync(10, source)).Select(r => r.AmountDue)
        );
        Assert.Same(unavailable, await history.ApplyAsync(Guid.NewGuid().ToString(), unavailable));
    }
}
