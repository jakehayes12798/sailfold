using System.Text.Json;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Models;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Reading the pet change log: newest first, with the number of rows kept between 1 and 200.</summary>
public sealed class PetChangeLogTests(DbFixture fx) : IClassFixture<DbFixture>
{
    [DbFact]
    public async Task The_change_log_is_newest_first_and_returns_between_1_and_200_rows()
    {
        await using (var db = await fx.Get<IDbContextFactory<PetsDbContext>>().CreateDbContextAsync())
        {
            var start = DateTimeOffset.UtcNow.AddMinutes(-10);
            db.ChangeLog.AddRange(
                Enumerable.Range(0, 201).Select(i => new ChangeLogEntry
                {
                    At = start.AddSeconds(i),
                    Action = "update",
                    Kind = "visit",
                    RecordId = Guid.NewGuid(),
                    Before = "{}",
                })
            );
            await db.SaveChangesAsync();
        }
        var tools = fx.Get<PetsTools>();

        async Task<List<DateTimeOffset>> TimesAsync(int limit)
        {
            using var rows = JsonDocument.Parse(await tools.GetChangeLog(limit));
            return rows
                .RootElement.EnumerateArray()
                .Select(r => r.EnumerateObject().Single(p => p.Name.Equals("at", StringComparison.OrdinalIgnoreCase)).Value.GetDateTimeOffset())
                .ToList();
        }

        var most = await TimesAsync(1000);
        Assert.Equal(200, most.Count);
        Assert.Equal(most.OrderDescending(), most);
        Assert.Single(await TimesAsync(0));
        Assert.Equal(3, (await TimesAsync(3)).Count);
    }
}
