using System.Globalization;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// Every field of a stored span or log as one string (TOBS-143), so the parity suites can assert that two tiers hand
/// back equal objects: the documents are classes without value equality, and a field a tier forgets to map shows up
/// as a difference in the string. Attributes are written in ordinal key order and the receive time as UTC ticks, so
/// neither dictionary order nor the offset a tier happens to return can make equal values differ. Linked into each
/// storage test project.
/// </summary>
internal static class TelemetryShape
{
    public static string Of(IngestedSpan s) => string.Join(" | ",
        $"id={s.Id}", $"project={s.ProjectId}", $"service={s.ServiceId}", $"env={s.EnvironmentId}", $"version={s.VersionId}",
        $"trace={s.TraceId}", $"span={s.SpanId}", $"parent={s.ParentSpanId}", $"name={s.Name}", $"kind={s.Kind}",
        $"start={s.StartUnixNano}", $"end={s.EndUnixNano}", $"duration={s.DurationNano}", $"status={s.StatusCode}",
        $"message={s.StatusMessage}", $"instance={s.InstanceId}", $"attrs={Attributes(s.Attributes)}",
        $"fingerprint={s.Fingerprint}", $"receipt={s.ReceiptId}", $"received={Ticks(s.ReceivedAt)}");

    public static string Of(IngestedLog l) => string.Join(" | ",
        $"id={l.Id}", $"project={l.ProjectId}", $"service={l.ServiceId}", $"env={l.EnvironmentId}", $"version={l.VersionId}",
        $"time={l.TimeUnixNano}", $"severity={l.SeverityNumber}", $"severityText={l.SeverityText}", $"body={l.Body}",
        $"trace={l.TraceId}", $"span={l.SpanId}", $"instance={l.InstanceId}", $"attrs={Attributes(l.Attributes)}",
        $"fingerprint={l.Fingerprint}", $"receipt={l.ReceiptId}", $"received={Ticks(l.ReceivedAt)}");

    public static string[] Of(IEnumerable<IngestedSpan> spans) => spans.Select(Of).ToArray();

    public static string[] Of(IEnumerable<IngestedLog> logs) => logs.Select(Of).ToArray();

    private static string Attributes(Dictionary<string, string> attrs) =>
        string.Join(",", attrs.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    private static string Ticks(DateTimeOffset t) => t.UtcTicks.ToString(CultureInfo.InvariantCulture);
}
