using Npgsql;

namespace Sailfold.Gateway.Admin;

/// <summary>A column of an explorable table.</summary>
/// <param name="Name">The column name.</param>
/// <param name="Type">The PostgreSQL type, as the catalog formats it.</param>
/// <param name="Nullable">Whether the column accepts null.</param>
/// <param name="PrimaryKey">Whether the column is part of the primary key.</param>
/// <param name="Visible">Whether the explorer may read it (ADR-0006).</param>
internal sealed record AdminColumn(string Name, string Type, bool Nullable, bool PrimaryKey, bool Visible)
{
    /// <summary>Whether the value is a JSON document.</summary>
    internal bool IsJson => Type is "json" or "jsonb";

    /// <summary>Whether the value is binary.</summary>
    internal bool IsBinary => Type == "bytea";

    /// <summary>Whether the column may be searched, filtered and sorted. Hidden and raw payload columns may not, so they cannot be probed.</summary>
    internal bool Queryable => Visible && !IsJson && !IsBinary;

    /// <summary>Whether the value is text, which can carry a credential the explorer redacts.</summary>
    internal bool IsText =>
        Type.StartsWith("text", StringComparison.Ordinal)
        || Type.StartsWith("character", StringComparison.Ordinal)
        || Type.StartsWith("citext", StringComparison.Ordinal);
}

/// <summary>A foreign key between two explorable tables.</summary>
/// <param name="Name">The constraint name.</param>
/// <param name="Table">The referencing table.</param>
/// <param name="Columns">The referencing columns.</param>
/// <param name="Target">The referenced table.</param>
/// <param name="TargetColumns">The referenced columns.</param>
internal sealed record AdminForeignKey(string Name, string Table, string[] Columns, string Target, string[] TargetColumns);

/// <summary>A table or view the explorer can browse.</summary>
internal sealed class AdminTable
{
    /// <summary>The schema name.</summary>
    public required string Schema { get; init; }
    /// <summary>The table or view name.</summary>
    public required string Name { get; init; }
    /// <summary>Whether it is a view.</summary>
    public required bool IsView { get; init; }
    /// <summary>The columns.</summary>
    public List<AdminColumn> Columns { get; } = [];
    /// <summary>The foreign keys.</summary>
    public List<AdminForeignKey> ForeignKeys { get; } = [];
    /// <summary>The index definitions.</summary>
    public List<string> Indexes { get; } = [];
    /// <summary>The constraint definitions.</summary>
    public List<string> Constraints { get; } = [];
    /// <summary>The schema-qualified name.</summary>
    public string FullName => $"{Schema}.{Name}";

    /// <summary>The table's name quoted for SQL. Only names read from the catalog are ever quoted here.</summary>
    public string Sql => $"{AdminCatalog.Quote(Schema)}.{AdminCatalog.Quote(Name)}";

    /// <summary>Finds a column by name, or null when there is none.</summary>
    public AdminColumn? Column(string name) => Columns.FirstOrDefault(c => c.Name == name);
}

/// <summary>The tables of the household schemas, read from the PostgreSQL catalog.</summary>
internal static class AdminCatalog
{
    /// <summary>The only schemas the explorer reads. Each holds household tables.</summary>
    internal static readonly string[] Schemas = ["core", "finance", "health", "pets", "smarthome", "vehicles", "wellness"];

    internal static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    /// <summary>
    /// Reads the tables this database role may select from, and the views that run with the caller's rights. A column that
    /// AdminColumns.txt does not list is never read.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="ct">Cancels the queries.</param>
    /// <returns>The tables by <c>schema.table</c>.</returns>
    internal static async Task<IReadOnlyDictionary<string, AdminTable>> LoadAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        var tables = new Dictionary<string, AdminTable>(StringComparer.Ordinal);
        await ReadAsync(
            connection,
            """
            SELECT n.nspname, c.relname, c.relkind IN ('v', 'm')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = ANY(@schemas) AND c.relname <> '__ef_migrations_history'
              AND (c.relkind IN ('r', 'p')
                   OR c.relkind = 'v' AND 'security_invoker=true' = ANY(c.reloptions))
              AND has_table_privilege(c.oid, 'SELECT')
            ORDER BY 1, 2
            """,
            r =>
            {
                var table = new AdminTable { Schema = r.GetString(0), Name = r.GetString(1), IsView = r.GetBoolean(2) };
                tables[table.FullName] = table;
            },
            ct
        );
        await ReadAsync(
            connection,
            """
            SELECT n.nspname || '.' || c.relname, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
                   EXISTS (SELECT 1 FROM pg_index i WHERE i.indrelid = c.oid AND i.indisprimary AND a.attnum = ANY(i.indkey))
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = ANY(@schemas) AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY c.oid, a.attnum
            """,
            r =>
            {
                if (!tables.TryGetValue(r.GetString(0), out var table))
                    return;
                var name = r.GetString(1);
                table.Columns.Add(
                    new AdminColumn(name, r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), AdminColumnPolicy.IsVisible(table.FullName, name))
                );
            },
            ct
        );
        await ReadAsync(
            connection,
            """
            SELECT n.nspname || '.' || c.relname, k.conname, fn.nspname || '.' || f.relname,
                   ARRAY(SELECT a.attname::text FROM unnest(k.conkey) WITH ORDINALITY u(num, ord)
                         JOIN pg_attribute a ON a.attrelid = k.conrelid AND a.attnum = u.num ORDER BY u.ord),
                   ARRAY(SELECT a.attname::text FROM unnest(k.confkey) WITH ORDINALITY u(num, ord)
                         JOIN pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = u.num ORDER BY u.ord)
            FROM pg_constraint k
            JOIN pg_class c ON c.oid = k.conrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_class f ON f.oid = k.confrelid JOIN pg_namespace fn ON fn.oid = f.relnamespace
            WHERE k.contype = 'f' AND n.nspname = ANY(@schemas)
            ORDER BY 1, 2
            """,
            r =>
            {
                if (tables.TryGetValue(r.GetString(0), out var table) && tables.ContainsKey(r.GetString(2)))
                    table.ForeignKeys.Add(
                        new AdminForeignKey(r.GetString(1), table.FullName, r.GetFieldValue<string[]>(3), r.GetString(2), r.GetFieldValue<string[]>(4))
                    );
            },
            ct
        );
        await ReadAsync(
            connection,
            "SELECT schemaname || '.' || tablename, indexdef FROM pg_indexes WHERE schemaname = ANY(@schemas) ORDER BY 1, indexname",
            r =>
            {
                if (tables.TryGetValue(r.GetString(0), out var table))
                    table.Indexes.Add(r.GetString(1));
            },
            ct
        );
        await ReadAsync(
            connection,
            """
            SELECT n.nspname || '.' || c.relname, k.conname || ': ' || pg_get_constraintdef(k.oid)
            FROM pg_constraint k JOIN pg_class c ON c.oid = k.conrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = ANY(@schemas) ORDER BY 1, k.conname
            """,
            r =>
            {
                if (tables.TryGetValue(r.GetString(0), out var table))
                    table.Constraints.Add(r.GetString(1));
            },
            ct
        );
        return tables;
    }

    /// <summary>Runs a catalog query that takes the explorable schemas as <c>@schemas</c>.</summary>
    internal static async Task ReadAsync(NpgsqlConnection connection, string sql, Action<NpgsqlDataReader> row, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("schemas", Schemas);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            row(reader);
    }
}
