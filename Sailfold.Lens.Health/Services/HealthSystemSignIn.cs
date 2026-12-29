using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace Sailfold.Lens.Health.Services;

/// <summary>One health system the household may connect from chat, including its OAuth client profile.</summary>
public sealed class HealthSystemDefinition
{
    /// <summary>The HTTPS FHIR R4 address registered for this health system.</summary>
    public string FhirBase { get; set; } = "";

    /// <summary>The display name for the configured health system.</summary>
    public string Name { get; set; } = "";

    /// <summary>Secrets Manager id of this system's client secret; empty means <see cref="HealthSystemOptions.ClientSecretId">ClientSecretId</see>.</summary>
    public string? ClientSecretId { get; set; }

    /// <summary>Optional BWS item id containing this system's public OAuth client id; takes precedence over the direct client id.</summary>
    public string? ClientIdSecretId { get; set; }

    /// <summary>Optional OAuth client id for this system; empty uses the configured default.</summary>
    public string? ClientId { get; set; }

    /// <summary>Set for a public client that uses PKCE and has no client secret.</summary>
    public bool PublicClient { get; set; }

    /// <summary>Explicit OAuth host allowed in addition to the FHIR host, for split-host SMART deployments.</summary>
    public string? TrustedAuthorizationHost { get; set; }
}

/// <summary>The OAuth client settings one sign-in uses.</summary>
/// <param name="ClientId">The OAuth client id.</param>
/// <param name="ClientSecret">The client secret, or null for a public client or when none is configured.</param>
/// <param name="ClientSecretId">The secret item id to keep with the connection; null means the configured default.</param>
/// <param name="PublicClient">True for a PKCE client without a secret.</param>
/// <param name="TrustedAuthorizationHost">A separate sign-in host allowed for this system, if any.</param>
public sealed record HealthClientProfile(
    string ClientId,
    string? ClientSecret,
    string? ClientSecretId,
    bool PublicClient,
    string? TrustedAuthorizationHost
);

/// <summary>
/// Settings for connecting from chat, read from <c>Sailfold:HealthSystems</c>. Only health systems listed in <see cref="Systems">Systems</see> can be
/// connected. Confidential-client secrets are only sent to that system's token endpoint; the assistant never chooses where they go.
/// </summary>
public sealed class HealthSystemOptions
{
    /// <summary>The shared OAuth client ID used by systems without their own registration ID.</summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Optional BWS item id whose value is the default public OAuth client id. Per-system client ID settings take precedence;
    /// this reference takes precedence over the direct default <see cref="ClientId">ClientId</see> value.
    /// </summary>
    public string? ClientIdSecretId { get; set; }

    /// <summary>The shared Bitwarden client secret item ID for confidential systems without an override.</summary>
    public string? ClientSecretId { get; set; }

    /// <summary>The https address registered with the portal, served by the gateway (<c>/health-systems/callback</c>).</summary>
    public string? RedirectUri { get; set; }

    /// <summary>The Bitwarden project ID used to store connection refresh tokens.</summary>
    public string? TokenProjectId { get; set; }

