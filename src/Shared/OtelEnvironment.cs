namespace Tamp.Observer.Connector;

/// <summary>
/// The standard OpenTelemetry environment formats the connectors fall back to (ADR 0018): the
/// <c>key1=value1,key2=value2</c> list of <c>OTEL_RESOURCE_ATTRIBUTES</c> and <c>OTEL_EXPORTER_OTLP_HEADERS</c>, and
/// the "explicit option first, environment second" rule. Linked into each connector so they read the environment the
/// same way without a shared runtime dependency.
/// </summary>
internal static class OtelEnvironment
{
    internal const string ResourceAttributesKey = "OTEL_RESOURCE_ATTRIBUTES";
    internal const string ProjectKeyAttribute = "tamp.project.key";

    /// <summary>
    /// Parses the OTel environment list format <c>key1=value1,key2=value2</c>. Keys and values are trimmed and
    /// percent-decoded; the first '=' splits a pair. An entry with no key is skipped, as the OTel SDK's own parsers do.
    /// </summary>
    internal static List<KeyValuePair<string, string>> ParseKeyValueList(string? value)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(value))
            return result;

        foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = Uri.UnescapeDataString(pair[..eq].Trim());
            var val = Uri.UnescapeDataString(pair[(eq + 1)..].Trim());
            result.Add(new(key, val));
        }

        return result;
    }

    /// <summary>The value of <paramref name="key"/>; the last one wins, as for repeated keys in the OTel SDK's own resource detector.</summary>
    internal static string? Get(List<KeyValuePair<string, string>> pairs, string key)
    {
        string? found = null;
        foreach (var (k, v) in pairs)
        {
            if (k == key)
                found = v;
        }

        return found;
    }

    /// <summary>The first value that is not null or blank, trimmed; null when there is none.</summary>
    internal static string? FirstNonBlank(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }

        return null;
    }
}
