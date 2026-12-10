using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace Tamp.Observer.Browser.Tests;

/// <summary>
/// ADR 0010 in a real browser engine (TOBS-237). Headless Chromium loads the fixture page, which records itself through
/// the real recorder bundle and the real replay front door at one masking level; the check then searches every string
/// in the stored blobs (and the session's metadata as the API serves it) for each marker the page holds. Strict may
/// record none of them. Default may record exactly the markers its documented limitation leaves visible
/// (<see cref="Markers"/>), and must record those, which proves the page was really captured where it says it was.
/// Then the SPA's replay page plays the session: the player renders the recorded page and seeking moves it forward.
/// </summary>
[Trait("Category", "Browser")]
[Collection(BrowserCollection.Name)]
public sealed class ReplayMaskingBrowserTests(BrowserHost host, ITestOutputHelper output)
{
    private static readonly TimeSpan LandTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Strict_records_no_marker_and_the_replay_plays_and_seeks()
    {
        var recorded = await RecordAsync("strict");
        var hits = Report(recorded);

        var leaks = hits.Where(h => h.Hits.Count > 0).ToList();
        Assert.True(leaks.Count == 0, "Strict masking leaked:\n" + Describe(leaks));
        AssertNothingInlined(recorded);

        await AssertReplayPlaysAndSeeksAsync(recorded);
    }

    [Fact]
    public async Task Default_records_only_what_its_documented_limitation_allows_and_the_replay_plays_and_seeks()
    {
        var recorded = await RecordAsync("default");
        var hits = Report(recorded);

        var leaks = hits.Where(h => !h.Marker.VisibleAtDefault && h.Hits.Count > 0).ToList();
        Assert.True(leaks.Count == 0, "Default masking leaked what it documents as masked:\n" + Describe(leaks));
        // The positive control: what default documents as recorded is there, so the page was captured where it says.
        var missing = hits.Where(h => h.Marker.VisibleAtDefault && h.Hits.Count == 0).Select(h => $"{h.Marker.Needle} ({h.Marker.Where})").ToList();
        Assert.True(missing.Count == 0, "Default should have recorded these, so the fixture did not reach the recording:\n  "
            + string.Join("\n  ", missing));
        AssertNothingInlined(recorded);

        await AssertReplayPlaysAndSeeksAsync(recorded);
    }

    // ----- recording -----

    private sealed record Recorded(string Level, Guid ProjectId, string SessionId, IReadOnlyList<Found> Strings, string Metadata);

    /// <summary>One string in the recording: where it is and its decoded value. Property names count as strings too, and
    /// numbers are kept as their JSON text.</summary>
    private sealed record Found(string Path, string Element, string Value);

