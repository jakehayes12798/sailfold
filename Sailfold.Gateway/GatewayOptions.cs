using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>A household member allowed through the gateway. The subject is issuer-qualified: "{iss}|{sub}".</summary>
public class GatewayUser
{
    /// <summary>The subject claim that identifies the user in a sign-in token.</summary>
    public string Subject { get; set; } = "";
    /// <summary>The user's display name.</summary>
    public string Name { get; set; } = "";

    /// <summary>"read" or "write".</summary>
    public string Access { get; set; } = "read";
}

/// <summary>Settings for the web app and its browser sign-in, read from "Gateway:Web".</summary>
public class GatewayWebOptions
{
    /// <summary>The Auth0 Regular Web Application's client id. Web sign-in is off until it is set.</summary>
    public string? ClientId { get; set; }

    /// <summary>The Secrets Manager id of that application's client secret.</summary>
    public string? ClientSecretSecretId { get; set; }

    /// <summary>Development only: the client secret itself, from User Secrets.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>A browser session ends after this many minutes without a request.</summary>
    public int IdleMinutes { get; set; } = 30;

    /// <summary>A browser session ends this many hours after sign-in, however busy it is.</summary>
    public int AbsoluteHours { get; set; } = 8;

    /// <summary>The folder holding the built web app. Defaults to "webapp" beside the Gateway.</summary>
    public string? StaticRoot { get; set; }
}

/// <summary>The admin database explorer (ADR-0006), read from "Gateway:Admin". Off until every setting is present.</summary>
public class GatewayAdminOptions
{
    /// <summary>A second loopback address that Tailscale Funnel never maps, for example http://127.0.0.1:5181.</summary>
    public string? ListenUrl { get; set; }

    /// <summary>The tailnet-only HTTPS address that serves that listener. Same host as Gateway:PublicUrl, another port.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>The issuer-qualified logins, each also in Gateway:Users, that may use the explorer.</summary>
    public List<string> Users { get; set; } = [];

    /// <summary>Whether the explorer is configured.</summary>
    public bool Enabled => !string.IsNullOrWhiteSpace(ListenUrl);

    internal int Port => new Uri(ListenUrl!).Port;
}

/// <summary>Home server status and alerts, read from "Gateway:HostWatch".</summary>
public class GatewayHostWatchOptions
{
    /// <summary>The issuer-qualified logins that may ask for the status and receive alerts. Empty uses Gateway:Admin:Users.</summary>
    public List<string> Administrators { get; set; } = [];

    /// <summary>The status file. Defaults to host-status.json beside the Gateway log.</summary>
    public string? StatusPath { get; set; }
}

/// <summary>Gateway settings, read from the "Gateway" configuration section (User Secrets in development).</summary>
public class GatewayOptions
{
    /// <summary>The local address the gateway listens on.</summary>
    public string ListenUrl { get; set; } = "http://127.0.0.1:5180";

    /// <summary>The public HTTPS address clients will use (the Funnel URL), used in OAuth discovery metadata.</summary>
    public string PublicUrl { get; set; } = "http://127.0.0.1:5180";

    /// <summary>OIDC issuer (for example the Auth0 tenant URL).</summary>
    public string? Authority { get; set; }

    /// <summary>The API identifier tokens must be issued for.</summary>
    // Compatibility: identity provider APIs and issued tokens carry this identifier, so it keeps the old product name.
    public string Audience { get; set; } = "guardianeye-mcp";

    /// <summary>Development only: signs locally minted test tokens. Never set outside Development.</summary>
    public string? DevSigningKey { get; set; }
    /// <summary>The people allowed to sign in.</summary>
    public List<GatewayUser> Users { get; set; } = [];

    /// <summary>
    /// When true, every other token (AI connectors and any client not in <see cref="MobileClientIds">MobileClientIds</see>) also needs
    /// <see cref="GatewayPolicy.ReadScope">guardianeye:read</see> to reach anything and <see cref="GatewayPolicy.WriteScope">guardianeye:write</see>
    /// to write. Off by default so existing connectors keep working until the identity provider grants the scopes. Native mobile tokens
    /// and web app sessions always need them, whatever this says.
    /// </summary>
    public bool EnforceConnectorScopes { get; set; }

    /// <summary>Auth0 native client IDs whose access also requires explicit Sailfold scopes.</summary>
    public string[] MobileClientIds { get; set; } = [];

