using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// What already exists in the observer schema, read from the catalog so a schema step sends DDL only for what is
/// missing (TOBS-157). The startup apply (<see cref="ObserverSchema"/>) runs every step at every API and evaluator
/// start, and some idempotent DDL still locks a table that already has everything: <c>ALTER TABLE ... ADD COLUMN IF
/// NOT EXISTS</c> takes an ACCESS EXCLUSIVE lock, which queues behind every open transaction on the table and blocks
/// every read and write queued behind it; <c>CREATE INDEX IF NOT EXISTS</c> takes a SHARE lock, which blocks writes;
/// <c>CREATE OR REPLACE FUNCTION</c> rewrites the catalog row. Reading the catalog takes none of those, so on an
/// up-to-date database a step sends nothing.
/// </summary>
internal sealed class SchemaCatalog
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    private const string Sql = @"
SELECT 's', nspname, NULL FROM pg_namespace WHERE nspname = @schema
UNION ALL
SELECT 'r', c.relname, NULL
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = @schema
UNION ALL
SELECT 'c', c.relname, a.attname
FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = @schema AND c.relkind IN ('r', 'p') AND a.attnum > 0 AND NOT a.attisdropped
UNION ALL
SELECT 'f', p.proname, p.prosrc
FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = @schema";

    private bool _schema;
    private readonly HashSet<string> _relations = new(StringComparer.Ordinal);
    private readonly HashSet<(string Table, string Column)> _columns = [];
    private readonly List<(string Name, string Body)> _functions = [];

    private SchemaCatalog()
    {
    }

    /// <summary>Read the observer schema's tables, indexes, sequences, columns and functions, in
    /// <paramref name="tx"/> when given (so the read sees the same state the DDL after it runs against).</summary>
    public static async Task<SchemaCatalog> ReadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, CancellationToken ct)
    {
        var catalog = new SchemaCatalog();
        await using var cmd = new NpgsqlCommand(Sql, conn, tx);
        cmd.Parameters.AddWithValue("schema", Schema);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var name = r.GetString(1);
            switch (r.GetString(0))
            {
                case "s": catalog._schema = true; break;
                case "r": catalog._relations.Add(name); break;
                case "c": catalog._columns.Add((name, r.GetString(2))); break;
                case "f": catalog._functions.Add((name, r.IsDBNull(2) ? "" : r.GetString(2))); break;
            }
        }
        return catalog;
    }

    /// <summary>Ensure one step's schema objects in a transaction on <paramref name="conn"/>: take the step's
    /// transaction-scoped advisory lock (so two processes cannot both find an object missing and race to create it),
    /// read the catalog, and run only what <paramref name="plan"/> finds missing. On an up-to-date database that is
    /// the lock and one catalog read.</summary>
    public static async Task EnsureAsync(
        NpgsqlConnection conn, long lockKey, Action<SchemaPlan> plan, CancellationToken ct)
    {
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", conn, tx))
        {
            lockCmd.Parameters.AddWithValue("k", lockKey);
            await lockCmd.ExecuteNonQueryAsync(ct);
        }
        var steps = (await ReadAsync(conn, tx, ct)).Plan();
        plan(steps);
        await steps.ExecuteAsync(conn, tx, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>A plan of the DDL this catalog is missing.</summary>
    public SchemaPlan Plan() => new(this);

    public bool HasSchema => _schema;

    /// <summary>Whether a table, index or sequence of this name exists in the observer schema.</summary>
    public bool HasRelation(string name) => _relations.Contains(name);

    public bool HasColumn(string table, string column) => _columns.Contains((table, column));

    /// <summary>Whether a function of this name exists with exactly this body (the text between its
    /// <c>$$</c> delimiters), line endings aside.</summary>
    public bool HasFunction(string name, string body)
    {
        var wanted = Normalize(body);
        return _functions.Any(f => f.Name == name && Normalize(f.Body) == wanted);
    }

    /// <summary>The body of a <c>CREATE FUNCTION ... AS $$ body $$</c> statement.</summary>
    public static string FunctionBody(string createSql)
    {
        var start = createSql.IndexOf("$$", StringComparison.Ordinal);
        var end = start < 0 ? -1 : createSql.IndexOf("$$", start + 2, StringComparison.Ordinal);
        if (end < 0)
            throw new ArgumentException("Not a $$-quoted function definition.", nameof(createSql));
        return createSql[(start + 2)..end];
    }

    private static string Normalize(string body) => body.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
}

/// <summary>
/// The DDL a schema step still needs, given what <see cref="SchemaCatalog"/> found (TOBS-157). Each statement is
/// still written idempotently (IF NOT EXISTS, OR REPLACE), so two steps planned from the same catalog stay safe;
/// the plan only leaves out what already exists. Empty on an up-to-date database.
/// </summary>
internal sealed class SchemaPlan(SchemaCatalog catalog)
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    private readonly List<string> _statements = [];
    private readonly HashSet<string> _creating = new(StringComparer.Ordinal);

    /// <summary>The statements to run, in order. Empty when everything exists.</summary>
    public IReadOnlyList<string> Statements => _statements;

    /// <summary>The statements as one batch, or null when there is nothing to do.</summary>
    public string? Batch => _statements.Count == 0 ? null : string.Join("\n", _statements);

    /// <summary>Create the observer schema when it does not exist.</summary>
    public SchemaPlan EnsureSchema()
    {
        if (!catalog.HasSchema && _creating.Add("schema:" + Schema))
            _statements.Add($"CREATE SCHEMA IF NOT EXISTS {Schema};");
        return this;
    }

    /// <summary>Create <paramref name="table"/> with <paramref name="createSql"/> when it does not exist.</summary>
    public SchemaPlan Table(string table, string createSql)
    {
        if (!catalog.HasRelation(table) && _creating.Add(table))
            _statements.Add(createSql);
        return this;
    }

    /// <summary>Add a column that came after the table did, when an existing table lacks it. A table this plan
    /// creates already has it.</summary>
    public SchemaPlan Column(string table, string column, string alterSql)
    {
        if (!_creating.Contains(table) && !catalog.HasColumn(table, column))
            _statements.Add(alterSql);
        return this;
    }

    /// <summary>Create an index (any relation) with <paramref name="createSql"/> when it does not exist.</summary>
    public SchemaPlan Index(string index, string createSql)
    {
        if (!catalog.HasRelation(index) && _creating.Add(index))
            _statements.Add(createSql);
        return this;
    }

    /// <summary>Create or replace a function when it is missing or its body differs.</summary>
    public SchemaPlan Function(string name, string createSql)
    {
        if (!catalog.HasFunction(name, SchemaCatalog.FunctionBody(createSql)))
            _statements.Add(createSql);
        return this;
    }

    /// <summary>Run the plan's statements in <paramref name="tx"/> as one batch. Does nothing when it is empty.</summary>
    public async Task ExecuteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, CancellationToken ct)
    {
        if (Batch is not { } sql)
            return;
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
