using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Sailfold.Core;
using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Core.Logging;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Gateway;
using Sailfold.Lens.Bills;
using Sailfold.Lens.Bills.Services;
using Sailfold.Lens.Coordination;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Services;
using Sailfold.Lens.Finance.Tools;
using Sailfold.Lens.Goals;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Sailfold.Lens.Mail;
using Sailfold.Lens.Media;
using Sailfold.Lens.Media.Tools;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Services;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Wellness;
using Sailfold.Lens.Wellness.Services;
using Sailfold.Lens.Weather;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog;
using Serilog.Events;

static void LoadServiceConfiguration(IConfigurationBuilder configuration)
{
    // The installer points the Gateway at its locked-down settings file.
    if (Environment.GetEnvironmentVariable("SAILFOLD_GATEWAY_CONFIG") is { Length: > 0 } path)
        configuration.AddJsonFile(path, optional: false, reloadOnChange: false);
}

// --== Dev helper: mint a local test token (Development only, loopback only) ==-- //
if (args.Contains("--mint-dev-token"))
{
    var cfg = new ConfigurationBuilder()
        .AddUserSecrets<GatewayOptions>()
        .AddEnvironmentVariables()
        .Build();
    var opts = GatewayOptions.From(cfg);
    var subject = args.SkipWhile(a => a != "--mint-dev-token").Skip(1).FirstOrDefault()
        ?? "dev-user";
    Console.WriteLine(DevTokens.Mint(opts, subject));
    return;
}

if (args.Contains("--encrypt-document-store") || args.Contains("--verify-document-store"))
{
    var documentBuilder = Host.CreateApplicationBuilder();
    documentBuilder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);
    LoadServiceConfiguration(documentBuilder.Configuration);
    var root = documentBuilder.Configuration["Sailfold:Documents:Root"]
        ?? "C:/Dev/sailfold-documents";
    var files = DocumentFiles.FromConfiguration(documentBuilder.Configuration);
    var encrypt = args.Contains("--encrypt-document-store");
    if (encrypt && !files.EncryptionEnabled)
        throw new InvalidOperationException(
            "Set Sailfold:Documents:EncryptionKeySecretId before running --encrypt-document-store."
        );
    var connection = DatabaseConnection.Resolve(
        documentBuilder.Configuration,
        "Sailfold.Gateway"
    );
    documentBuilder.Services.AddPetsLens(connection, root, files);
    documentBuilder.Services.AddHealthLens(connection, root, files);
    using var documentHost = documentBuilder.Build();
    await using var pets = await documentHost
        .Services.GetRequiredService<IDbContextFactory<PetsDbContext>>()
        .CreateDbContextAsync();
    await using var health = await documentHost
        .Services.GetRequiredService<IDbContextFactory<HealthDbContext>>()
        .CreateDbContextAsync();
    await using var core = await documentHost
        .Services.GetRequiredService<IDbContextFactory<CoreDbContext>>()
        .CreateDbContextAsync();
    var completed = 0;
    var failed = 0;
    await ProcessDocumentsAsync(pets.SourceDocuments.AsNoTracking());
    await ProcessDocumentsAsync(health.SourceDocuments.AsNoTracking());
    // Attached photos and videos are stored encrypted from the start, in their own folder, so this confirms the key still opens each one.
    var attachments = documentBuilder.Configuration[AttachmentStore.RootKey] is { Length: > 0 } photoRoot
        ? photoRoot
        : AttachmentStore.DefaultRoot;
    await foreach (var photo in core.Attachments.AsNoTracking().AsAsyncEnumerable())
    {
        try
        {
            await AttachmentStore.VerifyAsync(files, attachments, photo);
            completed++;
        }
        catch (Exception ex)
            when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            failed++;
            Console.Error.WriteLine(
                $"Attached photo or video {photo.Id} could not be verified ({ex.GetType().Name}). Check Sailfold:Attachments:Root and the document key, or restore the file from backup."
            );
        }
    }
    // Call recordings are stored encrypted from their first import, so this reads them to confirm the key still opens each one.
    await ProcessDocumentsAsync(
        core.CallRecordings.AsNoTracking()
            .Select(r => new SourceDocument
            {
                Id = r.Id,
                StoragePath = r.StoragePath,
                Sha256 = r.Sha256,
            })
    );
    Console.WriteLine($"Document store: {completed} verified, {failed} failed.");
    Environment.ExitCode = failed == 0 ? 0 : 1;
    return;

    async Task ProcessDocumentsAsync(IQueryable<SourceDocument> documents)
    {
        await foreach (var doc in documents.AsAsyncEnumerable())
        {
            try
            {
                var path = DocumentFiles.ResolveStoredPath(root, doc.StoragePath);
                if (encrypt)
                    await files.UpgradeAsync(path, doc.Sha256);
                else
                    await files.ReadAsync(path, doc.Sha256);
                completed++;
            }
            catch (Exception ex)
                when (ex
                        is IOException
                            or InvalidOperationException
                            or UnauthorizedAccessException
                            or FormatException
                )
            {
                failed++;
                var remedy = ex switch
                {
                    DocumentFileException safe => safe.Message,
                    FileNotFoundException or DirectoryNotFoundException =>
                        "The referenced payload is missing. Restore it from backup or reimport the original file.",
                    UnauthorizedAccessException =>
                        "The document file is inaccessible. Check the document store folder permissions and run verification again.",
                    InvalidOperationException =>
                        "The document key is unavailable. Configure the original Bitwarden document key and retry.",
                    FormatException =>
                        "The document digest is malformed. Check the database reference against the source backup.",
                    _ =>
                        $"The file read or replacement failed (I/O error 0x{ex.HResult:X8}). Check the document volume and permissions, then retry.",
                };
                Console.Error.WriteLine(
                    $"Stored document {doc.Id} could not be verified. {remedy}"
                );
            }
        }
    }
}

