using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>
/// The outbox delivery worker's rules (TOBS-128) over an in-memory outbox: a hung channel is cut off at the channel
/// timeout, a failed channel is retried with a capped backoff and recorded once delivery gives up, a channel that took
/// the alert is never sent it again (on a retry, or after a lost history write), and the routing matrix and the
/// enforcement gate apply on every attempt. The Postgres outbox is covered by the integration tests.
/// </summary>
public sealed class AlertDeliveryTests
{
    /// <summary>An in-memory <see cref="IAlertOutbox"/> with the Postgres one's claim and fencing semantics, minus time:
    /// a retried alert is due again at once, and <see cref="Delays"/> records the backoff asked for.</summary>
    private sealed class MemoryOutbox : IAlertOutbox
    {
        private sealed class Row
        {
            public required Guid Id { get; init; }
            public required AlertEvent Alert { get; init; }
            public int Attempts { get; set; }
            public List<ChannelDelivery> Deliveries { get; set; } = [];
            public Guid? Token { get; set; }
            public bool Completed { get; set; }
        }

        private readonly List<Row> _rows = [];

        public List<DispatchedAlert> Recorded { get; } = [];
        public List<TimeSpan> Delays { get; } = [];
        public int FailCompletions { get; set; }

        public Guid Add(AlertEvent alert)
        {
            var id = Guid.NewGuid();
            _rows.Add(new Row { Id = id, Alert = alert });
            return id;
        }

        public int Attempts(Guid id) => _rows.Single(r => r.Id == id).Attempts;
        public bool Completed(Guid id) => _rows.Single(r => r.Id == id).Completed;

        /// <summary>Lapse every claim, as the lease running out does.</summary>
        public void LapseClaims()
        {
            foreach (var r in _rows)
                r.Token = null;
        }

        public Task<ClaimedAlert?> ClaimAsync(TimeSpan lease, CancellationToken ct = default)
        {
            var row = _rows.FirstOrDefault(r => !r.Completed && r.Token is null);
            if (row is null)
                return Task.FromResult<ClaimedAlert?>(null);
            row.Token = Guid.NewGuid();
            return Task.FromResult<ClaimedAlert?>(
                new ClaimedAlert(row.Id, row.Token.Value, row.Alert, DateTimeOffset.UnixEpoch, row.Attempts, [.. row.Deliveries]));
        }

        private Row? Held(ClaimedAlert claim) =>
            _rows.SingleOrDefault(r => r.Id == claim.Id && r.Token == claim.ClaimToken && !r.Completed);

        public Task<bool> SaveProgressAsync(ClaimedAlert claim, IReadOnlyList<ChannelDelivery> deliveries, CancellationToken ct = default)
        {
            if (Held(claim) is not { } row)
                return Task.FromResult(false);
            row.Deliveries = [.. deliveries];
            return Task.FromResult(true);
        }

        public Task<bool> RetryLaterAsync(
            ClaimedAlert claim, int attempts, IReadOnlyList<ChannelDelivery> deliveries, TimeSpan delay, CancellationToken ct = default)
        {
            if (Held(claim) is not { } row)
                return Task.FromResult(false);
            row.Deliveries = [.. deliveries];
            row.Attempts = attempts;
            row.Token = null;
            Delays.Add(delay);
            return Task.FromResult(true);
        }

        public Task<bool> CompleteAsync(ClaimedAlert claim, int attempts, DispatchedAlert record, CancellationToken ct = default)
        {
            if (FailCompletions > 0)
            {
                FailCompletions--;
                throw new InvalidOperationException("the alert history is unreachable");
            }
            if (Held(claim) is not { } row)
                return Task.FromResult(false);
            row.Deliveries = [.. record.Deliveries];
            row.Attempts = attempts;
            row.Completed = true;
            row.Token = null;
            Recorded.Add(record);
            return Task.FromResult(true);
        }
    }

    private sealed class Channel(string name, bool reachback = false) : INotificationChannel
    {
        public string Name => name;
        public bool IsReachback => reachback;
        public int Sent { get; private set; }
        public int Calls { get; private set; }

