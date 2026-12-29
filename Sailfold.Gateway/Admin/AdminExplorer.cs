using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sailfold.Core.Auditing;
using Sailfold.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Gateway.Admin;

/// <summary>One condition on a column.</summary>
/// <param name="Column">The column name.</param>
/// <param name="Op">One of <c>eq</c>, <c>contains</c>, <c>gt</c>, <c>lt</c>, <c>null</c> or <c>notnull</c>.</param>
/// <param name="Value">The value compared with, not used by <c>null</c> and <c>notnull</c>.</param>
public sealed record AdminFilter(string? Column, string? Op, string? Value);

/// <summary>A request for rows of one table. It names columns and values only; it carries no SQL.</summary>
/// <param name="Table">The table as <c>schema.table</c>.</param>
/// <param name="Page">The page, from 0.</param>
/// <param name="Size">Rows per page, 1 to 100.</param>
/// <param name="Sort">The column to sort by.</param>
/// <param name="Descending">Sort direction.</param>
/// <param name="Search">Text looked for in every searchable column.</param>
/// <param name="Filters">Conditions that all have to hold.</param>
/// <param name="Full">Whether to return long values whole, for a single record's view.</param>
public sealed record AdminRowsRequest(
    string? Table,
    int Page = 0,
    int Size = 25,
    string? Sort = null,
    bool Descending = false,
    string? Search = null,
    AdminFilter[]? Filters = null,
    bool Full = false
);