// --== Administrative: bring every schema up to date (run on the PC, like the Lenses' own --migrate) ==-- //
// Needs no gateway sign-in settings. Connects the way a local run does (the Secrets Manager id in Sailfold__Database__ConnectionStringSecretId, or an
// explicit Sailfold__Database__ConnectionString) and applies the core, pets, health, finance, bills, smart home, vehicles and wellness migrations, which are safe to repeat.
if (args.Contains("--migrate"))
{
    var migrateBuilder = Host.CreateApplicationBuilder();
    migrateBuilder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);
    SerilogSetup.Configure(
        includeConsoleSink: true,
        path: migrateBuilder.Configuration["Sailfold:Logging:FilePath"]
            ?? "C:/Dev/logs/sailfold-gateway.log"
    );
    // The progress lines below are the output; EF Core's per-statement logging would bury them.
    migrateBuilder.Logging.ClearProviders();
    var migrateConnection = DatabaseConnection.Resolve(
        migrateBuilder.Configuration,
        "Sailfold.Gateway"
    );
    var migrateDocuments = migrateBuilder.Configuration["Sailfold:Documents:Root"]
        ?? "C:/Dev/sailfold-documents";
    migrateBuilder.Services.AddPetsLens(migrateConnection, migrateDocuments);
    migrateBuilder.Services.AddHealthLens(migrateConnection, migrateDocuments);
    migrateBuilder.Services.AddFinanceLens(migrateConnection, migrateBuilder.Configuration);
    migrateBuilder.Services.AddRemoteBillHistory(migrateConnection);
    migrateBuilder.Services.AddSmartHomeLens(migrateConnection, migrateBuilder.Configuration);
    migrateBuilder.Services.AddVehiclesLens(migrateConnection);
    migrateBuilder.Services.AddWellnessLens(migrateConnection);
    using var migrateHost = migrateBuilder.Build();

    // Core first: the other schemas refer to people and households in it.
    await MigrateAsync<CoreDbContext>("core");
    await MigrateAsync<PetsDbContext>("pets");
    await MigrateAsync<HealthDbContext>("health");
    await MigrateAsync<FinanceDbContext>("finance");
    await migrateHost.Services.GetRequiredService<BillHistory>().MigrateAsync();
    Console.WriteLine("  bills: migrated");
    await MigrateAsync<SmartHomeDbContext>("smarthome");
    await MigrateAsync<VehiclesDbContext>("vehicles");
    await MigrateAsync<WellnessDbContext>("wellness");
    Console.WriteLine("Database is up to date.");
    await Log.CloseAndFlushAsync();
    return;

    async Task MigrateAsync<TContext>(string name)
        where TContext : DbContext
    {
        await using var db = await migrateHost
            .Services.GetRequiredService<IDbContextFactory<TContext>>()
            .CreateDbContextAsync();
        await db.Database.MigrateAsync();
        Console.WriteLine($"  {name}: migrated");
    }
}

// --== Build step: write the OpenAPI document and exit (docs/standards/http-api-guidelines.md) ==-- //
var openApiTarget = OpenApiExport.TargetOf(args);
var builder = WebApplication.CreateBuilder(args);
if (openApiTarget is null)
    builder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);

// Run as a Windows service when installed as one (a no-op when run from a console).
builder.Host.UseWindowsService();

if (openApiTarget is null)
    LoadServiceConfiguration(builder.Configuration);
else
    OpenApiExport.UseMadeUpSettings(builder);

// --== Administrative: prove the gateway's own Secrets Manager token reaches only the gateway project (Issue #146) ==-- //
// Run elevated with SAILFOLD_GATEWAY_CONFIG pointing at the installed settings file, so it checks the token and ids the service really uses.
// Prints pass or fail per check and never a secret's value.
if (args.Contains("--verify-secrets-access"))
{
    GatewaySecretsAccessOptions accessOptions;
    try
    {
        accessOptions = GatewaySecretsAccessOptions.Parse(args);
    }
    catch (ArgumentException ex)
    {
        Console.WriteLine(ex.Message);
        Environment.ExitCode = 2;
        return;
    }

    var hostToken = Environment.GetEnvironmentVariable(BwsAccessToken.EnvironmentVariable);
    var gatewayToken = BwsAccessToken.FromConfiguration(builder.Configuration);
    var accessChecks = await new GatewaySecretsAccessVerification(
        builder.Configuration,
        new BwsSecretsProbe(gatewayToken ?? ""),
        hostToken is { Length: > 0 } && hostToken != gatewayToken
            ? new BwsSecretsProbe(hostToken)
            : null,
        hostToken
    ).CheckAsync(accessOptions);
    Console.WriteLine(SetupVerification.FormatReport(accessChecks));
    Environment.ExitCode = accessChecks.All(result => result.Passed) ? 0 : 1;
    return;
}

