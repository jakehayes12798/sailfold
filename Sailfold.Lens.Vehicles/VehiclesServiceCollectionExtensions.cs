using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Lens.Vehicles.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sailfold.Lens.Vehicles;

/// <summary>Registers the Vehicles Lens.</summary>
public static class VehiclesServiceCollectionExtensions
{
    /// <summary>Registers the Vehicles Lens database contexts and access service.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The household database connection string.</param>
    /// <param name="files">The document codec whose key protects VINs; without a key, VINs cannot be stored.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddVehiclesLens(
        this IServiceCollection services,
        string connectionString,
        DocumentFiles? files = null
    )
    {
        if (!services.Any(d => d.ServiceType == typeof(IDbContextFactory<CoreDbContext>)))
            services.AddDbContextFactory<CoreDbContext>(o =>
                o.UseSailfoldPostgres(connectionString, CoreModel.Schema)
            );
        services.AddDbContextFactory<VehiclesDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, VehiclesDbContext.Schema)
        );
        services.TryAddSingleton(files ?? new DocumentFiles());
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<VehicleAccess>();
        return services;
    }
}
