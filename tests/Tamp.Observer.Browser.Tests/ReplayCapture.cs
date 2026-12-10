using Tamp.Observer.Domain;

namespace Tamp.Observer.Browser.Tests;

/// <summary>
/// The one switch point for server-triggered, consented capture (ADR 0011, PR #208). Today the recorder streams from
/// the start and the front door stores any chunk, so there is nothing to do. With #208 the recorder buffers until the
/// server flags its session (a <c>ReplayCaptureTrigger</c> document, which #208's own tests store directly through
/// <c>PostgresApiFixture.TriggerReplayAsync</c>) and the host consents (the fixture page passes
/// <c>replayConsent: "preapproved"</c> in its connector config, which today's recorder ignores).
/// <para>So the check flags the session here the same way, found by name: once #208 is merged the type exists in the
/// Domain assembly and the flag is stored, with no edit to this harness; until then this is a no-op. If #208's shape
/// changes (another type or property name), this is the only place to change.</para>
/// </summary>
public static class ReplayCapture
{
    private const string TriggerType = "Tamp.Observer.Domain.ReplayCaptureTrigger";

    /// <summary>Whether this build has server-triggered capture (the trigger document exists).</summary>
    public static bool Gated => typeof(Project).Assembly.GetType(TriggerType) is not null;

    /// <summary>Flag <paramref name="sessionId"/> of <paramref name="projectId"/> for recording, when capture is gated.</summary>
    public static async Task ArmAsync(BrowserHost host, Guid projectId, string sessionId)
    {
        if (typeof(Project).Assembly.GetType(TriggerType) is not { } type)
            return;
        var trigger = Activator.CreateInstance(type)!;
        type.GetProperty("Id")!.SetValue(trigger, Guid.NewGuid());
        type.GetProperty("ProjectId")!.SetValue(trigger, projectId);
        type.GetProperty("SessionId")!.SetValue(trigger, sessionId);
        type.GetProperty("TriggeredAtUtc")?.SetValue(trigger, DateTimeOffset.UtcNow);
        type.GetProperty("Reason")?.SetValue(trigger, "replay browser check");
        await host.StoreAsync(trigger);
    }
}
