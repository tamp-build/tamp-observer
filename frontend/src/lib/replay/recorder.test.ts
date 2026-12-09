import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// rrweb needs a DOM; the recorder's wiring (attributes on every chunk, console/network breadcrumbs, unhook on
// stop) does not, so rrweb is replaced by a recorder double.
const rr = vi.hoisted(() => {
  const state = { emit: null as null | ((e: unknown) => void), options: null as unknown, stopped: false };
  const record = Object.assign(
    vi.fn((opts: { emit: (e: unknown) => void }) => {
      state.emit = opts.emit;
      state.options = opts;
      return () => {
        state.stopped = true;
      };
    }),
    { addCustomEvent: vi.fn((tag: string, payload: unknown) => state.emit?.({ type: 5, data: { tag, payload } })) },
  );
  return { state, record };
});
vi.mock("rrweb", () => ({ record: rr.record }));

const ORIGIN = "https://observer.example";

describe("startRecording", () => {
  let posted: { url: string; body: Record<string, unknown> }[];
  let sent: Request[];
  let consoleWarn: typeof console.warn;

  beforeEach(() => {
    posted = [];
    sent = [];
    consoleWarn = console.warn;
    console.warn = () => {};
    vi.stubGlobal("window", {
      innerWidth: 1280,
      innerHeight: 720,
      setInterval: vi.fn(() => 1),
      clearInterval: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    });
    vi.stubGlobal("location", { href: `${ORIGIN}/p/x/issues`, origin: ORIGIN });
    vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
      // The final flush runs after stop() has unhooked, so it arrives as a plain url + init.
      const url = input instanceof Request ? input.url : String(input);
      const text = input instanceof Request ? await input.text() : String(init?.body ?? "");
      if (url.endsWith("/ingest/replay")) posted.push({ url, body: JSON.parse(text) });
      else if (input instanceof Request) sent.push(input);
      return new Response("{}", { status: 200, headers: { "Content-Type": "application/json" } });
    });
  });

  afterEach(() => {
    console.warn = consoleWarn;
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
  });

  it("masks inputs, states its attributes and records console and network until stopped", async () => {
    const { startRecording, currentSessionId } = await import("./recorder");
    const rec = startRecording("key", { environment: "prod", version: "0.1.0" });

    expect(currentSessionId()).toBe(rec.sessionId);
    expect(rr.state.options).toMatchObject({ maskAllInputs: true });

    console.warn("cache stale for", "someone@example.com");
    await fetch(`${ORIGIN}/api/me?x=1`);
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    // After stop, nothing is recorded any more.
    console.warn("after stop");
    await fetch(`${ORIGIN}/api/me`);

    const body = posted[0].body;
    expect(body.attributes).toEqual({
      "tamp.masking.level": "inputs",
      "tamp.identity.mode": "off",
      "deployment.environment": "prod",
      "service.version": "0.1.0",
      "browser.viewport": "1280x720",
    });
    const custom = (body.events as { data: { tag: string; payload: Record<string, unknown> } }[]).map((e) => e.data);
    expect(custom).toHaveLength(2);
    expect(custom[0]).toEqual({ tag: "tamp.console", payload: { level: "warn", message: "cache stale for [email]" } });
    expect(custom[1].tag).toBe("tamp.network");
    expect(custom[1].payload).toMatchObject({ method: "GET", url: "/api/me", status: 200 });
    expect(custom[1].payload.traceId).toMatch(/^[\da-f]{32}$/);
    expect(rr.state.stopped).toBe(true);
    expect(currentSessionId()).toBeNull();
  });

  it("records under a given session, to a given endpoint, without recording its own posts", async () => {
    const other = "https://collector.example";
    vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = input instanceof Request ? input.url : String(input);
      const text = input instanceof Request ? await input.text() : String(init?.body ?? "");
      if (url.startsWith(other)) posted.push({ url, body: JSON.parse(text) });
      return new Response("{}", { status: 200 });
    });
    const { startRecording, currentSessionId } = await import("./recorder");
    const rec = startRecording("key", {}, {
      sessionId: "tab-session-1",
      ingestUrl: `${other}/ingest/replay`,
      unrecorded: [`${other}/ingest/client`],
    });

    expect(rec.sessionId).toBe("tab-session-1");
    expect(currentSessionId()).toBe("tab-session-1");
    await fetch(`${other}/ingest/client`, { method: "POST", body: "{}" });
    await fetch(`${other}/ingest/replay`, { method: "POST", body: "{}" });
    await fetch(`${ORIGIN}/api/me`);
    rec.stop();
    await vi.waitFor(() => expect(posted.filter((p) => p.url === `${other}/ingest/replay` && p.body.sessionId)).toHaveLength(1));

    const chunk = posted.find((p) => p.body.sessionId)!;
    const rows = (chunk.body.events as { data: { tag: string; payload: { url: string } } }[]).map((e) => e.data.payload.url);
    expect(rows).toEqual(["/api/me"]);
  });

  it("scrubs the query string from startUrl and rrweb Meta hrefs", async () => {
    vi.stubGlobal("location", { href: `${ORIGIN}/p/x/issues?token=abc#frag`, origin: ORIGIN });
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key");
    rr.state.emit?.({ type: 4, timestamp: 1, data: { href: `${ORIGIN}/p/x/issues?token=abc`, width: 1, height: 1 } });
    rr.state.emit?.({ type: 3, timestamp: 2, data: { source: 2 } });
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    const body = posted[0].body;
    expect(body.startUrl).toBe("/p/x/issues");
    const events = body.events as { type: number; data: Record<string, unknown> }[];
    expect(events[0].data).toEqual({ href: "/p/x/issues", width: 1, height: 1 });
    expect(events[1].data).toEqual({ source: 2 });
  });

  it("records calls made through the typed api client and stamps them with a traceparent", async () => {
    // The app talks to the backend through `api` (openapi-fetch), not raw fetch. The client is created at module
    // load, long before recording starts, so this pins that it still goes through the recording wrapper.
    vi.stubEnv("VITE_API_BASE", ORIGIN);
    const { api } = await import("../api/client");
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key");

    const { response } = await api.GET("/api/me");
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    expect(response.status).toBe(200);
    const custom = (posted[0].body.events as { data: { tag: string; payload: Record<string, unknown> } }[]).map((e) => e.data);
    expect(custom).toHaveLength(1);
    expect(custom[0].tag).toBe("tamp.network");
    expect(custom[0].payload).toMatchObject({ method: "GET", url: "/api/me", status: 200 });
    const traceId = custom[0].payload.traceId as string;
    expect(traceId).toMatch(/^[\da-f]{32}$/);
    // The request that left carried the same trace context the network row names, plus the session id.
    expect(sent).toHaveLength(1);
    expect(sent[0].headers.get("traceparent")).toMatch(new RegExp(`^00-${traceId}-[\\da-f]{16}-01$`));
    expect(sent[0].headers.get("X-Tamp-Session-Id")).toBe(rec.sessionId);
  });
});
