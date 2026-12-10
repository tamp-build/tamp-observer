# Tamp.Observer.Connector.Blazor

The tamp-observer connector for Blazor: the browser archetype. It adds, in either render mode (Interactive Server or
WebAssembly, and static SSR pages):

- **Session replay**: the same rrweb recorder the tamp-observer UI records itself with. The DOM is captured as a
  structured event log, masked in the browser before anything is sent (see "Privacy and masking levels"), and
  console and network breadcrumbs (method, path, status, duration; never bodies, headers or query strings) are
  interleaved. The replay is buffered in the browser's memory and sent only when tamp-observer triggers the session
  and your app consents (see "Replay consent"); by default nothing is sent.
- **Error capture**: uncaught script errors, failed resource loads and unhandled promise rejections, plus, in
  WebAssembly, .NET exceptions logged at Error or above (which never reach `window.onerror`). Messages and stacks are
  scrubbed of secret-shaped values, emails and query strings.
- **Session correlation**: one opaque session id per browser tab, carried to your server so its spans and logs are
  stamped `tamp.session.id`. In tamp-observer a server error then links to the exact replay of the session that hit
  it.

Replay and errors go to the tamp-observer session front door (`POST /ingest/replay` and `POST /ingest/client`).
Browser errors are filed under your app's service, version and environment once the server side has reported them
(see "Where browser errors land").
Server-side telemetry is not this package's job: the ASP.NET Core connector
(`Tamp.Observer.Connector.AspNetCore`) exports it over OTLP and does
the server half of the correlation.

## Install

```sh
dotnet add package Tamp.Observer.Connector.Blazor
```

In a Blazor Web App, add it to the server project, and also to the client project if any component runs in
WebAssembly. A standalone WebAssembly app only has the one project.

## Blazor Web App (Interactive Server, Interactive WebAssembly, Auto)

Server `Program.cs`:

```csharp
using Tamp.Observer.Connector.AspNetCore;
using Tamp.Observer.Connector.Blazor;

var builder = WebApplication.CreateBuilder(args);

// Server telemetry over OTLP, plus the server half of the session correlation (on by default).
builder.AddTampObserver(o =>
{
    o.ProjectKey = "my-project";
    o.CollectorEndpoint = "https://collector:4317";
    o.ServiceName = "shop-web";
});

// The browser half: replay, browser errors and the session id.
builder.AddTampObserverBlazor(o =>
{
    o.ProjectKey = "my-project";
    o.IngestEndpoint = "/observer";                      // same-origin path proxied to the tamp-observer API, see "Ingest endpoint" below
    o.ServiceName = "shop-web";                          // optional; must already exist, see "Where browser errors land"
    o.ServiceVersion = "1.4.2";
    o.DeploymentEnvironment = "production";
});
```

`Components/App.razor`, in the `<head>`:

```razor
<head>
    ...
    <TampObserverCapture />
    <HeadOutlet @rendermode="InteractiveServer" />
</head>
```

with `@using Tamp.Observer.Connector.Blazor` in `_Imports.razor`. That is all. The component renders the connector's
configuration into the page, and the package's JS initializer (`Tamp.Observer.Connector.Blazor.lib.module.js`,
loaded by Blazor automatically) starts capture from it **before Blazor starts**. The order matters: the session
cookie is set before the browser opens the Interactive Server circuit or makes its first WebAssembly `HttpClient`
call, so those requests already carry the session.

If components run in WebAssembly, register the connector in the client project too (see the next section), so the
.NET exception forwarding and the `HttpClient` header are available there.

## Standalone Blazor WebAssembly

Client `Program.cs`:

```csharp
using Tamp.Observer.Connector.Blazor;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

builder.Services.AddTampObserverBlazor(builder.Configuration, o =>
{
    o.ProjectKey = "my-project";
    o.IngestEndpoint = "/observer";
});

// Send the session id on calls to your API (see "How the session id travels").
builder.Services.AddHttpClient("api", c => c.BaseAddress = new Uri("https://api.example.com/"))
    .AddTampObserverSession();
builder.Services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>().CreateClient("api"));

await builder.Build().RunAsync();
```

`App.razor`:

```razor
<TampObserverCapture />
<Router AppAssembly="@typeof(App).Assembly">
    ...
</Router>
```

There is no prerendered page here, so the component starts capture through JS interop after its first render
instead. Anything before that (the runtime download) is not recorded.

## How the session id travels

