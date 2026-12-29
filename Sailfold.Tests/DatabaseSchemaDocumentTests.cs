using System.Text;
using System.Text.RegularExpressions;
using Sailfold.Lens.Bills.Services;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// Keeps <c>docs/database-schema.md</c> and <c>docs/database-schema.dbml</c> (for dbdiagram.io) equal to the database the
/// migrations build. Both are generated here from the PostgreSQL catalog, so it also covers tables that are created by hand-written SQL and are not in any EF Core model.
/// </summary>
/// <param name="fx">A freshly migrated scratch database.</param>
public sealed partial class DatabaseSchemaDocumentTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string UpdateVariable = "SAILFOLD_UPDATE_SCHEMA_DOC";

    private sealed record Column(string Name, string Type, bool Required);

    private sealed record ForeignKey(string Child, string Parent, string[] Columns, string[] ParentColumns, bool Required, bool OneToOne);

    private sealed record UniqueKey(string[] Parts, string? Condition);

    private sealed class Table
    {
        public List<Column> Columns { get; } = [];
        public HashSet<string> PrimaryKey { get; } = [];
        public HashSet<string> Unique { get; } = [];
        public List<UniqueKey> UniqueKeys { get; } = [];
        public bool AppendOnly { get; set; }
    }

    /// <summary>The committed schema documents match the schema the migrations create.</summary>
    [DbFact]
    public async Task The_database_schema_documents_match_the_migrated_database()
    {
        await using var source = NpgsqlDataSource.Create(fx.ConnectionString!);
        await new BillHistory(source).MigrateAsync();

        var (tables, keys) = await ReadAsync(source);
        await AssertDocumentAsync("database-schema.md", Render(tables, keys));
        await AssertDocumentAsync("database-schema.dbml", RenderDbml(tables, keys));
    }

    private async Task AssertDocumentAsync(string file, string expected)
    {
        var path = Path.Combine(TestRepository.Root(), "docs", file);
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
                    tables[name] = table = new Table { AppendOnly = reader.GetBoolean(4) };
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
            """))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var condition = reader.IsDBNull(2) ? null : reader.GetString(2);
                tables[reader.GetString(0)].UniqueKeys.Add(new UniqueKey(reader.GetFieldValue<string[]>(1), condition));
            }

        // Sorted here and not in SQL: the database's collation orders text differently from one server to the next.
        foreach (var table in tables.Values)
            table.UniqueKeys.Sort((a, b) => string.CompareOrdinal(Describe(a), Describe(b)));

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
            WHERE i.indisunique AND i.indpred IS NULL AND i.indexprs IS NULL AND {Scope}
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
                         JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.num ORDER BY k.ord),
                   ARRAY(SELECT a.attname::text FROM unnest(f.confkey) WITH ORDINALITY k(num, ord)
                         JOIN pg_attribute a ON a.attrelid = p.oid AND a.attnum = k.num ORDER BY k.ord)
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
                var oneToOne = uniqueSets.Any(u => u.Table == child && u.Columns.Length > 0 && u.Columns.All(columns.Contains));
                keys.Add(new ForeignKey(child, reader.GetString(1), columns, reader.GetFieldValue<string[]>(3), required, oneToOne));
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
        text.Append("Diagrams show key columns and foreign keys. ");
        text.Append("Click a table name under a diagram to see its columns and unique keys. A reference held without a foreign key (for example `record_kind` with `record_id`) has no line. ");
        text.Append("`append-only` means triggers refuse updates and deletes.\n");

        foreach (var schema in tables.Keys.GroupBy(SchemaOf))
        {
            text.Append($"\n## {schema.Key}\n\n```mermaid\nerDiagram\n");
            var links = keys.Where(k => SchemaOf(k.Child) == schema.Key).ToList();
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
        var rules = table.AppendOnly ? " · append-only" : "";
        text.Append($"\n<details>\n<summary><code>{name}</code>{rules}</summary>\n\n");
        text.Append("| Column | Type | Nullable | Key | References |\n|---|---|---|---|---|\n");
        foreach (var column in table.Columns)
        {
            var references = keys.Where(k => k.Child == name && k.Columns.Contains(column.Name)).Select(k => $"`{k.Parent}`").Distinct();
            text.Append($"| `{column.Name}` | {column.Type} | {(column.Required ? "" : "yes")} | {Marks(name, table, column.Name, keys)} | {string.Join(", ", references)} |\n");
        }
        if (table.UniqueKeys.Count > 0)
            text.Append($"\nUnique: {string.Join("; ", table.UniqueKeys.Select(Describe))}\n");
        text.Append("\n</details>\n");
    }

    private static string Describe(UniqueKey key) =>
        $"`({string.Join(", ", key.Parts)})`" + (key.Condition is null ? "" : $" where `{key.Condition}`");

    private static string RenderDbml(SortedDictionary<string, Table> tables, List<ForeignKey> keys)
    {
        var text = new StringBuilder();
        text.Append("// Database schema in DBML. Paste this whole file into https://dbdiagram.io.\n");
        text.Append($"// Generated by DatabaseSchemaDocumentTests; do not edit it by hand. Regenerate with {UpdateVariable}=1.\n");

        foreach (var (name, table) in tables)
        {
            var compositeKey = table.PrimaryKey.Count > 1;
            text.Append($"\nTable {name} {{\n");
            foreach (var column in table.Columns)
            {
                var settings = new List<string>();
                if (!compositeKey && table.PrimaryKey.Contains(column.Name))
                    settings.Add("pk");
                else if (column.Required)
                    settings.Add("not null");
                if (table.Unique.Contains(column.Name))
                    settings.Add("unique");
                var suffix = settings.Count == 0 ? "" : $" [{string.Join(", ", settings)}]";
                text.Append($"  \"{column.Name}\" \"{column.Type}\"{suffix}\n");
            }

            var indexes = new List<string>();
            if (compositeKey)
            {
                var parts = table.Columns.Where(c => table.PrimaryKey.Contains(c.Name)).Select(c => $"\"{c.Name}\"");
                indexes.Add($"({string.Join(", ", parts)}) [pk]");
            }
            foreach (var key in table.UniqueKeys)
            {
                // A whole-table key on one column is already marked on the column itself.
                if (key is { Condition: null, Parts: [var only] } && table.Unique.Contains(only.Trim('"')))
                    continue;
                var parts = key.Parts.Select(p => ColumnName().IsMatch(p) ? $"\"{p.Trim('"')}\"" : $"`{p}`");
                var note = key.Condition is null ? "" : $", note: 'where {key.Condition.Replace("'", "\\'")}'";
                indexes.Add($"({string.Join(", ", parts)}) [unique{note}]");
            }
            if (indexes.Count > 0)
                text.Append($"\n  indexes {{\n    {string.Join("\n    ", indexes)}\n  }}\n");
            if (table.AppendOnly)
                text.Append("\n  Note: 'append-only: triggers refuse updates and deletes'\n");
            text.Append("}\n");
        }

        text.Append('\n');
        foreach (var key in keys)
        {
            var relation = key.OneToOne ? "-" : ">";
            text.Append($"Ref: {Side(key.Child, key.Columns)} {relation} {Side(key.Parent, key.ParentColumns)}\n");
        }

        foreach (var schema in tables.Keys.GroupBy(SchemaOf))
            text.Append($"\nTableGroup {schema.Key} {{\n  {string.Join("\n  ", schema)}\n}}\n");
        return text.ToString();
    }

    private static string Side(string table, string[] columns)
    {
        var quoted = columns.Select(c => $"\"{c}\"").ToList();
        return quoted.Count == 1 ? $"{table}.{quoted[0]}" : $"{table}.({string.Join(", ", quoted)})";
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

    [GeneratedRegex("^\"?[A-Za-z0-9_]+\"?$")]
    private static partial Regex ColumnName();
}
