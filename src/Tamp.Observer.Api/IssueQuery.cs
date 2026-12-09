using System.Text;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// The parsed terms of an issue-list query (TOBS-32). Values within one key OR together; keys AND together.
/// <see cref="Errors"/> holds human-readable problems (an unknown status, a key with no value); a query with
/// errors is refused rather than half-applied. <see cref="ShortIds"/> are Issue short numbers (TOBS-65) from
/// <c>ISS-1042</c> and <c>id:1042</c> terms. <see cref="Environments"/> are Environment names from <c>env:</c> terms
/// (TOBS-141), the query-syntax spelling of the filter bar's Environment.
/// </summary>
public sealed record IssueQueryTerms(
    IReadOnlyList<IssueStatus> Statuses,
    IReadOnlyList<string> Services,
    IReadOnlyList<string> Versions,
    IReadOnlyList<string> Areas,
    IReadOnlyList<string> Text,
    IReadOnlyList<string> Errors,
    IReadOnlyList<long> ShortIds,
    IReadOnlyList<string> Environments)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// The small, explicit query grammar of the Issues list (TOBS-32). It is deliberately NOT the cross-signal search
/// language (TOBS-37); it covers exactly the terms the list's search field advertises:
/// <code>
/// query := term*                     (whitespace separated)
/// term  := key ':' values | short-id | text
/// key   := is | service | version | area | env | id (case-insensitive)
/// values:= value (',' value)*                  (OR within a key)
/// value := bare-word | '"' quoted text '"'
/// is    := unresolved | regressed | resolved | muted | ignored | open   (open = unresolved + regressed)
/// id    := number | 'ISS-' number              (the Issue short number, TOBS-65)
/// short-id := 'ISS-' number                     (case-insensitive; the same as id:number)
/// env   := an Environment name                  (an Issue with an occurrence in it, TOBS-141)
/// </code>
/// A token whose prefix is not one of the keys (a URL, "57014: canceling") is free text, so ordinary error
/// messages never need escaping. Free text matches the title / error type as a case-insensitive substring.
/// </summary>
public static class IssueQueryParser
{
    private static readonly Dictionary<string, IssueStatus[]> StatusWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["unresolved"] = [IssueStatus.Unresolved],
        ["regressed"] = [IssueStatus.Regressed],
        ["resolved"] = [IssueStatus.Resolved],
        ["muted"] = [IssueStatus.Ignored],
        ["ignored"] = [IssueStatus.Ignored],
        ["open"] = [IssueStatus.Unresolved, IssueStatus.Regressed],
    };

    private static readonly string[] Keys = ["is", "service", "version", "area", "env", "id"];

    public static IssueQueryTerms Parse(string? query)
    {
        var statuses = new List<IssueStatus>();
        var services = new List<string>();
        var versions = new List<string>();
        var areas = new List<string>();
        var text = new List<string>();
        var errors = new List<string>();
        var shortIds = new List<long>();
        var environments = new List<string>();

        foreach (var token in Tokenize(query ?? ""))
        {
            // A bare ISS-1042 names one Issue (TOBS-65). Quoted, it stays text like any other quoted term.
            if (!token.KeyQuoted && IssueShortId.TryParse(token.Raw, out var bare))
            {
                if (!shortIds.Contains(bare)) shortIds.Add(bare);
                continue;
            }

            var colon = token.Raw.IndexOf(':');
            var key = colon > 0 && !token.KeyQuoted ? token.Raw[..colon].ToLowerInvariant() : null;
            if (key is null || !Keys.Contains(key))
            {
                text.Add(token.Value);
                continue;
            }

            var values = SplitValues(token.Value[(colon + 1)..]);
            if (values.Count == 0)
            {
                errors.Add($"{key}: needs a value");
                continue;
            }
            foreach (var v in values)
            {
                switch (key)
                {
                    case "is" when StatusWords.TryGetValue(v, out var st):
                        foreach (var s in st)
                            if (!statuses.Contains(s)) statuses.Add(s);
                        break;
                    case "is":
                        errors.Add($"is:{v} is not a status (use unresolved, regressed, resolved, muted or open)");
                        break;
                    case "service":
                        AddDistinct(services, v);
                        break;
                    case "version":
                        AddDistinct(versions, v);
                        break;
                    case "env":
                        AddDistinct(environments, v);
                        break;
                    case "id" when IssueShortId.TryParse(v, out var n, allowBare: true):
                        if (!shortIds.Contains(n)) shortIds.Add(n);
                        break;
                    case "id":
                        errors.Add($"id:{v} is not an issue number (use id:1042 or ISS-1042)");
                        break;
                    default:
                        AddDistinct(areas, v);
                        break;
                }
            }
        }

        return new IssueQueryTerms(statuses, services, versions, areas, text, errors, shortIds, environments);
    }

    /// <summary>The sort query parameter: <c>last</c> (default), <c>first</c> or <c>events</c>.</summary>
    public static bool TryParseSort(string? sort, out IssueSort result)
    {
        switch (sort?.Trim().ToLowerInvariant())
        {
            case null or "" or "last" or "lastseen":
                result = IssueSort.LastSeen;
                return true;
            case "first" or "firstseen":
                result = IssueSort.FirstSeen;
                return true;
            case "events" or "count":
                result = IssueSort.Events;
                return true;
            default:
                result = IssueSort.LastSeen;
                return false;
        }
    }

    private static void AddDistinct(List<string> list, string v)
    {
        if (!list.Contains(v, StringComparer.OrdinalIgnoreCase)) list.Add(v);
    }

    private static List<string> SplitValues(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // A token keeps its raw form (for key detection) and its value with quotes removed. A quote opened at the
    // very start marks the whole token as text, so "is:open" in quotes searches for that literal string.
    private readonly record struct Token(string Raw, string Value, bool KeyQuoted);

    private static IEnumerable<Token> Tokenize(string query)
    {
        var raw = new StringBuilder();
        var value = new StringBuilder();
        var inQuotes = false;
        var startsQuoted = false;
        foreach (var c in query)
        {
            if (c == '"')
            {
                if (raw.Length == 0) startsQuoted = true;
                inQuotes = !inQuotes;
                raw.Append(c);
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (raw.Length > 0) yield return Emit();
                continue;
            }
            raw.Append(c);
            value.Append(c);
        }
        if (raw.Length > 0) yield return Emit();

        Token Emit()
        {
            var t = new Token(raw.ToString(), value.ToString(), startsQuoted);
            raw.Clear();
            value.Clear();
            startsQuoted = false;
            return t;
        }
    }
}