The browser module mints the id (a UUID) once per tab and keeps it in `sessionStorage`, so a full page load in the
same tab continues the same session. It then sends it two ways:

| Carrier | Set by | Reaches | Read by |
|---|---|---|---|
| Cookie `tamp_session_id` (session cookie, `Path=/`, `SameSite=Lax`, `Secure` over https) | the browser module, at start and whenever the tab regains focus | every same-origin request: page loads, enhanced navigation, the Blazor Server circuit's connection, WebAssembly `HttpClient` calls to the same origin | the ASP.NET Core connector |
| Header `X-Tamp-Session-Id` | `TampObserverSessionHandler`, on clients registered with `.AddTampObserverSession()` | the API those clients call, on any origin | the ASP.NET Core connector (the header wins over the cookie) |

On the server, the ASP.NET Core connector (`CaptureSessionId`, on by default) stamps `tamp.session.id` on the request
span and on every span and log record written while the request runs.

**Interactive Server.** The circuit's connection request carried the cookie when it connected, and the circuit's
work (event handlers, rendering, the logging of an unhandled circuit exception) runs in that request's async flow, so
the spans and logs it produces inherit the session with no code in your components. Telemetry produced outside that
flow, such as a background service the circuit merely signals, does not.

**WebAssembly.** `HttpClient` runs in the browser. Same-origin calls carry the cookie with no setup. For an API on
another origin, add `.AddTampObserverSession()` to its client; that API's CORS policy must allow the
`X-Tamp-Session-Id` header. To stamp the id on something of your own, inject `TampObserverSession` and call
`GetSessionIdAsync()`.

Limits worth knowing: the cookie is per site, not per tab, so with two tabs open a cookie-only request carries the id of
the tab that last had focus (the header is exact). On the server, `TampObserverSession` answers only inside a
circuit's interactive scope, not during prerendering or in an `IHttpClientFactory` handler scope.

## Options

Every option is optional in code; the environment (or, in WebAssembly, `wwwroot/appsettings.json` through
`builder.Configuration`) fills what is unset, and a value set in code always wins.

| Option | Meaning | Fallback | Default |
|---|---|---|---|
| `ProjectKey` | The project key the front door authenticates (`tamp.project.key`). It is sent to the browser; it is not a secret. | `tamp.project.key` in `OTEL_RESOURCE_ATTRIBUTES` | none (connector off) |
| `IngestEndpoint` | Base URL of the tamp-observer API serving the session front door. | `TAMP_OBSERVER_INGEST_ENDPOINT` | none (connector off) |
| `ServiceName` | `service.name` the browser's errors are filed under, if the project already has that service. | `OTEL_SERVICE_NAME`, then `service.name` in `OTEL_RESOURCE_ATTRIBUTES` | none (the observer's default web service) |
| `ServiceVersion` | `service.version` stated on each session, and on each browser error if that service already has the version. | `service.version` in `OTEL_RESOURCE_ATTRIBUTES` | none |
| `DeploymentEnvironment` | `deployment.environment` stated on each session, and on each browser error if the project already has the environment. | `deployment.environment` or `deployment.environment.name` in `OTEL_RESOURCE_ATTRIBUTES` | none (the observer's own environment) |
| `CaptureReplay` | Record a session replay (buffered in memory; sent only when triggered and consented, see "Replay consent"). | none | `true` |
| `ReplayConsent` | How your app consents to sending a triggered session: `ReplayConsentMode.Callback` asks the handler you register in the browser; `PreApproved` is your app's policy saying yes to every triggered session. | none | `Callback` (with no handler registered, nothing is sent) |
| `MaskingLevel` | How much of the page the replay masks in the browser: `ReplayMaskingLevel.Strict`, `Default` or `Inputs` (see "Privacy and masking levels"). A minimum: the project's enforcement can raise it, never lower it. | none | `Default` |
| `CaptureErrors` | Capture browser errors, and .NET exceptions in WebAssembly. | none | `true` |

Registration overloads: `builder.AddTampObserverBlazor(configure?)` on an `IHostApplicationBuilder` reads
`builder.Configuration`; `services.AddTampObserverBlazor(configuration, configure?)` reads the configuration you
pass (in WebAssembly, `builder.Configuration`); `services.AddTampObserverBlazor(configure?)` reads the process
environment.

### Where browser errors land

Each batch of browser errors states the app's `ServiceName`, `ServiceVersion` and `DeploymentEnvironment`, and the
front door's client relay files the errors under them as OTLP logs. **The browser can only attribute errors to a
service, environment and version the server side has already reported.** The project key is public (every visitor's
browser holds it), so the relay never lets it create anything: a stated service or environment is used only when the
project already has one by that name, which happens when your server's OTLP telemetry (the ASP.NET Core connector,
for example) has reported it, and a stated version only when that service already has it. Otherwise the errors are
filed under the observer's default web service and environment, with no version.

