using Sailfold.Core.Auditing;
using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Data;

/// <summary>A connected service as callers see it.</summary>
/// <param name="Id">The service's id.</param>
/// <param name="Name">The name shown in the launcher.</param>
/// <param name="Subtitle">What it is for, if said.</param>
/// <param name="Url">The address it opens, or null when none is entered.</param>
/// <param name="Icon">The icon key.</param>
/// <param name="Enabled">Whether the launcher shows it.</param>
public sealed record ConnectedServiceDetails(Guid Id, string Name, string? Subtitle, string? Url, string Icon, bool Enabled);

/// <summary>The result of adding a service.</summary>
/// <param name="Service">The stored service.</param>
/// <param name="AlreadyListed">True when it was already there and nothing was added.</param>
public sealed record ConnectedServiceAdded(ConnectedServiceDetails Service, bool AlreadyListed);

/// <summary>
/// The household's launcher entries. Every member linked to a person sees and changes the same list; row-level security and the
/// household filter here keep another household's entries out.
/// </summary>
/// <param name="coreFactory">The core database.</param>
public sealed class ConnectedServiceStore(IDbContextFactory<CoreDbContext> coreFactory)
{
    /// <summary>The icon used when none is chosen.</summary>
    public const string DefaultIcon = "app";

    /// <summary>The icons the apps can draw. packages/shared/src/services.ts holds the same list.</summary>
    public static readonly IReadOnlyList<string> Icons =
    [
        DefaultIcon, "video", "requests", "books", "search", "recipes", "games", "photos", "music", "files", "home",
    ];

    /// <summary>The longest name accepted.</summary>
    public const int MaxName = 60;

    /// <summary>The longest subtitle accepted.</summary>
    public const int MaxSubtitle = 120;

    /// <summary>The longest address accepted.</summary>
    public const int MaxUrl = 500;

    /// <summary>The most services one household keeps.</summary>
    public const int MaxServices = 50;

    private const string Domain = "services";

    /// <summary>Lists the household's services in launcher order, disabled ones included.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The services.</returns>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<ConnectedServiceDetails>> ListAsync(CancellationToken ct = default)
    {
        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (_, household) = await HouseholdAccess.ResolveMemberAsync(core, "connected services", ct);
        return (await OrderedAsync(core, household, ct)).Select(Details).ToList();
    }

