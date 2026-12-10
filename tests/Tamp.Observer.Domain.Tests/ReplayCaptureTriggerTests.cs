using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// A recording flag's lifetime (TOBS-230): open until it expires, after which it starts nothing; a recording that began
/// while it was open is still admitted; and retention may delete it only once nothing can be admitted by it again.
/// </summary>
public sealed class ReplayCaptureTriggerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static ReplayCaptureTrigger Flag(DateTimeOffset expires, DateTimeOffset? started = null) => new()
    {
        ProjectId = Guid.NewGuid(),
        SessionId = Guid.NewGuid().ToString(),
        TriggeredAtUtc = expires.AddHours(-1),
        ExpiresAtUtc = expires,
        RecordingStartedAtUtc = started,
    };

    [Fact]
    public void A_flag_is_open_until_the_instant_it_expires()
    {
        Assert.True(Flag(Now.AddTicks(1)).IsOpen(Now));
        Assert.False(Flag(Now).IsOpen(Now));
        Assert.False(Flag(Now.AddMinutes(-1)).IsOpen(Now));
    }

    [Fact]
    public void A_flag_that_never_had_an_expiry_set_is_closed()
    {
        // A flag written without a lifetime would otherwise flag its session forever.
        Assert.False(new ReplayCaptureTrigger { ProjectId = Guid.NewGuid(), SessionId = "s" }.IsOpen(Now));
    }

    [Fact]
    public void The_front_door_admits_an_open_flag_and_a_recording_that_began_before_it_closed()
    {
        Assert.True(Flag(Now.AddMinutes(5)).Admits(Now));
        Assert.False(Flag(Now.AddMinutes(-5)).Admits(Now));
        Assert.True(Flag(Now.AddMinutes(-5), started: Now.AddMinutes(-30)).Admits(Now));
    }

    [Fact]
    public void The_state_is_recording_once_a_chunk_arrived_else_requested_while_open_else_expired()
    {
        Assert.Equal(ReplayCaptureState.Requested, Flag(Now.AddMinutes(5)).StateAt(Now));
        Assert.Equal(ReplayCaptureState.Expired, Flag(Now.AddMinutes(-5)).StateAt(Now));
        Assert.Equal(ReplayCaptureState.Recording, Flag(Now.AddMinutes(5), started: Now.AddMinutes(-1)).StateAt(Now));
        Assert.Equal(ReplayCaptureState.Recording, Flag(Now.AddMinutes(-5), started: Now.AddMinutes(-10)).StateAt(Now));
    }

    [Fact]
    public void A_flag_is_spent_once_closed_with_no_recording_or_with_its_replay_gone()
    {
        // Open: never spent, whatever is kept.
        Assert.False(Flag(Now.AddMinutes(5)).IsSpent(Now, replayKept: false));
        Assert.False(Flag(Now.AddMinutes(5), started: Now).IsSpent(Now, replayKept: false));
        // Closed with nothing recorded under it.
        Assert.True(Flag(Now.AddMinutes(-5)).IsSpent(Now, replayKept: false));
        Assert.True(Flag(Now.AddMinutes(-5)).IsSpent(Now, replayKept: true));
        // Closed, recording began: kept while its replay is, since the front door admits that session by it.
        Assert.False(Flag(Now.AddMinutes(-5), started: Now.AddMinutes(-30)).IsSpent(Now, replayKept: true));
        Assert.True(Flag(Now.AddMinutes(-5), started: Now.AddMinutes(-30)).IsSpent(Now, replayKept: false));
    }

    [Fact]
    public void The_document_id_is_derived_from_the_project_and_the_session()
    {
        var project = Guid.NewGuid();
        var session = Guid.NewGuid().ToString();

        var id = ReplayCaptureTrigger.IdFor(project, session);

        Assert.Equal(id, ReplayCaptureTrigger.IdFor(project, session));
        Assert.NotEqual(id, ReplayCaptureTrigger.IdFor(Guid.NewGuid(), session));
        Assert.NotEqual(id, ReplayCaptureTrigger.IdFor(project, Guid.NewGuid().ToString()));
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(8, id.Version);
    }
}
