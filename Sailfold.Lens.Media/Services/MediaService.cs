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

/// <summary>A normalized watch-list addition and the entry, if any, that was reviewed.</summary>
/// <param name="Title">The requested title.</param>
/// <param name="Kind">Movie or show.</param>
/// <param name="Year">The requested release year.</param>
/// <param name="ExistingId">The matching entry seen at review time.</param>
/// <param name="ExistingTitle">The matching entry's stored title.</param>
/// <param name="ExistingYear">The matching entry's stored release year.</param>
/// <param name="Effect">The exact change the member reviews.</param>
public sealed record WatchListAdditionReview(
    string Title, string Kind, int? Year, Guid? ExistingId, string? ExistingTitle, int? ExistingYear, string Effect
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
        var addition = NormalizeAddition(title, kind, year);
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (me, caller) = await CallerAsync(core);
        await using var transaction = await core.Database.BeginTransactionAsync(ct);
        await LockTitleAsync(core, addition.Key, addition.Kind, ct);
        var listed = await ListedAsync(core, addition.Key, addition.Kind, addition.Year, ct);
        var (entry, changed) = StageAddition(core, me, addition, listed);
        try
        {
            if (changed)
            {
                await core.SaveChangesAsync(ct);
                await LogAsync(core, caller, me, "add_to_watch_list");
            }
        }
        catch (DbUpdateException ex)
            when (listed is null && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            core.ChangeTracker.Clear();
            var other = await ListedAsync(core, addition.Key, addition.Kind, addition.Year, ct);
            if (other is null)
                throw;
            await transaction.CommitAsync(ct);
            return (other.Id, other.Title, other.Year, true);
        }
        await transaction.CommitAsync(ct);
        return (entry.Id, entry.Title, entry.Year, listed is not null);
    }

    /// <summary>Describes what an authorized addition would do to the shared household watch list.</summary>
    /// <param name="core">The existing proposal transaction's context.</param>
    /// <param name="title">The requested title.</param>
    /// <param name="kind">Movie or show.</param>
    /// <param name="year">The requested release year, if known.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The canonical request, current match and review text.</returns>
    public async Task<WatchListAdditionReview> ReviewAdditionAsync(
        CoreDbContext core, string? title, string? kind, int? year, CancellationToken ct)
    {
        var addition = NormalizeAddition(title, kind, year);
        await CallerAsync(core);
        await LockTitleAsync(core, addition.Key, addition.Kind, ct);
        var listed = await ListedAsync(core, addition.Key, addition.Kind, addition.Year, ct);
        var effect = listed is null
            ? $"Add “{addition.Title}” ({addition.Kind}, {YearLabel(addition.Year)}) to the shared household watch list."
            : listed.Year is null && addition.Year is not null
                ? $"Fill in the release year of “{listed.Title}” ({addition.Kind}) from unspecified to {YearLabel(addition.Year)} on the shared household watch list."
                : $"Keep “{listed.Title}” ({addition.Kind}, {YearLabel(listed.Year)}) on the shared household watch list. The matching entry stays as it is.";
        return new(addition.Title, addition.Kind, addition.Year, listed?.Id, listed?.Title, listed?.Year, effect);
    }

    /// <summary>Applies an approved addition only when the matching entry still agrees with the member's preview.</summary>
    /// <param name="core">The confirmation transaction's context.</param>
    /// <param name="review">The server-held review.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The receipt outcome, saved by the caller in the same transaction.</returns>
    public async Task<string> ApplyReviewedAdditionAsync(
        CoreDbContext core, WatchListAdditionReview review, CancellationToken ct)
    {
        var addition = NormalizeAddition(review.Title, review.Kind, review.Year);
        var (me, caller) = await CallerAsync(core);
        await LockTitleAsync(core, addition.Key, addition.Kind, ct);
        var listed = await ListedAsync(core, addition.Key, addition.Kind, addition.Year, ct);
        if (listed?.Id != review.ExistingId || listed?.Title != review.ExistingTitle || listed?.Year != review.ExistingYear)
            return "resource-changed";
        var (_, changed) = StageAddition(core, me, addition, listed);
        if (!changed)
            return "unchanged";
        await LogAsync(core, caller, me, "add_to_watch_list");
        return "applied";
    }

    private sealed record Addition(string Title, string Key, string Kind, int? Year);

    private static Addition NormalizeAddition(string? title, string? kind, int? year)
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
        return new(text, key, type, year);
    }

    private (WatchListEntry Entry, bool Changed) StageAddition(
        CoreDbContext core, Guid personId, Addition addition, WatchListEntry? listed)
    {
        if (listed is not null)
        {
            if (listed.Year is not null || addition.Year is null)
                return (listed, false);
            listed.Year = addition.Year;
            return (listed, true);
        }

        var entry = new WatchListEntry
        {
            Title = addition.Title,
            TitleKey = addition.Key,
            Kind = addition.Kind,
            Year = addition.Year,
            AddedByPersonId = personId,
            AddedAt = clock.GetUtcNow(),
        };
        core.WatchList.Add(entry);
        return (entry, true);
    }

    private static string YearLabel(int? year) =>
        year is { } number ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "release year unspecified";

    // All changes for a normalized title and kind use one lock, including when a matching row does not exist yet.
    private static Task LockTitleAsync(CoreDbContext core, string key, string kind, CancellationToken ct) =>
        core.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"sailfold:watch-list:" + kind + ":" + key}, 0))", ct);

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
        await using var transaction = await core.Database.BeginTransactionAsync(ct);
        var match = await core.WatchList.AsNoTracking().Where(entry => entry.Id == entryId)
            .Select(entry => new { entry.TitleKey, entry.Kind }).FirstOrDefaultAsync(ct)
            ?? throw new ToolException("No watch list entry has that id; it may already have been removed. " + next);
        await LockTitleAsync(core, match.TitleKey, match.Kind, ct);
        var row =
            await core.WatchList.FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new ToolException("No watch list entry has that id; it may already have been removed. " + next);
        core.WatchList.Remove(row);
        await core.SaveChangesAsync(ct);
        await LogAsync(core, caller, me, "remove_from_watch_list");
        await transaction.CommitAsync(ct);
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
            .ThenBy(e => e.Id)
            .FirstOrDefaultAsync(ct);

    private static async Task<(Guid Me, HouseholdCaller Caller)> CallerAsync(CoreDbContext core)
    {
        var caller = await HouseholdAccess.ResolveMemberAsync(core, "watch list");
        return (caller.PersonId!.Value, caller);
    }

    private static Task LogAsync(CoreDbContext core, HouseholdCaller caller, Guid subject, string tool) =>
        HouseholdAccess.WriteAccessLogAsync(core, caller, subject, Domain, tool, "allowed", 0);
}
