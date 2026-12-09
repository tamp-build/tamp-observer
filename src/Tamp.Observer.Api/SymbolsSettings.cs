using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

// The project Symbols settings page (TOBS-70): per release, the source maps uploaded for it and the scripts its
// captured stack traces reference that have no map. The handlers take their inputs already loaded (versions,
// services) plus the store abstractions, so the logic is testable without a database.

/// <summary>A release on the Symbols page, with the maps uploaded for it (newest release first).</summary>
public sealed record SymbolVersionView(
    Guid VersionId, Guid ServiceId, string? ServiceName, string Version, long Sequence, IReadOnlyList<SymbolArtifactView> Maps);

/// <summary>Every release of a project with its uploaded maps (TOBS-70).</summary>
public sealed record SymbolsOverview(IReadOnlyList<SymbolVersionView> Versions);

/// <summary>A script seen in the release's captured stack frames with no map uploaded, and how many of the scanned
/// stacks reference it.</summary>
public sealed record MissingScriptView(string File, int Stacks);

/// <summary>
/// The scripts a release's captured stack traces reference that have no source map (TOBS-70).
/// <see cref="Known"/> is false when the store tier cannot answer (it does not keep exception attributes): then
/// <see cref="Scripts"/> is empty because nothing could be checked, not because nothing is missing.
/// <see cref="StacksScanned"/> is how many distinct recent stacks were read (the scan is bounded).
/// </summary>
public sealed record MissingScriptsView(Guid VersionId, bool Known, int StacksScanned, IReadOnlyList<MissingScriptView> Scripts);

public static class SymbolsSettings
{
    /// <summary>How many distinct recent stack traces per release the missing-script scan reads.</summary>
    public const int StackScanLimit = 200;

    /// <summary>Every release of <paramref name="projectId"/> (newest first) with the maps uploaded for each.</summary>
    public static async Task<SymbolsOverview> OverviewAsync(
        Guid projectId, IReadOnlyList<ServiceVersion> versions, IReadOnlyList<Service> services,
        ISymbolArtifactStore artifacts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(artifacts);
        var maps = (await artifacts.ListAsync(projectId, null, ct))
            .GroupBy(a => a.VersionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<SymbolArtifactView>)g.OrderBy(a => a.GeneratedFile, StringComparer.Ordinal).Select(SymbolArtifactView.From).ToList());
        var names = services.Where(s => s.ProjectId == projectId).ToDictionary(s => s.Id, s => s.ServiceName);
        var rows = versions
            .Where(v => v.ProjectId == projectId)
            .OrderByDescending(v => v.Sequence)
            .ThenBy(v => v.VersionString, StringComparer.Ordinal)
            .Select(v => new SymbolVersionView(
                v.Id, v.ServiceId, names.GetValueOrDefault(v.ServiceId), v.VersionString, v.Sequence,
                maps.GetValueOrDefault(v.Id) ?? []))
            .ToList();
        return new SymbolsOverview(rows);
    }

    /// <summary>
    /// The scripts the release's recent captured stacks reference with no map uploaded. Null (404) when the
    /// version is not in the project.
    /// </summary>
    public static async Task<MissingScriptsView?> MissingAsync(
        Guid projectId, ServiceVersion? version, IObservabilityStore store, ISymbolArtifactStore artifacts,
        CancellationToken ct = default, AppOrigins? appOrigins = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(artifacts);
        if (version is null || version.ProjectId != projectId)
            return null;
        var stacks = await store.GetExceptionStacktracesAsync(projectId, version.Id, StackScanLimit, ct);
        if (stacks is null)
            return new MissingScriptsView(version.Id, false, 0, []);
        var mapped = (await artifacts.ListAsync(projectId, version.Id, ct))
            .Where(a => a.ServiceId == version.ServiceId)
            .Select(a => a.GeneratedFile);
        return new MissingScriptsView(version.Id, true, stacks.Count, MissingScripts(stacks, mapped, appOrigins));
    }

    /// <summary>
    /// The browser scripts (http(s) frames with a line and column, the ones a source map applies to) referenced by
    /// <paramref name="stacks"/> that are not in <paramref name="mappedFiles"/>, keyed the way frames and maps are
    /// matched (<see cref="StackTraceParser.FileKey"/>). Third-party scripts are left out (<see cref="AppOrigins"/>).
    /// Most-referenced first, then by name.
    /// </summary>
    public static IReadOnlyList<MissingScriptView> MissingScripts(
        IEnumerable<string> stacks, IEnumerable<string> mappedFiles, AppOrigins? appOrigins = null)
    {
        ArgumentNullException.ThrowIfNull(stacks);
        ArgumentNullException.ThrowIfNull(mappedFiles);
        var mapped = new HashSet<string>(mappedFiles, StringComparer.Ordinal);
        var parsedStacks = stacks.Select(StackTraceParser.ParseFrames).ToList();
        // Own origins are learned across every scanned stack, so a third-party script is judged the same way in each.
        var own = (appOrigins ?? AppOrigins.None).OwnOrigins(parsedStacks.SelectMany(p => p), mapped);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var parsed in parsedStacks)
        {
            var files = parsed
                .Where(f => f.Minifiable && f.View.File is { Length: > 0 } && AppOrigins.IsOwn(f, own, mapped))
                .Select(f => f.View.File!)
                .Where(f => !mapped.Contains(f))
                .Distinct(StringComparer.Ordinal);
            foreach (var file in files)
                counts[file] = counts.GetValueOrDefault(file) + 1;
        }
        return counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new MissingScriptView(kv.Key, kv.Value))
            .ToList();
    }
}
