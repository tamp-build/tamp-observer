using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>The replay retention selection rules (TOBS-126): what is past the window, and which blobs are orphans.
/// Fast lane: no database.</summary>
public sealed class ReplayRetentionSelectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = ReplayRetention.Cutoff(Now, TimeSpan.FromDays(30));

    [Fact]
    public void The_cutoff_is_the_window_back_from_now_in_utc()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero), Cutoff);
        var local = ReplayRetention.Cutoff(Now.ToOffset(TimeSpan.FromHours(5)), TimeSpan.FromDays(30));
        Assert.Equal((Cutoff, TimeSpan.Zero), (local, local.Offset));
    }

    [Fact]
    public void A_session_is_past_the_window_only_when_its_last_chunk_arrived_before_the_cutoff()
    {
        Assert.True(ReplayRetention.IsExpired(Cutoff.AddTicks(-1), Cutoff));
        Assert.False(ReplayRetention.IsExpired(Cutoff, Cutoff));
        // Started long before the window but still receiving: judged by its last chunk, so kept.
        Assert.False(ReplayRetention.IsExpired(Now.AddMinutes(-1), Cutoff));
    }

    [Fact]
    public void An_orphan_is_an_old_blob_with_no_session_metadata()
    {
        var project = Guid.NewGuid();
        var old = new ReplayBlobSession(project, "old-orphan", Cutoff.AddDays(-1));
        var recent = new ReplayBlobSession(project, "recent-no-metadata", Cutoff.AddMinutes(1)); // metadata still being recorded
        var listed = new ReplayBlobSession(project, "old-with-metadata", Cutoff.AddDays(-1));
        var otherProject = new ReplayBlobSession(Guid.NewGuid(), "old-with-metadata", Cutoff.AddDays(-1));
        var withMetadata = new HashSet<(Guid, string)> { (project, "old-with-metadata") };

        var orphans = ReplayRetention.Orphans([old, recent, listed, otherProject], withMetadata, Cutoff);

        // The same session id under another project is a different session: its metadata does not cover this blob.
        Assert.Equal([old, otherProject], orphans);
    }
}
