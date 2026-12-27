using Sailfold.Data;
using Sailfold.Lens.Media.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.Media;

/// <summary>Registers the Media Lens.</summary>
public static class MediaServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Media Lens. It needs no settings. The household database (<see cref="CoreDbContext">CoreDbContext</see>)
    /// must be registered by another Lens.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddMediaLens(this IServiceCollection services) =>
        services.AddSingleton(sp => new MediaService(
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            TimeProvider.System
        ));
}