/// <summary>
/// Maps parsed query terms onto entity ids (TOBS-32): service names and version strings resolve against the
/// project's discovered Services and ServiceVersions. An <c>area:</c> name resolves two ways (TOBS-72): against the
/// project's Area vocabulary, which the store matches to the Issues tagged with it in triage, and against the
/// Services' OTel <c>service.namespace</c> (the connector's Area facet), which stands in for an Issue nobody has
/// tagged. A term that matches nothing yields an empty constraint, so the list is honestly empty.
/// </summary>
public static class IssueQueryResolver
{
    /// <summary>True when resolving the terms needs the project's services/versions catalog.</summary>
    public static bool NeedsCatalog(IssueQueryTerms terms) =>
        terms.Services.Count > 0 || terms.Versions.Count > 0 || terms.Areas.Count > 0 || terms.Environments.Count > 0;

    /// <summary>Load the catalog the issue query resolves names against, only when the terms need it: the
    /// Services always, the versions for a <c>version:</c> term, the Area vocabulary for an <c>area:</c> term and the
    /// Environments for an <c>env:</c> term.</summary>
    public static async Task<IssueQueryCatalog> LoadCatalogAsync(IDocumentStore docs, Guid projectId, IssueQueryTerms terms, CancellationToken ct)
    {
        if (!NeedsCatalog(terms))
            return IssueQueryCatalog.Empty;
        await using var s = docs.QuerySession();
        var services = await s.Query<Service>().Where(v => v.ProjectId == projectId).ToListAsync(ct);
        IReadOnlyList<ServiceVersion> versions = terms.Versions.Count > 0
            ? await s.Query<ServiceVersion>().Where(v => v.ProjectId == projectId).ToListAsync(ct)
            : [];
        IReadOnlyList<Area> areas = terms.Areas.Count > 0
            ? await s.Query<Area>().Where(a => a.ProjectId == projectId).ToListAsync(ct)
            : [];
        IReadOnlyList<DeploymentEnvironment> environments = terms.Environments.Count > 0
            ? await s.Query<DeploymentEnvironment>().Where(e => e.ProjectId == projectId).ToListAsync(ct)
            : [];
        return new IssueQueryCatalog(services, versions, areas, environments);
    }