    /// <summary>Signed session identifier stable over token renewals. Set only when issued for all native logins.</summary>
    public string? MobileSessionClaim { get; set; }

    /// <summary>The web app and its browser sign-in.</summary>
    public GatewayWebOptions Web { get; set; } = new();

    /// <summary>The admin database explorer.</summary>
    public GatewayAdminOptions Admin { get; set; } = new();

    /// <summary>Home server status and alerts.</summary>
    public GatewayHostWatchOptions HostWatch { get; set; } = new();

    private List<string> HostAdministrators =>
        HostWatch.Administrators.Count > 0 ? HostWatch.Administrators : Admin.Users;

    internal bool HasHostAdministrators => HostAdministrators.Count > 0;

    internal bool IsHostAdministrator(string login) => HostAdministrators.Contains(login, StringComparer.Ordinal);

    /// <summary>Every address the Gateway listens on.</summary>
    internal string ListenUrls => Admin.Enabled ? $"{ListenUrl};{Admin.ListenUrl}" : ListenUrl;

    /// <summary>The linked, issuer-qualified household owner allowed to manage pet care shares.</summary>
    public string? PetCareShareOwner { get; set; }

    internal bool IsMobile(ClaimsPrincipal principal) =>
        ClientsOf(principal).Any(id => MobileClientIds.Contains(id, StringComparer.Ordinal));

    /// <summary>Whether the caller is the web app, which is first party and not an AI connector.</summary>
    internal bool IsWeb(ClaimsPrincipal principal) =>
        !string.IsNullOrWhiteSpace(Web.ClientId)
        && ClientsOf(principal).Contains(Web.ClientId, StringComparer.Ordinal);

    private static IEnumerable<string> ClientsOf(ClaimsPrincipal principal) =>
        principal.FindAll("azp").Concat(principal.FindAll("client_id")).Select(c => c.Value);

    /// <summary>Reads the gateway settings from configuration.</summary>
    /// <param name="config">The application configuration.</param>
    public static GatewayOptions From(IConfiguration config)
    {
        var o = new GatewayOptions();
        config.GetSection("Gateway").Bind(o);
        return o;
    }

    /// <summary>Fails closed: refuses to start without real token validation, or with the dev key outside Development.</summary>
    public void Validate(bool isDevelopment)
    {
        var configuredAddresses = ListenUrl.Split(
            ';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (
            configuredAddresses.Length == 0
            || configuredAddresses.Any(address =>
                !Uri.TryCreate(address, UriKind.Absolute, out var uri)
                || !uri.IsLoopback
                || uri.Scheme != Uri.UriSchemeHttp
            )
        )
            throw new InvalidOperationException(
                "Every Gateway:ListenUrl address must be loopback; expose it with Tailscale Funnel instead of binding publicly."
            );
        if (
            !isDevelopment
            && (
                !Uri.TryCreate(PublicUrl, UriKind.Absolute, out var publicUri)
                || publicUri.Scheme != Uri.UriSchemeHttps
            )
        )
            throw new InvalidOperationException(
                "Gateway:PublicUrl must be an HTTPS URL outside Development."
            );
        if (!string.IsNullOrEmpty(DevSigningKey))
        {
            if (!isDevelopment)
                throw new InvalidOperationException(
                    "Gateway:DevSigningKey is only allowed when ASPNETCORE_ENVIRONMENT=Development."
                );
            if (DevSigningKey.Length < 32)
                throw new InvalidOperationException(
                    "Gateway:DevSigningKey must be at least 32 characters."
                );
        }
        else if (string.IsNullOrWhiteSpace(Authority))
        {
            throw new InvalidOperationException(
                "Set Gateway:Authority (OIDC issuer). The gateway does not run without token validation."
            );
        }
        if (!isDevelopment && !string.IsNullOrEmpty(Web.ClientSecret))
            throw new InvalidOperationException(
                "Gateway:Web:ClientSecret is only allowed when ASPNETCORE_ENVIRONMENT=Development. Set Gateway:Web:ClientSecretSecretId instead."
            );
        if (Web.IdleMinutes is < 1 or > 1440 || Web.AbsoluteHours is < 1 or > 24)
            throw new InvalidOperationException(
                "Gateway:Web:IdleMinutes must be 1 to 1440 and Gateway:Web:AbsoluteHours 1 to 24."
            );
        if (Web.ClientId is { Length: > 0 } webClient && MobileClientIds.Contains(webClient))
            throw new InvalidOperationException(
                "Gateway:Web:ClientId is also in Gateway:MobileClientIds. The web app needs its own Auth0 application."
            );
        if (Users.Count == 0)
            throw new InvalidOperationException(
                "Gateway:Users is empty; nobody could sign in. Add at least one user."
            );
        foreach (var user in Users)
            if (user.Access is not ("read" or "write"))
                throw new InvalidOperationException(
                    $"User '{user.Name}': Access must be 'read' or 'write'."
                );
        ValidateAdmin(configuredAddresses, isDevelopment);
        foreach (var administrator in HostWatch.Administrators)
            if (!Users.Any(u => string.Equals(u.Subject, administrator, StringComparison.Ordinal)))
                throw new InvalidOperationException(
                    $"Gateway:HostWatch:Administrators has '{administrator}', which is not the Subject of any Gateway:Users entry. Add the member first, or correct the value."
                );
    }

