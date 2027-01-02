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

namespace Sailfold.Gateway;

internal static class GatewayCommands
{
    internal static void LoadServiceConfiguration(IConfigurationBuilder configuration)
    {
        // The installer points the Gateway at its locked-down settings file.
        if (Environment.GetEnvironmentVariable("SAILFOLD_GATEWAY_CONFIG") is { Length: > 0 } path)
            configuration.AddJsonFile(path, optional: false, reloadOnChange: false);
    }

    internal static async Task<bool> TryRunAsync(string[] args)
    {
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
            return true;
        }

        if (args.Contains("--encrypt-document-store") || args.Contains("--verify-document-store"))
        {
            var documentBuilder = Host.CreateApplicationBuilder();
            documentBuilder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);
            LoadServiceConfiguration(documentBuilder.Configuration);
            var root = DocumentFiles.RootFrom(documentBuilder.Configuration);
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
            var attachments = AttachmentStore.RootFrom(documentBuilder.Configuration);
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
            return true;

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
                    ?? SerilogSetup.DefaultGatewayLogPath
            );
            // The progress lines below are the output; EF Core's per-statement logging would bury them.
            migrateBuilder.Logging.ClearProviders();
            var migrateConnection = DatabaseConnection.Resolve(
                migrateBuilder.Configuration,
                "Sailfold.Gateway"
            );
            var migrateDocuments = DocumentFiles.RootFrom(migrateBuilder.Configuration);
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
            // Not MigrateAsync<BillsDbContext>: BillHistory also removes the demonstration bills an earlier release stored.
            await migrateHost.Services.GetRequiredService<BillHistory>().MigrateAsync();
            Console.WriteLine("  bills: migrated");
            await MigrateAsync<SmartHomeDbContext>("smarthome");
            await MigrateAsync<VehiclesDbContext>("vehicles");
            await MigrateAsync<WellnessDbContext>("wellness");
            Console.WriteLine("Database is up to date.");
            await Log.CloseAndFlushAsync();
            return true;

            async Task MigrateAsync<TContext>(string name)
                where TContext : DbContext
            {
                await using var db = await migrateHost
                    .Services.GetRequiredService<IDbContextFactory<TContext>>()
                    .CreateDbContextAsync();
                await db.Database.MigrateSailfoldAsync();
                Console.WriteLine($"  {name}: migrated");
            }
        }

        if (args.Contains("--verify-secrets-access") || args.Contains("--verify-setup"))
        {
            var builder = CreateCommandBuilder(args);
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
                    return true;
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
                return true;
            }

            var options = GatewayOptions.From(builder.Configuration);
            if (args.Contains("--verify-setup"))
            {
                var check = SetupVerification.CheckDatabaseSetting(builder.Configuration);
                if (!check.Passed)
                {
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(check));
                    Environment.ExitCode = 1;
                    return true;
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
                    return true;
                }

                builder.Services.AddSetupVerificationData(verifyConnection, builder.Configuration);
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
                return true;
            }
        }

        if (args.Contains(BankLinkCommand.ExportVerb) || args.Contains(BankLinkCommand.ImportVerb))
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);
            LoadServiceConfiguration(builder.Configuration);
            SerilogSetup.Configure(
                includeConsoleSink: true,
                path: builder.Configuration["Sailfold:Logging:FilePath"] ?? SerilogSetup.DefaultGatewayLogPath
            );
            builder.Logging.ClearProviders();
            try
            {
                Environment.ExitCode = await BankLinkCommand.RunAsync(args, builder, Console.Out);
            }
            finally
            {
                await Log.CloseAndFlushAsync();
            }
            return true;
        }

        return false;
    }

    private static WebApplicationBuilder CreateCommandBuilder(string[] args)
    {
        var openApiTarget = OpenApiExport.TargetOf(args);
        var builder = WebApplication.CreateBuilder(args);
        if (openApiTarget is null)
            builder.Configuration.AddUserSecrets<GatewayOptions>(optional: true);
        builder.Host.UseWindowsService();
        if (openApiTarget is null)
            LoadServiceConfiguration(builder.Configuration);
        else
            OpenApiExport.UseMadeUpSettings(builder);
        return builder;
    }
}
