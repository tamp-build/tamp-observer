using Google.Protobuf.Reflection;
using Tamp.Observer.Evaluator.Otlp;
using Xunit;
using Official = OpenTelemetry.Proto;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-138: the evaluator's trimmed OTLP schema (otlp_min.proto) must agree with the official opentelemetry-proto
/// definitions, vendored under Protos/ at the version the collector is built against, for every message and field it
/// declares: same field number, name, wire type, cardinality and oneof. Enums are declared as int32 (same varint
/// encoding). A mismatch here is exactly what silently dropped every metric (ScopeMetrics.metrics declared as field 1,
/// which is the InstrumentationScope), so this checks the schema itself rather than a payload built from it.
/// </summary>
public sealed class OtlpSchemaConformanceTests
{
    private static readonly IReadOnlyList<FileDescriptor> OfficialFiles =
    [
        Official.Common.V1.CommonReflection.Descriptor,
        Official.Resource.V1.ResourceReflection.Descriptor,
        Official.Trace.V1.TraceReflection.Descriptor,
        Official.Logs.V1.LogsReflection.Descriptor,
        Official.Metrics.V1.MetricsReflection.Descriptor,
    ];

    private static IEnumerable<string> TrimmedNames() =>
        AllMessages(OtlpMinReflection.Descriptor.MessageTypes).Select(RelativeName);

    public static TheoryData<string> TrimmedMessages() => new(TrimmedNames());

    [Theory]
    [MemberData(nameof(TrimmedMessages))]
    public void Trimmed_message_matches_the_official_definition(string name)
    {
        var trimmed = Assert.Single(AllMessages(OtlpMinReflection.Descriptor.MessageTypes), m => RelativeName(m) == name);
        var official = Assert.Single(
            OfficialFiles.SelectMany(f => AllMessages(f.MessageTypes)), m => RelativeName(m) == name);

        foreach (var field in trimmed.Fields.InFieldNumberOrder())
        {
            var where = $"{name}.{field.Name} = {field.FieldNumber}";
            var expected = official.FindFieldByNumber(field.FieldNumber);
            Assert.True(expected is not null, $"{where}: the official {name} has no field {field.FieldNumber}");
            Assert.True(expected.Name == field.Name, $"{where}: officially field {field.FieldNumber} is {expected.Name}");
            Assert.True(SameType(field, expected),
                $"{where}: declared {Describe(field)}, officially {Describe(expected)}");
            Assert.True(field.IsRepeated == expected.IsRepeated,
                $"{where}: repeated is {field.IsRepeated}, officially {expected.IsRepeated}");
            Assert.True(field.RealContainingOneof?.Name == expected.RealContainingOneof?.Name,
                $"{where}: oneof is '{field.RealContainingOneof?.Name}', officially '{expected.RealContainingOneof?.Name}'");
        }
    }

    [Fact]
    public void Every_trimmed_message_is_covered()
    {
        // The theory above is keyed by name; make sure it is not silently empty or missing the signal roots.
        var names = TrimmedNames().ToList();
        Assert.Contains("ScopeMetrics", names);
        Assert.Contains("Metric", names);
        Assert.Contains("NumberDataPoint", names);
        Assert.Contains("ScopeSpans", names);
        Assert.Contains("Span.Event", names);
        Assert.Contains("ScopeLogs", names);
        Assert.Contains("LogRecord", names);
        Assert.Contains("AnyValue", names);
        // Declared for the quarantine redaction (TOBS-191).
        Assert.Contains("KeyValueList", names);
        Assert.Contains("InstrumentationScope", names);
        Assert.Contains("Span.Link", names);
        Assert.Contains("HistogramDataPoint", names);
        Assert.Contains("ExponentialHistogramDataPoint", names);
        Assert.Contains("SummaryDataPoint", names);
        Assert.Contains("Exemplar", names);
    }

    // An enum is carried as a varint, so the trimmed schema reads it as int32. Message fields must name the same message.
    private static bool SameType(FieldDescriptor trimmed, FieldDescriptor official) => official.FieldType switch
    {
        FieldType.Enum => trimmed.FieldType == FieldType.Int32,
        FieldType.Message => trimmed.FieldType == FieldType.Message
            && RelativeName(trimmed.MessageType) == RelativeName(official.MessageType),
        _ => trimmed.FieldType == official.FieldType,
    };

    private static string Describe(FieldDescriptor f) => f.FieldType switch
    {
        FieldType.Message => $"message {RelativeName(f.MessageType)}",
        FieldType.Enum => $"enum {f.EnumType.Name}",
        _ => f.FieldType.ToString(),
    };

    private static IEnumerable<MessageDescriptor> AllMessages(IEnumerable<MessageDescriptor> messages) =>
        messages.SelectMany(m => AllMessages(m.NestedTypes).Prepend(m));

    // "Span.Event" for opentelemetry.proto.trace.v1.Span.Event and tamp.observer.otlpmin.Span.Event alike.
    private static string RelativeName(MessageDescriptor m) => m.FullName[(m.File.Package.Length + 1)..];
}
