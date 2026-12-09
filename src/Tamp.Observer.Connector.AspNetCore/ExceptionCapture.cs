using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using OpenTelemetry;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// The OTel exception semantic convention (the attributes the evaluator builds Issues from, ADR 0009 / 0015).
/// One place, so the span event and the log record carry identical keys and values.
/// </summary>
internal static class ExceptionAttributes
{
    public const string EventName = "exception";
    public const string Type = "exception.type";
    public const string Message = "exception.message";
    public const string StackTrace = "exception.stacktrace";
    public const string ErrorType = "error.type";

    /// <summary>
    /// The full type name: the same value on spans and logs, so both group to the same Issue. A generic exception is
    /// named by its open definition (<c>App.Failure`1</c>, TOBS-106): a closed generic's full name embeds each type
    /// argument's assembly-qualified name, versions included, so the Issue would split on every framework upgrade.
    /// </summary>
    public static string TypeOf(Exception ex)
    {
        var type = ex.GetType();
        if (type.IsGenericType)
            type = type.GetGenericTypeDefinition();
        return type.FullName ?? type.Name;
    }

    /// <summary>The standard .NET string form (type, message, stack, inner exceptions), as OTel specifies.</summary>
    public static string StackTraceOf(Exception ex) => ex.ToString();

    /// <summary>
    /// Records <paramref name="ex"/> on <paramref name="activity"/> as an OTel <c>exception</c> event and sets the
    /// span status to Error. Idempotent per exception: a second call (or an instrumentation that already recorded
    /// the same exception) adds nothing.
    /// </summary>
    public static void Record(Activity? activity, Exception ex)
    {
        if (activity is null || !activity.IsAllDataRequested)
            return;

        var type = TypeOf(ex);
        if (!AlreadyRecorded(activity, type, ex.Message))
        {
            activity.AddEvent(new ActivityEvent(EventName, tags: new ActivityTagsCollection
            {
                [Type] = type,
                [Message] = ex.Message,
                [StackTrace] = StackTraceOf(ex),
            }));
        }

        activity.SetTag(ErrorType, type);
        activity.SetStatus(ActivityStatusCode.Error, ex.Message);
    }

    // "App.Failure`1[[System.Int32, ...]]" -> "App.Failure`1"; any other name unchanged.
    private static string OpenGeneric(string name)
    {
        var bracket = name.IndexOf('[');
        return bracket > 0 && name.AsSpan(0, bracket).Contains('`') ? name[..bracket] : name;
    }

    private static bool AlreadyRecorded(Activity activity, string type, string message)
    {
        foreach (var e in activity.Events)
        {
            if (e.Name != EventName)
                continue;
            string? t = null, m = null;
            foreach (var tag in e.Tags)
            {
                if (tag.Key == Type) t = tag.Value as string;
                else if (tag.Key == Message) m = tag.Value as string;
            }

            // Another recorder may spell the type differently: the closed generic FullName (the OTel instrumentation)
            // where TypeOf gives the open definition, or the short Type.Name. Compare in the open form.
            var open = t is null ? null : OpenGeneric(t);
            if ((open == type || (open is not null && type.EndsWith("." + open, StringComparison.Ordinal))) && m == message)
                return true;
        }

        return false;
    }
}

/// <summary>
/// Installs <see cref="ExceptionCaptureMiddleware"/> as the outermost middleware, so it sees every request
/// without the application having to call anything.
/// </summary>
internal sealed class ExceptionCaptureStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<ExceptionCaptureMiddleware>();
        next(app);
    };
}

/// <summary>
/// Records an unhandled request exception on the request span (exception event + Error status). It observes
/// only: an exception that escapes the pipeline is rethrown untouched, and one a handler inside the pipeline turned
/// into a response is read back after the fact, so the application's error response never changes. Two handlers
/// report what they caught: the application's own exception handler (<c>UseExceptionHandler</c> /
/// <c>IExceptionHandler</c>) through <see cref="IExceptionHandlerFeature"/>, and the developer exception page
/// through <see cref="DeveloperPageExceptionCapture"/>.
/// </summary>
/// <remarks>
/// <para>Recording after the pipeline returns, rather than as the handler sees the exception, is deliberate: the
/// ASP.NET Core instrumentation reacts to the handler's diagnostic event by setting the span status to Error with no
/// description (and, with <c>RecordException</c> on, by adding its own exception event). Recording last keeps the
/// status message, and the once-per-exception check sees any event the instrumentation already added.</para>
/// <para>An exception that escapes the pipeline is recorded later still (TOBS-121). Hosting reports it with its own
/// diagnostic event only once it has left every middleware, this one included, and the instrumentation reacts to
/// that event the same way. So the middleware only notes the exception on the span, and
/// <see cref="EscapedExceptionProcessor"/> records it when the span ends.</para>
/// </remarks>
internal sealed class ExceptionCaptureMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            EscapedExceptionProcessor.Note(RequestActivity(context), ex);
            throw;
        }

        var handled = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        if (handled is not null)
            ExceptionAttributes.Record(RequestActivity(context), handled);

        var shown = context.Features.Get<DeveloperPageExceptionFeature>()?.Error;
        if (shown is not null && !ReferenceEquals(shown, handled))
            ExceptionAttributes.Record(RequestActivity(context), shown);
    }

    private static Activity? RequestActivity(HttpContext context) =>
        context.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
}

