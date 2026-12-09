using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Metadata;

namespace Tamp.Observer.Api;

/// <summary>
/// A request the framework cannot bind to an endpoint's parameters (TOBS-153) answers with the same 400 validation
/// problem the endpoints' own checks give (<see cref="ReadQuery"/>), keyed by the parameter at fault, instead of a
/// bare 400 with no body. Binding runs before any handler or endpoint filter, so this is the one place that covers
/// every endpoint: a required query parameter left out (<c>start</c>), one that does not parse (<c>start=abc</c>), and
/// a JSON body that is missing or malformed.
///
/// The framework is told to throw on a bad request (<see cref="RouteHandlerOptions.ThrowOnBadRequest"/>, set in
/// Program.cs), and <see cref="Middleware"/> turns that exception into the response. Only the 400s are validation
/// problems; any other status the framework raises (415 for a body that is not JSON) keeps its status as a plain
/// problem, rather than becoming a 500.
///
/// The framework stops at the first parameter it cannot bind, so the exception names only that one. Every other
/// query parameter of the endpoint is then checked here the same way the framework checks it (present when required,
/// parsable when given), so one response names every bad query parameter (TOBS-160). Route values are not checked:
/// a route constraint that fails is a 404 before binding. A body is read whole by the framework, so a body that is
/// missing or malformed is reported as <c>body</c>, never field by field; the body's own fields are the endpoint's
/// checks, which run only once binding has succeeded.
/// </summary>
public static partial class BindingFailures
{
    /// <summary>The key a failure that names no parameter is reported under.</summary>
    public const string RequestKey = "request";

    // The framework's messages name the parameter as "Type name" (or just "name" for an inferred body), quoted. These
    // are the texts of ASP.NET Core's RequestDelegateFactory log messages, which become the BadHttpRequestException
    // message when ThrowOnBadRequest is on. They are not a public contract: they were read off .NET 10
    // (Microsoft.AspNetCore.App 10.0) and a framework upgrade may reword them. BindingFailuresTests pins each shape
    // against the running framework, so a reword fails a test instead of silently degrading every binding error to
    // the generic "request" key.
    //   Required parameter "long start" was not provided from query string.
    //   Failed to bind parameter "long start" from "abc".
    //   Implicit body inferred for parameter "body" but no body was provided. ...
    //   Failed to read parameter "AllowUserRequest body" from the request body as JSON.
    [GeneratedRegex("""parameter "(?:(?<type>[^"]*) )?(?<name>[^" ]+)"(?<rest>.*)$""", RegexOptions.Singleline)]
    private static partial Regex ParameterPattern();

    public static async Task Middleware(HttpContext http, RequestDelegate next)
    {
        try
        {
            await next(http);
        }
        catch (BadHttpRequestException ex) when (!http.Response.HasStarted)
        {
            await Result(ex, http).ExecuteAsync(http);
        }
    }

    /// <summary>The response a bad-request exception answers with. Given the request, a 400 also names every other
    /// query parameter of its endpoint that fails to bind.</summary>
    public static IResult Result(BadHttpRequestException ex, HttpContext? http = null)
    {
        if (ex.StatusCode != StatusCodes.Status400BadRequest)
            return Results.Problem(statusCode: ex.StatusCode, detail: ex.Message);
        var endpoint = http?.GetEndpoint() as RouteEndpoint;
        var (name, message) = Describe(ex.Message);
        // The framework names a parameter as the handler declares it; [FromQuery(Name = ...)] gives it another key.
        if (endpoint is not null && QueryKey(endpoint, name) is { } key && key != name)
            (name, message) = Describe(ex.Message, key);
        var check = ReadQuery.Check().Error(name, message);
        if (endpoint is not null)
        {
            foreach (var (other, why) in QueryFailures(endpoint, http!.Request.Query))
            {
                if (!string.Equals(other, name, StringComparison.Ordinal))
                    check.Error(other, why);
            }
        }
        return check.Problem!;
    }

    /// <summary>The parameter a framework binding message names, and what to tell the caller about it. Given
    /// <paramref name="key"/>, the parameter is reported under that key instead of the name the message gives.</summary>
    public static (string Name, string Message) Describe(string frameworkMessage, string? key = null)
    {
        var match = ParameterPattern().Match(frameworkMessage);
        if (!match.Success)
            return (RequestKey, frameworkMessage);
        var name = key ?? match.Groups["name"].Value;
        var type = Underlying(match.Groups["type"].Value);
        var rest = match.Groups["rest"].Value;
        if (frameworkMessage.StartsWith("Required parameter", StringComparison.Ordinal)
            || frameworkMessage.StartsWith("Implicit body", StringComparison.Ordinal))
            return (name, Required(name));
        if (rest.Contains("request body", StringComparison.Ordinal))
            return (name, "the request body is not valid JSON for this endpoint");
        if (frameworkMessage.StartsWith("Failed to bind parameter", StringComparison.Ordinal))
            return (name, Unparsable(name, type));
        return (name, frameworkMessage);
    }

