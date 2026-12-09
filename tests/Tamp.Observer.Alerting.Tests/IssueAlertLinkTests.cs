using System.Net;
using Tamp.Observer.Alerting;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>Issue alerts name the Issue by its short id and carry the short link to it (TOBS-98). An Issue with no
/// number yet, or an installation with no public URL, sends the alert as before. Fast lane.</summary>
public sealed class IssueAlertLinkTests
{
    private static readonly Guid Project = Guid.Parse("3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d");
    private static readonly Uri PublicUrl = new("https://observer.example.com");

    private static AlertEvent Issue(AlertKind kind = AlertKind.NewIssue, long? shortId = 1042) =>
        new(kind, Project, Guid.NewGuid(), Guid.NewGuid(), "fp", "t", "TimeoutException", 1, 3, ShortId: shortId);

    [Fact]
    public void A_numbered_issue_is_named_by_its_short_id()
    {
        Assert.Equal("[NEW] ISS-1042 TimeoutException (count 1, version seq 3)", AlertText.Format(Issue()));
        Assert.Equal(
            "[REGRESSED] ISS-7 TimeoutException (count 1, version seq 3)",
            AlertText.Format(Issue(AlertKind.RegressedIssue, 7)));
    }

    [Fact]
    public void An_unnumbered_issue_reads_as_before_and_gets_no_link()
    {
        var alert = AlertLinks.Apply(Issue(shortId: null), PublicUrl);

        Assert.Null(alert.Link);
        Assert.Equal("[NEW] TimeoutException (count 1, version seq 3)", AlertText.Format(alert));
    }

    [Fact]
    public void The_link_is_the_short_issue_url_under_the_public_url()
    {
        var alert = AlertLinks.Apply(Issue(), PublicUrl);

        Assert.Equal($"https://observer.example.com/p/{Project}/issues/ISS-1042", alert.Link);
        Assert.Equal(
            $"[NEW] ISS-1042 TimeoutException (count 1, version seq 3) https://observer.example.com/p/{Project}/issues/ISS-1042",
            AlertText.Format(alert));
        // The headline (an email subject) leaves the link to the body.
        Assert.Equal("[NEW] ISS-1042 TimeoutException (count 1, version seq 3)", AlertText.Headline(alert));
    }

    [Theory]
    [InlineData("https://example.com/observer", "https://example.com/observer/p/")]
    [InlineData("https://example.com/observer/", "https://example.com/observer/p/")]
    [InlineData("http://example.com:8080/?x=1#top", "http://example.com:8080/p/")]
    public void The_public_url_may_carry_a_path_prefix(string publicUrl, string prefix)
    {
        var url = AlertLinks.IssueUrl(AlertLinks.ParsePublicUrl(publicUrl)!, Project, 5);
        Assert.Equal($"{prefix}{Project}/issues/ISS-5", url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("observer.example.com")]
    [InlineData("/p/relative")]
    [InlineData("ftp://example.com")]
    public void Anything_but_an_absolute_http_url_means_no_links(string? value)
    {
        Assert.Null(AlertLinks.ParsePublicUrl(value));
        Assert.Null(AlertLinks.Apply(Issue(), AlertLinks.ParsePublicUrl(value)).Link);
    }

    [Fact]
    public void Health_and_test_alerts_get_no_issue_link()
    {
        var health = AlertEvent.ForHealth(new HealthAlert("Raw bucket", "lag", "warn", "slow", DateTimeOffset.UnixEpoch, null));
        var test = new AlertEvent(AlertKind.NewIssue, Guid.Empty, Guid.Empty, Guid.Empty, "test", "Test alert", "Observer.TestAlert", 1, 0, ShortId: 1);

        Assert.Same(health, AlertLinks.Apply(health, PublicUrl));
        Assert.Same(test, AlertLinks.Apply(test, PublicUrl));
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Slack_and_telegram_messages_carry_the_short_id_and_link()
    {
        var alert = AlertLinks.Apply(Issue(), PublicUrl);
        var slackHandler = new CapturingHandler();
        var telegramHandler = new CapturingHandler();
        using var slackHttp = new HttpClient(slackHandler);
        using var telegramHttp = new HttpClient(telegramHandler);

        await new SlackChannel(slackHttp, "https://hooks.example.com/abc").SendAsync(alert);
        await new TelegramChannel(telegramHttp, "TOKEN", "chat-1").SendAsync(alert);

        foreach (var body in new[] { slackHandler.Body, telegramHandler.Body })
        {
            Assert.Contains("[NEW] ISS-1042 TimeoutException", body);
            Assert.Contains($"https://observer.example.com/p/{Project}/issues/ISS-1042", body);
        }
    }
}