    /// <summary>The Environment ids the query's <c>env:</c> terms name (case-insensitive, as every name term matches),
    /// or null when it has none. Empty when the names matched no Environment, so the list is honestly empty.</summary>
    public static IReadOnlyList<Guid>? EnvironmentIds(IssueQueryTerms terms, IReadOnlyList<DeploymentEnvironment> environments)
    {
        ArgumentNullException.ThrowIfNull(terms);
        if (terms.Environments.Count == 0)
            return null;
        return environments
            .Where(e => terms.Environments.Contains(e.Name, StringComparer.OrdinalIgnoreCase))
            .Select(e => e.Id)
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Narrow a resolved filter to the Environments of the query's <c>env:</c> terms and to the filter bar's scope
    /// (TOBS-141). Within the <c>env:</c> terms the names OR together; the filter bar's Environment ANDs with them. An
    /// Issue has no environment of its own, so an Environment becomes the set of fingerprints with an occurrence in it
    /// (<see cref="IObservabilityStore.GetEnvironmentFingerprintCountsAsync"/>). The filter bar's Version becomes
    /// <see cref="IssueFilter.AffectedBy"/>: the Issue's Service must be that version's and list it as affected, the
    /// same test a <c>version:</c> term applies.
    /// </summary>
    public static async Task<IssueFilter> ScopeAsync(
        IssueFilter filter, IReadOnlyList<Guid>? termEnvironments, ReadScope scope, IObservabilityStore store, CancellationToken ct) =>
        (await ScopeWithCountsAsync(filter, termEnvironments, scope, store, ct)).Filter;

    /// <summary>
    /// <see cref="ScopeAsync"/>, with each Issue's Events in the Environment scope (TOBS-161): its occurrences in the
    /// filter bar's Environment, or, without one, in the <c>env:</c> terms' Environments together. Null when no
    /// Environment narrows the list, so each Issue's own all-environment total stands.
    /// </summary>
    public static async Task<IssueScope> ScopeWithCountsAsync(
        IssueFilter filter, IReadOnlyList<Guid>? termEnvironments, ReadScope scope, IObservabilityStore store, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(store);
        IReadOnlyList<string>? fingerprints = filter.Fingerprints;
        IReadOnlyDictionary<string, long>? counts = null;
        if (termEnvironments is not null)
        {
            counts = termEnvironments.Count == 0
                ? new EnvironmentFingerprintCounts()
                : await store.GetEnvironmentFingerprintCountsAsync(filter.ProjectId, termEnvironments, ct);
            fingerprints = Narrow(fingerprints, [.. counts.Keys]);
        }
        if (scope.EnvironmentId is { } env && fingerprints is not { Count: 0 })
        {
            counts = await store.GetEnvironmentFingerprintCountsAsync(filter.ProjectId, [env], ct);
            fingerprints = Narrow(fingerprints, [.. counts.Keys]);
        }
        return new IssueScope(filter with
        {
            Fingerprints = fingerprints,
            AffectedBy = scope.Version is { } v ? new IssueVersionRef(v.ServiceId, v.Sequence) : filter.AffectedBy,
        }, counts);
    }

    /// <summary>
    /// The issue list in an Environment scope (TOBS-161): a list sorted by Events is ranked by each Issue's occurrences
    /// there (<see cref="IssueScope.Counts"/>, which <see cref="IssueListItems.WithVersionsAsync"/> then shows). The store ranks by the
    /// all-environment total, so for that sort the whole scoped set is read (it is already bounded by the Issues with
    /// an occurrence in the scope) and ranked and limited here, ties broken as the store breaks them.
    /// </summary>
    public static async Task<IReadOnlyList<Issue>> QueryAsync(IssueScope scoped, IIssueStore issues, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scoped);
        ArgumentNullException.ThrowIfNull(issues);
        var (filter, counts) = scoped;
        if (counts is null)
            return await issues.QueryAsync(filter, ct);
        var limit = filter.Limit <= 0 ? 100 : filter.Limit;
        var rankHere = filter.Sort == IssueSort.Events && filter.Fingerprints is { Count: > 0 } fps && fps.Count > limit;
        var found = await issues.QueryAsync(rankHere ? filter with { Limit = filter.Fingerprints!.Count } : filter, ct);
        return filter.Sort == IssueSort.Events
            ? [.. found.OrderByDescending(i => counts.GetValueOrDefault(i.Fingerprint)).ThenByDescending(i => i.LastSeenAtUtc).Take(limit)]
            : found;
    }