    /// <summary>
    /// Every query parameter of <paramref name="endpoint"/> that <paramref name="query"/> fails to bind, with the same
    /// message <see cref="Describe"/> gives for it: a required one left out, or one given that does not parse. Which
    /// parameters are query parameters, and which are optional, is the framework's own reading of the handler
    /// (<see cref="IParameterBindingMetadata"/>); a parameter with a binding attribute other than [FromQuery], or
    /// named by the route, is left to the framework.
    /// </summary>
    public static IEnumerable<(string Name, string Message)> QueryFailures(RouteEndpoint endpoint, IQueryCollection query)
    {
        foreach (var parameter in endpoint.Metadata.GetOrderedMetadata<IParameterBindingMetadata>())
        {
            if (QueryName(endpoint, parameter) is not { } name)
                continue;
            var type = parameter.ParameterInfo.ParameterType;
            var values = query[name];
            if (values.Count == 0)
            {
                if (!parameter.IsOptional && !type.IsArray)
                    yield return (name, Required(name));
                continue;
            }
            if (type.IsArray)
            {
                var element = type.GetElementType()!;
                if (values.Any(v => !Parses(element, v)))
                    yield return (name, Unparsable(name, Display(element)));
                continue;
            }
            // A multi-valued parameter reaches a single-valued one joined with commas, as the framework binds it.
            var raw = values.ToString();
            if (raw.Length == 0 && Nullable.GetUnderlyingType(type) is not null)
                continue;
            if (!Parses(type, raw))
                yield return (name, Unparsable(name, Display(type)));
        }
    }

    /// <summary>The query-string key of the handler parameter named <paramref name="parameterName"/>, or null when it
    /// is not a query parameter of the endpoint.</summary>
    private static string? QueryKey(RouteEndpoint endpoint, string parameterName) =>
        endpoint.Metadata.GetOrderedMetadata<IParameterBindingMetadata>()
            .Where(p => string.Equals(p.ParameterInfo.Name, parameterName, StringComparison.Ordinal))
            .Select(p => QueryName(endpoint, p))
            .FirstOrDefault();

    /// <summary>The query-string key a parameter binds from, or null when it does not bind from the query string.</summary>
    private static string? QueryName(RouteEndpoint endpoint, IParameterBindingMetadata parameter)
    {
        var declared = parameter.ParameterInfo.Name ?? parameter.Name;
        var attributes = parameter.ParameterInfo.GetCustomAttributes(inherit: true);
        if (attributes.OfType<IFromQueryMetadata>().FirstOrDefault() is { } fromQuery)
            return fromQuery.Name ?? declared;
        if (attributes.Any(a => a is IFromRouteMetadata or IFromHeaderMetadata or IFromBodyMetadata
                or IFromServiceMetadata or IFromFormMetadata or AsParametersAttribute))
            return null;
        if (endpoint.RoutePattern.GetParameter(declared) is not null)
            return null;
        var type = parameter.ParameterInfo.ParameterType;
        var element = type.IsArray ? type.GetElementType()! : type;
        // The framework binds a string, or a type with a TryParse, from the route or the query; anything else is a
        // service, the body or a special type (HttpContext, CancellationToken).
        return element == typeof(string) || (!type.IsArray && parameter.HasTryParse) || (type.IsArray && (element.IsEnum || TryParseFor(element) is not null))
            ? declared
            : null;
    }

    private static string Required(string name) => $"{name} is required";

    private static string Unparsable(string name, string type) => $"{name} must be {Kind(type)}";

    /// <summary>Whether <paramref name="raw"/> parses as <paramref name="type"/>, the way the framework parses it.</summary>
    private static bool Parses(Type type, string? raw)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
            return true;
        if (raw is null)
            return false;
        if (type.IsEnum)
            return Enum.TryParse(type, raw, ignoreCase: false, out _);
        if (TryParseFor(type) is not { } method)
            return true; // Not something this check knows how to parse: the framework's verdict stands alone.
        var args = method.GetParameters().Length == 3
            ? new object?[] { raw, CultureInfo.InvariantCulture, null }
            : new object?[] { raw, null };
        return method.Invoke(null, args) is true;
    }

    /// <summary>The static <c>TryParse</c> a type is parsed with: <c>TryParse(string, IFormatProvider, out T)</c>
    /// (invariant culture, as the framework parses) when it has one, else <c>TryParse(string, out T)</c>.</summary>
    private static MethodInfo? TryParseFor(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var byRef = type.MakeByRefType();
        return type.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(IFormatProvider), byRef])
            ?? type.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, [typeof(string), byRef]);
    }

    /// <summary>A type as the framework's messages write it, for <see cref="Kind"/>.</summary>
    private static string Display(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
            return type.Name;
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Int16 => "short",
            TypeCode.Int32 => "int",
            TypeCode.Int64 => "long",
            TypeCode.Boolean => "bool",
            TypeCode.Double => "double",
            TypeCode.Single => "float",
            TypeCode.Decimal => "decimal",
            _ => type.Name,
        };
    }

    /// <summary>The type a nullable one wraps: the framework writes <c>Nullable&lt;Guid&gt;</c> (or <c>Guid?</c>). An
    /// array is described by its element type, as every value of it must parse as one.</summary>
    private static string Underlying(string type)
    {
        if (type.EndsWith("[]", StringComparison.Ordinal))
            type = type[..^2];
        return type.StartsWith("Nullable<", StringComparison.Ordinal) && type.EndsWith('>') ? type["Nullable<".Length..^1] : type.TrimEnd('?');
    }

    private static string Kind(string type) => type switch
    {
        "int" or "long" or "short" => "an integer",
        "Guid" => "a GUID",
        "bool" => "true or false",
        "DateTimeOffset" or "DateTime" => "a date and time",
        "double" or "float" or "decimal" => "a number",
        _ => "a valid value",
    };
}