/// <summary>
/// Records the exception that escaped a request's pipeline once the request span ends (TOBS-121).
/// </summary>
/// <remarks>
/// <para>With no exception handler (Production without <c>UseExceptionHandler</c>), the exception leaves
/// <see cref="ExceptionCaptureMiddleware"/> and only then does hosting write its
/// <c>Microsoft.AspNetCore.Hosting.UnhandledException</c> diagnostic event. The ASP.NET Core instrumentation handles
/// it by setting the span status to Error with no description, overwriting <c>error.type</c> with the closed
/// <c>Type.FullName</c>, and, with <c>RecordException</c> on, adding its own exception event. Anything recorded in
/// the middleware's catch was therefore partly undone (the status message was lost) or doubled (two exception
/// events). The span ends after all of that: hosting writes the instrumentation's stop event, then stops the
/// activity, and only then do the tracer provider's processors run.</para>
/// <para>So the middleware notes the exception on the span as a custom property (never exported), and this
/// processor records it in <see cref="OnEnd"/>, through the same once-per-exception
/// <see cref="ExceptionAttributes.Record"/> as every other path. The connector registers it ahead of the adopter's
/// processors and the exporter, so they all see the final span. A span with no noted exception is left exactly as
/// it is.</para>
/// </remarks>
internal sealed class EscapedExceptionProcessor : BaseProcessor<Activity>
{
    private const string PropertyName = "Tamp.Observer.Connector.EscapedException";

    /// <summary>Notes <paramref name="ex"/> on <paramref name="activity"/> for recording when the span ends.</summary>
    public static void Note(Activity? activity, Exception ex) => activity?.SetCustomProperty(PropertyName, ex);

    public override void OnEnd(Activity data)
    {
        if (data.GetCustomProperty(PropertyName) is Exception ex)
            ExceptionAttributes.Record(data, ex);
    }
}

/// <summary>The exception the developer exception page rendered for this request (TOBS-113).</summary>
internal sealed class DeveloperPageExceptionFeature(Exception error)
{
    public Exception Error { get; } = error;
}

/// <summary>
/// Hands the exception the developer exception page is about to render to <see cref="ExceptionCaptureMiddleware"/>.
/// </summary>
/// <remarks>
/// <para>In Development, <c>WebApplication</c> adds the developer exception page itself, at the start of the
/// application's pipeline. Startup-filter middleware (where the connector's capture runs) wraps that whole pipeline,
/// so the page sits INSIDE the capture: it catches the exception, writes its response and returns normally, and
/// unlike <c>UseExceptionHandler</c> it sets no <see cref="IExceptionHandlerFeature"/>. Without this filter the
/// capture saw a request that simply finished, and the span carried <c>error.type</c> from the instrumentation but no
/// exception event and no status message (TOBS-113).</para>
/// <para><see cref="IDeveloperPageExceptionFilter"/> is the page's own extension point, and it runs only when the
/// page is about to render an exception. The filter records nothing itself and always calls the next filter, so the
/// page renders exactly what it would have without the connector; it only notes the exception on the request for
/// the capture middleware to record once the page has returned.</para>
/// </remarks>
internal sealed class DeveloperPageExceptionCapture : IDeveloperPageExceptionFilter
{
    public Task HandleExceptionAsync(ErrorContext errorContext, Func<ErrorContext, Task> next)
    {
        try
        {
            errorContext.HttpContext.Features.Set(new DeveloperPageExceptionFeature(errorContext.Exception));
        }
        catch
        {
            // Telemetry never changes the error page.
        }

        return next(errorContext);
    }
}
