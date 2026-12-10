using System.Text.RegularExpressions;

namespace Tamp.Observer.Domain;

/// <summary>
/// One spelling of an exception's type for Issue grouping (ADR 0015, TOBS-114). Senders name the same exception class
/// in several ways, and an Issue fingerprint is a hash of the name, so every spelling of one class has to reduce to
/// the same string or a single exception shows up as several Issues:
/// <list type="bullet">
/// <item>The tamp .NET connector states the full name, a generic by its open definition (<c>App.Failure`1</c>,
/// TOBS-106).</item>
/// <item>A closed generic's <c>Type.FullName</c> embeds each argument's assembly-qualified name
/// (<c>App.Failure`1[[System.String, System.Private.CoreLib, Version=...]]</c>), versions included, and
/// <c>Type.ToString()</c> embeds the argument names (<c>App.Failure`1[System.String]</c>).</item>
/// <item>The OTel .NET log exporter writes <c>exception.type</c> as the short <c>Type.Name</c>
/// (<c>InvalidOperationException</c>) and the full name only at the head of <c>exception.stacktrace</c>.</item>
/// <item>Frameworks that fail a span without recording an exception state the type in the OTel <c>error.type</c>
/// attribute instead (a Blazor Server circuit's event span, ASP.NET Core's request span).</item>
/// <item>The OTel Java SDK writes a nested class as its canonical name (<c>com.example.Outer.Inner</c>) and the Java log
/// appenders, before they delegated to the SDK, as its binary name (<c>com.example.Outer$Inner</c>); an anonymous or
/// local class has no canonical name, so the SDK writes no <c>exception.type</c> for it at all (TOBS-245,
/// <see cref="JavaGroupingName"/>, <see cref="FromJavaStackTrace"/>).</item>
/// </list>
/// </summary>
public static partial class ExceptionTypeName
{
    // A namespaced type name: at least one namespace segment, then optional enclosing types joined by '+', then the
    // type itself, which starts with an upper-case letter. Generic arity (`1) is allowed on types, not namespaces.
    // "System.InvalidOperationException", "App.Outer+Inner", "App.Failure`1", "java.net.UnknownHostException".
    [GeneratedRegex(@"^(?:[A-Za-z_$][A-Za-z0-9_$]*\.)+(?:[A-Za-z_$][A-Za-z0-9_$]*(?:`[0-9]+)?\+)*[A-Z][A-Za-z0-9_$]*(?:`[0-9]+)?$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex NamespacedTypePattern();

    /// <summary>
    /// <paramref name="type"/> with a closed generic's type arguments removed: <c>App.Failure`1[[System.String, ...]]</c>
    /// and <c>App.Failure`1[System.String]</c> both become <c>App.Failure`1</c>, the name the connector states. Any
    /// other value, generic or not, is returned unchanged.
    /// </summary>
    public static string OpenGeneric(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var bracket = type.IndexOf('[');
        if (bracket > 0 && type.EndsWith(']') && type.AsSpan(0, bracket).Contains('`')
            && type.AsSpan(bracket).Count('[') == type.AsSpan(bracket).Count(']'))
            return type[..bracket];
        return type;
    }

    // A '$' that joins a member class to its enclosing class in a JVM binary name ("Outer$Inner"): between identifier
    // characters, before a letter. Not one before a digit (an anonymous or local class, "Outer$1", "Outer$1Local"),
    // and not one of a pair ("$$" in a generated proxy's name).
    [GeneratedRegex(@"(?<=[\p{L}\p{Nd}_])\$(?=[\p{L}_])", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex JavaMemberSeparator();

    // The number the compiler gives an anonymous or local class ("Outer$1", "Outer$1Local"), which changes when another
    // one is added above it in the same class.
    [GeneratedRegex(@"(?<=[\p{L}\p{Nd}_])\$\d+", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex JavaClassNumber();

    /// <summary>
    /// The grouping spelling of a JVM exception type (TOBS-245): a member class's binary name in canonical form
    /// (<c>com.example.Outer$Inner</c> becomes <c>com.example.Outer.Inner</c>, the name <c>getCanonicalName</c> gives
    /// and the OTel Java SDK records on a span), and an anonymous or local class's number replaced by <c>#</c>
    /// (<c>com.example.Outer$1</c> becomes <c>com.example.Outer$#</c>), as a Java throw site's is. A top-level class's
    /// name, which has no <c>$</c>, is returned unchanged. Only for a type whose stack trace is a JVM one: <c>$</c> is a
    /// legal identifier character elsewhere too.
    /// </summary>
    public static string JavaGroupingName(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.Contains('$') || type.Length > MaxTypeNameLength)
            return type;
        try
        {
            return JavaClassNumber().Replace(JavaMemberSeparator().Replace(type, "."), "$$#");
        }
        catch (RegexMatchTimeoutException)
        {
            return type;
        }
    }

    /// <summary>
    /// The class named at the head of a JVM stack trace, or null when the first line does not start with a namespaced
    /// type name (TOBS-245). The OTel Java SDK's <c>exception.stacktrace</c> starts with <c>Throwable.toString()</c>,
    /// which is <c>getClass().getName()</c>, then <c>": "</c> and the message when there is one, so it names the class
    /// even when <c>exception.type</c> is absent because the class is anonymous or local (<c>com.example.Outer$1</c>).
    /// The caller decides the stack is a JVM one.
    /// </summary>
    public static string? FromJavaStackTrace(string? stacktrace) => FullNameFromStackTrace(stacktrace);

    /// <summary>
    /// The exception type an OTel <c>error.type</c> value names, in the form <see cref="Canonical"/> gives an
    /// <c>exception.type</c>, or null when the value is not an exception type. <c>error.type</c> also carries HTTP
    /// status codes (<c>500</c>), the <c>_OTHER</c> fallback and lower-case keywords (<c>timeout</c>,
    /// <c>name_resolution_error</c>), which describe a failure, not a class, so only a namespaced type name
    /// (<c>System.InvalidOperationException</c>, <c>App.Outer+Inner</c>, a generic's full name) qualifies.
    /// </summary>
    public static string? FromErrorType(string? errorType) =>
        string.IsNullOrEmpty(errorType) ? null : NamespacedType(errorType);

    /// <summary>
    /// The grouping name for an <c>exception.type</c> value: its open generic form, and for a short name (no
    /// namespace) the full name read from the head of <paramref name="stacktrace"/> when that names the same type.
    /// .NET's <c>Exception.ToString()</c>, which is what OTel puts in <c>exception.stacktrace</c>, starts with
    /// <c>Namespace.Type: message</c>; the short name must equal that type's own name, so a stack from anything else
    /// (a JavaScript or Python trace, a custom <c>ToString</c>) leaves the value as it was. Null in, null out.
    /// </summary>
    public static string? Canonical(string? exceptionType, string? stacktrace)
    {
        if (exceptionType is null)
            return null;
        var type = OpenGeneric(exceptionType);
        if (type.Length == 0 || type.Contains('.') || type.Contains('+'))
            return type;
        return FullNameFromStackTrace(stacktrace) is { } full && SimpleName(full) == type ? full : type;
    }

    // The type named at the head of a .NET exception's ToString(): the first line, up to the ": message" separator.
    private static string? FullNameFromStackTrace(string? stacktrace)
    {
        if (string.IsNullOrEmpty(stacktrace))
            return null;
        var head = stacktrace.AsSpan();
        var eol = head.IndexOfAny('\r', '\n');
        if (eol >= 0)
            head = head[..eol];
        var colon = head.IndexOf(':');
        if (colon >= 0)
            head = head[..colon];
        return head.IsEmpty ? null : NamespacedType(head.ToString());
    }

    // The open generic form of a namespaced type name, or null when the value is not one.
    private static string? NamespacedType(string value)
    {
        var type = OpenGeneric(value);
        // Attribute values come from any sender: bound the input and the match time so a hostile value cannot make
        // the evaluator backtrack. Real type names are far shorter than the cap.
        if (type.Length > MaxTypeNameLength)
            return null;
        try
        {
            return NamespacedTypePattern().IsMatch(type) ? type : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>
    /// True for an <c>exception.type</c> the OTel Go SDK writes (TOBS-243). Its <c>typeStr</c> gives a pointer type as
    /// <c>reflect.Type.String()</c> (<c>*errors.errorString</c>, <c>*fmt.wrapError</c>) and any other named type as
    /// its import path and name (<c>github.com/acme/orders.NotFoundError</c>). A leading <c>*</c> or a <c>/</c> is
    /// never part of a .NET, Java, Python or JavaScript type name. Every <c>errors.New</c> and <c>fmt.Errorf</c> error
    /// shares one of a handful of such types, so the type alone does not tell two Go errors apart; the message does.
    /// </summary>
    public static bool IsGoErrorType(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.StartsWith('*') || type.Contains('/');
    }

    /// <summary>The longest value treated as a type name; anything longer is not one.</summary>
    public const int MaxTypeNameLength = 512;

    // The type's own name, without namespace or enclosing types: what Type.Name gives ("Inner", "Failure`1").
    private static string SimpleName(string fullName) => fullName[(fullName.LastIndexOfAny(['.', '+']) + 1)..];
}
