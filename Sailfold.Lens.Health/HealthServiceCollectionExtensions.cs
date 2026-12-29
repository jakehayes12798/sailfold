using Sailfold.Core.Configuration;
using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sailfold.Lens.Health;

/// <summary>Registers the Health Lens's services.</summary>
public static class HealthServiceCollectionExtensions
{
    /// <summary>Registers the database contexts, access service and importer the Health tools need.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="documentRoot">The document store root.</param>
    /// <param name="documentFiles">Reads and writes stored files.</param>
    /// <param name="attachmentRoot">
    /// The attachment folder, needed to remove files when health data or a recording is deleted;
    /// <see cref="AttachmentStore.DefaultRoot">the default</see> when omitted.
    /// </param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddHealthLens(
        this IServiceCollection services,
        string connectionString,
        string documentRoot,
        DocumentFiles? documentFiles = null,
        string? attachmentRoot = null
    )
    {
        if (!services.Any(d => d.ServiceType == typeof(IDbContextFactory<CoreDbContext>)))
            services.AddDbContextFactory<CoreDbContext>(o =>
                o.UseSailfoldPostgres(connectionString, CoreModel.Schema)
            );
        services.AddDbContextFactory<HealthDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, HealthDbContext.Schema)
        );
        services.AddSingleton<AccessService>();
        services.AddSingleton<HealthConnectImporter>();
        services.TryAddSingleton<CareReminderService>();
        services.AddSingleton<ProviderDirectory>();
        services.TryAddSingleton<HealthSyncGate>();
        services.TryAddSingleton<IRefreshTokenStore>(_ => new BwsRefreshTokenStore(""));
        var attachments = attachmentRoot is { Length: > 0 } ? attachmentRoot : AttachmentStore.DefaultRoot;
        // Health records and call recordings take attached photos and videos; the gateway registers the store itself.
        services.AddSingleton<IAttachmentTargets, HealthAttachmentTargets>();
        services.AddSingleton<IAttachmentTargets, CallRecordingAttachmentTargets>();
        services.AddSingleton(sp => new HealthDataDeletionService(
            sp.GetRequiredService<IDbContextFactory<HealthDbContext>>(),
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            attachments,
            sp.GetRequiredService<AccessService>(),
            documentRoot,
            sp.GetRequiredService<IRefreshTokenStore>(),
            sp.GetRequiredService<HealthSyncGate>()
        ));
        services.AddSingleton(sp => new HealthConnectionDisconnectService(
            sp.GetRequiredService<IDbContextFactory<HealthDbContext>>(),
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            sp.GetRequiredService<AccessService>(),
            sp.GetRequiredService<IRefreshTokenStore>(),
            sp.GetRequiredService<HealthSyncGate>(),
            sp.GetService<HealthSignInStore>()
        ));
        services.AddSingleton(sp => new HealthImporter(
            sp.GetRequiredService<IDbContextFactory<HealthDbContext>>(),
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            documentRoot,
            documentFiles
        ));
        services.TryAddSingleton(sp => new CallRecordingService(
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            documentRoot,
            documentFiles ?? new DocumentFiles(),
            sp.GetService<ILocalRecordingTranscriber>(),
            attachments,
            sp.GetService<TimeProvider>()
        ));
        return services;
    }

    /// <summary>
    /// Registers connecting a SMART on FHIR health record from chat (ADR-0014). Only the gateway calls this: it serves the /health-systems/callback route the
    /// sign-in returns to, so a process without that route must not offer the tool. Needs <c>bws</c> and <c>BWS_ACCESS_TOKEN</c>.
    /// </summary>
    public static IServiceCollection AddHealthSystemSignIn(
        this IServiceCollection services,
        IConfiguration config,
        string documentRoot,
        DocumentFiles? documentFiles = null
    )
    {
        // The service has no user profile to hold the machine-account token, so a locked-down settings file carries the gateway's own token into this process.
        BwsAccessToken.Apply(config);
        var options = HealthSystemOptions.From(config);
        services.AddSingleton(options);
        services.AddSingleton<HealthSignInStore>();
        services.AddSingleton(sp => new HealthSystemConnector(
            sp.GetRequiredService<IDbContextFactory<HealthDbContext>>(),
            sp.GetRequiredService<HealthImporter>(),
            new BwsRefreshTokenStore(options.TokenProjectId ?? "")
        ));
        services.AddSingleton(sp => new HealthSystemSignIn(
            options,
            sp.GetRequiredService<HealthSignInStore>(),
            sp.GetRequiredService<AccessService>(),
            sp.GetRequiredService<IDbContextFactory<HealthDbContext>>(),
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            sp.GetRequiredService<HealthSystemConnector>(),
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(60),
            },
            VaultSecrets.ReadAsync,
            sp.GetRequiredService<HealthSyncGate>()
        ));
        return services;
    }
}
