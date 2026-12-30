using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Sailfold.Data;

/// <summary>Applies migrations, refusing a database that another migration history built.</summary>
public static class SailfoldMigrations
{
    /// <summary>Applies the context's pending migrations.</summary>
    /// <param name="database">The context's database.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is up to date.</returns>
    /// <exception cref="InvalidOperationException">
    /// The history holds a migration this build does not have, as an install from before the rebaseline does. Nothing is changed.
    /// </exception>
    public static async Task MigrateSailfoldAsync(this DatabaseFacade database, CancellationToken cancellationToken = default)
    {
        var known = database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var unknown = (await database.GetAppliedMigrationsAsync(cancellationToken)).Where(id => !known.Contains(id)).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException(
                $"The database has {unknown.Count} migration(s) that this build does not have, starting with '{unknown[0]}', so nothing was changed. "
                    + "Next step: a database from before the migrations were rebuilt cannot be upgraded, so create a new empty one (docs/postgresql-upgrade.md). "
                    + "If a newer release migrated this database, run that release instead."
            );
        await database.MigrateAsync(cancellationToken);
    }
}
