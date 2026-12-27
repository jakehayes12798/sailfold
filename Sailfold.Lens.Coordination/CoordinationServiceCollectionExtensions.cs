using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Lens.Coordination;

/// <summary>Registers the Coordination Lens.</summary>
public static class CoordinationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the commitment service. The household database (<see cref="Sailfold.Data.CoreDbContext">CoreDbContext</see>)
    /// and a <see cref="TimeProvider">TimeProvider</see> must also be registered.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddCoordinationLens(this IServiceCollection services) =>
        services.AddSingleton<CommitmentService>();
}
