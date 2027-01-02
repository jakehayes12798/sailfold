using Sailfold.Core;
using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Coordination;

/// <summary>A commitment as one caller sees it.</summary>
/// <param name="Id">The commitment id.</param>
/// <param name="Title">What has to be done.</param>
/// <param name="Owner">Who is responsible for it.</param>
/// <param name="DueOn">The due date, if any.</param>
/// <param name="Status">open, done or cancelled.</param>
/// <param name="Overdue">True when it is still open and the due date has passed.</param>
/// <param name="DaysOverdue">How many days past the due date, when overdue.</param>
/// <param name="Visibility">private, selected or household.</param>
/// <param name="SharedWith">The people named on it; only shown to someone who may change it.</param>
/// <param name="CanChange">Whether the caller may change it.</param>
public sealed record CommitmentView(
    Guid Id,
    string Title,
    string Owner,
    DateOnly? DueOn,
    string Status,
    bool Overdue,
    int? DaysOverdue,
    string Visibility,
    IReadOnlyList<string>? SharedWith,
    bool CanChange
);

/// <summary>One history entry as a caller sees it.</summary>
/// <param name="At">When it happened.</param>
/// <param name="By">Who did it.</param>
/// <param name="Action">What happened.</param>
/// <param name="DueOn">The due date after the change.</param>
/// <param name="Visibility">The visibility after the change.</param>
public sealed record CommitmentHistoryView(
    DateTimeOffset At,
    string By,
    string Action,
    DateOnly? DueOn,
    string Visibility
);

/// <summary>A commitment together with its history.</summary>
/// <param name="Commitment">The commitment.</param>
/// <param name="History">Its history, oldest first.</param>
public sealed record CommitmentDetail(
    CommitmentView Commitment,
    IReadOnlyList<CommitmentHistoryView> History
);

/// <summary>The outcome of adding a commitment.</summary>
/// <param name="Created">False when the same open commitment already existed and nothing was changed.</param>
/// <param name="Commitment">The new or existing commitment.</param>
public sealed record CommitmentAdded(bool Created, CommitmentView Commitment);