    private void ValidateAdmin(string[] mainAddresses, bool isDevelopment)
    {
        if (!Admin.Enabled)
        {
            if (Admin.Users.Count > 0 || !string.IsNullOrWhiteSpace(Admin.PublicUrl))
                throw new InvalidOperationException(
                    "Gateway:Admin has Users or PublicUrl but no ListenUrl. Set Gateway:Admin:ListenUrl (for example http://127.0.0.1:5181), or remove the Gateway:Admin settings."
                );
            return;
        }
        if (!Uri.TryCreate(Admin.ListenUrl, UriKind.Absolute, out var listen)
            || !listen.IsLoopback || listen.Scheme != Uri.UriSchemeHttp || listen.Port == 0)
            throw new InvalidOperationException(
                $"Gateway:Admin:ListenUrl '{Admin.ListenUrl}' is not a plain-HTTP loopback address with a port. Use for example http://127.0.0.1:5181."
            );
        if (mainAddresses.Any(a => new Uri(a).Port == listen.Port))
            throw new InvalidOperationException(
                $"Gateway:Admin:ListenUrl uses port {listen.Port}, which Gateway:ListenUrl also uses. Funnel maps that port, so give the admin listener its own."
            );
        if (!Uri.TryCreate(Admin.PublicUrl, UriKind.Absolute, out var served)
            || !Uri.TryCreate(PublicUrl, UriKind.Absolute, out var site)
            || !isDevelopment && (served.Scheme != Uri.UriSchemeHttps
                || !string.Equals(served.Host, site.Host, StringComparison.OrdinalIgnoreCase)
                || served.Port == site.Port))
            throw new InvalidOperationException(
                $"Gateway:Admin:PublicUrl '{Admin.PublicUrl}' must be the tailnet-only HTTPS address on the same host as Gateway:PublicUrl with another port (for example :8443), so the web sign-in cookie reaches it."
            );
        if (Admin.Users.Count == 0)
            throw new InvalidOperationException(
                "Gateway:Admin:Users is empty, so nobody could use the explorer. Add an administrator's issuer|subject, or remove the Gateway:Admin settings."
            );
        foreach (var admin in Admin.Users)
            if (!Users.Any(u => string.Equals(u.Subject, admin, StringComparison.Ordinal)))
                throw new InvalidOperationException(
                    $"Gateway:Admin:Users has '{admin}', which is not the Subject of any Gateway:Users entry. Add the member first, or correct the value."
                );
    }

    /// <summary>Validates effective listener addresses after Kestrel has applied all configuration sources.</summary>
    public static void ValidateBoundAddresses(
        IEnumerable<string> addresses,
        string publicUrl,
        bool isDevelopment
    )
    {
        var bound = addresses.ToArray();
        if (
            bound.Length == 0
            || bound.Any(address =>
                !Uri.TryCreate(address, UriKind.Absolute, out var uri)
                || !uri.IsLoopback
                || uri.Scheme != Uri.UriSchemeHttp
            )
        )
            throw new InvalidOperationException(
                "The gateway bound a non-loopback or non-HTTP address. Only plain HTTP loopback listeners are allowed."
            );
        if (
            !isDevelopment
            && (
                !Uri.TryCreate(publicUrl, UriKind.Absolute, out var publicUri)
                || publicUri.Scheme != Uri.UriSchemeHttps
            )
        )
            throw new InvalidOperationException(
                "Gateway:PublicUrl must be an HTTPS URL outside Development."
            );
    }
}