        /// <summary>Fail this many sends, then succeed.</summary>
        public int FailTimes { get; set; }

        /// <summary>Never complete a send, ignoring the token.</summary>
        public bool Hangs { get; set; }

        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            Calls++;
            if (Hangs)
                return new TaskCompletionSource().Task;
            if (FailTimes > 0)
            {
                FailTimes--;
                throw new HttpRequestException("502 (Bad Gateway)");
            }
            Sent++;
            return Task.CompletedTask;
        }
    }

    private static readonly AlertEvent Alert =
        new(AlertKind.NewIssue, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fp", "Boom", "BoomException", 1, 1);

    private static AlertDelivery Delivery(
        MemoryOutbox outbox, IReadOnlyList<INotificationChannel> channels, AlertDeliveryOptions? options = null,
        IReadOnlyDictionary<AlertKind, IReadOnlySet<string>>? routing = null, EnforcementMode mode = EnforcementMode.Advisory) =>
        new(outbox, _ => Task.FromResult(new AlertChannelSet(channels, routing, new EnforcementGate(mode))),
            options ?? new AlertDeliveryOptions(), NullLogger.Instance);

    [Fact]
    public async Task A_hung_channel_is_cut_off_at_the_timeout_and_the_others_still_send()
    {
        var outbox = new MemoryOutbox();
        outbox.Add(Alert);
        var smtp = new Channel("smtp") { Hangs = true };
        var slack = new Channel("slack");
        var delivery = Delivery(outbox, [smtp, slack], new() { ChannelTimeout = TimeSpan.FromMilliseconds(200), MaxAttempts = 1 });

        var clock = Stopwatch.StartNew();
        Assert.Equal(1, await delivery.DeliverDueAsync());
        Assert.InRange(clock.Elapsed, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(5));

        var record = Assert.Single(outbox.Recorded);
        Assert.Equal(
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Failed, AlertDelivery.GaveUp("Timed out after 0.2 s.", 1)),
                new ChannelDelivery("slack", DeliveryOutcome.Sent),
            ],
            record.Deliveries);
        Assert.Equal(1, slack.Sent);
    }

    [Fact]
    public async Task A_failed_channel_is_retried_and_a_channel_that_took_the_alert_is_not_sent_it_again()
    {
        var outbox = new MemoryOutbox();
        var id = outbox.Add(Alert);
        var smtp = new Channel("smtp");
        var slack = new Channel("slack") { FailTimes = 2 };
        var delivery = Delivery(outbox, [smtp, slack]);

        Assert.True(await delivery.DeliverNextAsync());
        Assert.Empty(outbox.Recorded);
        Assert.Equal(1, outbox.Attempts(id));
        await delivery.DeliverNextAsync();
        Assert.Empty(outbox.Recorded);
        await delivery.DeliverNextAsync();

        var record = Assert.Single(outbox.Recorded);
        Assert.Equal([new ChannelDelivery("smtp", DeliveryOutcome.Sent), new ChannelDelivery("slack", DeliveryOutcome.Sent)], record.Deliveries);
        Assert.Equal((1, 1, 3), (smtp.Sent, slack.Sent, slack.Calls));
        Assert.Equal(3, outbox.Attempts(id));
        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)], outbox.Delays);
        Assert.False(await delivery.DeliverNextAsync()); // nothing left
    }

    [Fact]
    public async Task Delivery_gives_up_after_the_last_attempt_and_records_the_failure()
    {
        var outbox = new MemoryOutbox();
        var id = outbox.Add(Alert);
        var smtp = new Channel("smtp") { FailTimes = int.MaxValue };
        var delivery = Delivery(outbox, [smtp], new() { MaxAttempts = 3 });

        Assert.Equal(3, await delivery.DeliverDueAsync());

        var record = Assert.Single(outbox.Recorded);
        Assert.Equal(
            [new ChannelDelivery("smtp", DeliveryOutcome.Failed, "502 (Bad Gateway) (gave up after 3 attempts)")],
            record.Deliveries);
        Assert.Equal(3, smtp.Calls);
        Assert.True(outbox.Completed(id));
        Assert.Equal(3, outbox.Attempts(id));
    }

    [Fact]
    public async Task A_lost_history_write_is_retried_without_sending_again()
    {
        var outbox = new MemoryOutbox { FailCompletions = 1 };
        outbox.Add(Alert);
        var smtp = new Channel("smtp");
        var delivery = Delivery(outbox, [smtp]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => delivery.DeliverNextAsync());
        Assert.Empty(outbox.Recorded);
        outbox.LapseClaims(); // the claim runs out; another pass takes it

        Assert.True(await delivery.DeliverNextAsync());
        Assert.Equal(1, smtp.Sent);
        Assert.Equal([new ChannelDelivery("smtp", DeliveryOutcome.Sent)], Assert.Single(outbox.Recorded).Deliveries);
    }

    [Fact]
    public async Task A_worker_whose_claim_lapsed_cannot_record_the_alert()
    {
        var outbox = new MemoryOutbox();
        outbox.Add(Alert);
        var claim = await outbox.ClaimAsync(TimeSpan.FromMinutes(1));
        outbox.LapseClaims();
        var taken = await outbox.ClaimAsync(TimeSpan.FromMinutes(1));

        Assert.NotNull(claim);
        Assert.NotNull(taken);
        Assert.False(await outbox.CompleteAsync(claim, 1, new DispatchedAlert(Alert, DateTimeOffset.UnixEpoch, [])));
        Assert.True(await outbox.CompleteAsync(taken, 1, new DispatchedAlert(Alert, DateTimeOffset.UnixEpoch, [])));
        Assert.Single(outbox.Recorded);
    }

    [Fact]
    public async Task Routing_and_the_enforcement_gate_apply_and_are_not_retried()
    {
        var outbox = new MemoryOutbox();
        outbox.Add(Alert);
        var smtp = new Channel("smtp");
        var slack = new Channel("slack", reachback: true);
        var telegram = new Channel("telegram", reachback: true);
        var routing = new Dictionary<AlertKind, IReadOnlySet<string>> { [AlertKind.NewIssue] = new HashSet<string> { "smtp", "slack" } };
        var delivery = Delivery(outbox, [smtp, slack, telegram], routing: routing, mode: EnforcementMode.Enforcing);

        Assert.Equal(1, await delivery.DeliverDueAsync());

        Assert.Equal(
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Sent),
                new ChannelDelivery("slack", DeliveryOutcome.Skipped, "Reachback channel refused under Enforcing mode."),
                new ChannelDelivery("telegram", DeliveryOutcome.NotRouted, AlertDispatcher.NotRoutedReason),
            ],
            Assert.Single(outbox.Recorded).Deliveries);
        Assert.Equal((0, 0), (slack.Calls, telegram.Calls));
        Assert.Empty(outbox.Delays);
    }

    [Fact]
    public async Task A_channel_settings_read_failure_retries_without_counting_an_attempt()
    {
        var outbox = new MemoryOutbox();
        var id = outbox.Add(Alert);
        var delivery = new AlertDelivery(outbox, _ => throw new InvalidOperationException("db down"), new AlertDeliveryOptions(), NullLogger.Instance);

        Assert.True(await delivery.DeliverNextAsync());
        Assert.Equal(0, outbox.Attempts(id));
        Assert.Single(outbox.Delays);
        Assert.Empty(outbox.Recorded);
    }

    [Fact]
    public async Task Issue_alerts_get_the_issue_link_when_the_public_url_is_known()
    {
        var outbox = new MemoryOutbox();
        outbox.Add(Alert with { ShortId = 7 });
        var seen = new List<AlertEvent>();
        var capture = new CapturingChannel(seen);
        var delivery = new AlertDelivery(outbox,
            _ => Task.FromResult(new AlertChannelSet([capture], null, new EnforcementGate(EnforcementMode.Advisory))),
            new AlertDeliveryOptions(), NullLogger.Instance, new Uri("https://observer.example.com/"));

        await delivery.DeliverDueAsync();

        Assert.Equal($"https://observer.example.com/p/{Alert.ProjectId}/issues/ISS-7", Assert.Single(seen).Link);
        Assert.Equal(Assert.Single(seen).Link, Assert.Single(outbox.Recorded).Alert.Link);
    }

    private sealed class CapturingChannel(List<AlertEvent> seen) : INotificationChannel
    {
        public string Name => "slack";
        public bool IsReachback => false;

        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            seen.Add(alert);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void The_backoff_doubles_from_the_base_and_stops_at_the_cap()
    {
        var o = new AlertDeliveryOptions { RetryBase = TimeSpan.FromSeconds(10), RetryMax = TimeSpan.FromSeconds(60) };
        Assert.Equal(
            [10, 20, 40, 60, 60],
            Enumerable.Range(1, 5).Select(a => (int)o.Backoff(a).TotalSeconds));
        Assert.Equal(TimeSpan.FromSeconds(60), o.Backoff(500));
    }

    [Fact]
    public void Options_read_the_settings_and_fall_back_on_missing_or_invalid_values()
    {
        var set = AlertDeliveryOptions.From(key => key switch
        {
            AlertDeliveryOptions.ChannelTimeoutKey => "3",
            AlertDeliveryOptions.MaxAttemptsKey => "8",
            AlertDeliveryOptions.RetryBaseKey => "2.5",
            AlertDeliveryOptions.RetryMaxKey => "120",
            _ => null,
        });
        Assert.Equal(
            (TimeSpan.FromSeconds(3), 8, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(120)),
            (set.ChannelTimeout, set.MaxAttempts, set.RetryBase, set.RetryMax));
        // Every channel timing out still fits in the lease, with room to save.
        Assert.True(set.EffectiveLease > set.ChannelTimeout * 3);

        var bad = AlertDeliveryOptions.From(key => key == AlertDeliveryOptions.RetryMaxKey ? "1" : "nope");
        Assert.Equal(
            (AlertDeliveryOptions.DefaultChannelTimeout, AlertDeliveryOptions.DefaultMaxAttempts, AlertDeliveryOptions.DefaultRetryBase),
            (bad.ChannelTimeout, bad.MaxAttempts, bad.RetryBase));
        Assert.Equal(bad.RetryBase, bad.RetryMax); // a cap below the base is raised to it
        Assert.Equal(AlertDeliveryOptions.DefaultMaxAttempts, AlertDeliveryOptions.From(_ => "0").MaxAttempts);
    }

    [Fact]
    public void Intent_ids_are_stable_for_the_same_cause_and_distinct_otherwise()
    {
        var project = Guid.NewGuid();
        var a = AlertIntentIds.ForIssue("r1", AlertKind.NewIssue, project, "fp");
        Assert.Equal(a, AlertIntentIds.ForIssue("r1", AlertKind.NewIssue, project, "fp"));
        Assert.NotEqual(a, AlertIntentIds.ForIssue("r2", AlertKind.NewIssue, project, "fp"));
        Assert.NotEqual(a, AlertIntentIds.ForIssue("r1", AlertKind.RegressedIssue, project, "fp"));
        Assert.NotEqual(a, AlertIntentIds.ForIssue("r1", AlertKind.NewIssue, project, "fp2"));
        Assert.NotEqual(AlertIntentIds.ForIssue(null, AlertKind.NewIssue, project, "fp"), AlertIntentIds.ForIssue(null, AlertKind.NewIssue, project, "fp"));

        Assert.Equal(AlertIntentIds.ForHealth(4, resolved: false), AlertIntentIds.ForHealth(4, resolved: false));
        Assert.NotEqual(AlertIntentIds.ForHealth(4, resolved: false), AlertIntentIds.ForHealth(4, resolved: true));
    }

    [Fact]
    public void A_give_up_reason_stays_within_the_reason_cap()
    {
        var reason = AlertDelivery.GaveUp(new string('x', 600), 5);
        Assert.Equal(AlertDispatcher.MaxReasonLength, reason.Length);
        Assert.EndsWith("... (gave up after 5 attempts)", reason, StringComparison.Ordinal);
        Assert.Equal("Failed. (gave up after 1 attempt)", AlertDelivery.GaveUp(null, 1));
    }
}