var options = GatewayOptions.From(builder.Configuration);
if (args.Contains("--verify-setup"))
{
    var check = SetupVerification.CheckDatabaseSetting(builder.Configuration);
    if (!check.Passed)
    {
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(check));
        Environment.ExitCode = 1;
        return;
    }

    string verifyConnection;
    try
    {
        verifyConnection = DatabaseConnection.Resolve(builder.Configuration, "Sailfold.Gateway");
    }
    catch (InvalidOperationException)
    {
        Console.WriteLine(
            "The configured database connection could not be resolved. Check the Bitwarden machine credential, bws CLI, and database secret reference, then try --verify-setup again."
        );
        Environment.ExitCode = 1;
        return;
    }

    var verifyRoot = builder.Configuration["Sailfold:Documents:Root"]
        ?? "C:/Dev/sailfold-documents";
    builder.Services.AddPetsLens(verifyConnection, verifyRoot);
    builder.Services.AddHealthLens(verifyConnection, verifyRoot);
    builder.Services.AddFinanceLens(verifyConnection, builder.Configuration);
    builder.Services.AddSmartHomeLens(verifyConnection, builder.Configuration);
    builder.Services.AddVehiclesLens(verifyConnection);
    builder.Services.AddWellnessLens(verifyConnection);
    await using var verificationHost = builder.Build();
    var report = new SetupVerification(
        builder.Configuration,
        options,
        [
            new("gateway", BuildInfo.VersionOf<VersionTools>()),
            .. GatewayToolSurface
                .Lenses()
                .Select(lens => new ComponentVersion(
                    lens.Lens,
                    BuildInfo.VersionOf(lens.Marker.Assembly)
                )),
        ],
        verificationHost.Services
    );
    var checks = await report.CheckAsync();
    Console.WriteLine(SetupVerification.FormatReport(checks));
    Environment.ExitCode = checks.All(result => result.Passed) ? 0 : 1;
    return;
}

var minimumLevel = builder.Environment.IsProduction()
    ? LogEventLevel.Information
    : LogEventLevel.Debug;
var configuredMinimumLevel = builder.Configuration["Sailfold:Logging:MinimumLevel"];
if (
    !string.IsNullOrWhiteSpace(configuredMinimumLevel)
    && (
        !Enum.TryParse(configuredMinimumLevel, true, out minimumLevel)
        || !Enum.IsDefined(minimumLevel)
    )
)
    throw new InvalidOperationException(
        "Sailfold:Logging:MinimumLevel must be a Serilog level such as Information or Debug."
    );

SerilogSetup.Configure(
    includeConsoleSink: true,
    path: builder.Configuration["Sailfold:Logging:FilePath"]
        ?? "C:/Dev/logs/sailfold-gateway.log",
    minimumLevel: minimumLevel,
    quietFrameworkCategories: builder.Environment.IsProduction()
        && minimumLevel == LogEventLevel.Information
);
builder.Host.UseSerilog();

options.Validate(builder.Environment.IsDevelopment());
builder.WebHost.UseUrls(options.ListenUrls);

// The installed service carries its own least-privilege role as an explicit connection string in its protected settings file; a local run
// reads the shared connection string from Secrets Manager using the id in the Sailfold__Database__ConnectionStringSecretId environment variable (or the gateway's User Secrets).
var connectionString = DatabaseConnection.Resolve(builder.Configuration, "Sailfold.Gateway");
var documentRoot = builder.Configuration["Sailfold:Documents:Root"]
    ?? "C:/Dev/sailfold-documents";
var documentFiles = DocumentFiles.FromConfiguration(builder.Configuration);
builder.Services.AddPetsLens(connectionString, documentRoot, documentFiles);
var attachmentRoot = builder.Configuration[AttachmentStore.RootKey] is { Length: > 0 } configuredRoot
    ? configuredRoot
    : AttachmentStore.DefaultRoot;
builder.Services.AddSingleton<ConnectedServiceStore>();
builder.Services.AddSingleton(sp => new InboundWebhookStore(
    sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
    documentFiles,
    sp.GetRequiredService<TimeProvider>()
));
builder.Services.AddSingleton(sp => new AttachmentStore(
    sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
    sp.GetServices<IAttachmentTargets>(),
    attachmentRoot,
    documentFiles
));
// Profile photos of people and pets share the attachment store.
builder.Services.AddSingleton<IAttachmentTargets, ProfilePhotoTargets>();
builder.Services.AddHealthLens(connectionString, documentRoot, documentFiles, attachmentRoot);
builder.Services.AddSingleton<MobileRecordingDrafts>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MobileRecordingDrafts>());
builder.Services.AddHealthSystemSignIn(builder.Configuration, documentRoot);
builder.Services.AddFinanceLens(connectionString, builder.Configuration);
builder.Services.AddVehiclesLens(connectionString, documentFiles);
builder.Services.AddMailLens(builder.Configuration);
builder.Services.AddRemoteBillHistory(connectionString);
builder.Services.AddGoalsLens();
builder.Services.AddSingleton<IGoalActivitySource, AppUsageGoalSource>();
builder.Services.AddCoordinationLens();
builder.Services.AddWellnessLens(connectionString);
builder.Services.AddWeatherLens(builder.Configuration);
builder.Services.AddMediaLens();
var smartHomeEnabled = builder.Services.AddSmartHomeLens(connectionString, builder.Configuration);