/// <summary>Per-tool rules for the remote surface.</summary>
public static class GatewayPolicy
{
    /// <summary>The authorization policy for a signed-in user on the allow-list.</summary>
    public const string KnownUser = "known-user";
    /// <summary>The claim that carries the caller's access level.</summary>
    public const string AccessClaim = "ge:access";
    // Compatibility: the scopes are permissions of the identity provider's API, granted to apps and connectors, so they keep the old name.
    /// <summary>The token scope that allows reading.</summary>
    public const string ReadScope = "guardianeye:read";
    /// <summary>The token scope that allows changes.</summary>
    public const string WriteScope = "guardianeye:write";

    /// <summary>Claim added when a write-level member's token lacks <see cref="WriteScope">guardianeye:write</see>, so a denial can say why.</summary>
    public const string MissingScopeClaim = "ge:missing-scope";

    // Anything not listed here is denied.
    private static readonly HashSet<string> ReadTools =
    [
        "list_pets",
        "get_pet_record",
        "export_pet_fhir",
        "get_measurement_history",
        "get_upcoming_due",
        "get_health_reminders",
        "get_lab_orders",
        "list_documents",
        "list_attachments",
        "get_attachment",
        "list_health_people",
        "search_health_records",
        "get_health_record",
        "list_health_documents",
        "list_health_providers",
        "list_health_shares",
        "get_health_access_log",
        "get_current_health_list",
        "get_conflicts",
        "list_connectable_health_systems",
        "list_plaid_connections",
        "list_finance_accounts",
        "list_finance_shares",
        "get_account_balances",
        "list_investment_holdings",
        "get_transactions",
        "get_spending_summary",
        "list_credit_reports",
        "list_vehicles",
        "get_vehicle_history",
        "get_vehicle_due",
        "get_vehicle_vin",
        "list_liabilities",
        "list_bill_history",
        "get_liability_history",
        "list_recurring_charges",
        "get_recurring_charge_history",
        "get_credit_report_data",
        "search_credit_report_data",
        "get_screen_time",
        "get_app_usage",
        "list_usage_devices",
        "list_watch_list",
        "get_smart_home_status",
        "get_smart_home_states",
        "get_smart_home_history",
        "list_home_assistant_entities",
        "get_smart_home_control",
        "get_sailfold_version",
        HostStatusTools.ToolName,
        HostStatusTools.FileCheckToolName,
        SignedInPersonTools.ToolName,
        "list_mobile_devices",
        ActivityTools.ListTool,
        ActivityTools.GetPreferencesTool,
        TimelineTools.ListTool,
        ConnectedServiceTools.ListTool,
        InboundEventTools.ListTool,
        InboundEventTools.SetupTool,
        PushTools.StatusTool,
        "get_mobile_authority",
        "list_sailfold_actions",
        "list_sailfold_action_history",
        "list_call_recordings",
        "list_mailboxes",
        "search_email",
        "get_email_message",
        "list_goals",
        "get_goal_progress",
        "list_goal_check_ins",
        "suggest_goal_check_ins",
        "list_commitments",
        "get_commitment",
        "list_weather_locations",
        "get_weather_forecast",
        "get_weather_alerts",
        HostedPetAskTools.ToolName,
    ];