    private static IReadOnlyList<string> Narrow(IReadOnlyList<string>? current, IReadOnlyList<string> next) =>
        current is null ? next : current.Intersect(next, StringComparer.Ordinal).ToList();

    public static IssueFilter Resolve(
        Guid projectId,
        IssueQueryTerms terms,
        IReadOnlyList<Service> services,
        IReadOnlyList<ServiceVersion> versions,
        IssueStatus? status = null,
        Guid? serviceId = null,
        IssueSort sort = IssueSort.LastSeen,
        int limit = 100,
        IReadOnlyList<Area>? areas = null)
    {
        ArgumentNullException.ThrowIfNull(terms);

        // is: terms win over the tab's status parameter: the query is the more specific statement. So does an Issue
        // short number (TOBS-65): someone who typed ISS-1042 wants that Issue whichever tab they were on.
        IReadOnlyList<IssueStatus>? statuses = terms.Statuses.Count > 0 ? terms.Statuses
            : terms.ShortIds.Count > 0 ? null
            : status is { } st ? [st] : null;

        HashSet<Guid>? serviceSet = serviceId is { } only ? [only] : null;
        if (terms.Services.Count > 0)
            serviceSet = Intersect(serviceSet, terms.Services.SelectMany(n => ServicesNamed(services, n)));

        // area: is its own constraint rather than a narrowing of the service set: a triage tag can put an Issue in an
        // Area whatever its Service's namespace, so the store decides per Issue (see IssueAreaFilter).
        IssueAreaFilter? areaFilter = null;
        if (terms.Areas.Count > 0)
        {
            areaFilter = new IssueAreaFilter(
                (areas ?? [])
                    .Where(a => terms.Areas.Contains(a.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(a => a.Id)
                    .Distinct()
                    .ToList(),
                services
                    .Where(s => s.Namespace is { } ns && terms.Areas.Contains(ns, StringComparer.OrdinalIgnoreCase))
                    .Select(s => s.Id)
                    .ToList());
        }

        List<IssueVersionRef>? versionRefs = null;
        if (terms.Versions.Count > 0)
        {
            versionRefs = versions
                .Where(v => terms.Versions.Contains(v.VersionString, StringComparer.OrdinalIgnoreCase))
                .Where(v => serviceSet is null || serviceSet.Contains(v.ServiceId))
                .Select(v => new IssueVersionRef(v.ServiceId, v.Sequence))
                .Distinct()
                .ToList();
        }

        var text = terms.Text.Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        return new IssueFilter(
            projectId,
            statuses,
            serviceSet?.ToList(),
            versionRefs,
            text.Count > 0 ? text : null,
            Areas: areaFilter,
            Sort: sort,
            Limit: Math.Clamp(limit <= 0 ? 100 : limit, 1, 1000),
            ShortIds: terms.ShortIds.Count > 0 ? terms.ShortIds : null);
    }

    // A service name matches exactly (case-insensitive) when some service has that exact name; only otherwise is
    // it a substring, so service:api picks "api" alone when it exists, and still finds "orders-api" when not.
    private static IEnumerable<Guid> ServicesNamed(IReadOnlyList<Service> services, string name)
    {
        var exact = services.Where(s => string.Equals(s.ServiceName, name, StringComparison.OrdinalIgnoreCase)).ToList();
        var matched = exact.Count > 0 ? exact : services.Where(s => s.ServiceName.Contains(name, StringComparison.OrdinalIgnoreCase));
        return matched.Select(s => s.Id);
    }

    private static HashSet<Guid> Intersect(HashSet<Guid>? current, IEnumerable<Guid> next)
    {
        var set = next.ToHashSet();
        if (current is not null)
            set.IntersectWith(current);
        return set;
    }
}

/// <summary>The project catalog an issue query resolves its names against (TOBS-32, TOBS-141). Only what the query's
/// terms need is loaded; the rest stays empty.</summary>
public sealed record IssueQueryCatalog(
    IReadOnlyList<Service> Services,
    IReadOnlyList<ServiceVersion> Versions,
    IReadOnlyList<Area> Areas,
    IReadOnlyList<DeploymentEnvironment> Environments)
{
    public static readonly IssueQueryCatalog Empty = new([], [], [], []);
}

/// <summary>A resolved, scoped issue-list filter (<see cref="IssueQueryResolver.ScopeWithCountsAsync"/>) and, when an
/// Environment narrows it, each Issue's Events there by fingerprint (TOBS-161).</summary>
public sealed record IssueScope(IssueFilter Filter, IReadOnlyDictionary<string, long>? Counts);
