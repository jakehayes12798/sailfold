using Sailfold.Core.Configuration;
using Sailfold.Data;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.SmartHome;

/// <summary>Registration of the Smart Home Lens.</summary>
public static class SmartHomeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Lens. Its database context is always registered so migrations and setup checks cover its schema; the services
    /// and the timer are registered only when the operator approved a Home Assistant address (<c>GuardianEye:SmartHome:AllowedOrigins</c>).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="config">The configuration.</param>
    /// <returns>True when the Lens is enabled.</returns>
    /// <exception cref="InvalidOperationException">The settings are incomplete or invalid.</exception>
    public static bool AddSmartHomeLens(
        this IServiceCollection services,
        string connectionString,
        IConfiguration config
    )
    {
        if (!services.Any(d => d.ServiceType == typeof(IDbContextFactory<CoreDbContext>)))
            services.AddDbContextFactory<CoreDbContext>(o =>
                o.UseSailfoldPostgres(connectionString, CoreModel.Schema)
            );
        services.AddDbContextFactory<SmartHomeDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, SmartHomeDbContext.Schema)
        );
        var options = SmartHomeOptions.From(config);
        if (!options.Enabled)
            return false;

        BwsAccessToken.Apply(config);
        services.AddSingleton(options);
        if (!services.Any(d => d.ServiceType == typeof(TimeProvider)))
            services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new HomeAssistantClient());
        services.AddSingleton<ISecretStore>(_ => new BwsSecretStore(
            options.TokenProjectId,
            "Home Assistant access token"
        ));
        services.AddSingleton<SmartHomeGate>();
        services.AddSingleton<SmartHomeAccess>();
        services.AddSingleton<SmartHomeConnections>();
        services.AddSingleton<SmartHomeSync>();
        services.AddSingleton(_ => new HomeAssistantControlClient());
        services.AddSingleton<SmartHomeControl>();
        services.AddSingleton<SmartHomeQueries>();
        services.AddHostedService<SmartHomeSyncWorker>();
        services.AddSingleton(_ => new HomeAssistantLiveClient());
        services.AddSingleton<SmartHomeLive>();
        services.AddHostedService<SmartHomeLiveWorker>();
        return true;
    }
}
