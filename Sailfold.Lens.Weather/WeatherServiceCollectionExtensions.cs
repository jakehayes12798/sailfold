using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.Weather;

/// <summary>Registers the Weather Lens.</summary>
public static class WeatherServiceCollectionExtensions
{
    /// <summary>
    /// Registers the weather service. The household database (<see cref="CoreDbContext">CoreDbContext</see>) must already be
    /// registered. No key or account is needed. <c>GuardianEye:Weather:UserAgent</c> optionally replaces the generic client name sent
    /// to the National Weather Service.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="config">The configuration.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddWeatherLens(
        this IServiceCollection services,
        IConfiguration config
    )
    {
        // Built here rather than by IHttpClientFactory, whose request logging would write coordinates to the server log.
        var http = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
        )
        {
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
        var client = new NwsClient(http, config["GuardianEye:Weather:UserAgent"]);
        services.AddSingleton(sp => new WeatherService(
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            client,
            TimeProvider.System
        ));
        return services;
    }
}
