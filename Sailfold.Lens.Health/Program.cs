using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Core.Logging;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

const string LogPath = "C:/Dev/logs/sailfold-health.log";
const string DocumentRootKey = "Sailfold:Documents:Root";

// Administrative commands (run on the PC; they are not MCP tools):
//   --migrate                                   apply core and health migrations, create the import folders
//   --check-health                              exit 0 when the Lens can reach its database, 1 otherwise
//   --reflag-sensitive                          apply the current sensitivity rules to stored records (only ever raises);
//                                               --reflag-medications is the old name for the same command
//   --reimport-documents                        re-run stored XML documents through the current mapper
//   --health-sync [--health-base <url>] [--dry-run] [--probe-refresh] [--person "Name" --provider "Name"]
//                                               sign in to a health system (SMART, PKCE) and import your own record;
//                                               the default endpoint is Epic's sandbox, which only allows --dry-run
//                                               (--save-sample <path> then saves the sandbox records as a FHIR bundle)
//   --health-connect --health-base <url> --person "Name" --provider "Name" [--health-secret-id <Secrets Manager id of this health system's client secret>]
//                                               sign in once on this PC and save a refresh token (Secrets Manager) so the record can be refreshed
//                                               (a person can also connect from chat with the start_health_connection tool, served by the gateway)
//   --health-sync-all                             refresh every connected record with no sign-in (run this on a schedule; exits 1 if any fails)
//   --health-status                               list connections: last synced, and which need a new sign-in
//   --add-person "Name"                         add a person
//   --rename-person "Old name" --to "New name"  change how Sailfold names a person (records follow the person, not the name)
//   --link-account "<login>" --person "Name"    link a login (issuer|sub, or "local") to a person
//   --add-guardian "Guardian" --child "Name"    record an active guardianship starting today
//   --onboard-member "Name" --login "<login>" [--link-existing-person]
//                                               add a person and their login together; refuses a name already in use unless confirmed
//   --remove-member "Name"                      remove a person's login links and revoke shares to and from them (records stay)
static string? Arg(string[] a, string name)
{
    var i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

// A secret's value comes from Bitwarden Secrets Manager (BWS_ACCESS_TOKEN and the bws CLI); configuration holds only its id.
static string? ReadVaultSecret(string? secretId, string what) =>
    Sailfold.Lens.Health.Services.VaultSecrets.Read(secretId, what);

var migrate = args.Contains("--migrate");
var checkHealth = args.Contains("--check-health");
var reflag = args.Contains("--reflag-sensitive") || args.Contains("--reflag-medications");
var reimport = args.Contains("--reimport-documents");
var healthSync = args.Contains("--health-sync");
var healthConnect = args.Contains("--health-connect");
var healthSyncAll = args.Contains("--health-sync-all");
var healthStatus = args.Contains("--health-status");
var admin =
    migrate
    || reflag
    || reimport
    || healthSync
    || healthConnect
    || healthSyncAll
    || healthStatus
    || args.Contains("--add-person")
    || args.Contains("--rename-person")
    || args.Contains("--link-account")
    || args.Contains("--add-guardian")
    || args.Contains("--onboard-member")
    || args.Contains("--remove-member");

// stdout is the MCP transport in server mode, so the console sink is only safe for administrative commands.
SerilogSetup.Configure(includeConsoleSink: admin && !checkHealth, path: LogPath);

try
{
    var builder = Host.CreateApplicationBuilder(Array.Empty<string>());
    builder.Configuration.AddUserSecrets<HealthDbContext>(optional: true).AddEnvironmentVariables();
    builder.Logging.ClearProviders();
    builder.Logging.AddSerilog();

    var connectionString = DatabaseConnection.Resolve(
        builder.Configuration,
        "Sailfold.Lens.Health"
    );
    var documentRoot = builder.Configuration[DocumentRootKey] ?? "C:/Dev/sailfold-documents";
    builder.Services.AddHealthLens(
        connectionString,
        documentRoot,
        DocumentFiles.FromConfiguration(builder.Configuration),
        builder.Configuration[AttachmentStore.RootKey]
    );

    if (!admin && !checkHealth)
    {
        try
        {
            if (
                Sailfold.Lens.Health.Services.WhisperRecordingTranscriber.FromConfiguration(
                    builder.Configuration
                ) is
                { } localTranscriber
            )
                builder.Services.AddSingleton<ILocalRecordingTranscriber>(localTranscriber);
        }
        catch (ToolException ex)
        {
            Log.Warning("Local call transcription is disabled. {Reason}", ex.Message);
        }
    }

    if (checkHealth)
    {
        using var host = builder.Build();
        await LensReadiness.VerifyAsync<HealthDbContext>(host.Services);
        Console.WriteLine("Lens is ready.");
        return;
    }

    if (admin)
    {
        using var host = builder.Build();
        var coreFactory = host.Services.GetRequiredService<IDbContextFactory<CoreDbContext>>();

        if (migrate)
        {
            await using (var core = await coreFactory.CreateDbContextAsync())
                await core.Database.MigrateAsync();
            await using (
                var health = await host
                    .Services.GetRequiredService<IDbContextFactory<HealthDbContext>>()
                    .CreateDbContextAsync()
            )
                await health.Database.MigrateAsync();
            Directory.CreateDirectory(Path.Combine(documentRoot, "Pending"));
            Directory.CreateDirectory(Path.Combine(documentRoot, "Processed"));
            Console.WriteLine("Database is up to date.");
            return;
        }

        if (healthStatus)
        {
            await using var health = await host
                .Services.GetRequiredService<
                    IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>
                >()
                .CreateDbContextAsync();
            var rows = await (
                from c in health.HealthConnections
                join p in health.Providers on c.ProviderId equals p.Id
                select new
                {
                    c.Id,
                    c.SubjectId,
                    Provider = p.Name,
                    c.Status,
                    c.LastSyncedAt,
                    c.LastError,
                }
            ).ToListAsync();
            if (rows.Count == 0)
            {
                Console.WriteLine("No health connections. Add one with --health-connect.");
                return;
            }
            await using var core = await coreFactory.CreateDbContextAsync();
            foreach (var r in rows)
            {
                var person = await core
                    .DataSubjects.Where(s => s.Id == r.SubjectId)
                    .Select(s => s.DisplayName)
                    .FirstAsync();
                Console.WriteLine(
                    $"{person} / {r.Provider}: {r.Status}, last synced {(r.LastSyncedAt is { } t ? t.ToString("u") : "never")}{(r.LastError is { Length: > 0 } e ? " (last error: " + e + ")" : "")}"
                );
            }
            return;
        }

        if (healthConnect || healthSyncAll)
        {
            // Two runs at once would race on the rotating refresh token, so only one may run.
            using var gate =
                await new Sailfold.Lens.Health.Services.HealthSyncGate().TryEnterAsync(
                    TimeSpan.Zero
                ) ?? throw new InvalidOperationException("Another health sync is already running.");
            var clientId = builder.Configuration["Sailfold:HealthSystems:ClientId"] ?? "";
            var defaultSecretId = builder.Configuration["Sailfold:HealthSystems:ClientSecretId"];
            var projectId = builder.Configuration["Sailfold:HealthSystems:TokenProjectId"]
                ?? throw new InvalidOperationException(
                    "Missing 'Sailfold:HealthSystems:TokenProjectId' (the Secrets Manager project that holds refresh tokens)."
                );
            var connector = new Sailfold.Lens.Health.Services.HealthSystemConnector(
                host.Services.GetRequiredService<
                    IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>
                >(),
                host.Services.GetRequiredService<Sailfold.Lens.Health.Services.HealthImporter>(),
                documentRoot,
                new Sailfold.Lens.Health.Services.BwsRefreshTokenStore(projectId)
            );
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(60),
            };

            if (healthSyncAll)
            {
                var results = await connector.SyncAllAsync(
                    http,
                    clientId,
                    null,
                    CancellationToken.None,
                    (id, _) =>
                        Task.FromResult(
                            ReadVaultSecret(id ?? defaultSecretId, "health portal client secret")
                        )
                );
                foreach (var r in results)
                    Console.WriteLine(
                        $"{r.Person} / {r.Provider}: {(r.Succeeded ? "ok" : "FAILED")} - {r.Message}"
                    );
                Console.WriteLine(
                    results.Count == 0
                        ? "No active health connections."
                        : $"{results.Count(r => r.Succeeded)} of {results.Count} refreshed."
                );
                if (results.Any(r => !r.Succeeded))
                    Environment.ExitCode = 1;
                return;
            }

            var fhirBase = Arg(args, "--health-base")
                ?? throw new ArgumentException(
                    "--health-base <url> is required (the health system's FHIR R4 address)."
                );
            if (fhirBase.TrimEnd('/').Contains("fhir.epic.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Epic's sandbox holds made-up patients and cannot be connected to a real person."
                );
            await using var core = await coreFactory.CreateDbContextAsync();
            var personName = Arg(args, "--person")
                ?? throw new ArgumentException("--person \"Name\" is required.");
            var who = await core.DataSubjects.FirstOrDefaultAsync(s =>
                s.Kind == DataSubjectKind.Person && s.DisplayName == personName
            ) ?? throw new InvalidOperationException($"No person named '{personName}'.");
            var providerName = Arg(args, "--provider")
                ?? throw new ArgumentException(
                    "--provider \"Name\" is required (add it first with add_health_provider)."
                );
            await using var health = await host
                .Services.GetRequiredService<
                    IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>
                >()
                .CreateDbContextAsync();
            var provider = await Sailfold.Lens.Health.Services.ProviderLookup.RequireAsync(
                health,
                providerName
            );
            var secretId = Arg(args, "--health-secret-id");
            var profile = await Sailfold
                .Lens.Health.Services.HealthSystemOptions.From(builder.Configuration)
                .ResolveHostProfileAsync(
                    fhirBase,
                    secretId,
                    (id, what, _) => Task.FromResult(ReadVaultSecret(id, what)),
                    CancellationToken.None
                );
            var summary = await connector.ConnectAsync(
                http,
                fhirBase,
                profile.ClientId,
                profile.ClientSecret,
                8765,
                Console.WriteLine,
                who.Id,
                provider,
                CancellationToken.None,
                builder.Configuration["Sailfold:HealthSystems:RedirectUri"],
                profile.ClientSecretId,
                profile.PublicClient,
                profile.TrustedAuthorizationHost
            );
            foreach (var w in summary.Warnings)
                Console.WriteLine("Warning: " + w);
            Console.WriteLine(
                $"Connected {who.DisplayName} to {provider.Name}. Imported {summary.Added} added, {summary.Updated} updated, {summary.Skipped} unchanged ({summary.Documents} C-CDA documents). Later refreshes need no sign-in: --health-sync-all."
            );
            return;
        }

        if (healthSync)
        {
            var sandbox = "https://fhir.epic.com/interconnect-fhir-oauth/api/FHIR/R4";
            var fhirBase = Arg(args, "--health-base") ?? sandbox;
            var isSandbox = fhirBase
                .TrimEnd('/')
                .Equals(sandbox, StringComparison.OrdinalIgnoreCase);
            var dryRun = args.Contains("--dry-run");
            if (isSandbox && !dryRun)
                throw new InvalidOperationException(
                    "The Epic sandbox holds made-up patients. Use --dry-run with it; nothing from it may be stored in a real person's record."
                );
            // A confidential client's secret lives in Bitwarden Secrets Manager; the config holds only the secret's id.
            var profile = isSandbox
                ? new Sailfold.Lens.Health.Services.HealthClientProfile(
                    builder.Configuration["Sailfold:HealthSystems:NonProdClientId"]
                        ?? throw new InvalidOperationException(
                            "Missing 'Sailfold:HealthSystems:NonProdClientId' in user secrets."
                        ),
                    ReadVaultSecret(
                        builder.Configuration["Sailfold:HealthSystems:SandboxClientSecretId"],
                        "health portal client secret"
                    ),
                    null,
                    false,
                    null
                )
                : await Sailfold
                    .Lens.Health.Services.HealthSystemOptions.From(builder.Configuration)
                    .ResolveHostProfileAsync(
                        fhirBase,
                        null,
                        (id, what, _) => Task.FromResult(ReadVaultSecret(id, what)),
                        CancellationToken.None
                    );
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(60),
            };
            var probe = args.Contains("--probe-refresh");
            if (probe && !(isSandbox && dryRun))
                throw new InvalidOperationException(
                    "--probe-refresh is for the sandbox with --dry-run only."
                );
            var fetched = await Sailfold.Lens.Health.Services.SmartFhirSync.RunAsync(
                http,
                fhirBase,
                profile.ClientId,
                8765,
                Console.WriteLine,
                CancellationToken.None,
                probe,
                profile.ClientSecret,
                profile.TrustedAuthorizationHost
            );
            foreach (var note in fetched.Notes)
                Console.WriteLine("Note: " + note);
            var byType = fetched
                .Resources.GroupBy(r => r.GetProperty("resourceType").GetString())
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key}: {g.Count()}");
            Console.WriteLine(
                $"Fetched {fetched.Resources.Count} resources ({string.Join(", ", byType)})."
            );
            var documents = fetched.Documents ?? [];
            if (documents.Count > 0)
            {
                var converted = documents
                    .Select(d => Sailfold.Lens.Health.Services.CcdaConverter.Convert(d.Bytes))
                    .ToList();
                Console.WriteLine(
                    $"Downloaded {documents.Count} C-CDA documents; the converter read {converted.Sum(c => c.Resources.Count)} resources from them ({string.Join(", ", converted.SelectMany(c => c.Resources).GroupBy(r => r.Type).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}: {g.Count()}"))})."
                );
            }
            if (dryRun)
            {
                // Sandbox samples are made-up patients, so saving one to a local file for inspection is safe; a real endpoint never is.
                if (isSandbox && Arg(args, "--save-sample") is { } samplePath)
                {
                    await File.WriteAllTextAsync(
                        samplePath,
                        Sailfold.Lens.Health.Services.SmartFhirSync.ToBundle(fetched.Resources)
                    );
                    Console.WriteLine("Saved the sandbox sample to " + samplePath);
                }
                Console.WriteLine("Dry run: nothing was stored.");
                return;
            }

            await using var core = await coreFactory.CreateDbContextAsync();
            var personName = Arg(args, "--person")
                ?? throw new ArgumentException("--person \"Name\" is required.");
            var who = await core.DataSubjects.FirstOrDefaultAsync(s =>
                s.Kind == DataSubjectKind.Person && s.DisplayName == personName
            ) ?? throw new InvalidOperationException($"No person named '{personName}'.");
            var providerName = Arg(args, "--provider")
                ?? throw new ArgumentException(
                    "--provider \"Name\" is required (add it first with add_health_provider)."
                );
            await using var health = await host
                .Services.GetRequiredService<
                    IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>
                >()
                .CreateDbContextAsync();
            var provider = await Sailfold.Lens.Health.Services.ProviderLookup.RequireAsync(
                health,
                providerName
            );
            var oneOff = new Sailfold.Lens.Health.Services.HealthSystemConnector(
                host.Services.GetRequiredService<
                    IDbContextFactory<Sailfold.Lens.Health.HealthDbContext>
                >(),
                host.Services.GetRequiredService<Sailfold.Lens.Health.Services.HealthImporter>(),
                documentRoot,
                new Sailfold.Lens.Health.Services.BwsRefreshTokenStore("")
            );
            var imported = await oneOff.ImportAsync(who.Id, provider, fetched);
            foreach (var w in imported.Warnings)
                Console.WriteLine("Warning: " + w);
            var (added, updated, skipped) = (imported.Added, imported.Updated, imported.Skipped);
            Console.WriteLine(
                $"Imported for {who.DisplayName}: {added} added, {updated} updated, {skipped} unchanged ({imported.Documents} C-CDA documents)."
            );
            return;
        }

        if (reimport)
        {
            var r = await host
                .Services.GetRequiredService<Sailfold.Lens.Health.Services.HealthImporter>()
                .ReimportStoredXmlAsync();
            Console.WriteLine(
                $"Re-ran {r.Documents} stored documents: {r.Added} records added, {r.Updated} updated."
            );
            return;
        }

        if (reflag)
        {
            var n = await host
                .Services.GetRequiredService<Sailfold.Lens.Health.Services.HealthImporter>()
                .ReflagSensitiveAsync();
            Console.WriteLine($"{n} records moved to the sensitive tier.");
            return;
        }

        // The household's people are defined in core (Sailfold.Data.HouseholdPeople); these flags are only a front for it.
        await using var db = await coreFactory.CreateDbContextAsync();
        var people = new HouseholdPeople(db);

        if (Arg(args, "--add-person") is { } newName)
        {
            Console.WriteLine(
                await people.AddPersonAsync(newName) is null
                    ? $"'{newName}' already exists."
                    : $"Added person '{newName.Trim()}'."
            );
        }
        else if (Arg(args, "--rename-person") is { } oldName)
        {
            var renamed = await people.RenamePersonAsync(
                oldName,
                Arg(args, "--to") ?? throw new ArgumentException("--to \"New name\" is required.")
            );
            Console.WriteLine(
                $"Renamed '{oldName}' to '{renamed.DisplayName}'. Records, sign-in links and health connections follow the person."
            );
        }
        else if (Arg(args, "--link-account") is { } login)
        {
            var person = await people.LinkAccountAsync(
                login,
                Arg(args, "--person")
                    ?? throw new ArgumentException("--person \"Name\" is required.")
            );
            Console.WriteLine($"Linked a login to '{person.DisplayName}'.");
        }
        else if (Arg(args, "--onboard-member") is { } memberName)
        {
            var member = await people.OnboardMemberAsync(
                Arg(args, "--login")
                    ?? throw new ArgumentException("--login \"<issuer|sub>\" is required."),
                memberName,
                args.Contains("--link-existing-person")
            );
            Console.WriteLine($"'{member.DisplayName}' is in the household with that login.");
        }
        else if (Arg(args, "--remove-member") is { } leaving)
        {
            var (logins, grants, goalShares) = await people.RemoveMemberAsync(leaving);
            Console.WriteLine(
                $"Removed {logins} login link(s) and revoked {grants} access grant(s) and {goalShares} goal share(s). Records were kept."
            );
        }
        else if (Arg(args, "--add-guardian") is { } guardianName)
        {
            var (guardian, child) = await people.AddGuardianAsync(
                guardianName,
                Arg(args, "--child") ?? throw new ArgumentException("--child \"Name\" is required.")
            );
            Console.WriteLine(
                $"'{guardian.DisplayName}' is now guardian of '{child.DisplayName}'."
            );
        }
        return;
    }

    builder
        .Services.AddMcpServer(o => o.ServerInstructions = HealthInstructions.Text)
        .WithStdioServerTransport()
        .WithToolsFromAssembly()
        .WithRequestFilters(f => f.AddCallToolFilter(ToolArgumentErrors.Filter));

    await builder.Build().RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Health Lens failed");
    if (checkHealth)
    {
        Console.Error.WriteLine(
            $"Lens readiness failed. See {LogPath} for the cause and next step."
        );
        Environment.ExitCode = 1;
        return;
    }
    if (admin)
        Console.Error.WriteLine(ex.Message);
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
