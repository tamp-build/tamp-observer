using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>A page of a project's alert history as the API returns it: the rows newest first and the cursor for the
/// next (older) page, null on the last.</summary>
public sealed record AlertHistoryViewPage(IReadOnlyList<AlertEventView> History, string? NextCursor);

/// <summary>
/// Reads of the alert history (TOBS-99) for the API: the project's history page and an Issue's latest alert, as
/// views with the service name and version string resolved. Postgres in production
/// (<see cref="PostgresAlertHistoryReader"/>); a canned double in the fast-lane tests, which have no database.
/// </summary>
public interface IAlertHistoryReader
{
    Task<AlertHistoryViewPage> ProjectAsync(Guid projectId, int limit, string? cursor, DateTimeOffset? before, CancellationToken ct);

    Task<AlertEventView?> LatestForIssueAsync(Guid projectId, Guid issueId, CancellationToken ct);
}

/// <summary>The Postgres alert history (<see cref="AlertHistory"/>), with names resolved from the project's
/// <see cref="Service"/> and <see cref="ServiceVersion"/> documents.</summary>
public sealed class PostgresAlertHistoryReader(string connectionString, IDocumentStore docs) : IAlertHistoryReader
{
    public async Task<AlertHistoryViewPage> ProjectAsync(
        Guid projectId, int limit, string? cursor, DateTimeOffset? before, CancellationToken ct)
    {
        var page = await AlertHistory.ProjectPageAsync(connectionString, projectId, limit, cursor, before, ct);
        return new AlertHistoryViewPage(await ResolveAsync(projectId, page.Rows, ct), page.NextCursor);
    }

    public async Task<AlertEventView?> LatestForIssueAsync(Guid projectId, Guid issueId, CancellationToken ct)
    {
        var row = await AlertHistory.LatestForIssueAsync(connectionString, projectId, issueId, ct);
        return row is null ? null : (await ResolveAsync(projectId, [row], ct))[0];
    }

    private async Task<IReadOnlyList<AlertEventView>> ResolveAsync(Guid projectId, IReadOnlyList<AlertHistoryRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
            return [];
        var serviceIds = rows.Where(r => r.ServiceId is not null).Select(r => r.ServiceId!.Value).Distinct().ToList();
        await using var session = docs.QuerySession();
        var services = await session.Query<Service>()
            .Where(s => s.ProjectId == projectId && serviceIds.Contains(s.Id))
            .ToListAsync(ct);
        var versions = await session.Query<ServiceVersion>()
            .Where(v => v.ProjectId == projectId && serviceIds.Contains(v.ServiceId))
            .ToListAsync(ct);
        return AlertHistoryViews.Build(
            rows,
            services.ToDictionary(s => s.Id, s => s.ServiceName),
            versions.GroupBy(v => (v.ServiceId, v.Sequence)).ToDictionary(g => g.Key, g => g.First().VersionString));
    }
}

/// <summary>Pure shaping of the alert history for the API (TOBS-99): paging bounds and row-to-view mapping.</summary>
public static class AlertHistoryViews
{
    /// <summary>The page size when none is asked for.</summary>
    public const int DefaultLimit = 50;

    /// <summary>The page size asked for, bounded to 1 to <see cref="AlertHistory.MaxPage"/>.</summary>
    public static int Limit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, AlertHistory.MaxPage);

    /// <summary>True when <paramref name="cursor"/> is absent or one the history handed out.</summary>
    public static bool ValidCursor(string? cursor) =>
        string.IsNullOrWhiteSpace(cursor) || AlertHistory.ParseCursor(cursor) is not null;

    /// <summary>Map history rows to views. Only issue alerts belong to a project, so a row without an Issue (a
    /// health alert) is left out.</summary>
    public static IReadOnlyList<AlertEventView> Build(
        IReadOnlyList<AlertHistoryRow> rows,
        IReadOnlyDictionary<Guid, string> serviceNames,
        IReadOnlyDictionary<(Guid ServiceId, long Sequence), string> versions)
    {
        var views = new List<AlertEventView>(rows.Count);
        foreach (var r in rows)
        {
            if (r.IssueId is not { } issueId)
                continue;
            var serviceId = r.ServiceId ?? Guid.Empty;
            var sequence = r.VersionSequence ?? 0;
            views.Add(new AlertEventView(
                r.Id, r.Kind, issueId, r.IssueShortId, r.Title, r.ErrorType, r.FiredAt,
                serviceId, serviceNames.GetValueOrDefault(serviceId),
                sequence, versions.GetValueOrDefault((serviceId, sequence)),
                r.Count,
                [.. r.Deliveries.Select(d => new AlertDeliveryView(d.Channel, d.Outcome, d.Reason))]));
        }
        return views;
    }
}