// Which build each part is (git version stamped at build time), reported by the get_sailfold_version tool and logged at startup.
var componentVersions = new List<ComponentVersion>
{
    new("gateway", BuildInfo.VersionOf<VersionTools>()),
};
componentVersions.AddRange(
    GatewayToolSurface
        .Lenses(smartHomeEnabled)
        .Select(lens => new ComponentVersion(lens.Lens, BuildInfo.VersionOf(lens.Marker.Assembly)))
);
builder.Services.AddSingleton<IReadOnlyList<ComponentVersion>>(componentVersions);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AlertRules>();
builder.Services.AddHostedService<AlertRuleWorker>();
builder.Services.AddSingleton<RecordPruning>();
builder.Services.AddHostedService<RecordPruningWorker>();
builder.Services.AddTransient<HealthTools>();
builder.Services.AddSingleton<SetupVerification>();
builder.Services.AddApiDocs();
builder.Services.AddLocalChat(builder.Configuration);
builder.Services.AddSingleton<Sailfold.Gateway.Admin.AdminExplorer>();

// The Gateway binds only to loopback. Trust one forwarded client address only when the direct peer is local; remote callers
// cannot choose their rate-limit partition by supplying X-Forwarded-For.
builder.Services.Configure<ForwardedHeadersOptions>(o => GatewayForwardedHeaders.Configure(o));

string CallerPartition(HttpContext context)
{
    if (
        GatewayRateLimit.RouteName(context)
            is var route
        && (route is "mcp" or MobileRecordingEndpoint.Limit or WebRecordingEndpoint.Limit
                or AttachmentEndpoint.Limit
                or LocalChatEndpoint.Limit
            || PhoneUpload.Noun(route) is not null)
        && context.User.Identity?.IsAuthenticated == true
    )
    {
        var issuer = context.User.FindFirstValue("iss");
        var subject = context.User.FindFirstValue("sub");
        if (!string.IsNullOrWhiteSpace(issuer) && !string.IsNullOrWhiteSpace(subject))
            return $"{issuer}|{subject}";
    }
    return GatewayRateLimit.AddressPartition(context.Connection.RemoteIpAddress);
}

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (context, cancellationToken) =>
    {
        var error = GatewayRateLimit.RouteName(context.HttpContext) switch
        {
            { } upload when PhoneUpload.Noun(upload) is { } noun =>
                noun + " uploads reached the per-minute rate limit. Wait one minute and retry the same upload.",
            MobileRecordingEndpoint.Limit =>
                "Call recording requests reached the per-minute rate limit. Wait one minute and try again. Review an existing preview before uploading another file.",
            WebRecordingEndpoint.Limit =>
                "Recording playback reached the per-minute rate limit. Wait one minute, then press play again.",
            AttachmentEndpoint.Limit =>
                "Photo and video requests reached the per-minute rate limit. Wait one minute and retry. A repeated upload does not add a second copy.",
            InboundWebhookEndpoints.DeliveryLimit =>
                "Webhook deliveries reached the per-minute rate limit. Wait one minute and send the same event again with the same id.",
            _ => null,
        };
        await GatewayRateLimit.RejectedAsync(context.HttpContext, error, cancellationToken);
    };
    o.AddGatewayLimits(CallerPartition);
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IClaimsTransformation, HouseholdAccessClaims>();

builder
    .Services.AddAuthentication(o =>
    {
        o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        o.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        if (options.DevSigningKey is { Length: > 0 } devKey)
        {
            // Development only (Validate() refuses this outside Development): locally minted tokens.
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = DevTokens.Issuer,
                ValidAudience = options.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(devKey)),
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                NameClaimType = "sub",
            };
        }
        else
        {
            o.Authority = options.Authority;
            o.Audience = options.Audience;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                NameClaimType = "sub",
            };
        }
    })
    .AddMcp(o =>
    {
        o.ResourceMetadata = new ProtectedResourceMetadata
        {
            Resource = options.PublicUrl.TrimEnd('/') + "/mcp",
            AuthorizationServers = { options.Authority ?? options.PublicUrl },
            ScopesSupported = [GatewayPolicy.ReadScope, GatewayPolicy.WriteScope],
        };
    });

// Browser sign-in for the web app. A missing or broken setting leaves it off and everything else running.
string? webClientSecret = null;
try
{
    webClientSecret = WebSignIn.LoadClientSecret(builder.Configuration, options);
}
catch (InvalidOperationException ex)
{
    Log.Warning("Web sign-in is unavailable. {SettingProblem}", ex.Message);
}
builder.Services.AddWebSignIn(options, webClientSecret);

builder
    .Services.AddAuthorizationBuilder()
    .AddPolicy(GatewayPolicy.KnownUser, p =>
        p.RequireAuthenticatedUser().RequireClaim(GatewayPolicy.AccessClaim)
    );

var mcpServer = builder
    .Services.AddMcpServer(o =>
    {
        o.ServerInfo = BrandAssets.ServerInfo(options.PublicUrl);
        GatewayInstructions.Configure(o, smartHomeEnabled);
    })
    .WithHttpTransport(o => o.Stateless = true)
    .WithGatewayTools(smartHomeEnabled)
    .WithRequestFilters(f => GatewayToolFilters.Add(f, options));

