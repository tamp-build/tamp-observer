using ClickHouse.Client.ADO;
using ClickHouse.Client.Utility;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// What the current database holds, read from <c>system.tables</c>, <c>system.columns</c> and
/// <c>system.data_skipping_indices</c>, so the schema ensure sends DDL only for what is missing or different (TOBS-159,
/// the ClickHouse twin of the Postgres floor's catalog-first apply). On an up-to-date database an ensure is then a few
/// catalog reads and no ALTER, CREATE or mutation at all: an <c>ADD COLUMN IF NOT EXISTS</c> that finds the column still
/// takes the table's alter lock and writes a metadata version, and a view rewrite swaps the view every evaluator start.
/// </summary>
internal sealed class ClickHouseSchemaCatalog
{
    private readonly Dictionary<string, (string EngineFull, string AsSelect)> _tables = new(StringComparer.Ordinal);
    private readonly HashSet<(string Table, string Column)> _columns = [];
    private readonly HashSet<(string Table, string Index)> _indexes = [];

    public string Database { get; private set; } = "";

    public bool HasTable(string table) => _tables.ContainsKey(table);

    public bool HasColumn(string table, string column) => _columns.Contains((table, column));

    public bool HasIndex(string table, string index) => _indexes.Contains((table, index));

    /// <summary>The table's engine with its keys, TTL and settings, as the server formats it.</summary>
    public string EngineFull(string table) => _tables.TryGetValue(table, out var t) ? t.EngineFull : "";

    /// <summary>A view's stored SELECT, as the server formats it.</summary>
    public string AsSelect(string table) => _tables.TryGetValue(table, out var t) ? t.AsSelect : "";

    public static async Task<ClickHouseSchemaCatalog> ReadAsync(ClickHouseConnection conn, CancellationToken ct)
    {
        var catalog = new ClickHouseSchemaCatalog();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT currentDatabase()";
            catalog.Database = (string)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name, engine_full, as_select FROM system.tables WHERE database = currentDatabase()";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                catalog._tables[reader.GetString(0)] = (reader.GetString(1), reader.GetString(2));
        }
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT table, name FROM system.columns WHERE database = currentDatabase()";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                catalog._columns.Add((reader.GetString(0), reader.GetString(1)));
        }
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT table, name FROM system.data_skipping_indices WHERE database = currentDatabase()";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                catalog._indexes.Add((reader.GetString(0), reader.GetString(1)));
        }
        return catalog;
    }

    /// <summary>SQL text as the server's formatter writes it on one line, so a definition we hold compares with one the
    /// catalog reports however either was spaced or spelled (<c>INTERVAL 30 DAY</c> is stored as
    /// <c>toIntervalDay(30)</c>).</summary>
    public static async Task<string> FormatAsync(ClickHouseConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = "SELECT formatQuerySingleLine({sql:String})";
        cmd.AddParameter("sql", "String", sql);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }
}

/// <summary>One piece of the ClickHouse schema: the statements that bring it about, sent only when
/// <see cref="Needed"/> finds it missing or different in the catalog (TOBS-159).</summary>
internal sealed record SchemaStep(
    Func<ClickHouseSchemaCatalog, ClickHouseConnection, CancellationToken, Task<bool>> Needed, params string[] Statements)
{
    /// <summary>A table or view that does not exist yet.</summary>
    public static SchemaStep Create(string table, string ddl) =>
        new((c, _, _) => Task.FromResult(!c.HasTable(table)), ddl);

    /// <summary>A column added to a table created before it existed.</summary>
    public static SchemaStep AddColumn(string table, string column, string ddl) =>
        new((c, _, _) => Task.FromResult(c.HasTable(table) && !c.HasColumn(table, column)), ddl);

    /// <summary>A skip index added to a table created before it existed, then built for the parts already written,
    /// which a new index otherwise skips until a merge rewrites them: a mutation, issued with the index, once.</summary>
    public static SchemaStep AddIndex(string table, string index, string definition) =>
        new((c, _, _) => Task.FromResult(c.HasTable(table) && !c.HasIndex(table, index)),
            $"ALTER TABLE {table} ADD INDEX IF NOT EXISTS {index} {definition}",
            $"ALTER TABLE {table} MATERIALIZE INDEX {index}");

    /// <summary>A table setting, when the table does not carry this value.</summary>
    public static SchemaStep Setting(string table, string setting, string value) =>
        new((c, _, _) => Task.FromResult(c.HasTable(table) && !c.EngineFull(table).Contains($"{setting} = {value}", StringComparison.Ordinal)),
            $"ALTER TABLE {table} MODIFY SETTING {setting} = {value}");

    /// <summary>The table's TTL, when it is not this expression (a changed retention window).</summary>
    public static SchemaStep Ttl(string table, string expression) =>
        new(async (c, conn, ct) =>
        {
            if (!c.HasTable(table))
                return false;
            var formatted = (await ClickHouseSchemaCatalog.FormatAsync(conn, "SELECT " + expression, ct))["SELECT ".Length..];
            return !c.EngineFull(table).Contains(" TTL " + formatted, StringComparison.Ordinal);
        }, $"ALTER TABLE {table} MODIFY TTL {expression}");

    /// <summary>Apply each step whose piece is missing or different, in order, rereading the catalog after any DDL so
    /// a later step sees what an earlier one made. Returns the statements sent.</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(
        ClickHouseConnection conn, IEnumerable<SchemaStep> steps, CancellationToken ct)
    {
        var sent = new List<string>();
        ClickHouseSchemaCatalog? catalog = null;
        foreach (var step in steps)
        {
            catalog ??= await ClickHouseSchemaCatalog.ReadAsync(conn, ct);
            if (!await step.Needed(catalog, conn, ct))
                continue;
            foreach (var sql in step.Statements)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync(ct);
                sent.Add(sql);
            }
            catalog = null;
        }
        return sent;
    }
}