/// <summary>
/// Household commitments and who may use them. A person manages their own commitments and those of a child they are an active
/// guardian of (ADR-0006). Sharing with selected people or the household lets them read, never change. Household membership
/// alone reveals nothing private. Reads of another person's commitments, writes to them and refusals go to the access log,
/// which never holds a title.
/// </summary>
/// <param name="coreFactory">The household-scoped database.</param>
/// <param name="clock">The clock.</param>
public sealed class CommitmentService(
    IDbContextFactory<CoreDbContext> coreFactory,
    TimeProvider clock
)
{
    /// <summary>The access log domain.</summary>
    public const string Domain = "commitments";

    private const int MaxTitle = 200;
    private const string NotFound =
        "No commitment with that id is available to you. Next step: call list_commitments and use an id from it.";
    private const string OpenTwin =
        "The same owner already has an open commitment with that title and due date, so nothing was changed. Next step: use that one, or choose a different title or date.";

    private sealed record Me(HouseholdCaller Caller, Guid Id, HashSet<Guid> Manages);

    /// <summary>Lists the commitments the caller may see, soonest due first and undated last.</summary>
    /// <param name="includeClosed">Whether to include done and cancelled ones.</param>
    /// <param name="dueWithinDays">
    /// When given, only commitments due within that many days or already past due; undated ones are left out.
    /// </param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitments.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The look-ahead window is out of range.</exception>
    public async Task<IReadOnlyList<CommitmentView>> ListAsync(
        bool includeClosed = false,
        int? dueWithinDays = null,
        CancellationToken ct = default
    )
    {
        if (dueWithinDays is { } days)
            CareReminderService.ValidateLookAheadDays(days);
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var me = await CallerAsync(core, ct);
        var query = Visible(core, me).AsNoTracking();
        if (!includeClosed)
            query = query.Where(c => c.Status == CommitmentStatus.Open);
        if (dueWithinDays is { } window)
        {
            var until = Today().AddDays(window);
            query = query.Where(c => c.DueOn != null && c.DueOn <= until);
        }
        var rows = await query.ToListAsync(ct);
        var views = await ViewsAsync(core, me, rows, ct);
        foreach (
            var others in rows.Where(c => c.OwnerPersonId != me.Id).GroupBy(c => c.OwnerPersonId)
        )
            await LogAsync(core, me, others.Key, "list_commitments", "allowed", others.Count());
        return
        [
            .. views
                .OrderBy(v => v.DueOn is null)
                .ThenBy(v => v.DueOn)
                .ThenBy(v => v.Title, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>Returns one commitment and its history.</summary>
    /// <param name="id">The commitment id.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitment and its history.</returns>
    /// <exception cref="UnauthorizedAccessException">It does not exist or the caller may not see it.</exception>
    public async Task<CommitmentDetail> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var me = await CallerAsync(core, ct);
        var row = await FindVisibleAsync(core, me, id, "get_commitment", ct);
        var events = await core
            .CommitmentEvents.AsNoTracking()
            .Where(e => e.CommitmentId == id)
            .OrderBy(e => e.At)
            .ToListAsync(ct);
        var names = await NamesAsync(core, events.Select(e => e.ActorPersonId), ct);
        var view = (await ViewsAsync(core, me, [row], ct))[0];
        if (row.OwnerPersonId != me.Id)
            await LogAsync(core, me, row.OwnerPersonId, "get_commitment", "allowed", 1);
        return new CommitmentDetail(
            view,
            [
                .. events.Select(e => new CommitmentHistoryView(
                    e.At,
                    names[e.ActorPersonId],
                    e.Action,
                    e.DueOn,
                    e.Visibility
                )),
            ]
        );
    }

    /// <summary>
    /// Adds a commitment. Adding the same open title and due date for the same owner again changes nothing and returns the
    /// existing one.
    /// </summary>
    /// <param name="title">What has to be done.</param>
    /// <param name="owner">The owner's name, or null or "me" for the caller. Otherwise a child the caller is guardian of.</param>
    /// <param name="dueOn">The due date, if any.</param>
    /// <param name="visibility">private (default), selected or household.</param>
    /// <param name="sharedWith">The names to share with; required for selected, refused otherwise.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitment, and whether it was created.</returns>
    /// <exception cref="ToolException">A value is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not add for that owner.</exception>
    public async Task<CommitmentAdded> AddAsync(
        string? title,
        string? owner = null,
        DateOnly? dueOn = null,
        string? visibility = null,
        IReadOnlyList<string>? sharedWith = null,
        CancellationToken ct = default
    )
    {
        var (text, key) = RequireTitle(title);
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var me = await CallerAsync(core, ct);
        var ownerId = me.Id;
        if (
            owner?.Trim() is { Length: > 0 } name
            && !name.Equals("me", StringComparison.OrdinalIgnoreCase)
        )
        {
            ownerId = (await PeopleAsync(core, [name], ct))[0];
            if (!me.Manages.Contains(ownerId))
            {
                await LogAsync(core, me, ownerId, "add_commitment", "denied", 0);
                throw new UnauthorizedAccessException(
                    "You can add a commitment only for yourself or for a child you are the guardian of. Next step: add it as your own and share it with that person."
                );
            }
        }
        var (scope, people) = await SharingAsync(core, ownerId, visibility, sharedWith, ct);

        var existing = await OpenDuplicateAsync(core, ownerId, key, dueOn, ct);
        if (existing is not null)
            return new CommitmentAdded(false, (await ViewsAsync(core, me, [existing], ct))[0]);

        var row = new Commitment
        {
            OwnerPersonId = ownerId,
            Title = text,
            TitleKey = key,
            DueOn = dueOn,
            Visibility = scope,
            SharedWith = people,
            CreatedAt = clock.GetUtcNow(),
        };
        core.Commitments.Add(row);
        Record(core, me.Id, row, "created");
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another call added the same commitment between the check and the save.
            core.ChangeTracker.Clear();
            var concurrent = await OpenDuplicateAsync(core, ownerId, key, dueOn, ct);
            if (concurrent is null)
                throw;
            return new CommitmentAdded(false, (await ViewsAsync(core, me, [concurrent], ct))[0]);
        }
        if (ownerId != me.Id)
            await LogAsync(core, me, ownerId, "add_commitment", "allowed", 1);
        return new CommitmentAdded(true, (await ViewsAsync(core, me, [row], ct))[0]);
    }

    /// <summary>Changes the title or due date of a commitment the caller manages.</summary>
    /// <param name="id">The commitment id.</param>
    /// <param name="title">The new title, or null to keep it.</param>
    /// <param name="dueOn">The new due date, or null to keep it.</param>
    /// <param name="clearDueDate">True to remove the due date.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitment.</returns>
    /// <exception cref="ToolException">A value is invalid, nothing was given, or it clashes with another open one.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not change it.</exception>
    public Task<CommitmentView> UpdateAsync(
        Guid id,
        string? title = null,
        DateOnly? dueOn = null,
        bool clearDueDate = false,
        CancellationToken ct = default
    )
    {
        if (title is null && dueOn is null && !clearDueDate)
            throw new ToolException(
                "Nothing to change was given. Retry with a title, a dueOn date, or clearDueDate."
            );
        if (dueOn is not null && clearDueDate)
            throw new ToolException(
                "Both a new due date and clearDueDate were given. Retry with only one of them."
            );
        var renamed = title is null ? default((string Text, string Key)?) : RequireTitle(title);
        return ChangeAsync(
            id,
            "update_commitment",
            (_, row) =>
            {
                var newTitle = renamed?.Text ?? row.Title;
                var newDue = clearDueDate ? null : dueOn ?? row.DueOn;
                if (newTitle == row.Title && newDue == row.DueOn)
                    return Task.FromResult<string?>(null);
                row.Title = newTitle;
                row.TitleKey = renamed?.Key ?? row.TitleKey;
                row.DueOn = newDue;
                return Task.FromResult<string?>("updated");
            },
            ct
        );
    }

    /// <summary>Changes who may see a commitment the caller manages. Removing someone takes effect at once.</summary>
    /// <param name="id">The commitment id.</param>
    /// <param name="visibility">private, selected or household.</param>
    /// <param name="sharedWith">The names to share with; required for selected, refused otherwise.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitment.</returns>
    /// <exception cref="ToolException">A value is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not change it.</exception>
    public Task<CommitmentView> SetVisibilityAsync(
        Guid id,
        string? visibility,
        IReadOnlyList<string>? sharedWith = null,
        CancellationToken ct = default
    )
    {
        if (string.IsNullOrWhiteSpace(visibility))
            throw new ToolException(
                "No visibility was given. Retry with private, selected or household."
            );
        return ChangeAsync(
            id,
            "set_commitment_visibility",
            async (core, row) =>
            {
                var (scope, people) = await SharingAsync(
                    core,
                    row.OwnerPersonId,
                    visibility,
                    sharedWith,
                    ct
                );
                if (scope == row.Visibility && people.ToHashSet().SetEquals(row.SharedWith))
                    return null;
                row.Visibility = scope;
                row.SharedWith = people;
                return "visibility_changed";
            },
            ct
        );
    }

    /// <summary>Completes, reopens or cancels a commitment the caller manages. Repeating the current status changes nothing.</summary>
    /// <param name="id">The commitment id.</param>
    /// <param name="status">done, open or cancelled.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The commitment.</returns>
    /// <exception cref="ToolException">The status is unknown or cannot follow the current one.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not change it.</exception>
    public Task<CommitmentView> SetStatusAsync(
        Guid id,
        string? status,
        CancellationToken ct = default
    )
    {
        var wanted = WantedStatus(status);
        return ChangeAsync(
            id,
            "set_commitment_status",
            (_, row) => Task.FromResult(ApplyStatus(row, wanted)),
            ct
        );
    }

    /// <summary>Describes an owned commitment's exact status change and returns its current row version.</summary>
    /// <param name="core">The proposal transaction's database context.</param>
    /// <param name="personId">The signed-in person, verified by the Gateway.</param>
    /// <param name="id">The selected commitment.</param>
    /// <param name="status">The requested status.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The normalized status, reviewed version and effect to show.</returns>
    public async Task<(string Status, uint Version, string Effect)> ReviewOwnedStatusAsync(
        CoreDbContext core, Guid personId, Guid id, string? status, CancellationToken ct)
    {
        var wanted = WantedStatus(status);
        var row = await core.Commitments.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id && item.OwnerPersonId == personId, ct);
        if (row is null)
            throw new ToolException("No commitment with that id belongs to your account. Open your commitments and select one you own.");
        var action = StatusEvent(row.Status, wanted);
        if (await ReopenClashesAsync(core, row, wanted, ct))
            throw new ToolException(OpenTwin);
        var effect = action is null
            ? $"Keep your commitment “{row.Title}” at {wanted}. Its status is already {wanted}."
            : $"Change your commitment “{row.Title}” from {row.Status} to {wanted}.";
        return (wanted, row.Version, effect);
    }

    /// <summary>Stages an approved status and its history only if the reviewed row still belongs to the member and matches.</summary>
    /// <param name="core">The confirmation transaction's database context.</param>
    /// <param name="personId">The signed-in person, verified by the Gateway.</param>
    /// <param name="id">The selected commitment.</param>
    /// <param name="status">The normalized reviewed status.</param>
    /// <param name="version">The reviewed row version.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The receipt outcome. The caller saves it in the same transaction as the change.</returns>
    public async Task<string> StageReviewedStatusAsync(
        CoreDbContext core, Guid personId, Guid id, string status, uint version, CancellationToken ct)
    {
        await core.Database.ExecuteSqlAsync(
            $"SELECT id FROM commitments.commitment WHERE id = {id} AND owner_person_id = {personId} FOR UPDATE", ct);
        var row = await core.Commitments.SingleOrDefaultAsync(
            item => item.Id == id && item.OwnerPersonId == personId && item.Version == version, ct);
        if (row is null)
            return "resource-changed";
        var wanted = WantedStatus(status);
        // A matching open commitment may have been added since review.
        if (await ReopenClashesAsync(core, row, wanted, ct))
            return "resource-changed";
        if (ApplyStatus(row, wanted) is not { } action)
            return "unchanged";
        Record(core, personId, row, action);
        return "applied";
    }

    private static string WantedStatus(string? status)
    {
        var wanted = status?.Trim().ToLowerInvariant();
        if (
            wanted
            is not (CommitmentStatus.Open or CommitmentStatus.Done or CommitmentStatus.Cancelled)
        )
            throw new ToolException(
                $"Status '{status}' is not supported. Retry with done, cancelled, or open to reopen."
            );
        return wanted;
    }

    private static string? ApplyStatus(Commitment row, string wanted)
    {
        var action = StatusEvent(row.Status, wanted);
        if (action is not null)
            row.Status = wanted;
        return action;
    }

    private static string? StatusEvent(string current, string wanted)
    {
        if (current == wanted)
            return null;
        if (wanted != CommitmentStatus.Open && current != CommitmentStatus.Open)
            throw new ToolException(
                $"The commitment is {current}, so it cannot be marked {wanted}. Next step: reopen it with status open first."
            );
        return wanted switch
        {
            CommitmentStatus.Done => "completed",
            CommitmentStatus.Cancelled => "cancelled",
            _ => "reopened",
        };
    }

    /// <summary>Applies one change and its history entry in a single save.</summary>
    private async Task<CommitmentView> ChangeAsync(
        Guid id,
        string tool,
        Func<CoreDbContext, Commitment, Task<string?>> apply,
        CancellationToken ct
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var me = await CallerAsync(core, ct);
        var row = await FindVisibleAsync(core, me, id, tool, ct);
        if (!me.Manages.Contains(row.OwnerPersonId))
        {
            await LogAsync(core, me, row.OwnerPersonId, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                "This commitment is shared with you to read. Only its owner, or the owner's guardian, can change it. Next step: ask them to make the change."
            );
        }
        if (await apply(core, row) is { } action)
        {
            Record(core, me.Id, row, action);
            try
            {
                await core.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw new ToolException(
                    "Someone else changed this commitment at the same moment, so nothing was changed. Next step: call get_commitment, check it, and retry if the change is still wanted.",
                    ex
                );
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is Npgsql.PostgresException
                        {
                            SqlState: Npgsql.PostgresErrorCodes.UniqueViolation
                        }
                )
            {
                throw new ToolException(OpenTwin, ex);
            }
            if (row.OwnerPersonId != me.Id)
                await LogAsync(core, me, row.OwnerPersonId, tool, "allowed", 1);
        }
        return (await ViewsAsync(core, me, [row], ct))[0];
    }

    private void Record(CoreDbContext core, Guid personId, Commitment row, string action) =>
        core.CommitmentEvents.Add(
            new CommitmentEvent
            {
                CommitmentId = row.Id,
                ActorPersonId = personId,
                Action = action,
                DueOn = row.DueOn,
                Visibility = row.Visibility,
                At = clock.GetUtcNow(),
            }
        );

    private DateOnly Today() => clock.Today();

    private static IQueryable<Commitment> Visible(CoreDbContext core, Me me)
    {
        var managed = me.Manages.ToList();
        var id = me.Id;
        return core.Commitments.Where(c =>
            managed.Contains(c.OwnerPersonId)
            || c.Visibility == CommitmentVisibility.Household
            || (c.Visibility == CommitmentVisibility.Selected && c.SharedWith.Contains(id))
        );
    }

    private async Task<Commitment> FindVisibleAsync(
        CoreDbContext core,
        Me me,
        Guid id,
        string tool,
        CancellationToken ct
    )
    {
        var row = await Visible(core, me).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row is not null)
            return row;
        await LogAsync(core, me, null, tool, "denied", 0);
        throw new UnauthorizedAccessException(NotFound);
    }

    private static Task<Commitment?> OpenDuplicateAsync(
        CoreDbContext core,
        Guid owner,
        string key,
        DateOnly? dueOn,
        CancellationToken ct
    ) =>
        core
            .Commitments.AsNoTracking()
            .FirstOrDefaultAsync(
                c =>
                    c.OwnerPersonId == owner
                    && c.TitleKey == key
                    && c.DueOn == dueOn
                    && c.Status == CommitmentStatus.Open,
                ct
            );

    // Only one open commitment may have an owner, title and due date, so reopening can clash with a newer one.
    private static async Task<bool> ReopenClashesAsync(
        CoreDbContext core,
        Commitment row,
        string wanted,
        CancellationToken ct
    ) =>
        wanted == CommitmentStatus.Open
        && row.Status != CommitmentStatus.Open
        && await OpenDuplicateAsync(core, row.OwnerPersonId, row.TitleKey, row.DueOn, ct) is not null;

    private async Task<List<CommitmentView>> ViewsAsync(
        CoreDbContext core,
        Me me,
        IReadOnlyList<Commitment> rows,
        CancellationToken ct
    )
    {
        var names = await NamesAsync(
            core,
            rows.SelectMany(r => r.SharedWith.Append(r.OwnerPersonId)),
            ct
        );
        var today = Today();
        return
        [
            .. rows.Select(r =>
            {
                var canChange = me.Manages.Contains(r.OwnerPersonId);
                int? late =
                    r.Status == CommitmentStatus.Open && r.DueOn is { } due && due < today
                        ? today.DayNumber - due.DayNumber
                        : null;
                return new CommitmentView(
                    r.Id,
                    r.Title,
                    names[r.OwnerPersonId],
                    r.DueOn,
                    r.Status,
                    late is not null,
                    late,
                    r.Visibility,
                    canChange
                        ? [.. r.SharedWith.Select(p => names[p]).Order(StringComparer.Ordinal)]
                        : null,
                    canChange
                );
            }),
        ];
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(
        CoreDbContext core,
        IEnumerable<Guid> ids,
        CancellationToken ct
    )
    {
        var wanted = ids.Distinct().ToList();
        return await core
            .DataSubjects.Where(s => wanted.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
    }

    private static async Task<List<Guid>> PeopleAsync(
        CoreDbContext core,
        IReadOnlyList<string> names,
        CancellationToken ct
    )
    {
        var people = await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .ToListAsync(ct);
        return
        [
            .. names.Select(name =>
            {
                var matches = people
                    .Where(p =>
                        p.DisplayName.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)
                    )
                    .ToList();
                return matches.Count == 1
                    ? matches[0].Id
                    : throw new ToolException(
                        $"{(matches.Count == 0 ? "No person" : "More than one person")} in this household is named '{name}'. Next step: use the exact name of one household member, as list_health_people shows it."
                    );
            }),
        ];
    }

    private static async Task<(string Visibility, List<Guid> SharedWith)> SharingAsync(
        CoreDbContext core,
        Guid owner,
        string? visibility,
        IReadOnlyList<string>? sharedWith,
        CancellationToken ct
    )
    {
        var scope = string.IsNullOrWhiteSpace(visibility)
            ? CommitmentVisibility.Private
            : visibility.Trim().ToLowerInvariant();
        if (
            scope
            is not (
                CommitmentVisibility.Private
                or CommitmentVisibility.Selected
                or CommitmentVisibility.Household
            )
        )
            throw new ToolException(
                $"Visibility '{visibility}' is not supported. Retry with private, selected or household."
            );
        var names = sharedWith?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [];
        if (scope != CommitmentVisibility.Selected)
            return names.Count == 0
                ? (scope, [])
                : throw new ToolException(
                    $"sharedWith is only used with selected visibility, not {scope}. Retry with visibility selected, or without sharedWith."
                );
        var people = (await PeopleAsync(core, names, ct))
            .Where(p => p != owner)
            .Distinct()
            .ToList();
        return people.Count > 0
            ? (scope, people)
            : throw new ToolException(
                "Selected visibility needs at least one person other than the owner. Retry with sharedWith, or use private."
            );
    }

    private static (string Text, string Key) RequireTitle(string? title)
    {
        var text = title?.Trim() ?? "";
        var key = NameKey.Normalize(text);
        if (key.Length == 0 || text.Length > MaxTitle)
            throw new ToolException(
                $"A commitment needs a title of at most {MaxTitle} characters with at least one letter or digit; this one has {text.Length} characters. Retry with such a title."
            );
        return (text, key);
    }

    private async Task<Me> CallerAsync(CoreDbContext core, CancellationToken ct)
    {
        var caller = await HouseholdAccess.ResolveMemberAsync(core, "commitments", ct);
        var id = caller.PersonId!.Value;
        var children = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.GuardianId == id)
            .Select(g => g.ChildId)
            .ToListAsync(ct);
        return new Me(caller, id, [id, .. children]);
    }

    private static Task LogAsync(
        CoreDbContext core,
        Me me,
        Guid? subject,
        string tool,
        string outcome,
        int count
    ) =>
        HouseholdAccess.WriteAccessLogAsync(core, me.Caller, subject, Domain, tool, outcome, count);
}