try
{
    if (HostedPetModel.Load(builder.Configuration) is { } createHostedPetModel)
    {
        builder
            .Services.AddHttpClient(HostedPetModel.HttpClientName, http =>
            {
                http.Timeout = TimeSpan.FromSeconds(12);
                http.MaxResponseContentBufferSize = HostedPetModel.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
            )
            .RemoveAllLoggers();
        builder.Services.AddSingleton(sp =>
            createHostedPetModel(sp.GetRequiredService<IHttpClientFactory>())
        );
        mcpServer.WithTools<HostedPetAskTools>();
    }
}
catch (InvalidOperationException ex)
{
    Log.Warning("Hosted pet Ask is unavailable. {SettingProblem}", ex.Message);
}

// Phones and browsers share one dispatcher; each sender is set up, or fails, on its own.
var pushSenders = new List<Func<IServiceProvider, IPushProvider>>();
try
{
    if (FcmPushProvider.Load(builder.Configuration) is { } createFcmProvider)
    {
        builder
            .Services.AddHttpClient(FcmPushProvider.HttpClientName, http =>
            {
                http.Timeout = TimeSpan.FromSeconds(12);
                http.MaxResponseContentBufferSize = FcmPushProvider.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
            )
            .RemoveAllLoggers();
        pushSenders.Add(sp =>
            createFcmProvider(
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<ILogger<FcmPushProvider>>()
            )
        );
    }
}
catch (InvalidOperationException ex)
{
    Log.Warning("FCM push is unavailable. {SettingProblem}", ex.Message);
}

VapidKey? vapidKey = null;
try
{
    vapidKey = VapidKey.Load(builder.Configuration);
}
catch (InvalidOperationException ex)
{
    Log.Warning("Browser push is unavailable. {SettingProblem}", ex.Message);
}
if (vapidKey is not null)
{
    builder
        .Services.AddHttpClient(WebPushProvider.HttpClientName, http =>
            http.Timeout = TimeSpan.FromSeconds(12)
        )
        .ConfigurePrimaryHttpMessageHandler(() =>
            new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
        )
        // A subscription endpoint is a capability, so it must not reach the request log.
        .RemoveAllLoggers();
    pushSenders.Add(sp => new WebPushProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(WebPushProvider.HttpClientName),
        vapidKey,
        options.PublicUrl,
        sp.GetRequiredService<TimeProvider>(),
        sp.GetRequiredService<ILogger<WebPushProvider>>()
    ));
}

if (pushSenders.Count > 0)
{
    builder.Services.AddSingleton<IPushProvider>(sp => new PushProviders(
        [.. pushSenders.Select(create => create(sp))]
    ));
    builder.Services.AddSingleton(sp => new PushDispatcher(
        sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
        sp.GetRequiredService<IPushProvider>(),
        // Removing a member from Gateway:Users takes a restart, which this reads.
        login => options.Users.Any(u => string.Equals(u.Subject, login, StringComparison.Ordinal))
    ));
    builder.Services.AddHostedService<PushDispatchWorker>();
}

// Home server alerts run whenever someone is an administrator; without push they only record state.
if (options.HasHostAdministrators)
{
    builder.Services.AddSingleton(sp => new HostAlerts(
        sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
        sp.GetService<IPushProvider>(),
        options.IsHostAdministrator
    ));
    builder.Services.AddHostedService(sp => new HostWatchWorker(
        HostStatus.PathFrom(builder.Configuration),
        sp.GetRequiredService<HostAlerts>(),
        sp.GetRequiredService<TimeProvider>(),
        sp.GetRequiredService<ILogger<HostWatchWorker>>()
    ));
    builder.Services.AddHostedService(sp => new FileCheckWorker(
        new FileCheck(documentFiles, documentRoot, attachmentRoot),
        sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
        FileCheck.ReportPath(builder.Configuration),
        sp.GetRequiredService<HostAlerts>(),
        sp.GetRequiredService<TimeProvider>(),
        sp.GetRequiredService<ILogger<FileCheckWorker>>()
    ));
}

if (openApiTarget is not null)
    OpenApiExport.RemoveBackgroundWorkers(builder.Services);

var app = builder.Build();
Log.Information(
    "Sailfold starting: {Components} on {Runtime}",
    string.Join(", ", componentVersions.Select(c => $"{c.Component} {c.Version}")),
    System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription
);
Log.Information(
    "Gateway:EnforceConnectorScopes={Enforced}. Native mobile sign-ins always require Sailfold scopes.",
    options.EnforceConnectorScopes
);
var boundAddressesValidated = false;
// Outermost, so every JSON API error from the steps below is Problem Details.
app.UseApiProblems();
app.Use(
    async (context, next) =>
    {
        if (!Volatile.Read(ref boundAddressesValidated))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        await next();
    }
);
app.UseGatewaySecurity(options);
app.UseMemberSessions(options);

// Brand assets: public and static, so browsers and connector lists can show the mark.
var brandCache = "public, max-age=86400";
IResult Asset(string file, string mime) =>
    Results.Bytes(BrandAssets.Bytes(file), mime, null, false, null, null);
// The web app and its sign-in (ADR-0005).
app.MapWebApp(options);
app.MapWebSignIn(options);
app.MapWebPush(vapidKey?.PublicKey);
app.MapLocalChat();
app.MapApiDocs();
Sailfold.Gateway.Admin.AdminWeb.MapAdminExplorer(app, options);
foreach (
    var (route, file, mime) in new[]
    {
        ("/favicon.svg", "favicon.svg", "image/svg+xml"),
        ("/lockup.svg", "lockup.svg", "image/svg+xml"),
        ("/lockup-dark.svg", "lockup-dark.svg", "image/svg+xml"),
        ("/favicon.ico", "favicon.ico", "image/x-icon"),
        ("/apple-touch-icon.png", "apple-touch-icon.png", "image/png"),
        ("/icon-512.png", "icon-512.png", "image/png"),
    }
)
    app.MapGet(route, (HttpContext c) =>
        {
            c.Response.Headers.CacheControl = brandCache;
            return Asset(file, mime);
        })
        .AllowAnonymous();

// A health connection link opens this page first; going on to the portal needs the requester's web session.
app.MapHealthConnectPage();

// The health system app registers an HTTPS redirect. A sign-in started from chat (start_health_connection) is finished here, and only when the
// state is one the server issued, once, before it expires. Anything else is the local --health-connect sign-in: the browser (on the same PC) is
// handed on to its listener. The target is fixed, so it cannot be used to redirect anywhere else; the code in the query is useless without the
// sign-in's PKCE verifier. Pages carry no token, code or secret, and an unknown state gets the same answer as before.
app.MapGet("/health-systems/callback", async (HttpContext c, HealthSystemSignIn healthSignIn) =>
    {
        var result = await healthSignIn.CompleteAsync(
            c.Request.Query["state"],
            c.Request.Query["code"],
            c.Request.Query["error"].FirstOrDefault(),
            RequesterSession.Bound(c, HealthConnectPage.Flow, c.Request.Query["state"])
        );
        if (result.Kind == HealthCallbackKind.NotOurs)
            return Results.Redirect("http://localhost:8765/callback" + c.Request.QueryString.Value);
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Content(
            $"<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Sailfold</title><p style=\"font-family:sans-serif;font-size:1.1rem;margin:2rem\">{System.Net.WebUtility.HtmlEncode(result.Message)}</p>",
            "text/html; charset=utf-8",
            statusCode: result.Kind == HealthCallbackKind.Connected ? 200 : 400
        );
    })
    .AllowAnonymous()
    .RequireRateLimiting("health-systems-callback");

// Connected Google mailboxes and the public privacy page.
app.MapMailboxPages();

// Plaid Link: a link started from chat (start_plaid_link) is opened on a hosted page by a one-use state, and the page posts Plaid's
// one-time public token back to /plaid/callback. Opening Plaid and finishing both need the requester's web session. /plaid/webhook is
// Plaid's own call, accepted only with a valid signed Plaid-Verification header. All are rate limited; pages and replies carry no
// secret.
app.MapPlaidLinkPage();
app.MapPost("/plaid/callback", async (HttpContext c, PlaidWebLink plaid) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        PlaidCallbackBody? body = null;
        if (c.Request.HasJsonContentType())
        {
            if (
                await BoundedRequestBody.ReadAsync(
                    c.Request,
                    BoundedRequestBody.PlaidCallbackBytes,
                    c.RequestAborted
                )
                is not { } json
            )
                return Results.Json(
                    new
                    {
                        message = "Linking did not finish because the sign-in page sent too much data. Ask your assistant for a new link and select fewer accounts.",
                    },
                    statusCode: StatusCodes.Status413PayloadTooLarge
                );
            try
            {
                body = System.Text.Json.JsonSerializer.Deserialize<PlaidCallbackBody>(
                    json,
                    System.Text.Json.JsonSerializerOptions.Web
                );
            }
            catch (System.Text.Json.JsonException)
            {
                body = null;
            }
        }
        var result = await plaid.CompleteAsync(
            body?.State,
            body?.PublicToken,
            body?.InstitutionName,
            body?.Accounts,
            await RequesterSession.PersonAsync(c)
        );
        return Results.Json(
            new { message = result.Message },
            statusCode: result.Kind == PlaidCallbackKind.Connected ? 200 : 400
        );
    })
    .AllowAnonymous()
    .WithMetadata(new RequestSizeLimitAttribute(BoundedRequestBody.PlaidCallbackBytes))
    .RequireRateLimiting("plaid-callback");
