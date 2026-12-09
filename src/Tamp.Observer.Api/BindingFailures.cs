using System.Text.RegularExpressions;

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
/// </summary>
public static partial class BindingFailures
{
    /// <summary>The key a failure that names no parameter is reported under.</summary>
    public const string RequestKey = "request";

    // The framework's messages name the parameter as "Type name" (or just "name" for an inferred body), quoted:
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
            await Result(ex).ExecuteAsync(http);
        }
    }

    /// <summary>The response a bad-request exception answers with.</summary>
    public static IResult Result(BadHttpRequestException ex)
    {
        if (ex.StatusCode != StatusCodes.Status400BadRequest)
            return Results.Problem(statusCode: ex.StatusCode, detail: ex.Message);
        var (name, message) = Describe(ex.Message);
        return ReadQuery.Check().Error(name, message).Problem!;
    }

    /// <summary>The parameter a framework binding message names, and what to tell the caller about it.</summary>
    public static (string Name, string Message) Describe(string frameworkMessage)
    {
        var match = ParameterPattern().Match(frameworkMessage);
        if (!match.Success)
            return (RequestKey, frameworkMessage);
        var name = match.Groups["name"].Value;
        var type = Underlying(match.Groups["type"].Value);
        var rest = match.Groups["rest"].Value;
        if (frameworkMessage.StartsWith("Required parameter", StringComparison.Ordinal)
            || frameworkMessage.StartsWith("Implicit body", StringComparison.Ordinal))
            return (name, $"{name} is required");
        if (rest.Contains("request body", StringComparison.Ordinal))
            return (name, "the request body is not valid JSON for this endpoint");
        if (frameworkMessage.StartsWith("Failed to bind parameter", StringComparison.Ordinal))
            return (name, $"{name} must be {Kind(type)}");
        return (name, frameworkMessage);
    }

    /// <summary>The type a nullable one wraps: the framework writes <c>Nullable&lt;Guid&gt;</c> (or <c>Guid?</c>).</summary>
    private static string Underlying(string type) =>
        type.StartsWith("Nullable<", StringComparison.Ordinal) && type.EndsWith('>') ? type["Nullable<".Length..^1] : type.TrimEnd('?');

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
