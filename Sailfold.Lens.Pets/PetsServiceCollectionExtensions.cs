using Sailfold.Core.Import;
using Sailfold.Data;
using Sailfold.Lens.Pets.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sailfold.Lens.Pets;

/// <summary>Registers the Pets Lens's services.</summary>
public static class PetsServiceCollectionExtensions
{
    /// <summary>Registers the database contexts and document store the Pets tools need.</summary>
    public static IServiceCollection AddPetsLens(
        this IServiceCollection services,
        string connectionString,
        string documentRoot,
        DocumentFiles? documentFiles = null
    )
    {
        services.AddDbContextFactory<CoreDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, CoreModel.Schema)
        );
        services.AddDbContextFactory<PetsDbContext>(o =>
            o.UseSailfoldPostgres(connectionString, PetsDbContext.Schema)
        );
        services.TryAddSingleton<CareReminderService>();
        services.AddSingleton(sp => new DocumentStore(
            sp.GetRequiredService<IDbContextFactory<PetsDbContext>>(),
            documentRoot,
            documentFiles
        ));
        services.AddSingleton<PetDocumentExtraction>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PetCareShares>();
        services.AddSingleton<IAttachmentTargets, PetAttachmentTargets>();
        return services;
    }
}