app.MapPost("/plaid/webhook", async (HttpContext c, PlaidWebLink plaid) =>
    {
        // An unsigned request is refused before its body is read.
        var signature = c.Request.Headers["Plaid-Verification"].FirstOrDefault();
        if (string.IsNullOrEmpty(signature))
            return Results.Unauthorized();
        if (
            await BoundedRequestBody.ReadAsync(
                c.Request,
                BoundedRequestBody.PlaidWebhookBytes,
                c.RequestAborted
            )
            is not { } body
        )
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        return await plaid.HandleWebhookAsync(body, signature)
            ? Results.Ok()
            : Results.Unauthorized();
    })
    .AllowAnonymous()
    .WithMetadata(new RequestSizeLimitAttribute(BoundedRequestBody.PlaidWebhookBytes))
    .RequireRateLimiting("plaid-webhook");

app.MapInboundWebhooks(options);

app.MapGet("/finance/credit-report/import", (HttpContext c) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Content(
            CreditReportImportPage.Upload((string)c.Items[WebHosting.CspNonceKey]!),
            "text/html; charset=utf-8"
        );
    })
    .AllowAnonymous()
    .RequireRateLimiting("credit-report-import");
app.MapPost("/finance/credit-report/recipient", async (HttpContext c, CreditReportImportFlow flow) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        var state = c.Request.HasFormContentType
            ? (await c.Request.ReadFormAsync(c.RequestAborted))["state"].FirstOrDefault()
            : null;
        try
        {
            var name = flow.Recipient(state, await RequesterSession.PersonAsync(c));
            return Results.Json(new { message = RequesterSession.SavedTo(name) });
        }
        catch (CreditReportImportException exception)
        {
            return Results.Json(
                new { message = exception.Message },
                statusCode: StatusCodes.Status400BadRequest
            );
        }
    })
    .AllowAnonymous()
    .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
    .RequireRateLimiting("credit-report-import");