That makes the default the useful one. `ServiceName` falls back the same way the ASP.NET Core connector's does, so
the browser's errors share the service your server already reports, in the environment and version it already
reports. If you set a separate name such as `shop-web`, that service has to exist in the project first (something on
the server side must report under it), or the browser's errors fall back to the default.

The values must also be short and plain: letters, digits and `. _ - / : @` for the service name, up to 128
characters; the version and environment follow the same rule as the replay session's labels, up to 64 characters. A
value that is malformed or unknown is not an error. It is ignored, so it can never cost you the errors themselves.

WebAssembly .NET exceptions carry their full type name as `exception.type` (the spelling the ASP.NET Core connector
uses on the server; a generic type is reduced to its open generic name, e.g. `App.Failure`1`), and tamp-observer
groups errors into Issues by `exception.type` within a service. So the same .NET exception class thrown in
WebAssembly and on the server, under one service, is one Issue. JavaScript errors (script errors, failed resource
loads, unhandled rejections) send no type: JavaScript error names are too coarse to group by (nearly everything is a
`TypeError` or an `Error`), so they group by their message, with numbers and ids normalized away.

### Off when unconfigured

With no project key or no ingest endpoint, the connector is a silent no-op: `<TampObserverCapture />` renders
nothing, the JS initializer finds no configuration and starts nothing, no cookie is written and nothing is sent. It
is safe to leave the component in place and switch the connector on by configuration.

### Ingest endpoint

`IngestEndpoint` must be on your app's own origin: a path (e.g. `/observer`) that your reverse proxy forwards to the
tamp-observer API, or an absolute URL with the same scheme, host and port as the app. The browser posts to
`{IngestEndpoint}/ingest/replay` and `{IngestEndpoint}/ingest/client` with an `X-Tamp-Project-Key` header and a JSON
body, and reads `{IngestEndpoint}/ingest/replay/policy` the same way before recording and, while it buffers, every 5
seconds with `?session=<id>` (see "Replay consent").

**A cross-origin endpoint does not work today.** Those requests carry a custom header, so the browser sends a CORS
preflight first, and the tamp-observer API does not answer CORS: the browser blocks every request and nothing is
recorded. Cross-origin browser ingest is a proposed design (ADR 0025), not yet built. Keep the endpoint same-origin.
That is also the better setup when it is supported: your own origin keeps the project key and the observer's address
out of third-party request logs, and your proxy can rate-limit and size-cap what reaches the observer.

## Replay consent

The connector does not stream a replay from the moment the page loads (ADR 0011). It records into a bounded buffer in
the browser's memory (at least the last 30 seconds, never more than 4 MiB) and sends nothing. Every 5 seconds it asks
the observer whether this session is wanted (`GET {IngestEndpoint}/ingest/replay/policy?session=<id>`). When the
observer triggers the session, the connector asks **your app** for consent; it never renders a prompt of its own. If
your app approves, the buffered lead-up is sent first and the session streams from then on. If your app declines, or
gives no answer, recording stops and the buffer is discarded: nothing of that session is ever sent. The observer
refuses (`403`) any chunk of a session it did not trigger, or one that does not carry your app's approval, so the rule
holds even for a client that skips it.

**The default is no consent.** With `ReplayConsent = Callback` (the default) the connector asks the handler your app
registers, and until one is registered a triggered session simply waits. Register it from JavaScript, once your own
UI can show a prompt; a request already waiting is handed to it at once:

```js
TampObserver.onRecordingRequested((request) => {
  // request.sessionId: the session the observer wants recorded.
  showMyConsentDialog().then((ok) => (ok ? request.approve() : request.deny()));
});
```

Call exactly one of `approve()` or `deny()`; the first call wins. A handler that throws counts as a refusal.
`TampObserver.onRecordingRequested(null)` removes the handler. `TampObserver.replayState()` tells you where the replay
is: `buffering`, `requested` (waiting for your answer), `streaming`, `stopped`, or `null` when replay is off.

**Consent by policy.** Where consent is given by employment or policy (internal tools), skip the prompt:

```csharp
builder.AddTampObserverBlazor(o =>
{
    o.ProjectKey = "my-project";
    o.IngestEndpoint = "/observer";
    o.ReplayConsent = ReplayConsentMode.PreApproved;
});
```

Each chunk sent after an approval states `tamp.replay.consent = granted`, and the session keeps it as an attribute.
A full page load starts a new recorder, which asks again.

**What triggers a session is not built yet.** In tamp-observer the trigger belongs to the server (an error-rate anomaly
against a baseline, configured as capture policy). Until it exists no session is triggered, so the connector buffers
and never sends a replay. Error capture and the session correlation are unaffected.

## Privacy and masking levels

Masking happens in the browser at record time, before a chunk is sent, so nothing unmasked ever reaches the observer
and nothing masked can be recovered there. `MaskingLevel` chooses how much:

| Level | Page text | Images, video, canvas, SVG | Inputs | Attributes | URLs in CSS | Page, network and error paths | Console breadcrumbs |
|---|---|---|---|---|---|---|---|
| `Strict` | every visible character replaced by `*` (whitespace kept, so the layout still wraps), HTML comments too | replaced by a placeholder of the same size | masked | allowlist (below): everything else masked, URL-valued ones removed, link targets reduced to their origin | replaced by an empty data URI | each segment masked | masked |
| `Default` (the default) | scrubbed of pattern-matched PII: emails, long numbers, tokens, JWTs, secret-shaped `key=value` pairs | recorded | masked | text attributes (`title`, `alt`, `placeholder`, ARIA labels) scrubbed the same way, the rest recorded | recorded | recorded | scrubbed |
| `Inputs` | recorded | recorded | masked | recorded | recorded | recorded | scrubbed |

`Default` is best effort: patterns miss names, addresses, free text and anything drawn rather than written. **Strict is
the only hard guarantee.** Canvas recording and image inlining are off at every level, and network bodies and headers
are never recorded. Query strings and fragments are never recorded at any level; `Default` and `Inputs` record page
paths in the page URL, network rows and browser error URLs, `Strict` masks every segment of them (`/customers/42` is
recorded as `/*********/**`). A URL that is not http(s) is recorded only as what it is, at every level: a `data:` URL
as its media type (`data:image/png`, never the payload), a `blob:` URL as its origin (`blob:https://app.example`), any
other as its scheme plus its origin where it has one (`wss://push.example`, `about:`).

Page text includes text placed directly in a shadow root: it is masked (`Strict`) or scrubbed (`Default`) when the page
first loads and whenever it is added or changed later.

### What strict keeps

Strict treats attributes as an allowlist, not a blocklist. An attribute survives only when replay needs it to lay the
page out, and only in the shape that need implies; a value of any other shape is masked, because a page can put
anything in any attribute.

| Attributes | Kept as | Why replay needs them |
|---|---|---|
| `class`, `id` | recorded | the page's own stylesheets select on them; without them the replay is unstyled |
| `style` | recorded, every URL replaced by an empty data URI | inline layout and colors |
| `rel`, `type`, `role` | a keyword | how an element renders (an input's type, a list's numbering) and the selectors that match on them |
| `width`, `height`, `colspan`, `rowspan`, `span`, `cols`, `rows`, `size`, `tabindex` | a number | sizes and table structure |
| `dir`, `lang` | `ltr`/`rtl`/`auto`, a language tag | text direction, hyphenation, `:lang()` selectors |
| `hidden`, `disabled`, `checked`, `selected`, `open`, `multiple`, `readonly` | present or absent | what is shown, open, checked or disabled |
| `aria-expanded`, `aria-hidden`, `aria-selected`, `aria-checked`, `aria-pressed`, `aria-current`, `aria-disabled`, `aria-invalid`, `aria-busy`, `aria-modal`, `aria-readonly`, `aria-required` | `true`, `false`, `mixed` and the other ARIA state keywords | menus, tabs and dialogs are commonly shown and hidden by selectors on these |
| rrweb's `rr_width`, `rr_height`, `rr_scrollLeft`, `rr_scrollTop`, `rr_open_mode` | a number, `modal`/`non-modal` | a blocked element's placeholder size, scroll positions, a dialog's modality |

Everything else is masked character by character (`data-*`, `title`, `alt`, `value`, `name`, `content`, ARIA labels
and descriptions, ...). Attributes whose value is a URL (`src`, `srcset`, `action`, `formaction`, `poster`,
`background`, `data`, `cite`, `ping`, `xlink:href`, `srcdoc` and the like, and rrweb's own `rr_src` and `rr_dataURL`)
are removed, as are event handler attributes. An `href` is reduced to its origin (`https://app.example/`, or just
`mailto:` for a URL without one), and a `<link>` element's `href` is removed outright, so the replay viewer never
requests it.

Every URL in recorded CSS is replaced by an empty data URI (`url("data:,")`), in every place rrweb records CSS: inline
`style` attributes and their changes, stylesheet text, `<style>` elements, rules the page inserts through the CSSOM,
and adopted stylesheets. That covers background and list images, cursors, masks, border images, `content` images,
`@font-face` sources, `image-set()` candidates and `@import` targets. The CSS stays parseable and keeps its rule count,
so the replay lays out the same; images and web fonts are simply absent.

What strict cannot hide: the page's structure (which elements exist, their nesting and sizes), the values of `class`
and `id` (keep personal data out of them, or mark the element `tamp-block`), attribute names, the length of masked
text and path segments, string literals in CSS (`content: "..."` on a pseudo-element), and the origins of link
targets and cross-origin requests.

The session states the level it was actually recorded at (`tamp.masking.level`), and the replay header shows it.

### Class hooks

Mark elements in your own markup to mask more than the level does, at any level:

| Class | Effect |
|---|---|
| `tamp-mask` | The element's text (and its descendants') is masked character by character. |
| `tamp-block` | The element is not recorded at all; the replay shows an empty placeholder of the same size. |
| `tamp-ignore` | Input events on the element are not recorded. |

rrweb's own `rr-mask`, `rr-block` and `rr-ignore` classes keep working too. `tamp-mask` does not reliably reach across
a shadow root boundary (the check looks upwards from the text and stops at the shadow root): to mask a component's
shadow content, put the class on an element inside its shadow root, or put `tamp-block` on the host.

```razor
<div class="tamp-mask">@customer.FullName</div>
<img class="tamp-block" src="@customer.AvatarUrl" />
```

### Enforcement

Before it records, the browser asks the observer for the project's masking floor (`GET {IngestEndpoint}/ingest/replay/policy`
with the project key) and records at whichever is stricter, `MaskingLevel` or the floor. When the project's effective
enforcement mode is enforcing (set on the project, on the instance, or forced by a locked instance floor), the floor
is strict, and the observer refuses (`403`) any replay chunk that does not state `strict`, so a client that skips
the check still cannot store a weaker replay. Under advisory the floor is `inputs` and your `MaskingLevel` decides.

