using System.Text;
using System.Text.RegularExpressions;
using Sailfold.Lens.Bills.Services;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// Keeps <c>docs/database-schema.md</c> equal to the database the migrations build. The document is generated here from the
/// PostgreSQL catalog, so it also covers tables that are created by hand-written SQL and are not in any EF Core model.
/// </summary>
/// <param name="fx">A freshly migrated scratch database.</param>
public sealed partial class DatabaseSchemaDocumentTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string UpdateVariable = "SAILFOLD_UPDATE_SCHEMA_DOC";

    private sealed record Column(string Name, string Type, bool Required);

    private sealed record ForeignKey(string Child, string Parent, string[] Columns, bool Required, bool OneToOne);

    private sealed class Table
    {
        public List<Column> Columns { get; } = [];
        public HashSet<string> PrimaryKey { get; } = [];
        public HashSet<string> Unique { get; } = [];
        public List<string> UniqueKeys { get; } = [];
        public bool RowSecurity { get; set; }
        public bool AppendOnly { get; set; }
    }

    /// <summary>The committed schema document matches the schema the migrations create.</summary>
    [DbFact]
    public async Task The_database_schema_document_matches_the_migrated_database()
    {
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await new BillHistory(source).MigrateAsync();

        var (tables, keys) = await ReadAsync(source);
        var expected = Render(tables, keys);

        var path = Path.Combine(TestRepository.Root(), "docs", "database-schema.md");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
            await File.WriteAllTextAsync(path, expected);

        var actual = File.Exists(path) ? (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n") : "";
        Assert.True(
            actual == expected,
            $"{path} does not match the migrated database. Next step: set {UpdateVariable}=1, run this test against a scratch database ({DbFactAttribute.Variable}), and commit the document."
        );
    }

    private static async Task<(SortedDictionary<string, Table>, List<ForeignKey>)> ReadAsync(NpgsqlDataSource source)
    {
        var tables = new SortedDictionary<string, Table>(StringComparer.Ordinal);
        const string Scope = "n.nspname NOT IN ('pg_catalog', 'information_schema', 'public') AND n.nspname NOT LIKE 'pg\\_%' AND c.relkind IN ('r', 'p') AND c.relname <> '__ef_migrations_history'";

        await using (var command = source.CreateCommand(
            $"""
            SELECT n.nspname || '.' || c.relname, a.attname, format_type(a.atttypid, a.atttypmod), a.attnotnull,
                   c.relrowsecurity AND c.relforcerowsecurity,
                   EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = c.oid AND t.tgname LIKE '%no\_update\_or\_delete')
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE {Scope}
            ORDER BY 1, a.attnum
            """))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var name = reader.GetString(0);
                if (!tables.TryGetValue(name, out var table))
                    tables[name] = table = new Table { RowSecurity = reader.GetBoolean(4), AppendOnly = reader.GetBoolean(5) };
                table.Columns.Add(new Column(reader.GetString(1), ShortType(reader.GetString(2)), reader.GetBoolean(3)));
            }

        await using (var command = source.CreateCommand(
            $"""
            SELECT n.nspname || '.' || c.relname,
                   ARRAY(SELECT pg_get_indexdef(i.indexrelid, k, true) FROM generate_series(1, i.indnkeyatts) k ORDER BY k),
                   pg_get_expr(i.indpred, i.indrelid)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE i.indisunique AND NOT i.indisprimary AND {Scope}
            ORDER BY 1, 2, 3
            """))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var condition = reader.IsDBNull(2) ? "" : $" where `{reader.GetString(2)}`";
                tables[reader.GetString(0)].UniqueKeys.Add($"`({string.Join(", ", reader.GetFieldValue<string[]>(1))})`{condition}");
            }

        // Partial unique indexes do not make a column unique across the table, so they do not shape the diagram.
        var uniqueSets = new List<(string Table, string[] Columns, bool Primary)>();
        await using (var command = source.CreateCommand(
            $"""
            SELECT n.nspname || '.' || c.relname, i.indisprimary,
                   ARRAY(SELECT a.attname::text FROM unnest(i.indkey) WITH ORDINALITY k(num, ord)
                         JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.num ORDER BY k.ord)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE i.indisunique AND i.indpred IS NULL AND {Scope}
            ORDER BY 1
            """))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                uniqueSets.Add((reader.GetString(0), reader.GetFieldValue<string[]>(2), reader.GetBoolean(1)));

        foreach (var (name, columns, primary) in uniqueSets)
        {
            if (primary)
                tables[name].PrimaryKey.UnionWith(columns);
            else if (columns.Length == 1)
                tables[name].Unique.Add(columns[0]);
        }

        var keys = new List<ForeignKey>();
        await using (var command = source.CreateCommand(
            $"""
            SELECT n.nspname || '.' || c.relname, pn.nspname || '.' || p.relname,
                   ARRAY(SELECT a.attname::text FROM unnest(f.conkey) WITH ORDINALITY k(num, ord)
                         JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.num ORDER BY k.ord)
            FROM pg_constraint f
            JOIN pg_class c ON c.oid = f.conrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_class p ON p.oid = f.confrelid
            JOIN pg_namespace pn ON pn.oid = p.relnamespace
            WHERE f.contype = 'f' AND {Scope}
            """))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var child = reader.GetString(0);
                var columns = reader.GetFieldValue<string[]>(2);
                var required = columns.All(x => tables[child].Columns.Single(column => column.Name == x).Required);
                var oneToOne = uniqueSets.Any(u => u.Table == child && u.Columns.All(columns.Contains));
                keys.Add(new ForeignKey(child, reader.GetString(1), columns, required, oneToOne));
            }

        keys.Sort((a, b) => string.CompareOrdinal(
            $"{a.Child}|{a.Parent}|{string.Join(',', a.Columns)}",
            $"{b.Child}|{b.Parent}|{string.Join(',', b.Columns)}"));
        return (tables, keys);
    }

    private static string Render(SortedDictionary<string, Table> tables, List<ForeignKey> keys)
    {
        var text = new StringBuilder();
        text.Append("# Database schema\n\n");
        text.Append("Generated from a freshly migrated database by `DatabaseSchemaDocumentTests`. Do not edit it by hand: after a schema change, set ");
        text.Append($"`{UpdateVariable}=1`, run that test against a scratch database and commit the result. The test fails while this file is out of date.\n\n");
        text.Append("Diagrams show key columns and foreign keys. Lines to `core.household` are left out, because almost every table has one. ");
        text.Append("Click a table name under a diagram to see its columns and unique keys. A reference held without a foreign key (for example `RecordKind` with `RecordId`) has no line. ");
        text.Append("`RLS` means row-level security is enabled and forced; `append-only` means triggers refuse updates and deletes.\n");

        foreach (var schema in tables.Keys.GroupBy(SchemaOf))
        {
            text.Append($"\n## {schema.Key}\n\n```mermaid\nerDiagram\n");
            var links = keys.Where(k => SchemaOf(k.Child) == schema.Key && k.Parent != "core.household").ToList();
            foreach (var name in schema)
            {
                var table = tables[name];
                var keyColumns = table.Columns
                    .Select(column => (column, marks: Marks(name, table, column.Name, keys)))
                    .Where(x => x.marks.Length > 0)
                    .ToList();
                text.Append($"    {Id(name)}[\"{name}\"] {{\n");
                foreach (var (column, marks) in keyColumns)
                    text.Append($"        {Bare(column.Type)} {column.Name} {marks}\n");
                text.Append("    }\n");
            }
            foreach (var parent in links.Select(k => k.Parent).Where(p => SchemaOf(p) != schema.Key).Distinct().Order(StringComparer.Ordinal))
                text.Append($"    {Id(parent)}[\"{parent}\"]\n");
            foreach (var key in links)
            {
                var left = key.Required ? "||" : "|o";
                var right = key.OneToOne ? "o|" : "o{";
                text.Append($"    {Id(key.Parent)} {left}--{right} {Id(key.Child)} : \"{string.Join(", ", key.Columns)}\"\n");
            }
            text.Append("```\n");
            foreach (var name in schema)
                AppendTable(text, name, tables[name], keys);
        }
        return text.ToString();
    }

    private static void AppendTable(StringBuilder text, string name, Table table, List<ForeignKey> keys)
    {
        var rules = new[] { table.RowSecurity ? "RLS" : null, table.AppendOnly ? "append-only" : null }.OfType<string>();
        text.Append($"\n<details>\n<summary><code>{name}</code>{string.Concat(rules.Select(rule => " · " + rule))}</summary>\n\n");
        text.Append("| Column | Type | Nullable | Key | References |\n|---|---|---|---|---|\n");
        foreach (var column in table.Columns)
        {
            var references = keys.Where(k => k.Child == name && k.Columns.Contains(column.Name)).Select(k => $"`{k.Parent}`").Distinct();
            text.Append($"| `{column.Name}` | {column.Type} | {(column.Required ? "" : "yes")} | {Marks(name, table, column.Name, keys)} | {string.Join(", ", references)} |\n");
        }
        if (table.UniqueKeys.Count > 0)
            text.Append($"\nUnique: {string.Join("; ", table.UniqueKeys)}\n");
        text.Append("\n</details>\n");
    }

    private static string Marks(string name, Table table, string column, List<ForeignKey> keys) =>
        string.Join(", ", new[]
        {
            table.PrimaryKey.Contains(column) ? "PK" : null,
            keys.Any(k => k.Child == name && k.Columns.Contains(column)) ? "FK" : null,
            table.Unique.Contains(column) ? "UK" : null,
        }.OfType<string>());

    private static string SchemaOf(string table) => table[..table.IndexOf('.')];

    private static string Id(string table) => table.Replace('.', '_');

    private static string ShortType(string type) =>
        type.Replace("timestamp with time zone", "timestamptz").Replace("character varying", "varchar").Replace("double precision", "float8");

    private static string Bare(string type) => TypeSuffix().Replace(type, "").Replace(' ', '_');

    [GeneratedRegex(@"\(.*\)|\[\]")]
    private static partial Regex TypeSuffix();
}
