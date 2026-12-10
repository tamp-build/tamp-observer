using Microsoft.AspNetCore.Http;

namespace Tamp.Observer.Api;

/// <summary>
/// The Content-Security-Policy the API sends with the SPA it serves from wwwroot (TOBS-218): the index page, its
/// client-side routes (the index.html fallback) and its static assets. API, ingest, OpenAPI, health and runtime-config
/// responses are left alone; they are JSON for clients, not documents a browser renders.
///
/// The policy is as strict as the app allows:
/// <list type="bullet">
/// <item><c>script-src 'self'</c> with no <c>'unsafe-inline'</c>, <c>'unsafe-eval'</c> or <c>'wasm-unsafe-eval'</c>:
/// the built index.html has no inline script (FrontendBundleCheck holds it to that), and without
/// <c>'wasm-unsafe-eval'</c> the browser refuses to compile WebAssembly at all, which backs ADR 0014.</item>
/// <item><c>style-src 'self' 'unsafe-inline'</c>: the replay player rebuilds a recorded page inside an about:blank
/// iframe, which inherits this policy, and that page is recorded <c>style</c> attributes and <c>&lt;style&gt;</c>
/// elements holding the recorded stylesheets' text. Their content is whatever the recorded app had, so neither a hash
/// nor a nonce can cover them; without inline styles every replay renders unstyled. The SPA's own CSS is an external
/// file. Inline styles cannot run code, so this does not weaken the script policy.</item>
/// <item><c>img-src</c> and <c>font-src</c> add <c>data:</c>: strict replay masking rewrites every CSS URL to an
/// empty data URI (TOBS-108), which the replay frame then loads.</item>
/// <item><c>connect-src 'self'</c> plus the origin of <c>OBSERVER_OIDC_AUTHORITY</c> (the SPA fetches the IdP's
/// discovery document and token endpoint from the browser) and any origins in
/// <see cref="ConnectOriginsKey"/>.</item>
/// <item><c>frame-src 'none'</c>: the replay frame is about:blank, which is not fetched and so not subject to it, and
/// the app frames nothing else. <c>frame-ancestors 'none'</c>: nothing embeds the app.</item>
/// </list>
/// Images, fonts, media and stylesheets of a page recorded below strict masking stay on the recorded app's origin, so a
/// replay of it shows them only when that origin is listed in <see cref="ReplayOriginsKey"/>; by default the viewer
/// fetches nothing from a recorded app.
/// </summary>
public sealed class SpaContentSecurityPolicy
{
    /// <summary>Extra origins the SPA may call (fetch/XHR): an API or IdP endpoint on another origin.</summary>
    public const string ConnectOriginsKey = "OBSERVER_CSP_CONNECT_ORIGINS";

    /// <summary>Origins a replay may load a recorded page's images, fonts, media and stylesheets from.</summary>
    public const string ReplayOriginsKey = "OBSERVER_CSP_REPLAY_ORIGINS";

    public const string HeaderName = "Content-Security-Policy";

    /// <summary>Paths outside the SPA: the API's own prefixes plus the anonymous health and runtime-config routes.</summary>
    private static readonly string[] NotSpaPaths = [.. UnmatchedPaths.Prefixes, "/health", "/config.json"];

    /// <summary>The header value.</summary>
    public string Value { get; }

    private SpaContentSecurityPolicy(string value) => Value = value;

    /// <summary>
    /// Builds the policy from the OIDC authority the API validates tokens against and the two origin settings read
    /// through <paramref name="setting"/>. An authority that is not an absolute http(s) URL adds nothing (the bearer
    /// scheme cannot use it either).
    /// </summary>
    /// <exception cref="FormatException">An origin setting holds something that is not an http(s) origin
    /// (or ws(s) for connect origins).</exception>
    public static SpaContentSecurityPolicy From(string? oidcAuthority, Func<string, string?> setting)
    {
        var connect = new List<string> { "'self'" };
        if (Origin(oidcAuthority, WebSchemes) is { } idp)
            connect.Add(idp);
        connect.AddRange(Origins(ConnectOriginsKey, setting(ConnectOriginsKey), ConnectSchemes));
        var replay = Origins(ReplayOriginsKey, setting(ReplayOriginsKey), WebSchemes);

        string[] directives =
        [
            "default-src 'self'",
            "script-src 'self'",
            Directive("style-src", ["'self'", "'unsafe-inline'", .. replay]),
            Directive("img-src", ["'self'", "data:", .. replay]),
            Directive("font-src", ["'self'", "data:", .. replay]),
            Directive("media-src", ["'self'", .. replay]),
            Directive("connect-src", connect),
            "frame-src 'none'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            "frame-ancestors 'none'",
        ];
        return new SpaContentSecurityPolicy(string.Join("; ", directives));
    }

    /// <summary>Whether a response to <paramref name="path"/> is the SPA's (and so carries the policy).</summary>
    public static bool Covers(PathString path) =>
        !NotSpaPaths.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sets the header on every SPA response. Runs ahead of the static files and the index.html fallback.</summary>
    public Task Middleware(HttpContext http, RequestDelegate next)
    {
        if (Covers(http.Request.Path))
            http.Response.Headers[HeaderName] = Value;
        return next(http);
    }

    private static readonly string[] WebSchemes = ["http", "https"];
    private static readonly string[] ConnectSchemes = ["http", "https", "ws", "wss"];

    private static string Directive(string name, IEnumerable<string> sources) =>
        name + " " + string.Join(" ", sources.Distinct(StringComparer.Ordinal));

    /// <summary>The origins in a setting, separated by spaces or commas. Each must be an absolute URL with one of the
    /// allowed schemes; a path, query or fragment is dropped, since CSP is applied here per origin.</summary>
    internal static IReadOnlyList<string> Origins(string key, string? value, string[] schemes)
    {
        if (string.IsNullOrWhiteSpace(value))
            return [];
        var origins = new List<string>();
        foreach (var item in value.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            origins.Add(Origin(item, schemes) ?? throw new FormatException(
                $"{key}: '{item}' is not an origin. List absolute {string.Join(" or ", schemes)} URLs such as "
                + $"{schemes[^1]}://host.example:8443, separated by spaces or commas."));
        return origins;
    }

    /// <summary>The origin of an absolute URL (scheme, host and any non-default port, lowercased), or null.</summary>
    internal static string? Origin(string? url, string[] schemes)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || !schemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo))
            return null;
        return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
    }
}
