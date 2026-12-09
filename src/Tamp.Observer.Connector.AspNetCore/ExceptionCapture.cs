using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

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

            if ((t == type || (t is not null && type.EndsWith("." + t, StringComparison.Ordinal))) && m == message)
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
/// only: an exception that escapes the pipeline is rethrown untouched, and one the application's own exception
/// handler (<c>UseExceptionHandler</c> / <c>IExceptionHandler</c>) turned into a response is read back from
/// <see cref="IExceptionHandlerFeature"/> after the fact, so the application's error response never changes.
/// </summary>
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
            ExceptionAttributes.Record(RequestActivity(context), ex);
            throw;
        }

        if (context.Features.Get<IExceptionHandlerFeature>()?.Error is { } handled)
            ExceptionAttributes.Record(RequestActivity(context), handled);
    }

    private static Activity? RequestActivity(HttpContext context) =>
        context.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
}