    private async Task<Recorded> RecordAsync(string level)
    {
        var project = await host.NewProjectAsync();
        await using var context = await host.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = host.BaseAddress.ToString() });
        var page = await context.NewPageAsync();
        var console = new List<string>();
        page.Console += (_, m) => console.Add($"{m.Type}: {m.Text}");
        page.PageError += (_, e) => console.Add($"pageerror: {e}");
        var inFlight = 0;
        page.Request += (_, r) => { if (r.Url.Contains("/ingest/replay", StringComparison.Ordinal)) Interlocked.Increment(ref inFlight); };
        page.RequestFinished += (_, r) => { if (r.Url.Contains("/ingest/replay", StringComparison.Ordinal)) Interlocked.Decrement(ref inFlight); };
        page.RequestFailed += (_, r) => { if (r.Url.Contains("/ingest/replay", StringComparison.Ordinal)) Interlocked.Decrement(ref inFlight); };

        await page.GotoAsync($"/fixture/masking.html?level={level}&key={project.Key}&p=QxzPageQueryValue#qxzpagefragment");
        await page.WaitForFunctionAsync("() => !!window.fixture");

        var started = await page.EvaluateAsync<JsonElement>("() => window.fixture.begin()");
        var sessionId = started.GetProperty("sessionId").GetString()!;
        var applied = started.GetProperty("level").GetString();
        Assert.True(applied == level, $"The recorder resolved {applied ?? "nothing"}, not {level}. Console:\n{string.Join("\n", console)}");
        await ReplayCapture.ArmAsync(host, project.Id, sessionId);

        await page.Locator("#input-typed").PressSequentiallyAsync(Markers.Typed);
        await page.EvaluateAsync("() => window.fixture.mutate()");

        // Chunks are delivered one at a time, oldest first, every five seconds: once the last thing the page did is
        // stored, everything before it is too. Then stop, which sends whatever is still buffered, and let it land.
        // Anything after the end marker (nothing the page placed) is searched too, as far as it lands within the settle.
        _ = await WaitForAsync(project.Id, sessionId, s => s.Any(f => f.Value == Markers.EndSentinel), console);
        await page.EvaluateAsync("() => window.fixture.stop()");
        await Task.Delay(500); // the final send's request event reaches the counter asynchronously
        var settle = DateTime.UtcNow.AddSeconds(15);
        while (Volatile.Read(ref inFlight) > 0 && DateTime.UtcNow < settle)
            await Task.Delay(100);
        var strings = await ReadAsync(project.Id, sessionId);

        // The session's metadata as the API serves it (start URL, user agent, attributes): searched like the blobs.
        using var api = ViewerClient();
        var metadata = await api.GetStringAsync($"/api/projects/{project.Id}/sessions/{sessionId}");
        output.WriteLine($"{level}: session {sessionId}, {strings.Count} strings stored. Metadata: {metadata}");
        return new Recorded(level, project.Id, sessionId, strings, metadata);
    }

    private async Task<IReadOnlyList<Found>> WaitForAsync(Guid projectId, string sessionId, Func<IReadOnlyList<Found>, bool> done, List<string> console)
    {
        var deadline = DateTime.UtcNow + LandTimeout;
        while (true)
        {
            var strings = await ReadAsync(projectId, sessionId);
            if (done(strings))
                return strings;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The recording never stored #{Markers.EndSentinel} ({strings.Count} strings stored). "
                    + $"Page console:\n{string.Join("\n", console)}");
            await Task.Delay(500);
        }
    }

    /// <summary>Every string in the session's stored chunks, decoded from JSON so no escaping can hide a marker.</summary>
    private async Task<IReadOnlyList<Found>> ReadAsync(Guid projectId, string sessionId)
    {
        var chunks = await host.Services.GetRequiredService<IReplayBlobStore>().ReadChunksAsync(projectId, sessionId);
        var found = new List<Found>();
        var index = 0;
        foreach (var chunk in chunks)
        {
            using var doc = JsonDocument.Parse(chunk);
            foreach (var e in doc.RootElement.EnumerateArray())
                Walk(e, $"$[{index++}]", "", found);
        }
        return found;
    }

    /// <summary>Collect every string under <paramref name="e"/>, with its path and the nearest recorded element
    /// (tag#id) above it, so a leak names the element it came from.</summary>
    private static void Walk(JsonElement e, string path, string element, List<Found> found)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                if (e.TryGetProperty("tagName", out var tag) && tag.ValueKind == JsonValueKind.String)
                {
                    var id = e.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object
                        && a.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? "#" + i.GetString() : "";
                    element = tag.GetString() + id;
                }
                foreach (var p in e.EnumerateObject())
                {
                    found.Add(new Found($"{path}.{p.Name} (name)", element, p.Name));
                    Walk(p.Value, $"{path}.{p.Name}", element, found);
                }
                break;
            case JsonValueKind.Array:
                var n = 0;
                foreach (var item in e.EnumerateArray())
                    Walk(item, $"{path}[{n++}]", element, found);
                break;
            case JsonValueKind.String:
                found.Add(new Found(path, element, e.GetString()!));
                break;
            case JsonValueKind.Number:
                found.Add(new Found(path, element, e.GetRawText()));
                break;
        }
    }

    // ----- what was found -----

    private sealed record MarkerHits(Marker Marker, IReadOnlyList<string> Hits);

    /// <summary>Each marker's hits (in the blobs and the metadata), written to the test output and to
    /// artifacts/replay-browser-check/&lt;level&gt;.txt as the spike's evidence.</summary>
    private IReadOnlyList<MarkerHits> Report(Recorded recorded)
    {
        var result = Markers.All.Select(m =>
        {
            var hits = recorded.Strings
                .Where(f => f.Value.Contains(m.Needle, StringComparison.Ordinal))
                .Select(f => $"blob {f.Path} in <{(f.Element == "" ? "?" : f.Element)}>: \"{Clip(f.Value, m.Needle)}\"")
                .ToList();
            if (recorded.Metadata.Contains(m.Needle, StringComparison.Ordinal))
                hits.Add($"session metadata: \"{Clip(recorded.Metadata, m.Needle)}\"");
            return new MarkerHits(m, hits);
        }).ToList();

        var text = new StringBuilder();
        text.AppendLine($"Replay masking in headless Chromium, level {recorded.Level}, session {recorded.SessionId}");
        text.AppendLine($"{recorded.Strings.Count} strings stored; capture gated by server trigger: {ReplayCapture.Gated}");
        text.AppendLine();
        foreach (var h in result)
        {
            var expected = recorded.Level == "strict" || !h.Marker.VisibleAtDefault ? "masked" : "visible";
            var got = h.Hits.Count == 0 ? "masked" : $"VISIBLE x{h.Hits.Count}";
            text.AppendLine($"{(expected == "visible" == (h.Hits.Count > 0) ? "ok  " : "FAIL")} {h.Marker.Needle,-22} expected {expected,-7} got {got,-12} {h.Marker.Where}");
            foreach (var hit in h.Hits.Take(3))
                text.AppendLine($"       {hit}");
        }
        File.WriteAllText(Path.Combine(BrowserHost.ReportDir, $"{recorded.Level}.txt"), text.ToString());
        output.WriteLine(text.ToString());
        return result;
    }

    private static string Describe(IEnumerable<MarkerHits> leaks) => string.Join("\n", leaks.Select(l =>
        $"  {l.Marker.Needle} ({l.Marker.Where}; {l.Marker.Rule}):\n    " + string.Join("\n    ", l.Hits)));

    private static string Clip(string value, string needle)
    {
        var at = value.IndexOf(needle, StringComparison.Ordinal);
        var from = Math.Max(0, at - 60);
        return value.Substring(from, Math.Min(value.Length - from, needle.Length + 120)).ReplaceLineEndings(" ");
    }

    /// <summary>Canvas recording and image inlining are off at every level: no data URL of drawn or loaded pixels, and
    /// no canvas mutation (incremental source 9), may reach a recording.</summary>
    private static void AssertNothingInlined(Recorded recorded)
    {
        var inlined = recorded.Strings.Where(f => f.Value == "rr_dataURL" || f.Value.StartsWith("data:image/", StringComparison.Ordinal)).ToList();
        Assert.True(inlined.Count == 0, "Pixels were inlined: " + string.Join("; ", inlined.Select(f => $"{f.Path} in <{f.Element}>")));
        Assert.DoesNotContain(recorded.Strings, f => f.Path.EndsWith(".data.source", StringComparison.Ordinal) && f.Value == "9");
    }

    // ----- playback -----

    private HttpClient ViewerClient()
    {
        var client = new HttpClient { BaseAddress = host.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.IdToken(BrowserHost.ViewerEmail));
        return client;
    }

    /// <summary>
    /// Open the SPA's replay page for the session as a signed-in viewer and check the player: it rebuilds the recorded
    /// page in its frame (paused at the start, before the page's last change), and seeking to the end of the track moves
    /// the playhead and brings the frame to the page's last change.
    /// </summary>
    private async Task AssertReplayPlaysAndSeeksAsync(Recorded recorded)
    {
        await using var context = await host.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = host.BaseAddress.ToString(),
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        await SignInAsync(context);
        var page = await context.NewPageAsync();
        var console = new List<string>();
        page.Console += (_, m) => console.Add($"{m.Type}: {m.Text}");
        page.PageError += (_, e) => console.Add($"pageerror: {e}");
        var shot = Path.Combine(BrowserHost.ReportDir, $"{recorded.Level}-player.png");

        try
        {
            await page.GotoAsync($"/p/{recorded.ProjectId}/replay/{recorded.SessionId}");
            var stage = page.Locator(".stage iframe");
            await stage.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            Assert.Equal(0, await page.GetByText("This recording cannot be replayed").CountAsync());

            var frame = page.FrameLocator(".stage iframe");
            await frame.Locator("#fixture-root").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 15_000 });
            Assert.Equal(0, await frame.Locator("#" + Markers.DoneSentinel).CountAsync());

            var seek = page.GetByRole(AriaRole.Slider, new PageGetByRoleOptions { Name = "Seek" });
            var before = await seek.GetAttributeAsync("aria-valuenow");
            // Click the end of the track, as a person scrubs to the end (Playwright scrolls it into view first).
            var box = await seek.BoundingBoxAsync() ?? throw new InvalidOperationException("The seek track has no box.");
            await seek.ClickAsync(new LocatorClickOptions { Position = new Position { X = box.Width - 2, Y = box.Height / 2 } });

            await frame.Locator("#" + Markers.DoneSentinel).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 15_000 });
            var after = await seek.GetAttributeAsync("aria-valuenow");
            Assert.True(int.Parse(after!) > int.Parse(before!), $"Seeking did not move the playhead ({before} s to {after} s).");

            // TOBS-240: the very end of the track shows the page's last change. Drag the playhead past the right edge, as a
            // person scrubs to the end: the seek lands on the total length, and the recording's last event (#fixture-end,
            // the last thing the page did) is applied, where a seek to exactly the total length used to leave it out.
            await DragPastEndAsync(page, seek);
            await AssertShowsEndAsync(page, frame, "seeking to the end");

            // And the natural end: seek back to three quarters of the track (before the page's last change), play to the
            // end, and the frame shows the last change while the time readout follows playback to the total length.
            box = await seek.BoundingBoxAsync() ?? throw new InvalidOperationException("The seek track has no box.");
            await seek.ClickAsync(new LocatorClickOptions { Position = new Position { X = box.Width * 0.75f, Y = box.Height / 2 } });
            await frame.Locator("#" + Markers.EndSentinel).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached, Timeout = 15_000 });
            var play = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Play", Exact = true });
            await play.ClickAsync();
            // Playing (the button reads Pause), then finished (it reads Play again).
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Pause", Exact = true })
                .WaitForAsync(new LocatorWaitForOptions { Timeout = 5_000 });
            await play.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await AssertShowsEndAsync(page, frame, "playing to the end");

            await page.ScreenshotAsync(new PageScreenshotOptions { Path = shot, FullPage = true });
            output.WriteLine($"{recorded.Level}: the player rendered the recording, seeked from {before} s to {after} s, and showed the "
                + "page's last change at the end of the track, by seeking and by playing.");
        }
        catch
        {
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = shot, FullPage = true });
            output.WriteLine($"SPA console:\n{string.Join("\n", console)}");
            throw;
        }
    }

    /// <summary>Press on the track and drag the pointer well past its right edge before releasing. The track captures the
    /// pointer, so the release still lands on it and the seek clamps to the total length.</summary>
    private static async Task DragPastEndAsync(IPage page, ILocator seek)
    {
        await seek.ScrollIntoViewIfNeededAsync();
        var box = await seek.BoundingBoxAsync() ?? throw new InvalidOperationException("The seek track has no box.");
        var y = box.Y + box.Height / 2;
        await page.Mouse.MoveAsync(box.X + box.Width / 2, y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(box.X + box.Width + 60, y, new MouseMoveOptions { Steps = 5 });
        await page.Mouse.UpAsync();
    }

    /// <summary>The frame holds the page's last change (#fixture-end) and the time readout reads the total length.</summary>
    private static async Task AssertShowsEndAsync(IPage page, IFrameLocator frame, string how)
    {
        try
        {
            await frame.Locator("#" + Markers.EndSentinel).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 10_000 });
        }
        catch (TimeoutException)
        {
            throw new Xunit.Sdk.XunitException($"After {how}, the frame does not show the page's last change (#{Markers.EndSentinel}).");
        }
        var time = page.Locator(".controls .time");
        var at = (await time.Locator("strong").TextContentAsync())?.Trim();
        var total = (await time.Locator(".muted").TextContentAsync())?.Trim().TrimStart('/').Trim();
        Assert.True(at == total, $"After {how}, the time readout reads {at}, not the total length {total}.");
    }

    /// <summary>Hand the SPA a completed login the way oidc-client-ts stores one (key oidc.user:&lt;authority&gt;:&lt;client
    /// id&gt;), so it starts signed in and sends the id token as its bearer, which the API validates for real.</summary>
    private async Task SignInAsync(IBrowserContext context)
    {
        using var anonymous = new HttpClient { BaseAddress = host.BaseAddress };
        using var config = JsonDocument.Parse(await anonymous.GetStringAsync("/config.json"));
        var authority = config.RootElement.GetProperty("oidcAuthority").GetString();
        // The SPA's own fallback when the API names no authority (frontend/src/lib/auth.ts).
        if (string.IsNullOrEmpty(authority))
            authority = "http://id.localhost:5556/dex";
        var clientId = config.RootElement.GetProperty("oidcClientId").GetString();

        var token = host.IdToken(BrowserHost.ViewerEmail);
        var user = JsonSerializer.Serialize(new
        {
            id_token = token,
            access_token = token,
            token_type = "Bearer",
            scope = "openid profile email",
            profile = new { sub = $"human-{BrowserHost.ViewerEmail}", email = BrowserHost.ViewerEmail, email_verified = true },
            expires_at = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds(),
        });
        var origin = JsonSerializer.Serialize(host.BaseAddress.GetLeftPart(UriPartial.Authority));
        await context.AddInitScriptAsync(
            $"try {{ if (location.origin === {origin}) localStorage.setItem({JsonSerializer.Serialize($"oidc.user:{authority}:{clientId}")}, "
            + $"{JsonSerializer.Serialize(user)}); }} catch {{}}");
    }
}