    /// <summary>Private health system definitions keyed by provider slug.</summary>
    public Dictionary<string, HealthSystemDefinition> Systems { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>Loads and validates the private health system definitions.</summary>
    public static HealthSystemOptions From(IConfiguration config)
    {
        const string section = "Sailfold:HealthSystems";
        var options = new HealthSystemOptions();
        config.GetSection(section).Bind(options);
        var endpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slug, system) in options.Systems)
        {
            var key = $"{section}:Systems:{slug}";
            if (!Regex.IsMatch(slug, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
                throw new InvalidOperationException(
                    $"{key} has an invalid slug. Use lowercase letters and digits separated by single hyphens."
                );
            if (string.IsNullOrWhiteSpace(system.Name))
                throw new InvalidOperationException(
                    $"{key}:Name is required. Set the provider display name."
                );
            system.Name = system.Name.Trim();
            system.FhirBase = system.FhirBase.Trim();
            if (
                !Uri.TryCreate(system.FhirBase, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrWhiteSpace(uri.Host)
            )
                throw new InvalidOperationException(
                    $"{key}:FhirBase must be an absolute HTTPS URL. Set the provider's registered FHIR R4 address."
                );
            if (!endpoints.Add(system.FhirBase.TrimEnd('/')))
                throw new InvalidOperationException(
                    $"{key}:FhirBase duplicates another definition. Keep one slug for this FHIR endpoint."
                );
        }
        return options;
    }

    /// <summary>True when everything needed to start and finish a sign-in is set.</summary>
    public bool IsConfigured =>
        (
            !string.IsNullOrWhiteSpace(ClientId)
            || !string.IsNullOrWhiteSpace(ClientIdSecretId)
            || Systems.Values.Any(s =>
                !string.IsNullOrWhiteSpace(s.ClientId)
                || !string.IsNullOrWhiteSpace(s.ClientIdSecretId)
            )
        )
        && !string.IsNullOrWhiteSpace(TokenProjectId)
        && Systems.Count > 0
        && Uri.TryCreate(RedirectUri, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps;

    /// <summary>The OAuth client id for a configured system: its own secret reference or value first, then the household default.</summary>
    /// <param name="slug">The system's configuration key.</param>
    /// <param name="system">The system definition.</param>
    /// <param name="readSecret">Reads a Secrets Manager item, given its id and what it is for.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The client id.</returns>
    /// <exception cref="InvalidOperationException">The secret cannot be read, or no client id is configured.</exception>
    public async Task<string> ResolveClientIdAsync(
        string slug,
        HealthSystemDefinition system,
        Func<string?, string, CancellationToken, Task<string?>> readSecret,
        CancellationToken ct
    )
    {
        var purpose = $"OAuth client ID for {system.Name}";
        string? clientId;
        string setting;
        if (!string.IsNullOrWhiteSpace(system.ClientIdSecretId))
        {
            clientId = await readSecret(system.ClientIdSecretId, purpose, ct);
            setting = $"Sailfold:HealthSystems:Systems:{slug}:ClientIdSecretId";
        }
        else if (!string.IsNullOrWhiteSpace(system.ClientId))
        {
            clientId = system.ClientId;
            setting = $"Sailfold:HealthSystems:Systems:{slug}:ClientId";
        }
        else if (!string.IsNullOrWhiteSpace(ClientIdSecretId))
        {
            clientId = await readSecret(ClientIdSecretId, purpose, ct);
            setting = "Sailfold:HealthSystems:ClientIdSecretId";
        }
        else
        {
            clientId = ClientId;
            setting = "Sailfold:HealthSystems:ClientId";
        }
        return string.IsNullOrWhiteSpace(clientId)
            ? throw new InvalidOperationException(
                $"No OAuth client id is configured for {system.Name}. Next step: the household administrator must set {setting} to a valid value and confirm its BWS item is readable."
            )
            : clientId;
    }

    /// <summary>
    /// The OAuth client profile for a sign-in started on the host: the configured system with this FHIR address supplies the same
    /// client id, public-client setting, secret and trusted authorization host as chat does. An address that is not configured
    /// uses the shared settings.
    /// </summary>
    /// <param name="fhirBase">The FHIR address given on the command line.</param>
    /// <param name="secretIdOverride">A client secret item id given on the command line, which wins over configuration.</param>
    /// <param name="readSecret">Reads a Secrets Manager item, given its id and what it is for.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="InvalidOperationException">No client id is configured, or a secret cannot be read.</exception>
    public async Task<HealthClientProfile> ResolveHostProfileAsync(
        string fhirBase,
        string? secretIdOverride,
        Func<string?, string, CancellationToken, Task<string?>> readSecret,
        CancellationToken ct
    )
    {
        var wanted = fhirBase.Trim().TrimEnd('/');
        var match = Systems.FirstOrDefault(s =>
            s.Value.FhirBase.TrimEnd('/').Equals(wanted, StringComparison.OrdinalIgnoreCase)
        );
        string clientId;
        var system = match.Value;
        if (system is not null)
            clientId = await ResolveClientIdAsync(match.Key, system, readSecret, ct);
        else
        {
            var shared = !string.IsNullOrWhiteSpace(ClientIdSecretId)
                ? await readSecret(ClientIdSecretId, "OAuth client ID", ct)
                : ClientId;
            clientId = string.IsNullOrWhiteSpace(shared)
                ? throw new InvalidOperationException(
                    "No OAuth client id is configured for this FHIR address. Set Sailfold:HealthSystems:ClientId, or add the system under Sailfold:HealthSystems:Systems with this address."
                )
                : shared;
        }
        if (system?.PublicClient == true)
            return new(clientId, null, null, true, system.TrustedAuthorizationHost);
        var own = !string.IsNullOrWhiteSpace(secretIdOverride) ? secretIdOverride
            : !string.IsNullOrWhiteSpace(system?.ClientSecretId) ? system.ClientSecretId
            : null;
        var effective = own ?? ClientSecretId;
        var secret = string.IsNullOrWhiteSpace(effective)
            ? null
            : await readSecret(effective, "health portal client secret", ct);
        return new(clientId, secret, own, false, system?.TrustedAuthorizationHost);
    }

    /// <summary>Lists configured slugs, names and FHIR addresses without exposing credentials.</summary>
    public IReadOnlyList<(string Slug, string Name, string FhirBase)> ConnectableSystems() =>
        [
            .. Systems
                .OrderBy(s => s.Key, StringComparer.Ordinal)
                .Select(s => (s.Key, s.Value.Name.Trim(), s.Value.FhirBase.Trim())),
        ];
}

/// <summary>A sign-in the server started and is waiting for the portal to return. Holds the PKCE verifier, so it never leaves the server.</summary>
public sealed record PendingHealthSignIn(
    string State,
    string Verifier,
    Guid CallerPersonId,
    string Login,
    Guid SubjectId,
    Guid ProviderId,
    string FhirBase,
    string? ClientSecretId,
    string ClientId,
    bool PublicClient,
    string? TrustedAuthorizationHost,
    DateTimeOffset ExpiresAt
)
{
    /// <summary>The display name of the person whose record is connected.</summary>
    public string PersonName { get; init; } = "";

    /// <summary>The provider's name.</summary>
    public string ProviderName { get; init; } = "";

    /// <summary>The portal's sign-in address, given only to the requester's browser.</summary>
    public string AuthorizeUrl { get; init; } = "";

    /// <summary>The connection the person already had to this provider when the sign-in started, if any.</summary>
    public Guid? ExistingConnectionId { get; init; }

    /// <summary>Whether that connection's disconnection had already started, so that signing in is meant to restore it.</summary>
    public bool ExistingWasDisconnecting { get; init; }
}

/// <summary>What became of a state value that came back from the portal.</summary>
public enum StateLookup
{
    /// <summary>No sign-in matches the value.</summary>
    Unknown,
    /// <summary>The sign-in expired or was already used.</summary>
    Expired,
    /// <summary>The sign-in is waiting to be finished.</summary>
    Pending,
}

/// <summary>
/// Sign-ins waiting for the portal, held in memory (lost on a restart, which only means asking for a new link). A state is good for
/// one use: <see cref="Take">Take</see> removes it, so a second return with the same value finds nothing. Spent and expired values are
/// remembered for a while so the person sees "expired or already used" instead of being sent on to the local sign-in.
/// </summary>
public sealed class HealthSignInStore(TimeProvider? clock = null, int capacity = 50)
{
    /// <summary>How long a started sign-in stays usable.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Remembered = TimeSpan.FromHours(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, PendingHealthSignIn> _pending = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _spent = new();
    // Sign-ins the portal has returned but that may still be finishing, so a disconnection can still stop them.
    private readonly ConcurrentDictionary<string, PendingHealthSignIn> _taken = new();
    private readonly ConcurrentDictionary<string, bool> _cancelled = new();
    // Makes moving a sign-in from pending to taken one step for Cancel, which would otherwise miss it in between.
    private readonly Lock _handover = new();

    /// <summary>Starts a sign-in and returns it. Any earlier one for the same person and provider is dropped. Fails when too many are waiting.</summary>
    public PendingHealthSignIn Add(
        string verifier,
        Guid callerPersonId,
        string login,
        Guid subjectId,
        Guid providerId,
        string fhirBase,
        string? clientSecretId,
        string clientId = "",
        bool publicClient = false,
        string? trustedAuthorizationHost = null
    )
    {
        var now = _clock.GetUtcNow();
        Purge(now);
        foreach (
            var old in _pending.Values.Where(p =>
                p.SubjectId == subjectId && p.ProviderId == providerId
            )
        )
            Spend(old.State, now);
        if (_pending.Count >= capacity)
            throw new InvalidOperationException(
                "Too many sign-ins are waiting. Try again in a few minutes."
            );
        var entry = new PendingHealthSignIn(
            SmartFhirSync.NewState(),
            verifier,
            callerPersonId,
            login,
            subjectId,
            providerId,
            fhirBase,
            clientSecretId,
            clientId,
            publicClient,
            trustedAuthorizationHost,
            now + Lifetime
        );
        _pending[entry.State] = entry;
        return entry;
    }

    /// <summary>Records what the Gateway's own page shows for a pending sign-in.</summary>
    /// <param name="pending">The sign-in returned by <c>Add</c>.</param>
    /// <param name="personName">Whose record it connects.</param>
    /// <param name="providerName">The provider.</param>
    /// <param name="authorizeUrl">The portal's sign-in address.</param>
    /// <param name="existing">The connection the person already has to the provider, or <see langword="null"/>.</param>
    public void Present(
        PendingHealthSignIn pending,
        string personName,
        string providerName,
        string authorizeUrl,
        HealthConnection? existing = null
    ) =>
        _pending.TryUpdate(
            pending.State,
            pending with
            {
                PersonName = personName,
                ProviderName = providerName,
                AuthorizeUrl = authorizeUrl,
                ExistingConnectionId = existing?.Id,
                ExistingWasDisconnecting = existing?.Status == HealthConnection.Disconnecting,
            },
            pending
        );

    /// <summary>A live sign-in, without consuming it.</summary>
    /// <param name="state">The one-use state.</param>
    /// <returns>The sign-in, or <see langword="null"/> when it is unknown, used or expired.</returns>
    public PendingHealthSignIn? Find(string? state) =>
        Peek(state) == StateLookup.Pending && _pending.TryGetValue(state!, out var pending) ? pending : null;

    /// <summary>Whether a value is a live sign-in, one that was used or timed out, or not ours. Does not consume it.</summary>
    public StateLookup Peek(string? state)
    {
        if (string.IsNullOrEmpty(state))
            return StateLookup.Unknown;
        if (_pending.TryGetValue(state, out var p))
            return p.ExpiresAt > _clock.GetUtcNow() ? StateLookup.Pending : StateLookup.Expired;
        return _spent.ContainsKey(state) ? StateLookup.Expired : StateLookup.Unknown;
    }

    /// <summary>Consumes a state once. Null when it is unknown, already used or expired.</summary>
    public PendingHealthSignIn? Take(string? state)
    {
        if (string.IsNullOrEmpty(state))
            return null;
        lock (_handover)
        {
            if (!_pending.TryRemove(state, out var entry))
                return null;
            var now = _clock.GetUtcNow();
            _spent[state] = now + Remembered;
            _taken[state] = entry;
            return entry.ExpiresAt > now ? entry : null;
        }
    }

    /// <summary>Stops every sign-in for one person and provider, including one the portal has already returned.</summary>
    /// <param name="subjectId">The person.</param>
    /// <param name="providerId">The provider.</param>
    public void Cancel(Guid subjectId, Guid providerId)
    {
        var now = _clock.GetUtcNow();
        lock (_handover)
        {
            foreach (var p in _pending.Values.Where(p => p.SubjectId == subjectId && p.ProviderId == providerId))
                Spend(p.State, now);
            foreach (var p in _taken.Values.Where(p => p.SubjectId == subjectId && p.ProviderId == providerId))
                _cancelled[p.State] = true;
        }
    }

    /// <summary>Whether a sign-in that was already taken has since been cancelled.</summary>
    /// <param name="state">The sign-in's state value.</param>
    /// <returns><see langword="true"/> when it must not be finished.</returns>
    public bool IsCancelled(string state) => _cancelled.ContainsKey(state);

    private void Spend(string state, DateTimeOffset now)
    {
        if (_pending.TryRemove(state, out _))
            _spent[state] = now + Remembered;
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var (state, p) in _pending)
            if (p.ExpiresAt <= now)
                Spend(state, now);
        foreach (var (state, until) in _spent)
            if (until <= now)
            {
                _spent.TryRemove(state, out _);
                _taken.TryRemove(state, out _);
                _cancelled.TryRemove(state, out _);
            }
    }
}

/// <summary>
/// The same machine-wide lock <c>--health-connect</c> and <c>--health-sync-all</c> take, because two runs at once would race on a
/// rotating refresh token. A Windows mutex belongs to one thread, so a dedicated thread holds it until released.
/// </summary>
public class HealthSyncGate(string name = "Global\\Sailfold.SmartFhirSync")
{
    /// <summary>Takes the machine-wide sync lock.</summary>
    /// <param name="wait">How long to wait for it.</param>
    /// <returns>A handle that releases the lock when disposed, or null when it was not free in time.</returns>
    public virtual async Task<IDisposable?> TryEnterAsync(TimeSpan wait)
    {
        var entered = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var release = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            Mutex? mutex = null;
            var held = false;
            try
            {
                mutex = Open(name);
                try
                {
                    held = mutex.WaitOne(wait);
                }
                catch (AbandonedMutexException)
                {
                    held = true;
                }
                entered.TrySetResult(held);
                if (held)
                    release.Wait();
            }
            catch (Exception ex)
            {
                entered.TrySetException(ex);
            }
            finally
            {
                if (held)
                    try
                    {
                        mutex!.ReleaseMutex();
                    }
                    catch
                    { /* already released */
                    }
                mutex?.Dispose();
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();
        return await entered.Task ? new Releaser(release) : null;
    }

    /// <summary>
    /// The gateway (a virtual service account) and the scheduled refresh (the signed-in user) must open the same mutex, and a mutex's default
    /// security lets only its creator's identity in, so it is created with full control for authenticated local users (opening an existing mutex asks for it) (a home PC; the lock holds no data).
    /// </summary>
    private static Mutex Open(string name)
    {
        if (!OperatingSystem.IsWindows())
            return new Mutex(false, name);
        var security = new System.Security.AccessControl.MutexSecurity();
        security.AddAccessRule(
            new System.Security.AccessControl.MutexAccessRule(
                new System.Security.Principal.SecurityIdentifier(
                    System.Security.Principal.WellKnownSidType.AuthenticatedUserSid,
                    null
                ),
                System.Security.AccessControl.MutexRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow
            )
        );
        return System.Threading.MutexAcl.Create(false, name, out _, security);
    }

    private sealed class Releaser(ManualResetEventSlim release) : IDisposable
    {
        public void Dispose() => release.Set();
    }
}

/// <summary>What the callback did, in terms the gateway turns into a page. <see cref="NotOurs">NotOurs</see> means the state is not a server-side sign-in (the local <c>--health-connect</c> listener's), so the caller forwards it as before.</summary>
public enum HealthCallbackKind
{
    /// <summary>The return does not belong to a sign-in started here.</summary>
    NotOurs,
    /// <summary>The record was connected.</summary>
    Connected,
    /// <summary>The sign-in was no longer valid.</summary>
    Expired,
    /// <summary>Connecting failed.</summary>
    Failed,
}

/// <summary>The outcome of a finished sign-in.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Message">The text to show.</param>
public sealed record HealthCallbackResult(HealthCallbackKind Kind, string Message);

/// <summary>
/// Connecting a person's health record from chat. <see cref="StartAsync">StartAsync</see> (a tool call) checks the caller may connect that person
/// and returns the health system's sign-in address; <see cref="CompleteAsync">CompleteAsync</see> (the gateway's /health-systems/callback) consumes the state,
/// exchanges the code with the client secret from Secrets Manager and runs <see cref="HealthSystemConnector.CompleteConnectionAsync">HealthSystemConnector.CompleteConnectionAsync</see>.
/// The assistant never sees a code, token or secret (ADR-0014).
/// </summary>
public sealed class HealthSystemSignIn(
    HealthSystemOptions options,
    HealthSignInStore store,
    AccessService access,
    IDbContextFactory<HealthDbContext> healthFactory,
    IDbContextFactory<CoreDbContext> coreFactory,
    HealthSystemConnector connector,
    HttpClient http,
    Func<string?, string, CancellationToken, Task<string?>> readSecret,
    HealthSyncGate gate
)
{
    /// <summary>How long finishing a connection may take.</summary>
    public static readonly TimeSpan CompletionLimit = TimeSpan.FromMinutes(10);

    /// <summary>Whether connecting from chat is set up.</summary>
    public bool IsConfigured => options.IsConfigured;

    /// <summary>Lists health systems available for a new sign-in.</summary>
    public IReadOnlyList<(string Slug, string Name, string FhirBase)> ConnectableSystems() =>
        options.ConnectableSystems();

    private (string Slug, HealthSystemDefinition System) ResolveSystem(string? requested)
    {
        var systems = options.ConnectableSystems();
        var wanted = requested?.Trim();
        if (!string.IsNullOrEmpty(wanted))
        {
            var normalized = ProviderNameMatcher.Normalize(wanted);
            var hits = systems
                .Where(s =>
                    s.Slug.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    || s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    || (
                        normalized.Length > 0
                        && (
                            ProviderNameMatcher.Normalize(s.Slug) == normalized
                            || ProviderNameMatcher.Normalize(s.Name) == normalized
                        )
                    )
                )
                .ToList();
            if (hits.Count == 1)
                return (hits[0].Slug, options.Systems[hits[0].Slug]);
        }
        var available = string.Join("; ", systems.Select(s => $"{s.Slug} ({s.Name})"));
        throw new ArgumentException(
            (
                string.IsNullOrEmpty(wanted)
                    ? "No health system was given."
                    : $"'{wanted}' is not a health system this server can connect."
            )
                + $" Available: {available}. Next step: retry with one of these slugs; list_connectable_health_systems also shows each FHIR address."
        );
    }

    /// <summary>Starts a sign-in for a person the caller may connect (themself or a child they are an active guardian of) and returns the address to open.</summary>
    public async Task<(
        string Url,
        string Person,
        string Provider,
        DateTimeOffset ExpiresAt
    )> StartAsync(
        string? person,
        string providerName,
        string systemSlug,
        CancellationToken ct = default
    )
    {
        if (!options.IsConfigured)
            throw new ToolException(
                "Connecting a health record from chat is not set up on this server. Next step: the household administrator must configure Sailfold:HealthSystems (see 'Opt in to a health system' in docs/operations.md)."
            );
        var (resolvedSlug, system) = ResolveSystem(systemSlug);
        systemSlug = resolvedSlug;

        var (subject, caller) = await access.ResolveAsync(person, "start_health_connection");
        // Full reach is not enough: a person who was only shared someone's records cannot connect them. The person or their active guardian can.
        await using (var core = await coreFactory.CreateDbContextAsync(ct))
            if (
                caller.PersonId is not { } me
                || !await AccessService.CanManageAsync(core, me, subject.Id)
            )
            {
                await access.LogAsync(caller, subject.Id, "start_health_connection", "denied", 0);
                throw new UnauthorizedAccessException(
                    "Only a person, or their guardian, can connect their records."
                );
            }

        Provider provider;
        HealthConnection? existing;
        await using (var db = await healthFactory.CreateDbContextAsync(ct))
        {
            provider = await ProviderLookup.RequireAsync(db, providerName, ct);
            existing = await db
                .HealthConnections.AsNoTracking()
                .SingleOrDefaultAsync(c => c.SubjectId == subject.Id && c.ProviderId == provider.Id, ct);
        }

        var origin = system.FhirBase.TrimEnd('/');
        string clientId;
        try
        {
            clientId = await options.ResolveClientIdAsync(
                systemSlug,
                system,
                (id, what, token) => SecretCalls.RunAsync(what, () => readSecret(id, what, token)),
                ct
            );
        }
        catch (InvalidOperationException ex)
        {
            throw new ToolException(ex.Message, ex);
        }

        if (origin.Contains("fhir.epic.com", StringComparison.OrdinalIgnoreCase))
            throw new ToolException(
                $"{system.Name} points at Epic's sandbox, which holds made-up patients and cannot be connected to a real person. Next step: choose a production health system from list_connectable_health_systems."
            );
        SmartFhirSync.SmartConfiguration smart;
        try
        {
            smart = await SmartFhirSync.DiscoverDetailsAsync(
                http,
                origin,
                ct,
                system.TrustedAuthorizationHost
            );
        }
        catch (Exception ex)
            when (ex
                    is HttpRequestException
                        or InvalidOperationException
                        or ArgumentException
                        or System.Text.Json.JsonException
                        or TaskCanceledException
            )
        {
            Log.Warning(
                "Health portal sign-in could not read {Origin}'s sign-in endpoints: {Reason}",
                origin,
                ex.Message
            );
            throw new ToolException(
                $"Could not reach {system.Name}'s sign-in service ({ex.GetType().Name}). The full reason is in the Health Lens log. Next step: try again later; if it keeps failing, the household administrator should check the FHIR address for '{systemSlug}' in list_connectable_health_systems."
            );
        }

        var verifier = Pkce.NewVerifier();
        var secretId = system.ClientSecretId is { Length: > 0 } own ? own : null;
        var pending = store.Add(
            verifier,
            caller.PersonId!.Value,
            caller.Login,
            subject.Id,
            provider.Id,
            origin,
            system.PublicClient ? null : secretId,
            clientId,
            system.PublicClient,
            system.TrustedAuthorizationHost
        );
        var url = SmartFhirSync.BuildAuthorizeUrl(
            smart.AuthorizationEndpoint,
            origin,
            pending.ClientId,
            options.RedirectUri!,
            pending.State,
            verifier,
            offlineAccess: true,
            supportedScopes: smart.ScopesSupported
        );
        store.Present(pending, subject.Name, provider.Name, url, existing);
        await access.LogAsync(caller, subject.Id, "start_health_connection", "allowed", 0);
        // The caller gets Sailfold's own page, never the portal address: that page requires the requester's web session.
        var page = new Uri(options.RedirectUri!).GetLeftPart(UriPartial.Authority);
        return ($"{page}/health-systems/connect?state={pending.State}", subject.Name, provider.Name, pending.ExpiresAt);
    }

    /// <summary>The pending sign-in behind a link, for the Gateway's page. Does not consume it.</summary>
    /// <param name="state">The state from the link.</param>
    /// <returns>The sign-in, or <see langword="null"/> when it is unknown, used or expired.</returns>
    public PendingHealthSignIn? Find(string? state) => store.Find(state);

    /// <summary>
    /// Finishes a sign-in the portal has returned. Never throws for a bad or unknown state and never puts a token, code or secret in the
    /// message: the messages are plain text for the person's browser, and details go to the log.
    /// </summary>
    public async Task<HealthCallbackResult> CompleteAsync(
        string? state,
        string? code,
        string? error,
        Guid? browserPersonId
    )
    {
        var seen = store.Peek(state);
        if (seen == StateLookup.Unknown)
            return new HealthCallbackResult(HealthCallbackKind.NotOurs, "");
        var pending = store.Take(state);
        if (pending is null)
            return new HealthCallbackResult(
                HealthCallbackKind.Expired,
                "This sign-in link has expired or was already used. Ask your assistant for a new one."
            );
        if (browserPersonId != pending.CallerPersonId)
        {
            Log.Warning(
                "Health portal sign-in returned to a browser that is not signed in as the person who asked, so nothing was stored"
            );
            return new HealthCallbackResult(
                HealthCallbackKind.Failed,
                "Nothing was connected, because this browser is not signed in as the person who asked for the link. Ask your assistant for a new link, then open it in a browser signed in to your own Sailfold web app."
            );
        }
        if (error is not null || string.IsNullOrEmpty(code))
        {
            Log.Warning(
                "Health portal sign-in was not completed by the portal ({Error})",
                error ?? "no code"
            );
            return new HealthCallbackResult(
                HealthCallbackKind.Failed,
                "Sign-in did not complete. Ask your assistant to start again."
            );
        }

        using var scope = AuditContext.Begin(pending.Login, "remote", Guid.NewGuid().ToString("N"));
        using var limit = new CancellationTokenSource(CompletionLimit);
        var ct = limit.Token;
        SmartFhirSync.SmartTokens tokens;
        Provider provider;
        try
        {
            // The person or guardian must still be allowed to connect this person now, not only when the link was made.
            await using (var core = await coreFactory.CreateDbContextAsync(ct))
                if (
                    !await AccessService.CanManageAsync(
                        core,
                        pending.CallerPersonId,
                        pending.SubjectId
                    )
                )
                    return new HealthCallbackResult(
                        HealthCallbackKind.Failed,
                        "That sign-in is no longer allowed. Ask your assistant to start again."
                    );
            await using (var db = await healthFactory.CreateDbContextAsync(ct))
                provider = await db
                    .Providers.AsNoTracking()
                    .FirstAsync(p => p.Id == pending.ProviderId, ct);

            var (_, tokenUrl) = await SmartFhirSync.DiscoverAsync(
                http,
                pending.FhirBase,
                ct,
                pending.TrustedAuthorizationHost
            );
            var secret = pending.PublicClient
                ? null
                : await readSecret(
                    pending.ClientSecretId ?? options.ClientSecretId,
                    $"OAuth client secret for {new Uri(pending.FhirBase).Host}",
                    ct
                );
            tokens = await SmartFhirSync.ExchangeCodeAsync(
                http,
                tokenUrl,
                pending.ClientId,
                secret,
                code,
                options.RedirectUri!,
                pending.Verifier,
                ct
            );
        }
        catch (Exception ex)
        {
            Log.Warning("Health portal sign-in could not be exchanged: {Reason}", ex.Message);
            return new HealthCallbackResult(
                HealthCallbackKind.Failed,
                "Sign-in did not complete. Ask your assistant to start again."
            );
        }

        // Two runs at once would race on a rotating refresh token.
        IDisposable? held;
        try
        {
            held = await gate.TryEnterAsync(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
            Log.Warning("Health portal sign-in could not take the sync lock: {Reason}", ex.Message);
            held = null;
        }
        using var _ = held;
        if (held is null)
        {
            Log.Warning("Health portal sign-in found another health sync running");
            return new HealthCallbackResult(
                HealthCallbackKind.Failed,
                "Another refresh is running. Ask your assistant to start again in a minute."
            );
        }
        // Checked under the sync lock, which a disconnection also holds.
        const string Disconnected =
            "Nothing was connected, because this connection was disconnected while you were signing in. Ask your assistant for a new link if you still want to connect it.";
        if (store.IsCancelled(pending.State))
            return new HealthCallbackResult(HealthCallbackKind.Failed, Disconnected);
        try
        {
            // Another process, such as the local Health Lens, cannot reach this store, so the database has the last word.
            if (pending.ExistingConnectionId is { } existingId)
            {
                await using var db = await healthFactory.CreateDbContextAsync(ct);
                var current = await db
                    .HealthConnections.AsNoTracking()
                    .SingleOrDefaultAsync(c => c.Id == existingId, ct);
                if (
                    current is null
                    || current.Status == HealthConnection.Disconnecting && !pending.ExistingWasDisconnecting
                )
                    return new HealthCallbackResult(HealthCallbackKind.Failed, Disconnected);
            }
            var secretId = pending.ClientSecretId;
            await connector.CompleteConnectionAsync(
                http,
                pending.FhirBase,
                tokens,
                pending.SubjectId,
                provider,
                ct,
                secretId,
                pending.ClientId,
                pending.PublicClient,
                pending.TrustedAuthorizationHost
            );
            return new HealthCallbackResult(
                HealthCallbackKind.Connected,
                "Signed in. Your record is connected. You can close this tab."
            );
        }
        catch (Exception ex) when (ex is HealthPatientMismatchException or HealthPatientInUseException)
        {
            Log.Warning("Health portal sign-in was refused: {Reason}", ex.Message);
            return new HealthCallbackResult(HealthCallbackKind.Failed, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Warning("Health portal sign-in could not finish connecting: {Reason}", ex.Message);
            return new HealthCallbackResult(
                HealthCallbackKind.Failed,
                "Signed in, but connecting the record did not finish. Ask your assistant to check the connection."
            );
        }
    }
}
