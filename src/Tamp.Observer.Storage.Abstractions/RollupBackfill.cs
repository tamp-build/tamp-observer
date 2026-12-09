using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// One fold of stored telemetry into rollup deltas: feed it spans and logs, then <see cref="Build"/>. The evaluator
/// supplies it from its <c>RollupAccumulator</c> (<c>AddStoredSpan</c> / <c>AddStoredLog</c>), so the storage tiers'
/// rollup backfills (Postgres and ClickHouse) never re-implement the rollup's semantics and cannot drift apart.
/// </summary>
public sealed record RollupFold(Action<IngestedSpan> AddSpan, Action<IngestedLog> AddLog, Func<RollupDelta> Build);

/// <summary>What a backfill run did: rows folded, rollup rows written, and the event-time lower bound applied.</summary>
public sealed record RollupBackfillResult(long Spans, long Logs, long RollupRows, long CutoffUnixNano);
