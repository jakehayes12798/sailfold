using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>A linked caller and which person-scoped smart home data they may see.</summary>
/// <param name="Caller">The caller.</param>
/// <param name="People">The caller and the children they are an active guardian of.</param>
public sealed record SmartHomeViewer(HouseholdCaller Caller, IReadOnlyList<Guid> People)
{
    /// <summary>Whether the viewer may see something with this audience: household-wide (null) or one of their people.</summary>
    /// <param name="subjectId">The audience.</param>
    /// <returns>True when visible.</returns>
    public bool CanSee(Guid? subjectId) => subjectId is not { } id || People.Contains(id);
}

/// <summary>
/// The single place smart home authorization is decided (ADR-0023). An entity is shared with the household or scoped to one
/// person, who is seen only by themselves and their active guardians. Only the configured owner manages the hub and allowlist, and
/// managing it does not let them read another adult's entities.
/// </summary>
public sealed class SmartHomeAccess(
    IDbContextFactory<CoreDbContext> coreFactory,
    SmartHomeOptions options
)
{
    /// <summary>The access-log domain.</summary>
    public const string Domain = "smarthome";

    /// <summary>Resolves a linked household caller.</summary>
    /// <param name="tool">The tool, for the access log.</param>
    /// <returns>The viewer.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<SmartHomeViewer> ViewerAsync(string tool)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        if (caller.PersonId is not { } me)
        {
            await HouseholdAccess.WriteAccessLogAsync(
                core,
                caller,
                null,
                Domain,
                tool,
                "denied",
                0
            );
            throw new UnauthorizedAccessException(
                "This login is not linked to a household person, so it cannot see smart home data. Ask the household administrator to link it with scripts/add-household-member.ps1."
            );
        }
        var children = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.GuardianId == me)
            .Select(g => g.ChildId)
            .ToListAsync();
        return new SmartHomeViewer(caller, [me, .. children]);
    }

    /// <summary>Requires the configured owner.</summary>
    /// <param name="tool">The tool, for the access log.</param>
    /// <returns>The viewer.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not linked or is not the owner.</exception>
    public async Task<SmartHomeViewer> OwnerAsync(string tool)
    {
        var viewer = await ViewerAsync(tool);
        if (!IsOwner(viewer.Caller))
        {
            await LogAsync(viewer.Caller, null, tool, "denied", 0);
            throw new UnauthorizedAccessException(
                $"Only the login set in {SmartHomeOptions.Section}:Owner may connect Home Assistant or choose its entities. Ask that person to do it."
            );
        }
        return viewer;
    }

    /// <summary>Whether the caller is the configured owner.</summary>
    /// <param name="caller">The caller.</param>
    /// <returns>True for the owner.</returns>
    public bool IsOwner(HouseholdCaller caller) =>
        options.Owner.Length > 0
        && string.Equals(caller.Login, options.Owner, StringComparison.Ordinal);

    /// <summary>Appends to the access log.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="subjectId">The person concerned, if any.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="outcome"><c>allowed</c> or <c>denied</c>.</param>
    /// <param name="count">Records returned.</param>
    /// <returns>A task that completes when saved.</returns>
    public async Task LogAsync(
        HouseholdCaller caller,
        Guid? subjectId,
        string tool,
        string outcome,
        int count
    )
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        await HouseholdAccess.WriteAccessLogAsync(
            core,
            caller,
            subjectId,
            Domain,
            tool,
            outcome,
            count
        );
    }

    /// <summary>The household this database holds.</summary>
    /// <returns>Its id.</returns>
    public async Task<Guid> HouseholdIdAsync()
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        return await core.Households.Select(h => h.Id).FirstAsync();
    }

    /// <summary>Names of the household's people, by id.</summary>
    /// <returns>The names.</returns>
    public async Task<Dictionary<Guid, string>> PeopleAsync()
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        return await core
            .DataSubjects.AsNoTracking()
            .Where(s => s.Kind == DataSubjectKind.Person)
            .ToDictionaryAsync(s => s.Id, s => s.DisplayName);
    }

    /// <summary>Who may see something scoped to one person: that person and their active guardians.</summary>
    /// <param name="subjectId">The person.</param>
    /// <returns>Their ids.</returns>
    public async Task<IReadOnlyList<Guid>> SeersAsync(Guid subjectId)
    {
        await using var core = await coreFactory.CreateDbContextAsync();
        var guardians = await HouseholdAccess
            .ActiveGuardianships(core)
            .Where(g => g.ChildId == subjectId)
            .Select(g => g.GuardianId)
            .ToListAsync();
        return [subjectId, .. guardians];
    }

    /// <summary>Turns an audience argument into a person id, or null for the whole household.</summary>
    /// <param name="audience"><c>household</c>, <c>me</c>, a person id or an exact display name.</param>
    /// <param name="viewer">The owner making the choice.</param>
    /// <returns>The audience.</returns>
    /// <exception cref="ArgumentException">The audience is blank, unknown or ambiguous.</exception>
    public async Task<Guid?> AudienceAsync(string? audience, SmartHomeViewer viewer)
    {
        var wanted = audience?.Trim() ?? "";
        if (wanted.Equals("household", StringComparison.OrdinalIgnoreCase))
            return null;
        if (wanted.Equals("me", StringComparison.OrdinalIgnoreCase))
            return viewer.Caller.PersonId;
        var people = await PeopleAsync();
        if (Guid.TryParse(wanted, out var id) && people.ContainsKey(id))
            return id;
        var named = people
            .Where(p => p.Value.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return named.Count == 1
            ? named[0].Key
            : throw new ArgumentException(
                "Say who may see this entity: 'household', 'me', or one household person's exact name or id. There is no default."
            );
    }
}