var creditReportUploads = new CreditReportUploadSlots(2);
app.MapPost("/finance/credit-report/preview", async (HttpContext c, CreditReportImportFlow flow) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
        // Held from the first byte of the PDF until it has been parsed and cleared.
        IDisposable? slot = null;
        try
        {
            var person = await RequesterSession.PersonAsync(c);
            var (state, pdf) = await CreditReportUploadReader.ReadAsync(
                c.Request,
                token =>
                {
                    flow.RequireActiveUploadLink(token, person);
                    slot = creditReportUploads.Enter();
                },
                c.RequestAborted
            );
            var preview = await flow.PreviewAsync(state, pdf, person);
            return Results.Content(
                CreditReportImportPage.Preview(preview),
                "text/html; charset=utf-8"
            );
        }
        catch (CreditReportImportException exception)
        {
            return Results.Content(
                CreditReportImportPage.Message("Report not imported", exception.Message),
                "text/html; charset=utf-8",
                statusCode: StatusCodes.Status400BadRequest
            );
        }
        finally
        {
            slot?.Dispose();
        }
    })
    .AllowAnonymous()
    .WithMetadata(
        new RequestSizeLimitAttribute(CreditReportImportFlow.MaximumPdfBytes + 256 * 1024)
    )
    .RequireRateLimiting("credit-report-import");