    /// <summary>Adds a service at the end of the list. Adding one that is already there changes nothing.</summary>
    /// <param name="name">The name shown in the launcher.</param>
    /// <param name="subtitle">What it is for, or null.</param>
    /// <param name="url">Its http or https address, or null to enter it later.</param>
    /// <param name="icon">An icon key from <see cref="Icons">Icons</see>, or null for the default.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The stored service and whether it was already listed.</returns>
    /// <exception cref="ToolException">A value is not usable, the list is full, or the name is taken by another address.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<ConnectedServiceAdded> AddAsync(
        string? name,
        string? subtitle = null,
        string? url = null,
        string? icon = null,
        CancellationToken ct = default
    )
    {
        var (text, key) = Name(name);
        var described = Subtitle(subtitle);
        var address = Address(url);
        var iconKey = Icon(icon);

        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (caller, household) = await HouseholdAccess.ResolveMemberAsync(core, "connected services", ct);
        var rows = await OrderedAsync(core, household, ct);
        if (rows.FirstOrDefault(s => s.NameKey == key) is { } listed)
        {
            if (address is not null && address != listed.Url)
                throw new ToolException(
                    $"A connected service named '{listed.Name}' is already listed (id {listed.Id}) with a different address. Change it with update_connected_service, or add this one under another name."
                );
            return new ConnectedServiceAdded(Details(listed), true);
        }
        if (rows.Count >= MaxServices)
            throw new ToolException(
                $"The household already has {MaxServices} connected services, the most it can keep. Rename or re-use one with update_connected_service."
            );

        var service = new ConnectedService
        {
            HouseholdId = household,
            Name = text,
            NameKey = key,
            Subtitle = described,
            Url = address,
            IconKey = iconKey,
            SortOrder = rows.Count == 0 ? 0 : rows[^1].SortOrder + 1,
        };
        core.ConnectedServices.Add(service);
        await SaveAsync(core, text, ct);
        await LogAsync(core, caller, "add_connected_service", 1);
        return new ConnectedServiceAdded(Details(service), false);
    }

    /// <summary>Changes the values given; a null value keeps what is stored.</summary>
    /// <param name="id">The service's id.</param>
    /// <param name="name">A new name, or null.</param>
    /// <param name="subtitle">A new subtitle, an empty string to clear it, or null.</param>
    /// <param name="url">A new address, an empty string to clear it, or null.</param>
    /// <param name="icon">A new icon key, or null.</param>
    /// <param name="enabled">Whether the launcher shows it, or null.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The service after the change.</returns>
    /// <exception cref="ToolException">A value is not usable, the name is taken, or the household has no such service.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<ConnectedServiceDetails> UpdateAsync(
        string? id,
        string? name = null,
        string? subtitle = null,
        string? url = null,
        string? icon = null,
        bool? enabled = null,
        CancellationToken ct = default
    )
    {
        var serviceId = Id(id);
        var renamed = name is null ? default((string Text, string Key)?) : Name(name);
        var described = subtitle is null ? null : Subtitle(subtitle);
        var address = url is null ? null : Address(url);
        var iconKey = icon is null ? null : Icon(icon);

        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (caller, household) = await HouseholdAccess.ResolveMemberAsync(core, "connected services", ct);
        var service =
            await core.ConnectedServices.FirstOrDefaultAsync(s => s.Id == serviceId && s.HouseholdId == household, ct)
            ?? throw Missing(serviceId);
        if (renamed is { } value)
        {
            if (await core.ConnectedServices.AnyAsync(s => s.HouseholdId == household && s.Id != serviceId && s.NameKey == value.Key, ct))
                throw new ToolException(
                    $"Another connected service is already named '{value.Text}'. Choose a different name, or change that service instead."
                );
            (service.Name, service.NameKey) = value;
        }
        if (subtitle is not null)
            service.Subtitle = described;
        if (url is not null)
            service.Url = address;
        if (iconKey is not null)
            service.IconKey = iconKey;
        if (enabled is { } shown)
            service.IsEnabled = shown;
        if (core.ChangeTracker.HasChanges())
        {
            await SaveAsync(core, service.Name, ct);
            await LogAsync(core, caller, "update_connected_service", 1);
        }
        return Details(service);
    }

    /// <summary>Puts the services in the order given.</summary>
    /// <param name="ids">The id of every service, disabled ones included, each once, first to last.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The services in their new order.</returns>
    /// <exception cref="ToolException">The ids are not exactly the household's services.</exception>
    /// <exception cref="UnauthorizedAccessException">The login is not linked to a person.</exception>
    public async Task<IReadOnlyList<ConnectedServiceDetails>> ReorderAsync(IReadOnlyList<string>? ids, CancellationToken ct = default)
    {
        var order = (ids ?? []).Select(Id).ToList();
        if (order.Distinct().Count() != order.Count)
            throw new ToolException("The new order names a connected service twice. Send each id from list_connected_services once.");

        await using var core = await coreFactory.CreateDbContextAsync(ct);
        var (caller, household) = await HouseholdAccess.ResolveMemberAsync(core, "connected services", ct);
        var rows = await OrderedAsync(core, household, ct);
        var byId = rows.ToDictionary(s => s.Id);
        foreach (var unknown in order.Where(i => !byId.ContainsKey(i)))
            throw Missing(unknown);
        if (order.Count != rows.Count)
            throw new ToolException(
                $"The new order names {order.Count} of the household's {rows.Count} connected services. Send the id of every service from list_connected_services, disabled ones included."
            );
        for (var position = 0; position < order.Count; position++)
            byId[order[position]].SortOrder = position;
        if (core.ChangeTracker.HasChanges())
        {
            await core.SaveChangesAsync(ct);
            await LogAsync(core, caller, "reorder_connected_services", order.Count);
        }
        return order.Select(i => Details(byId[i])).ToList();
    }

    private static (string Text, string Key) Name(string? name)
    {
        var text = name?.Trim() ?? "";
        var key = NameKey.Normalize(text);
        if (key.Length == 0 || text.Length > MaxName || text.Any(char.IsControl))
            throw new ToolException(
                $"A connected service name needs at least one letter or digit, no line breaks and at most {MaxName} characters; this one has {text.Length} characters. Retry with such a name."
            );
        return (text, key);
    }

    private static string? Subtitle(string? subtitle)
    {
        var text = subtitle?.Trim() ?? "";
        if (text.Length > MaxSubtitle || text.Any(char.IsControl))
            throw new ToolException(
                $"A connected service subtitle has no line breaks and at most {MaxSubtitle} characters; this one has {text.Length} characters. Retry with a shorter one."
            );
        return text.Length == 0 ? null : text;
    }

    private static string? Address(string? url) => WebAddress.Normalize(url, "service address", MaxUrl);

    private static string Icon(string? icon)
    {
        var key = icon?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(key))
            return DefaultIcon;
        return Icons.Contains(key)
            ? key
            : throw new ToolException($"There is no service icon '{icon}'. Use one of: {string.Join(", ", Icons)}.");
    }

    private static Guid Id(string? id) =>
        Guid.TryParse(id, out var value)
            ? value
            : throw new ToolException($"'{id}' is not a connected service id. Use an id from list_connected_services.");

    private static ToolException Missing(Guid id) =>
        new($"The household has no connected service with id {id}. Use an id from list_connected_services.");

    private static Task<List<ConnectedService>> OrderedAsync(CoreDbContext core, Guid household, CancellationToken ct) =>
        core.ConnectedServices.Where(s => s.HouseholdId == household).OrderBy(s => s.SortOrder).ThenBy(s => s.NameKey).ToListAsync(ct);

    // Two members can save the same name at once; the unique index decides, and the loser is told what happened.
    private static async Task SaveAsync(CoreDbContext core, string name, CancellationToken ct)
    {
        try
        {
            await core.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ToolException(
                $"Another change saved a connected service named '{name}' at the same time. Read list_connected_services and retry if it is still needed.",
                ex
            );
        }
    }

    private static Task LogAsync(CoreDbContext core, HouseholdCaller caller, string tool, int count) =>
        HouseholdAccess.WriteAccessLogAsync(core, caller, null, Domain, tool, "allowed", count);

    private static ConnectedServiceDetails Details(ConnectedService s) =>
        new(s.Id, s.Name, s.Subtitle, s.Url, s.IconKey, s.IsEnabled);
}