/// <summary>
/// A request for a page of one table's rows, continued by cursor. It names columns and values only; it carries no SQL.
/// </summary>
/// <param name="Table">The table as <c>schema.table</c>.</param>
/// <param name="Limit">Rows per page, 1 to 100.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the page before; null for the first page.</param>
/// <param name="Sort">The column to sort by, with a leading <c>-</c> for descending.</param>
/// <param name="Search">Text looked for in every searchable column.</param>
/// <param name="Filters">Conditions that all have to hold.</param>
/// <param name="Full">Whether to return long values whole, for a single record's view.</param>
public sealed record AdminRowsQuery(
    string? Table,
    int Limit = 25,
    string? Cursor = null,
    string? Sort = null,
    string? Search = null,
    AdminFilter[]? Filters = null,
    bool Full = false
)
{
    /// <summary>Members that are not part of the request. Any is refused.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A request the explorer refuses. The message names the cause and the next step and holds no stored data.</summary>
internal sealed class AdminRequestException(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    /// <summary>The HTTP status to answer with.</summary>
    public int Status { get; } = status;
}

/// <summary>
/// Reads the household database for the admin explorer (ADR-0006): inside a read-only transaction, with identifiers taken only from the catalog and every value a parameter. Before an
/// answer leaves, the read is written to the access log, against each person whose records it holds.
/// </summary>
internal sealed class AdminExplorer(IDbContextFactory<CoreDbContext> factory, IDataProtectionProvider protection)
{
    private const int MaxSize = 100;
    private const int MaxOffset = 100_000;
    private const int MaxFilters = 10;
    private const int MaxText = 200;
    private const int PreviewLength = 200;
    private const int FullLength = 200_000;
    private const int MaxSubjectHops = 3;

    /// <summary>The structure of every explorable table.</summary>
    public Task<object> CatalogAsync(CancellationToken ct) =>
        ReadAsync(
            "catalog",
            async (connection, subjects) =>
            {
                var tables = await AdminCatalog.LoadAsync(connection, ct);
                return (
                    (object)new
                    {
                        tables = tables.Values.Select(t => new
                        {
                            name = t.FullName,
                            schema = t.Schema,
                            view = t.IsView,
                            columns = t.Columns.Select(c => new
                            {
                                name = c.Name,
                                type = c.Type,
                                nullable = c.Nullable,
                                primaryKey = c.PrimaryKey,
                                visible = c.Visible,
                                queryable = c.Queryable,
                            }),
                            foreignKeys = t.ForeignKeys.Select(Describe),
                            referencedBy = tables.Values.SelectMany(o => o.ForeignKeys).Where(k => k.Target == t.FullName).Select(Describe),
                            indexes = t.Indexes,
                            constraints = t.Constraints,
                        }),
                    },
                    0
                );
            },
            ct
        );

    private static object Describe(AdminForeignKey key) =>
        new
        {
            name = key.Name,
            table = key.Table,
            columns = key.Columns,
            target = key.Target,
            targetColumns = key.TargetColumns,
        };

    /// <summary>A page of rows by page number, for the older <c>/web/admin/rows</c> address.</summary>
    public Task<object> RowsAsync(AdminRowsRequest request, CancellationToken ct) => RowsAsync(request, null, ct);

    /// <summary>A page of rows continued by cursor.</summary>
    /// <param name="query">The request.</param>
    /// <param name="account">The signed-in account, which the cursor is bound to.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The page: <c>items</c>, <c>nextCursor</c> and <c>hasMore</c>, with the table's <c>total</c>.</returns>
    /// <exception cref="AdminRequestException">A field, filter or cursor is not acceptable.</exception>
    public Task<object> PageAsync(AdminRowsQuery query, string account, CancellationToken ct)
    {
        if (query.Unknown is { Count: > 0 })
            throw new AdminRequestException(
                "The request has a field this address does not accept. Send only table, limit, cursor, sort, search, filters and full."
            );
        if (query.Limit is < 1 or > MaxSize)
            throw new AdminRequestException($"limit is {query.Limit}. Ask for 1 to {MaxSize} rows a page.");
        var descending = query.Sort?.StartsWith('-') == true;
        var sort = descending ? query.Sort![1..] : query.Sort;
        // The page size and the preview length may change between pages; what is matched and its order may not.
        var scope = new { account, query.Table, sort, descending, search = query.Search?.Trim(), filters = query.Filters ?? [] };
        var request = new AdminRowsRequest(query.Table, 0, query.Limit, sort, descending, query.Search, query.Filters, query.Full);
        return RowsAsync(request, new Keyset(scope, query.Cursor), ct);
    }

    /// <summary>How a cursor page is bound and where it starts.</summary>
    private sealed record Keyset(object Scope, string? Cursor);

    /// <summary>
    /// Where the next page starts: after these values of the ordering columns, or, for a relation with no unique key, after
    /// this many rows.
    /// </summary>
    private sealed record Position(string?[]? After, int Offset);

    private Task<object> RowsAsync(AdminRowsRequest request, Keyset? keyset, CancellationToken ct) =>
        ReadAsync(
            request.Table ?? "",
            async (connection, subjects) =>
            {
                var tables = await AdminCatalog.LoadAsync(connection, ct);
                if (request.Table is null || !tables.TryGetValue(request.Table, out var table))
                    throw new AdminRequestException(
                        "That table is not available to the explorer. Choose one from the table list.",
                        StatusCodes.Status404NotFound
                    );
                if (request.Size is < 1 or > MaxSize)
                    throw new AdminRequestException($"size is {request.Size}. Ask for 1 to {MaxSize} rows a page.");
                if (request.Page < 0 || (long)request.Page * request.Size > MaxOffset)
                    throw new AdminRequestException($"page {request.Page} is out of range. Paging stops after {MaxOffset} rows; narrow the filters instead.");

                var parameters = new List<NpgsqlParameter>();
                var where = Where(table, request, parameters);
                var shown = table.Columns.Where(c => c.Visible).ToList();
                var owners = SubjectExpressions(tables, table);

                long total;
                await using (var count = new NpgsqlCommand($"SELECT count(*) FROM {table.Sql} t{where}", connection))
                {
                    count.Parameters.AddRange(parameters.Select(p => p.Clone()).ToArray());
                    total = (long)(await count.ExecuteScalarAsync(ct))!;
                }

                // With a filter or search, the total says whose records match, including ones on no returned page. So
                // everyone in the whole match is logged, not only those on this page.
                var narrowed = where.Length > 0 && owners.Count > 0;
                if (narrowed)
                {
                    var columns = string.Join(", ", Enumerable.Range(1, owners.Count));
                    await using var matched = new NpgsqlCommand($"SELECT {string.Join(", ", owners)}, count(*) FROM {table.Sql} t{where} GROUP BY {columns}", connection);
                    matched.Parameters.AddRange(parameters.Select(p => p.Clone()).ToArray());
                    await using var reader = await matched.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                        subjects.AddRow(table.FullName, reader, 0, owners.Count, (int)reader.GetInt64(owners.Count));
                }

                var ordering = new List<(AdminColumn Column, bool Descending)>();
                if (request.Sort is not null)
                    ordering.Add((Queryable(table, request.Sort, "sort by"), request.Descending));
                // The whole primary key breaks ties, so rows with equal sort values are neither skipped nor repeated.
                var primary = table.Columns.Where(c => c.PrimaryKey).ToList();
                var unique = primary.Count > 0 && primary.All(c => c.Queryable);
                var ties = unique ? primary
                    : primary.Any(c => c.Visible) ? primary.Where(c => c.Visible)
                    : shown.Where(c => c.Queryable).Take(1);
                ordering.AddRange(ties.Where(c => c.Name != request.Sort).Select(c => (c, false)));
                var order = ordering.Select(o => $"{Ordered(o.Column)} {(o.Descending ? "DESC" : "ASC")}").ToList();

                var offset = request.Page * request.Size;
                var condition = where;
                if (keyset is not null)
                {
                    offset = 0;
                    if (keyset.Cursor is { } cursor)
                    {
                        var position = ApiCursor.Read<Position>(protection, keyset.Scope, cursor)
                            ?? throw new AdminRequestException(
                                "The cursor is not one this account was given for this table, search, filters and sort, or it has expired. Ask for the first page again, without a cursor."
                            );
                        if (position.After is { } after)
                            condition += (where.Length == 0 ? " WHERE " : " AND ") + After(ordering, after, parameters);
                        else
                            offset = position.Offset;
                        if (offset > MaxOffset)
                            throw new AdminRequestException($"Paging this table stops after {MaxOffset} rows; narrow the filters instead.");
                    }
                }

                var select = shown
                    .Select(c => c.IsBinary
                        ? $"'(binary, ' || octet_length(t.{AdminCatalog.Quote(c.Name)}) || ' bytes)'"
                        : $"t.{AdminCatalog.Quote(c.Name)}::text")
                    .Concat(owners)
                    .ToList();
                // The ordering values are read whole and unshortened; they only ever leave inside the encrypted cursor.
                var positionColumn = select.Count;
                if (keyset is not null && unique)
                    select.AddRange(ordering.Select(o => $"({Ordered(o.Column)})::text"));
                // A cursor page reads one row more than it returns, to say whether another page follows.
                var sql = $"SELECT {(select.Count == 0 ? "NULL" : string.Join(", ", select))} FROM {table.Sql} t{condition}"
                    + (order.Count == 0 ? "" : " ORDER BY " + string.Join(", ", order))
                    + $" LIMIT {request.Size + (keyset is null ? 0 : 1)} OFFSET {offset}";

                var rows = new List<Dictionary<string, object?>>();
                var hasMore = false;
                string?[]? last = null;
                await using (var command = new NpgsqlCommand(sql, connection))
                {
                    command.Parameters.AddRange(parameters.ToArray());
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        if (rows.Count == request.Size)
                        {
                            hasMore = true;
                            break;
                        }
                        if (keyset is not null && unique)
                            last = Enumerable.Range(positionColumn, ordering.Count)
                                .Select(i => reader.IsDBNull(i) ? null : reader.GetString(i))
                                .ToArray();
                        var row = new Dictionary<string, object?>();
                        for (var i = 0; i < shown.Count; i++)
                            row[shown[i].Name] = reader.IsDBNull(i) ? null : Show(shown[i], reader.GetString(i), request.Full);
                        rows.Add(row);
                        if (!narrowed)
                            subjects.AddRow(table.FullName, reader, shown.Count, owners.Count);
                    }
                }
                var hidden = table.Columns.Where(c => !c.Visible).Select(c => c.Name);
                if (keyset is null)
                    return (
                        (object)new { table = table.FullName, total, page = request.Page, size = request.Size, hidden, rows },
                        rows.Count
                    );
                var next = hasMore
                    ? ApiCursor.Write(protection, keyset.Scope, new Position(last, unique ? 0 : offset + rows.Count))
                    : null;
                return ((object)new { table = table.FullName, total, items = rows, nextCursor = next, hasMore, hidden }, rows.Count);
            },
            ct
        );

    /// <summary>The tables holding a record with this id.</summary>
    public Task<object> FindAsync(string? id, CancellationToken ct) =>
        ReadAsync(
            "find",
            async (connection, subjects) =>
            {
                if (!Guid.TryParse(id, out var value))
                    throw new AdminRequestException("The id is not a record id. Paste the whole 36-character id.");
                var matches = new List<object>();
                var tables = await AdminCatalog.LoadAsync(connection, ct);
                foreach (var table in tables.Values)
                {
                    var keys = table.Columns.Where(c => c.PrimaryKey).ToList();
                    if (keys is not [{ Type: "uuid", Visible: true } key])
                        continue;
                    var owners = SubjectExpressions(tables, table);
                    var select = string.Join(", ", owners.Prepend("1"));
                    await using var command = new NpgsqlCommand($"SELECT {select} FROM {table.Sql} t WHERE t.{AdminCatalog.Quote(key.Name)} = @id", connection);
                    command.Parameters.AddWithValue("id", value);
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                        continue;
                    matches.Add(new { table = table.FullName, column = key.Name });
                    // Saying which table holds a member's record is a read of it, so it is logged against them.
                    subjects.AddRow(table.FullName, reader, 1, owners.Count);
                }
                return ((object)new { matches }, matches.Count);
            },
            ct
        );

    /// <summary>Migration versions, how fresh each table is, and the latest recorded failures.</summary>
    public Task<object> StatusAsync(CancellationToken ct) =>
        ReadAsync(
            "status",
            async (connection, subjects) =>
            {
                var tables = await AdminCatalog.LoadAsync(connection, ct);

                var migrations = new List<object>();
                foreach (var schema in AdminCatalog.Schemas)
                {
                    await using var exists = new NpgsqlCommand("SELECT to_regclass(@name) IS NOT NULL", connection);
                    exists.Parameters.AddWithValue("name", schema + ".__ef_migrations_history");
                    if (!(bool)(await exists.ExecuteScalarAsync(ct))!)
                        continue;
                    await using var command = new NpgsqlCommand(
                        $"SELECT count(*), max(\"MigrationId\") FROM {AdminCatalog.Quote(schema)}.\"__ef_migrations_history\"",
                        connection
                    );
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    await reader.ReadAsync(ct);
                    migrations.Add(new { schema, applied = reader.GetInt64(0), latest = reader.IsDBNull(1) ? null : reader.GetString(1) });
                }

                var freshness = new List<object>();
                var failures = new List<object>();
                foreach (var table in tables.Values)
                {
                    var times = table.Columns.Where(c => c.Visible && c.Type == "timestamp with time zone" && !c.Name.StartsWith("expires", StringComparison.Ordinal)).ToList();
                    var latest = times.Count == 0
                        ? "NULL"
                        : $"max(GREATEST({string.Join(", ", times.Select(c => "t." + AdminCatalog.Quote(c.Name)))}))::text";
                    await using (var command = new NpgsqlCommand($"SELECT count(*), {latest} FROM {table.Sql} t", connection))
                    {
                        await using var reader = await command.ExecuteReaderAsync(ct);
                        await reader.ReadAsync(ct);
                        freshness.Add(new { table = table.FullName, rows = reader.GetInt64(0), latest = reader.IsDBNull(1) ? null : reader.GetString(1) });
                    }

                    var error = table.Columns.FirstOrDefault(c => c.Visible && c.Name is "last_error" or "error");
                    var keys = table.Columns.Where(c => c.PrimaryKey && c.Visible).ToList();
                    if (error is null || keys.Count == 0)
                        continue;
                    var owners = SubjectExpressions(tables, table);
                    var column = "t." + AdminCatalog.Quote(error.Name);
                    var order = times.Count == 0 ? "" : $" ORDER BY GREATEST({string.Join(", ", times.Select(c => "t." + AdminCatalog.Quote(c.Name)))}) DESC NULLS LAST";
                    var select = string.Join(", ", keys.Select(k => $"t.{AdminCatalog.Quote(k.Name)}::text").Append(column + "::text").Concat(owners));
                    await using var find = new NpgsqlCommand($"SELECT {select} FROM {table.Sql} t WHERE COALESCE({column}::text, '') <> ''{order} LIMIT 5", connection);
                    await using var rows = await find.ExecuteReaderAsync(ct);
                    while (await rows.ReadAsync(ct))
                    {
                        failures.Add(new
                        {
                            table = table.FullName,
                            key = keys.Select((k, i) => (k.Name, Value: rows.GetString(i))).ToDictionary(p => p.Name, p => p.Value),
                            error = Show(error, rows.GetString(keys.Count), full: false),
                        });
                        subjects.AddRow(table.FullName, rows, keys.Count + 1, owners.Count);
                    }
                }
                return ((object)new { migrations, freshness, failures }, failures.Count);
            },
            ct
        );

    private static string Show(AdminColumn column, string value, bool full)
    {
        var safe = column.IsJson ? AdminColumnPolicy.ScrubJson(value) : AdminColumnPolicy.ScrubText(value);
        var limit = full ? FullLength : PreviewLength;
        return safe.Length <= limit ? safe : safe[..limit] + "…";
    }

    private static AdminColumn Queryable(AdminTable table, string? name, string use)
    {
        var column = name is null ? null : table.Column(name);
        return column is { Queryable: true }
            ? column
            : throw new AdminRequestException($"You cannot {use} that column of {table.FullName}: it does not exist, is hidden, or holds a raw payload. Choose another column.");
    }

    private static string Where(AdminTable table, AdminRowsRequest request, List<NpgsqlParameter> parameters)
    {
        var conditions = new List<string>();
        var filters = request.Filters ?? [];
        if (filters.Length > MaxFilters)
            throw new AdminRequestException($"{filters.Length} filters were sent. Use at most {MaxFilters}.");
        foreach (var filter in filters)
        {
            var column = Queryable(table, filter.Column, "filter on");
            var name = Compared(column);
            if (filter.Op is "null" or "notnull")
            {
                name = "t." + AdminCatalog.Quote(column.Name);
                conditions.Add($"{name} IS {(filter.Op == "null" ? "" : "NOT ")}NULL");
                continue;
            }
            var value = filter.Value ?? "";
            if (value.Length > MaxText)
                throw new AdminRequestException($"A filter value on {column.Name} is {value.Length} characters. Use at most {MaxText}.");
            var parameter = "p" + parameters.Count;
            // The type name comes from the catalog. The value is sent as a parameter and converted by PostgreSQL.
            conditions.Add(filter.Op switch
            {
                "eq" => $"{name} = CAST(@{parameter} AS {column.Type})",
                "gt" => $"{name} > CAST(@{parameter} AS {column.Type})",
                "lt" => $"{name} < CAST(@{parameter} AS {column.Type})",
                "contains" => $"{name}::text ILIKE @{parameter}",
                _ => throw new AdminRequestException("A filter's op is not eq, contains, gt, lt, null or notnull."),
            });
            parameters.Add(new NpgsqlParameter<string>(parameter, filter.Op == "contains" ? Pattern(value) : value));
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            if (search.Length > MaxText)
                throw new AdminRequestException($"The search text is {search.Length} characters. Use at most {MaxText}.");
            var searched = table.Columns.Where(c => c.Queryable).Select(c => $"({Compared(c)})::text ILIKE @search").ToList();
            conditions.Add(searched.Count == 0 ? "false" : "(" + string.Join(" OR ", searched) + ")");
            if (searched.Count > 0)
                parameters.Add(new NpgsqlParameter<string>("search", Pattern(search)));
        }
        return conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", conditions);
    }

    /// <summary>
    /// The SQL for a column's value wherever it decides which rows match. Text that looks like it holds a credential counts
    /// as null, so that matching follows what <see cref="Show">Show</see> returns.
    /// </summary>
    private static string Compared(AdminColumn column)
    {
        var name = "t." + AdminCatalog.Quote(column.Name);
        return column.IsText ? $"CASE WHEN {name}::text ~* '{AdminColumnPolicy.SecretHint}' THEN NULL ELSE {name} END" : name;
    }

    /// <summary>The SQL a column is ordered by. A key stays as stored, so that it still tells rows apart.</summary>
    private static string Ordered(AdminColumn column) =>
        column.PrimaryKey ? "t." + AdminCatalog.Quote(column.Name) : Compared(column);

    /// <summary>
    /// The condition for rows that follow the given values in this ordering. PostgreSQL sorts nulls last ascending and first
    /// descending, and the condition follows that.
    /// </summary>
    private static string After(
        List<(AdminColumn Column, bool Descending)> ordering,
        string?[] values,
        List<NpgsqlParameter> parameters
    )
    {
        var later = new List<string>();
        var equal = new List<string>();
        foreach (var ((column, descending), value) in ordering.Zip(values))
        {
            var name = Ordered(column);
            string same;
            string? beyond;
            if (value is null)
            {
                same = $"{name} IS NULL";
                beyond = descending ? $"{name} IS NOT NULL" : null;
            }
            else
            {
                var parameter = "p" + parameters.Count;
                parameters.Add(new NpgsqlParameter<string>(parameter, value));
                var typed = $"CAST(@{parameter} AS {column.Type})";
                same = $"{name} = {typed}";
                beyond = descending ? $"{name} < {typed}" : $"({name} > {typed} OR {name} IS NULL)";
            }
            if (beyond is not null)
                later.Add("(" + string.Join(" AND ", equal.Append(beyond)) + ")");
            equal.Add(same);
        }
        return later.Count == 0 ? "false" : "(" + string.Join(" OR ", later) + ")";
    }

    private static string Pattern(string text) =>
        "%" + new StringBuilder(text).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>
    /// SQL expressions giving the people or pets a row of the table (aliased <c>t</c>) is about: its own subject columns, or
    /// else those of the nearest parent reached through foreign keys.
    /// </summary>
    internal static List<string> SubjectExpressions(IReadOnlyDictionary<string, AdminTable> tables, AdminTable table)
    {
        if (table.FullName == "core.data_subject")
            return ["t.id::text"];
        var own = SubjectColumns(table).Select(c => $"t.{AdminCatalog.Quote(c)}::text").ToList();
        if (own.Count > 0)
            return own;

        var frontier = new List<(AdminTable Table, List<AdminForeignKey> Path)> { (table, []) };
        for (var hop = 1; hop <= MaxSubjectHops; hop++)
        {
            frontier = [.. frontier.SelectMany(f => f.Table.ForeignKeys.Select(k => (Table: tables[k.Target], Path: f.Path.Append(k).ToList())))];
            var found = frontier.SelectMany(f => SubjectColumns(f.Table).Select(c => Parent(tables, f.Path, c))).ToList();
            if (found.Count > 0)
                return found;
        }
        return [];
    }

    private static IEnumerable<string> SubjectColumns(AdminTable table) =>
        table.Columns
            .Where(c => c.Type == "uuid" && c.Visible)
            .Select(c => c.Name)
            .Where(name =>
                name is "subject_id" or "pet_id" or "person_id" or "owner_person_id"
                || table.ForeignKeys.Any(k => k.Columns is [var only] && only == name && k.Target is "core.data_subject" or "pets.pet"));

    private static string Parent(IReadOnlyDictionary<string, AdminTable> tables, List<AdminForeignKey> path, string column)
    {
        var joins = new StringBuilder();
        for (var i = 0; i < path.Count; i++)
        {
            var from = i == 0 ? "t" : $"a{i - 1}";
            var on = string.Join(" AND ", path[i].Columns.Select((c, n) => $"a{i}.{AdminCatalog.Quote(path[i].TargetColumns[n])} = {from}.{AdminCatalog.Quote(c)}"));
            joins.Append(i == 0 ? $" FROM {tables[path[i].Target].Sql} a0" : $" JOIN {tables[path[i].Target].Sql} a{i} ON {on}");
        }
        var first = string.Join(" AND ", path[0].Columns.Select((c, n) => $"a0.{AdminCatalog.Quote(path[0].TargetColumns[n])} = t.{AdminCatalog.Quote(c)}"));
        return $"(SELECT a{path.Count - 1}.{AdminCatalog.Quote(column)}::text{joins} WHERE {first} LIMIT 1)";
    }

    /// <summary>Counts the rows of each person or pet in an answer, for the access log.</summary>
    internal sealed class Subjects
    {
        /// <summary>Row counts by table and subject.</summary>
        public Dictionary<(string Table, Guid Subject), int> Rows { get; } = [];

        /// <summary>Counts the reader's current row, standing for <c>times</c> records, for everyone named in its subject columns.</summary>
        public void AddRow(string table, DbDataReader row, int first, int count, int times = 1)
        {
            foreach (var subject in Enumerable.Range(first, count).Where(i => !row.IsDBNull(i)).Select(row.GetString).Distinct())
                if (Guid.TryParse(subject, out var id))
                    Rows[(table, id)] = Rows.GetValueOrDefault((table, id)) + times;
        }
    }

    /// <summary>Starts the transaction every explorer query runs in: PostgreSQL itself refuses writes and long statements.</summary>
    internal static async Task<NpgsqlTransaction> BeginReadOnlyAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using var guard = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '10s'", connection, transaction);
        await guard.ExecuteNonQueryAsync(ct);
        return transaction;
    }

    private async Task<object> ReadAsync(
        string what,
        Func<NpgsqlConnection, Subjects, Task<(object Answer, int Count)>> read,
        CancellationToken ct
    )
    {
        var subjects = new Subjects();
        (object Answer, int Count) result;
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            await db.Database.OpenConnectionAsync(ct);
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var transaction = await BeginReadOnlyAsync(connection, ct);
            try
            {
                result = await read(connection, subjects);
            }
            catch (PostgresException ex) when (ex.SqlState.StartsWith("22", StringComparison.Ordinal) || ex.SqlState is "42883" or "42846")
            {
                throw new AdminRequestException($"A filter value or operator does not fit its column's type (PostgreSQL {ex.SqlState}). Correct the value or choose another operator.");
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.QueryCanceled)
            {
                throw new AdminRequestException("The query ran longer than 10 seconds and was stopped. Add a filter, or sort by a date, number or id column: sorting or filtering a text column cannot use its index.", StatusCodes.Status503ServiceUnavailable);
            }
            // Nothing was written; the transaction is rolled back.
        }
        await RecordAsync(what, result.Count, subjects);
        return result.Answer;
    }

    /// <summary>Writes the access log. An answer is returned only after this succeeds.</summary>
    private async Task RecordAsync(string what, int count, Subjects subjects)
    {
        await using var core = await factory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        var domain = what.Length > 50 ? what[..50] : what;
        await HouseholdAccess.WriteAccessLogAsync(core, caller, null, domain, HouseholdAccess.AdminExplorerTool, "allowed", count);
        foreach (var ((table, subject), rows) in subjects.Rows)
            if (subject != caller.PersonId)
                await HouseholdAccess.WriteAccessLogAsync(core, caller, subject, table, HouseholdAccess.AdminExplorerTool, "allowed", rows);
    }

    /// <summary>Writes the access log for a signed-in person who is not an administrator.</summary>
    public async Task RecordRefusalAsync()
    {
        await using var core = await factory.CreateDbContextAsync();
        var caller = await HouseholdAccess.ResolveCallerAsync(core);
        await HouseholdAccess.WriteAccessLogAsync(core, caller, null, "admin", HouseholdAccess.AdminExplorerTool, "denied", 0);
    }
}