If the floor cannot be read (the observer is unreachable, the key is unknown, or the observer predates the policy
endpoint), the browser records at `Strict`: failing closed costs replay fidelity, failing open could record what the
project forbids. If enforcement is switched on while a page is recording, the next chunk is refused and that page stops
recording; the next page load records at strict.

### Everything else

- No user identity is attached to a session (`tamp.identity.mode = off`), only the opaque session id.
- Network breadcrumbs keep the method, path, status, duration and trace id; never bodies, headers or query strings.
  Page URLs lose their query string too.
- Console breadcrumbs and error messages are scrubbed of secret-shaped values (`password=`, bearer tokens, JWTs,
  emails, long numbers, long tokens) and truncated. Error messages sent to `/ingest/client` are scrubbed the same way
  at every masking level. An error's URL (the failing script or resource) loses its query string at every level and,
  at `Strict`, has every path segment masked exactly as the replay's paths are. The level is the one the replay
  actually records at, after the project's floor, so a project that enforces strict masks error paths too; until that
  level is known an error's path is masked. With `CaptureReplay` off nothing reads the floor, and `MaskingLevel` decides.
- The session cookie holds only the opaque id. Whether it needs consent where you operate is your call; switch the
  connector off by configuration if it does and you have none.

## How the browser module is built

`wwwroot/Tamp.Observer.Connector.Blazor.lib.module.js` is generated from the tamp-observer frontend's own sources
(`frontend/src/lib/connector`, which reuses `frontend/src/lib/replay`), so the connector and the tamp-observer UI ship
the same recorder and the same scrubbing rules. Regenerate it with `dotnet run --project build -- ConnectorBundle`
after changing either; `ConnectorBundleCheck` fails the frontend CI lane when the committed copy is stale.
