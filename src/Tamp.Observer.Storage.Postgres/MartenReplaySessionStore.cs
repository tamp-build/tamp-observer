using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Marten implementation of the replay metadata half of the split (ADR 0010 section 3). Session metadata is a
/// small queryable document in the Postgres baseline store; the payload firehose lives in the blob store, never
/// here. Unique on (Project, SessionId) so chunk upserts converge on one row per session.
/// </summary>
public sealed class MartenReplaySessionStore(IDocumentStore store) : IReplaySessionStore
{
    /// <summary>Attempts per chunk before giving up on a contended session (TOBS-125). Each round at least one
    /// contender saves, so this many chunks of one session can arrive together and all be recorded.</summary>
    internal const int MaxAttempts = 16;

    private readonly IDocumentStore _store = store;

    public async Task UpsertAsync(ReplaySession session, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        // The document is versioned, so a plain Store of a copy read elsewhere would fail the version check. Replace
        // through the versioned path instead, keeping the stored document id so the write lands on the same row.
        await AdvanceAsync(session.ProjectId, session.SessionId, current =>
        {
            if (current is not null)
                session.Id = current.Id;
            return session;
        }, ct);
    }

    public async Task<ReplaySession> AdvanceAsync(
        Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(advance);
        try
        {
            return await WriteConflictRetry.RunAsync(async token =>
            {
                await using var s = _store.LightweightSession();
                var current = await s.Query<ReplaySession>()
                    .Where(x => x.ProjectId == projectId && x.SessionId == sessionId)
                    .FirstOrDefaultAsync(token);
                var next = advance(current);

                // ReplaySession is versioned (optimistic concurrency): Update saves only on top of the version just
                // read, and Insert of a session another chunk created meanwhile hits the (Project, SessionId) unique
                // index. Either way this attempt loses and goes round again on the newer metadata, so no chunk's
                // counts are lost and concurrent first chunks converge on one session.
                if (current is null)
                    s.Insert(next);
                else
                    s.Update(next);
                await s.SaveChangesAsync(token);
                return next;
            }, IsLostRace, MaxAttempts, ct);
        }
        catch (Exception ex) when (IsLostRace(ex))
        {
            throw new ReplaySessionContendedException(
                $"Replay session metadata stayed contended after {MaxAttempts} attempts.", ex);
        }
    }

    /// <summary>A version conflict, or a create that lost to another chunk's create of the same session (a unique
    /// violation, which Marten reports as already-exists for the primary key and as a command failure wrapping the
    /// Postgres error for the (Project, SessionId) index).</summary>
    internal static bool IsLostRace(Exception ex) =>
        MartenWriteConflicts.IsWriteConflict(ex) || IsUniqueViolation(ex);

    private static bool IsUniqueViolation(Exception? ex) => ex switch
    {
        null => false,
        PostgresException pg => pg.SqlState == PostgresErrorCodes.UniqueViolation,
        AggregateException agg => agg.InnerExceptions.Count > 0 && agg.InnerExceptions.All(IsUniqueViolation),
        _ => IsUniqueViolation(ex.InnerException),
    };

    public async Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<ReplaySession>()
            .Where(x => x.ProjectId == projectId && x.SessionId == sessionId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(
        Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        var q = s.Query<ReplaySession>().Where(x => x.ProjectId == projectId);
        // The stamped labels, compared in the database (TOBS-141), the rule ReplaySessionFilter.Matches states.
        if (filter?.Environment is { } env)
            q = q.Where(x => x.Attributes[ReplaySessionFilter.EnvironmentAttribute] == env);
        if (filter?.Version is { } ver)
        {
            q = q.Where(x => x.Attributes[ReplaySessionFilter.VersionAttribute] == ver);
            // The Version's own Service (TOBS-161): a session that stated another Service ran another version, and one
            // that stated none matches only when the string is not ambiguous.
            if (filter.Service is { } svc)
                q = filter.UnstampedServiceMatches
                    ? q.Where(x => x.Attributes[ReplaySessionFilter.ServiceAttribute] == svc
                                   || x.Attributes[ReplaySessionFilter.ServiceAttribute] == null)
                    : q.Where(x => x.Attributes[ReplaySessionFilter.ServiceAttribute] == svc);
        }
        var rows = await q
            .OrderByDescending(x => x.LastEventAtUtc)
            .Take(limit <= 0 ? 50 : Math.Min(limit, IReplaySessionStore.MaxListLimit))
            .ToListAsync(ct);

        return rows.Select(x => new ReplaySessionSummary(
            x.SessionId, x.StartedAtUtc, x.LastEventAtUtc, x.EventCount, x.PayloadBytes, x.StartUrl, x.UserAgent,
            x.ChunkCount, x.Attributes)).ToList();
    }
}