    // start_health_connection is remote by design (ADR-0014): it only hands back a sign-in link, for a person the caller may connect.
    // start_plaid_link is remote by the same reasoning: it only hands back a Plaid Link address for a person the caller may link, and sync_finance_item only refreshes data the caller may already read.
    // start_credit_report_import only returns a short-lived, single-use upload URL. Credit-report deletion is allowed only for the person or an active guardian.
    // list_call_recordings returns metadata only and delete_call_recording is limited to the person, their active guardians and the household for pets; neither returns or plays audio.
    // get_vehicle_vin is remote and read-level, but the Lens returns a VIN only to the vehicle's owner or their guardian.
    // The smart home tools read Home Assistant; connecting and choosing entities are limited to the configured owner, and the token is typed on a gateway page. No tool switches a device: a person confirms on a gateway page (ADR-0023).
    // Goal tools are remote: every goal is private to its owner and their guardians until shared with a named person, and there is no local Goals server.
    // export_pet_fhir is remote by design: it is a read-only view of the same pet records that get_pet_record exposes.
    // list_bill_history reads stored observations only and refuses anyone who is not an adult household member.
    // Never remote: get_all_bills (it signs in to the bill providers with logins only the host holds), import_document, import_health_file and import_call_recording (they read files on the host PC), import_pet_portal_records (it writes a user-supplied portal snapshot locally), add_pet_clinic, update_pet_clinic and list_pet_clinics (a saved portal address is where the owner later types a password, so only someone at the host may change it), extract_pet_pdf_records, list_pet_extraction_candidates, approve_pet_extraction_candidate and reject_pet_extraction_candidate (extraction reads a file on the host PC and approval writes medical records, ADR-0016), share_health_data, add_health_provider, merge_health_providers and delete_health_provider (they widen access, add sources, or rewrite or remove household-wide provider records),
    // the call transcript tools transcribe_call_recording, search_call_recording_transcripts and get_call_recording_transcript (a transcript is the call's content),
    // and every medical-record edit and delete tool. Reminder lifecycle tools only change the separate reminder state. Health tools only ever return what the caller's linked person may see (ADR-0006).

    /// <summary>The access level recorded on the signed-in user.</summary>
    /// <param name="user">The signed-in user.</param>
    /// <returns>The access level, or null when the user has none.</returns>
    public static string? AccessOf(ClaimsPrincipal? user) => user?.FindFirst(AccessClaim)?.Value;

    /// <summary>Whether the access level permits calling a tool.</summary>
    /// <param name="access">The caller's access level.</param>
    /// <param name="tool">The tool's name.</param>
    public static bool Allows(string? access, string tool) =>
        access switch
        {
            "write" => ReadTools.Contains(tool)
                || GatewayMutationPolicy.Classify(tool) is not null
                || tool == "verify_sailfold_setup",
            "read" => ReadTools.Contains(tool),
            _ => false,
        };

    /// <summary>Whether a tool only reads, so a read-level member may call it.</summary>
    /// <param name="tool">The MCP tool name.</param>
    /// <returns>Whether the tool is on the read list.</returns>
    internal static bool IsReadTool(string tool) => ReadTools.Contains(tool);

    /// <summary>Whether this request may call a tool: the member's access level and every per-tool session rule.</summary>
    /// <param name="config">Gateway settings.</param>
    /// <param name="http">The current request, or <see langword="null"/> outside a request.</param>
    /// <param name="tool">The MCP tool name.</param>
    /// <returns>Whether the tool is listed to and may be run by this caller.</returns>
    internal static bool MayCall(GatewayOptions config, HttpContext? http, string tool) =>
        Allows(AccessOf(http?.User), tool)
        && PetCareShareTools.Available(config, http?.User, tool)
        && HostStatusTools.Available(config, http?.User, tool)
        && MobileDevices.Available(http, tool)
        && ConfirmedActionTools.DirectCallAllowed(http, tool);

    /// <summary>The message returned to a caller refused a tool.</summary>
    /// <param name="user">The refused caller.</param>
    /// <param name="tool">The tool that was called.</param>
    /// <returns>
    /// Names the missing scope and the next step when the token's scope is the only reason for the refusal; otherwise a message that
    /// does not reveal what other accounts may call.
    /// </returns>
    public static string DeniedMessage(ClaimsPrincipal? user, string tool) =>
        user?.FindFirst(MissingScopeClaim)?.Value is { } scope
        && !Allows(AccessOf(user), tool)
        && Allows("write", tool)
            ? $"Not permitted: '{tool}' changes data and this sign-in's token does not carry the {scope} scope. Ask the gateway administrator to grant that scope to this app at the identity provider, then disconnect and reconnect it."
            : $"Not permitted: '{tool}' is not available to this account over the remote connection.";
}

/// <summary>Sets the proxy and network allow-list used for forwarded client addresses.</summary>
public static class GatewayForwardedHeaders
{
    /// <summary>Trusts forwarded addresses only when the direct peer is an IPv4 or IPv6 loopback proxy.</summary>
    /// <param name="options">The forwarded-header options to configure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static void Configure(ForwardedHeadersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(System.Net.IPAddress.Loopback);
        options.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
    }
}