app.MapPost("/finance/credit-report/confirm", async (HttpContext c, CreditReportImportFlow flow) =>
    {
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
        try
        {
            var person = await RequesterSession.PersonAsync(c);
            var form = await CreditReportConfirmationForm.ReadAsync(
                c.Request,
                token => flow.RequireActiveReviewDraft(token, person),
                c.RequestAborted
            );
            if (!string.Equals(form["reviewed"].FirstOrDefault(), "true", StringComparison.Ordinal))
                return Results.Content(
                    CreditReportImportPage.Message(
                        "Report not saved",
                        "Confirm that you reviewed the extracted text before saving."
                    ),
                    "text/html; charset=utf-8",
                    statusCode: StatusCodes.Status400BadRequest
                );
            if (
                !DateOnly.TryParseExact(
                    form["reportDate"].FirstOrDefault(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var reportDate
                )
            )
                return Results.Content(
                    CreditReportImportPage.Message(
                        "Report not saved",
                        "Enter the report's as-of date in the date field, then try again."
                    ),
                    "text/html; charset=utf-8",
                    statusCode: StatusCodes.Status400BadRequest
                );

            if (
                !int.TryParse(
                    form["pageCount"].FirstOrDefault(),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var pageCount
                ) || pageCount is < 1 or > CreditReportPdfParser.MaximumPages
            )
                throw new CreditReportImportException(
                    $"The review form must include between 1 and {CreditReportPdfParser.MaximumPages} report pages."
                );
            var pages = Enumerable
                .Range(0, pageCount)
                .Select(index => form[$"page_{index}"].FirstOrDefault() ?? "")
                .ToArray();
            var result = await flow.ConfirmAsync(
                form["draftToken"].FirstOrDefault(),
                form["bureau"].FirstOrDefault(),
                reportDate,
                pages,
                person
            );
            var message = result.WasDuplicate
                ? $"This report was already saved. No duplicate was created (report id: {result.ReportId})."
                : $"The reviewed report was saved (report id: {result.ReportId}). The source PDF was not retained.";
            return Results.Content(
                CreditReportImportPage.Message("Report saved", message),
                "text/html; charset=utf-8"
            );
        }
        catch (CreditReportImportException exception)
        {
            return Results.Content(
                CreditReportImportPage.Message("Report not saved", exception.Message),
                "text/html; charset=utf-8",
                statusCode: StatusCodes.Status400BadRequest
            );
        }
    })
    .AllowAnonymous()
    .WithMetadata(
        new RequestSizeLimitAttribute(16 * 1024 * 1024),
        new RequestFormLimitsAttribute
        {
            ValueLengthLimit = CreditReportPdfParser.MaximumTextCharacters,
            ValueCountLimit = CreditReportPdfParser.MaximumPages + 8,
        }
    )
    .RequireRateLimiting("credit-report-import");

if (smartHomeEnabled)
{
    SmartHomeConnectPage.Map(app);
    SmartHomeConfirmPage.Map(app);
}

app.MapGet("/pet-care", (HttpContext http) =>
        PetCareShareEndpoint.Landing(http, (string)http.Items[WebHosting.CspNonceKey]!)
    )
    .AllowAnonymous()
    .RequireRateLimiting(PetCareShareEndpoint.Limit);
app.MapApi(HttpMethods.Post, "/pet-care/read", PetCareShareEndpoint.ReadAsync)
    .AllowAnonymous()
    .WithMetadata(new RequestSizeLimitAttribute(PetCareShareEndpoint.MaxRequestBytes))
    .RequireRateLimiting(PetCareShareEndpoint.Limit)
    .Produces<PetCareSummary>()
    .Documented(
        "readPetCareShare",
        "Pet care sharing",
        "Read a shared pet care summary",
        "Needs no sign-in: the share's credential grants the read. An unknown, expired or revoked credential is not told apart.",
        new(ApiAuth.Anonymous, [404], typeof(PetCareRead))
    );
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapApi(HttpMethods.Post, "/health/connect/import", HealthConnectEndpoint.ImportAsync)
    .RequireAuthorization(GatewayPolicy.KnownUser)
    .WithMetadata(new RequestSizeLimitAttribute(HealthConnectImporter.MaximumBytes))
    .RequireRateLimiting(HealthConnectImporter.ImportName)
    .Produces<HealthConnectReceipt>()
    .Documented(
        "importHealthConnect",
        "Phone uploads",
        "Upload Health Connect summaries",
        "Stores daily totals, sleep, heart rate and workouts for the signed-in person. Sending the same batch again adds nothing.",
        new(ApiAuth.Phone, [400, 413, 415], typeof(HealthConnectBatch))
    );
app.MapApi(HttpMethods.Post, "/wellness/usage/import", UsageEndpoint.ImportAsync)
    .RequireAuthorization(GatewayPolicy.KnownUser)
    .WithMetadata(new RequestSizeLimitAttribute(UsageImporter.MaximumBytes))
    .RequireRateLimiting(UsageImporter.ImportName)
    .Produces<UsageReceipt>()
    .Documented(
        "importAppUsage",
        "Phone uploads",
        "Upload app usage",
        "Stores whole days of app usage for the signed-in person, replacing what was stored for those days. Repeating a batch changes nothing.",
        new(ApiAuth.Phone, [400, 413, 415], typeof(UsageBatch))
    );
foreach (var prefix in ApiRoutes.Prefixes)
{
    var recordingRoutes = app.MapGroup(prefix + "/mobile/recordings")
        .RequireAuthorization(GatewayPolicy.KnownUser)
        .RequireRateLimiting(MobileRecordingEndpoint.Limit);
    recordingRoutes
        .MapPost("/preview", MobileRecordingEndpoint.PreviewAsync)
        .WithMetadata(new RequestSizeLimitAttribute(MobileRecordingEndpoint.MaxRequestBytes))
        .Produces<RecordingPreview>()
        .Documented(
            "previewRecording",
            "Call recordings",
            "Upload a recording for review",
            "Holds one WAV, MP3 or M4A file in memory until it is confirmed, discarded or expires. Nothing is stored yet.",
            new(ApiAuth.Phone, [400, 413, 503], typeof(MobileRecordingEndpoint.RecordingMetadata), FileField: "file")
        );
    recordingRoutes
        .MapGet("/capabilities", MobileRecordingEndpoint.Capabilities)
        .Produces<RecordingCapabilities>()
        .Documented(
            "getRecordingCapabilities",
            "Call recordings",
            "What this phone may do with recordings",
            "Says whether uploading and playback are available.",
            new(ApiAuth.Phone, [400])
        );
    recordingRoutes
        .MapPost("/{draftId:guid}/confirm", MobileRecordingEndpoint.ConfirmAsync)
        .Produces<RecordingImportResult>()
        .Documented(
            "confirmRecording",
            "Call recordings",
            "Save a previewed recording",
            "Stores the previewed file. A file already stored for the same subject adds nothing. A saved preview cannot be confirmed again.",
            new(ApiAuth.Phone, [400, 404, 409])
        );
    recordingRoutes
        .MapDelete("/{draftId:guid}", MobileRecordingEndpoint.Discard)
        .Produces(StatusCodes.Status204NoContent)
        .Documented(
            "discardRecording",
            "Call recordings",
            "Discard a previewed recording",
            "Drops a preview without storing it. A preview already gone answers 404.",
            new(ApiAuth.Phone, [400, 404])
        );
    recordingRoutes
        .MapGet("/{recordingId:guid}/audio", MobileRecordingEndpoint.PlayAsync)
        .Documented(
            "getRecordingAudio",
            "Call recordings",
            "Play a recording on the phone",
            "Answers with the audio of a recording the person may play, and writes the access log.",
            new(ApiAuth.Phone, [400, 404], ResponseContentType: "audio/*")
        );
}
app.MapWebRecordings();
app.MapAttachments();
app.MapMcp("/mcp").RequireAuthorization(GatewayPolicy.KnownUser).RequireRateLimiting("mcp");

try
{
    await app.StartAsync();
    var addresses = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()
        ?.Addresses
        ?? throw new InvalidOperationException(
            "Kestrel did not expose its effective bound addresses."
        );
    GatewayOptions.ValidateBoundAddresses(
        addresses,
        options.PublicUrl,
        app.Environment.IsDevelopment()
    );
    Volatile.Write(ref boundAddressesValidated, true);
    if (openApiTarget is not null)
    {
        await OpenApiExport.WriteAsync(app.Services, openApiTarget);
        Console.WriteLine($"OpenAPI document written to {openApiTarget}.");
        await app.StopAsync();
        return;
    }
    await app.WaitForShutdownAsync();
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>The JSON the hosted Plaid Link page posts to /plaid/callback.</summary>
public sealed record PlaidCallbackBody(
    string? State,
    string? PublicToken,
    string? InstitutionName,
    List<LinkedAccountInfo?>? Accounts
);

public partial class Program;
