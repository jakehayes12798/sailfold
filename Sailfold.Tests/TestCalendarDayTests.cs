using System.Text.RegularExpressions;

namespace Sailfold.Tests;

/// <summary>
/// Keeps the tests on the same calendar day as the product, which decides "today" in the host's time zone. CI runs in UTC,
/// where a test that takes the day from UTC passes, so only the source can show the mistake there.
/// </summary>
public sealed class TestCalendarDayTests
{
    /// <summary>No test turns a UTC time into a calendar day.</summary>
    [Fact]
    public void No_test_takes_the_calendar_day_from_utc()
    {
        var root = Path.Combine(TestRepository.Root(), "Sailfold.Tests");
        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (file, line, number: index + 1)))
            .Where(x => Regex.IsMatch(x.line, @"DateOnly\.FromDateTime\([^;]*Utc"))
            .Select(x => $"{Path.GetRelativePath(root, x.file)}:{x.number}")
            .ToList();

        Assert.True(
            offenders.Count == 0,
            $"These lines take a calendar day from UTC, which differs from the household's day for part of every day outside UTC: "
                + $"{string.Join(", ", offenders)}. Next step: use TimeProvider.System.Today(), or Today() on the test's own clock."
        );
    }
}
