using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sailfold.Lens.Goals;

/// <summary>Registers the Goals Lens.</summary>
public static class GoalsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the goal service. The household database (<see cref="CoreDbContext">CoreDbContext</see>) must already be
    /// registered; its migrations hold the goal tables.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddGoalsLens(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new GoalService(
            sp.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IGoalActivitySource>()
        ));
        return services;
    }
}
