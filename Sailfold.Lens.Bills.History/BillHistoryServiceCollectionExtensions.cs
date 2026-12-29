using Sailfold.Lens.Bills.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Sailfold.Lens.Bills;

/// <summary>Registers the part of the Bills Lens that a remote server may host.</summary>
public static class BillHistoryServiceCollectionExtensions
{
    /// <summary>
    /// Registers stored bill history for remote callers, readable by adult household members only. It registers no bill source,
    /// provider login or live refresh. The core database context factory must be registered by another Lens.
    /// </summary>
    /// <param name="services">The services to add to.</param>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>The same services, for chaining.</returns>
    public static IServiceCollection AddRemoteBillHistory(
        this IServiceCollection services,
        string connectionString
    )
    {
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddDbContextFactory<BillsDbContext>((provider, options) =>
            BillsDbContext.Configure(options, provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<BillHistory>();
        services.AddSingleton<IBillHistoryAccess, AdultBillHistoryAccess>();
        return services;
    }
}
