using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Tamp.Observer.Api;

/// <summary>
/// Unix-nanosecond timestamps on the wire (TOBS-139). A present-day value is about 1.8e18, far above the 2^53 a JSON
/// number survives in a browser, so as a number the SPA reads it back several hundred nanoseconds off: a keyset
/// cursor built from it re-sends or skips rows. Every <c>long</c> property whose JSON name ends in
/// <see cref="Suffix"/> is therefore written as a decimal string. Reading still accepts a number or a string, so an
/// older client that posts numbers keeps working, and the OpenAPI schema (integer or string) is unchanged.
/// Durations (<c>*Nano</c> without the <c>Unix</c>) stay numbers: they are far below 2^53.
/// </summary>
public static class UnixNanoJson
{
    /// <summary>The JSON property-name suffix that marks a Unix-nanosecond timestamp.</summary>
    public const string Suffix = "UnixNano";

    /// <summary>Install the modifier on <paramref name="options"/>, keeping whatever resolver it already has.</summary>
    public static void Apply(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var resolver = options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver();
        options.TypeInfoResolver = resolver.WithAddedModifier(Modify);
    }

    /// <summary>Mark each Unix-nanosecond property of an object contract as written as a string.</summary>
    public static void Modify(JsonTypeInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Kind != JsonTypeInfoKind.Object)
            return;
        foreach (var property in info.Properties)
        {
            if ((property.PropertyType == typeof(long) || property.PropertyType == typeof(long?))
                && property.Name.EndsWith(Suffix, StringComparison.Ordinal))
                property.NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
        }
    }
}
