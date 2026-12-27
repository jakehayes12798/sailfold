using Sailfold.Data;
using Sailfold.Lens.Wellness.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.Wellness;

/// <summary>Registers the Digital Wellness Lens.</summary>
public static class WellnessServiceCollectionExtensions
{
    /// <summary>Registers the database contexts and services the Wellness tools and upload endpoint need.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddWellnessLens(
        this IServiceCollection services,
        string connectionString
    )
    {
        if (!services.Any(d => d.ServiceType == typeof(IDbContextFactory<CoreDbContext>)))
            services.AddDbContextFactory<CoreDbContext>(o =>
                o.UseSailfoldPostgres(connectionString, CoreModel.Schema)
            );
        services.AddDbContextFactory<WellnessDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, WellnessDbContext.Schema)
        );
        services.AddSingleton<UsageImporter>();
        services.AddSingleton<UsageService>();
        return services;
    }
}
