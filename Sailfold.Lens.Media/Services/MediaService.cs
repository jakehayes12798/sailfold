using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Lens.Media.Services;

/// <summary>A watch list entry as a caller sees it.</summary>
/// <param name="Id">The entry id, used to remove it.</param>
/// <param name="Title">The title as a member wrote it.</param>
/// <param name="Kind">"movie" or "show".</param>
/// <param name="Year">The release year, when one was given.</param>
/// <param name="AddedBy">Who added it.</param>
/// <param name="AddedAt">When it was added.</param>
public sealed record WatchListItem(
    Guid Id,
    string Title,
    string Kind,
    int? Year,
    string AddedBy,
    DateTimeOffset AddedAt
);

/// <summary>The household watch list: one list every member reads and changes. It stores only what members type.</summary>
/// <param name="coreFactory">The household-scoped database.</param>
/// <param name="clock">The clock.</param>
public sealed class MediaService(IDbContextFactory<CoreDbContext> coreFactory, TimeProvider clock)
{
    /// <summary>The access log domain.</summary>
    public const string Domain = "media";

    private const string Movie = "movie";
    private const string Show = "show";
    private const int MaxTitleLength = 200;

    /// <summary>Adds a movie or show to the watch list. A title already listed stays a single entry.</summary>
    /// <param name="title">The title.</param>
    /// <param name="kind">"movie" or "show".</param>
    /// <param name="year">The release year, or null.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The entry's id, title and year as stored, and whether it was already listed.</returns>
    /// <exception cref="ToolException">The title, kind or year is not usable.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<(Guid Id, string Title, int? Year, bool AlreadyListed)> AddToWatchListAsync(
        string? title,
        string? kind,
        int? year,
        CancellationToken ct = default
    )
    {
        var text = title?.Trim() ?? "";
        var key = NameKey.Normalize(text);
        if (key.Length == 0 || text.Length > MaxTitleLength)
            throw new ToolException(
                $"A watch list title needs at least one letter or digit and at most {MaxTitleLength} characters; this one has {text.Length} characters. Retry with such a title."
            );
        var type = kind?.Trim().ToLowerInvariant();
        if (type is not (Movie or Show))
            throw new ToolException($"kind must be '{Movie}' or '{Show}', not '{kind}'. Retry with one of them.");
        if (year is < 1870 or > 2200)
            throw new ToolException(
                $"year must be a release year from 1870 to 2200, not {year}. Retry with that year, or leave it out."
            );

        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, caller) = await CallerAsync(core);
        if (await ListedAsync(core, key, type, year, ct) is { } listed)
        {
            // A year given later completes an entry that had none.
            if (listed.Year is null && year is not null)
            {
                listed.Year = year;
                await core.SaveChangesAsync(ct);
                await LogAsync(core, caller, me, "add_to_watch_list");
            }
            return (listed.Id, listed.Title, listed.Year, true);
        }

        var entry = new WatchListEntry
        {
            HouseholdId = await core.Households.Select(h => h.Id).FirstAsync(ct),
            Title = text,
            TitleKey = key,
            Kind = type,
            Year = year,
            AddedByPersonId = me,
            AddedAt = clock.GetUtcNow(),
        };
        core.WatchList.Add(entry);
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone else added it between the check and the save.
            core.ChangeTracker.Clear();
            var other = await ListedAsync(core, key, type, year, ct);
            if (other is null)
                throw;
            return (other.Id, other.Title, other.Year, true);
        }
        await LogAsync(core, caller, me, "add_to_watch_list");
        return (entry.Id, entry.Title, entry.Year, false);
    }

    /// <summary>Lists the watch list.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The entries, oldest first.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<WatchListItem>> WatchListAsync(CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        await CallerAsync(core);
        var rows = await core.WatchList.AsNoTracking().OrderBy(e => e.AddedAt).ThenBy(e => e.Title).ToListAsync(ct);
        var adders = rows.Select(e => e.AddedByPersonId).Distinct().ToList();
        var names = await core
            .DataSubjects.Where(s => adders.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return
        [
            .. rows.Select(e => new WatchListItem(e.Id, e.Title, e.Kind, e.Year, names[e.AddedByPersonId], e.AddedAt)),
        ];
    }

    /// <summary>Removes an entry from the watch list. Any member may remove any entry.</summary>
    /// <param name="id">The entry id from the list.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The removed title.</returns>
    /// <exception cref="ToolException">No entry has that id.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<string> RemoveFromWatchListAsync(string? id, CancellationToken ct = default)
    {
        const string next = "Next step: call list_watch_list and use an id from the result.";
        if (!Guid.TryParse(id, out var entryId))
            throw new ToolException("That is not a watch list entry id. " + next);
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, caller) = await CallerAsync(core);
        var row =
            await core.WatchList.FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new ToolException("No watch list entry has that id; it may already have been removed. " + next);
        core.WatchList.Remove(row);
        await core.SaveChangesAsync(ct);
        await LogAsync(core, caller, me, "remove_from_watch_list");
        return row.Title;
    }

    private static Task<WatchListEntry?> ListedAsync(
        CoreDbContext core,
        string key,
        string kind,
        int? year,
        CancellationToken ct
    ) =>
        core
            .WatchList.Where(e =>
                e.TitleKey == key && e.Kind == kind && (year == null || e.Year == null || e.Year == year)
            )
            // The same year first, then the oldest.
            .OrderByDescending(e => e.Year == year)
            .ThenBy(e => e.AddedAt)
            .FirstOrDefaultAsync(ct);

    private static async Task<(Guid Me, HouseholdCaller Caller)> CallerAsync(CoreDbContext core)
    {
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        return caller.PersonId is { } me
            ? (me, caller)
            : throw new UnauthorizedAccessException(
                "This login is not linked to a person, so it has no watch list. Next step: the household administrator links the login to a person."
            );
    }

    private static Task LogAsync(CoreDbContext core, HouseholdCaller caller, Guid subject, string tool) =>
        HouseholdAccess.WriteAccessLogAsync(core, caller, subject, Domain, tool, "allowed", 0);
}