/// <summary>Adds the household access level to an authenticated caller if (and only if) they are on the allow-list.</summary>
public class HouseholdAccessClaims(GatewayOptions options) : IClaimsTransformation
{
    // One log line per member, client and granted scopes, not one per request.
    private readonly ConcurrentDictionary<(string, string, bool, bool), bool> reportedScopes =
        new();

    /// <inheritdoc />
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return Task.FromResult(principal);

        // Access is a local policy decision, never an identity-provider claim. Remove a claim
        // from every identity before consulting the allow-list, including on repeated transforms.
        var clone = principal.Clone();
        foreach (var identity in clone.Identities)
        {
            foreach (
                var claim in identity
                    .FindAll(c =>
                        c.Type is GatewayPolicy.AccessClaim or GatewayPolicy.MissingScopeClaim
                    )
                    .ToList()
            )
                identity.RemoveClaim(claim);
        }

        var iss = clone.FindFirst("iss")?.Value ?? "";
        var sub = clone.FindFirst("sub")?.Value ?? "";
        var key = $"{iss}|{sub}";
        var user = options.Users.FirstOrDefault(u =>
            string.Equals(u.Subject, key, StringComparison.Ordinal)
        );
        if (user is null)
            return Task.FromResult(clone);

        var access = user.Access;
        var scopes = clone
            .FindAll("scope")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);
        var canRead = scopes.Contains(GatewayPolicy.ReadScope);
        var canWrite = scopes.Contains(GatewayPolicy.WriteScope);
        // Mobile and web are Sailfold's own apps; every other client is an AI connector.
        var firstParty = options.IsMobile(clone) || options.IsWeb(clone);
        if (!firstParty)
            ReportConnectorScopes(clone, key, canRead, canWrite);
        if (firstParty || options.EnforceConnectorScopes)
        {
            if (!canRead)
                return Task.FromResult(clone);
            if (!canWrite && access == "write")
            {
                access = "read";
                ((ClaimsIdentity)clone.Identity!).AddClaim(
                    new Claim(GatewayPolicy.MissingScopeClaim, GatewayPolicy.WriteScope)
                );
            }
        }
        ((ClaimsIdentity)clone.Identity!).AddClaim(new Claim(GatewayPolicy.AccessClaim, access));
        return Task.FromResult(clone);
    }

    // Lets the administrator see what each connector's token carries, both before and after turning enforcement on. A token without
    // the read scope is refused before any tool runs, so this line is also the only record of why.
    private void ReportConnectorScopes(
        ClaimsPrincipal principal,
        string subject,
        bool canRead,
        bool canWrite
    )
    {
        var client = (principal.FindFirst("azp") ?? principal.FindFirst("client_id"))?.Value
            ?? "unknown";
        if (!reportedScopes.TryAdd((subject, client, canRead, canWrite), true))
            return;
        Log.Information(
            "Connector {Client} for {Subject} has guardianeye:read={HasRead} guardianeye:write={HasWrite}; Gateway:EnforceConnectorScopes={Enforced}. With enforcement on, a missing scope refuses that access: grant it to this application at the identity provider and reconnect.",
            client,
            subject,
            canRead,
            canWrite,
            options.EnforceConnectorScopes
        );
    }
}

/// <summary>Locally minted tokens for testing the gateway without an identity provider.</summary>
public static class DevTokens
{
    /// <summary>The issuer of development tokens.</summary>
    public const string Issuer = "https://dev.sailfold.local/";

    /// <summary>Creates a signed development token.</summary>
    /// <param name="options">The gateway settings that hold the signing values.</param>
    /// <param name="subject">The subject claim to put in the token.</param>
    public static string Mint(GatewayOptions options, string subject)
    {
        if (string.IsNullOrEmpty(options.DevSigningKey) || options.DevSigningKey.Length < 32)
            throw new InvalidOperationException(
                "Set Gateway:DevSigningKey (32+ characters) in User Secrets first."
            );
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = options.Audience,
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject,
                ["scope"] = $"{GatewayPolicy.ReadScope} {GatewayPolicy.WriteScope}",
            },
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.DevSigningKey)),
                SecurityAlgorithms.HmacSha256
            ),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
