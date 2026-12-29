using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Sailfold.Data;

public static class DatabaseConfig
{
    public const string ConnectionStringKey = "Sailfold:Database:ConnectionString";
    public const string DesignTimeEnvVar = "SAILFOLD_DB";

    /// <summary>Applies Npgsql with the standard per-context migrations history table.</summary>
    public static DbContextOptionsBuilder<T> UseSailfoldPostgres<T>(
        this DbContextOptionsBuilder<T> options,
        string connectionString,
        string historySchema
    )
        where T : DbContext
    {
        options.UseNpgsql(connectionString, o =>
            o.MigrationsHistoryTable("__ef_migrations_history", historySchema)
        );
        return options;
    }

    /// <summary>Connection string for design-time tooling only (<c>dotnet ef</c>); never contains real secrets in source.</summary>
    public static string DesignTimeConnectionString() =>
        Environment.GetEnvironmentVariable(DesignTimeEnvVar)
        ?? "Host=localhost;Database=sailfold;Username=sailfold;Password=design-time-only";
}

public class CoreDesignTimeFactory : IDesignTimeDbContextFactory<CoreDbContext>
{
    public CoreDbContext CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<CoreDbContext>().UseSailfoldPostgres(
            DatabaseConfig.DesignTimeConnectionString(),
            CoreModel.Schema
        );
        return new CoreDbContext(o.Options);
    }
}

public static class DatabaseConfigNonGeneric
{
    /// <summary>Applies Npgsql on an existing data source, with the standard per-context migrations history table.</summary>
    /// <param name="options">The options to configure.</param>
    /// <param name="database">The data source to connect with.</param>
    /// <param name="historySchema">The schema that holds the context's migrations history table.</param>
    /// <returns>The same options, for chaining.</returns>
    public static DbContextOptionsBuilder UseSailfoldPostgres(
        this DbContextOptionsBuilder options,
        NpgsqlDataSource database,
        string historySchema
    )
    {
        options.UseNpgsql(database, o =>
            o.MigrationsHistoryTable("__ef_migrations_history", historySchema)
        );
        return options;
    }

    /// <summary>Non-generic overload for <c>AddDbContextFactory</c> option lambdas.</summary>
    public static DbContextOptionsBuilder UseSailfoldPostgres(
        this DbContextOptionsBuilder options,
        string connectionString,
        string historySchema
    )
    {
        options.UseNpgsql(connectionString, o =>
            o.MigrationsHistoryTable("__ef_migrations_history", historySchema)
        );
        return options;
    }
}
