using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// The WebAssembly side of the correlation (ADR 0010 section 4): the session id is read from the browser module and
/// sent as <c>X-Tamp-Session-Id</c> on HttpClient calls; with no session (or no browser) nothing is added.
/// </summary>
public sealed class SessionHandlerTests
{
    private const string Session = "6f1c2a0e-1111-4c4c-9a9a-0123456789ab";

    private static TampObserverSession SessionOver(IJSRuntime? js)
    {
        var services = new ServiceCollection();
        if (js is not null)
            services.AddSingleton(js);
        return new TampObserverSession(services.BuildServiceProvider());
    }

    private static async Task<HttpRequestMessage> SendAsync(TampObserverSession session, Action<HttpRequestMessage>? prepare = null)
    {
        var inner = new RecordingHandler();
        using var client = new HttpClient(new TampObserverSessionHandler(session) { InnerHandler = inner });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example/orders");
        prepare?.Invoke(request);
        using var response = await client.SendAsync(request);
        return Assert.Single(inner.Requests);
    }

    [Fact]
    public async Task The_session_id_goes_out_in_the_header()
    {
        var js = new FakeJsRuntime { Respond = (_, _) => Session };

        var request = await SendAsync(SessionOver(js));

        Assert.Equal(Session, Assert.Single(request.Headers.GetValues("X-Tamp-Session-Id")));
        Assert.Equal("TampObserver.sessionId", Assert.Single(js.Calls).Identifier);
    }

    [Fact]
    public async Task A_header_already_set_is_kept()
    {
        var js = new FakeJsRuntime { Respond = (_, _) => Session };

        var request = await SendAsync(SessionOver(js), r => r.Headers.Add("X-Tamp-Session-Id", "caller-chosen-id"));

        Assert.Equal("caller-chosen-id", Assert.Single(request.Headers.GetValues("X-Tamp-Session-Id")));
        Assert.Empty(js.Calls);
    }

    [Fact]
    public async Task No_session_running_adds_nothing()
    {
        var request = await SendAsync(SessionOver(new FakeJsRuntime { Respond = (_, _) => null }));

        Assert.False(request.Headers.Contains("X-Tamp-Session-Id"));
    }

    [Fact]
    public async Task No_js_runtime_adds_nothing()
    {
        var request = await SendAsync(SessionOver(null));

        Assert.False(request.Headers.Contains("X-Tamp-Session-Id"));
    }

    [Theory]
    [InlineData("js")]
    [InlineData("disconnected")]
    [InlineData("prerendering")]
    public async Task A_failing_interop_call_adds_nothing(string failure)
    {
        var js = new FakeJsRuntime
        {
            Respond = (_, _) => throw failure switch
            {
                "js" => new JSException("TampObserver is not defined"),
                "disconnected" => new JSDisconnectedException("gone"),
                _ => new InvalidOperationException("JavaScript interop calls cannot be issued at this time."),
            },
        };

        var request = await SendAsync(SessionOver(js));

        Assert.False(request.Headers.Contains("X-Tamp-Session-Id"));
    }

    [Fact]
    public async Task A_malformed_id_from_the_browser_is_not_sent()
    {
        var request = await SendAsync(SessionOver(new FakeJsRuntime { Respond = (_, _) => "bad id; with spaces" }));

        Assert.False(request.Headers.Contains("X-Tamp-Session-Id"));
    }

    [Fact]
    public async Task The_session_id_is_read_once_then_kept()
    {
        var js = new FakeJsRuntime { Respond = (_, _) => Session };
        var session = SessionOver(js);

        Assert.Equal(Session, await session.GetSessionIdAsync());
        Assert.Equal(Session, await session.GetSessionIdAsync());
        Assert.Single(js.Calls);
    }

    [Fact]
    public async Task An_absent_session_is_asked_again_later()
    {
        string? answer = null;
        var js = new FakeJsRuntime { Respond = (_, _) => answer };
        var session = SessionOver(js);

        Assert.Null(await session.GetSessionIdAsync());
        answer = Session;
        Assert.Equal(Session, await session.GetSessionIdAsync());
        Assert.Equal(2, js.Calls.Count);
    }

    [Fact]
    public async Task An_async_only_runtime_is_asked_asynchronously()
    {
        var inner = new FakeJsRuntime { Respond = (_, _) => Session };

        Assert.Equal(Session, await SessionOver(new AsyncOnlyJsRuntime(inner)).GetSessionIdAsync());
        Assert.Equal("TampObserver.sessionId", Assert.Single(inner.Calls).Identifier);
    }

    [Fact]
    public async Task A_remembered_id_spares_the_interop_call()
    {
        var js = new FakeJsRuntime { Respond = (_, _) => throw new JSException("not called") };
        var session = SessionOver(js);

        session.Remember("not valid");
        session.Remember(Session);

        Assert.Equal(Session, await session.GetSessionIdAsync());
        Assert.Empty(js.Calls);
    }
}
