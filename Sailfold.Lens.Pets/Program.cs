using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Core.Logging;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Pets;
using Sailfold.Lens.Pets.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

const string LogPath = "C:/Dev/logs/guardianeye-pets.log";
const string DocumentRootKey = "GuardianEye:Documents:Root";
const string HouseholdNameKey = "GuardianEye:HouseholdName";

var migrate = args.Contains("--migrate");
var checkHealth = args.Contains("--check-health");

// --import-portal <file> [--skip "Name"]... previews a portal userscript file and imports it after a typed yes.
var portalFile = (string?)null;
var portalSkip = new List<string>();
var hostArgs = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    var flag = args[i];
    if (flag is "--import-portal" or "--skip")
    {
        var value = i + 1 < args.Length ? args[++i] : "";
        if (flag == "--skip")
            portalSkip.Add(value);
        else
            portalFile = value;
    }
    else if (args[i] is not ("--migrate" or "--check-health"))
        hostArgs.Add(args[i]);
}
var importPortal = args.Contains("--import-portal");

// stdout is the MCP transport in server mode, so the console sink is only safe for --migrate.
SerilogSetup.Configure(includeConsoleSink: migrate && !checkHealth, path: LogPath);

try
{
    var builder = Host.CreateApplicationBuilder(hostArgs.ToArray());
    builder.Configuration.AddUserSecrets<PetsDbContext>(optional: true).AddEnvironmentVariables();

    builder.Logging.ClearProviders();
    builder.Logging.AddSerilog();

    var connectionString = DatabaseConnection.Resolve(
        builder.Configuration,
        "Sailfold.Lens.Pets"
    );
    var documentRoot = builder.Configuration[DocumentRootKey] ?? "C:/Dev/guardianeye-documents";

    builder.Services.AddPetsLens(
        connectionString,
        documentRoot,
        DocumentFiles.FromConfiguration(builder.Configuration)
    );

    if (checkHealth)
    {
        using var host = builder.Build();
        await LensReadiness.VerifyAsync<PetsDbContext>(host.Services);
        Console.WriteLine("Lens is ready.");
        return;
    }

    if (importPortal)
    {
        if (string.IsNullOrWhiteSpace(portalFile))
            throw new ToolException(
                "--import-portal needs the path of the file the userscript saved, for example --import-portal \"C:/Users/you/Downloads/shepherd-portal.json\"."
            );
        using var host = builder.Build();
        await using var db = await host
            .Services.GetRequiredService<IDbContextFactory<PetsDbContext>>()
            .CreateDbContextAsync();
        await using var core = await host
            .Services.GetRequiredService<IDbContextFactory<CoreDbContext>>()
            .CreateDbContextAsync();
        await PetPortalFileImport.RunAsync(
            db,
            core,
            host.Services.GetRequiredService<DocumentStore>(),
            portalFile,
            portalSkip,
            // A piped or scripted answer is not the owner's confirmation.
            Console.IsInputRedirected ? null : Console.In,
            Console.Out
        );
        return;
    }

    if (migrate)
    {
        using var host = builder.Build();
        var coreFactory = host.Services.GetRequiredService<IDbContextFactory<CoreDbContext>>();
        var petsFactory = host.Services.GetRequiredService<IDbContextFactory<PetsDbContext>>();

        await using (var core = await coreFactory.CreateDbContextAsync())
        {
            await core.Database.MigrateAsync();
            if (!await core.Households.AnyAsync())
            {
                var name = builder.Configuration[HouseholdNameKey] ?? "Household";
                core.Households.Add(new Household { Name = name });
                await core.SaveChangesAsync();
                Log.Information("Created household '{Name}'", name);
            }
        }
        await using (var pets = await petsFactory.CreateDbContextAsync())
            await pets.Database.MigrateAsync();

        Directory.CreateDirectory(documentRoot);
        Directory.CreateDirectory(Path.Combine(documentRoot, "Pending"));
        Directory.CreateDirectory(Path.Combine(documentRoot, "Processed"));
        Log.Information("Database is up to date. Document store: {Root}", documentRoot);
        return;
    }

    builder
        .Services.AddMcpServer(o => o.ServerInstructions = PetsInstructions.Text)
        .WithStdioServerTransport()
        .WithToolsFromAssembly()
        .WithRequestFilters(f => f.AddCallToolFilter(ToolArgumentErrors.Filter));

    await builder.Build().RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Pets Lens failed");
    if (importPortal)
    {
        Console.Error.WriteLine(
            ex is ToolException
                ? ex.Message
                : $"The portal import failed: {ex.Message} See {LogPath} for the full detail."
        );
        Environment.ExitCode = 1;
        return;
    }
    if (checkHealth)
    {
        Console.Error.WriteLine(
            $"Lens readiness failed. See {LogPath} for the cause and next step."
        );
        Environment.ExitCode = 1;
        return;
    }
    if (migrate)
        Console.Error.WriteLine(ex.Message);
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
