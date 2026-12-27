using Sailfold.Core.Configuration;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.Mail;

/// <summary>Registers the Mail Lens.</summary>
public static class MailServiceCollectionExtensions
{
    /// <summary>
    /// Registers the mailbox service. The household database (<see cref="CoreDbContext">CoreDbContext</see>) must already be
    /// registered, and only the gateway calls this, because it serves the <c>/google/callback</c> route.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="config">The configuration.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddMailLens(
        this IServiceCollection services,
        IConfiguration config
    )
    {
        BwsAccessToken.Apply(config);
        var options = GoogleMailOptions.From(config);
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
        services.AddSingleton(sp => new MailboxService(
            options,
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            new BwsSecretStore(options.TokenProjectId ?? ""),
            new GoogleOAuth(http),
            new GmailMcp(http),
            TimeProvider.System
        ));
        return services;
    }
}
