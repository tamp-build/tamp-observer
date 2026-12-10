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
  let policyAsks: { url: string; key: string | null }[];
  let policy: { status: number; body: unknown };
  let consoleWarn: typeof console.warn;

  beforeEach(() => {
    posted = [];
    sent = [];
    policyAsks = [];
    policy = { status: 200, body: { minimumMaskingLevel: "inputs", enforced: false } };
    rr.record.mockClear();
    rr.state.stopped = false;
    rr.state.options = null;
    consoleWarn = console.warn;
    console.warn = () => {};
    vi.stubGlobal("window", {
      innerWidth: 1280,
      innerHeight: 720,
      setInterval: vi.fn(() => 1),
      clearInterval: vi.fn(),
      setTimeout: vi.fn(() => 2),
      clearTimeout: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    });
    vi.stubGlobal("document", { visibilityState: "visible", addEventListener: vi.fn(), removeEventListener: vi.fn() });
    vi.stubGlobal("location", { href: `${ORIGIN}/p/x/issues`, origin: ORIGIN });
    vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
      // The final flush runs after stop() has unhooked, so it arrives as a plain url + init.
      const url = input instanceof Request ? input.url : String(input);
      if (url.endsWith("/ingest/replay/policy")) {
        policyAsks.push({ url, key: new Headers(init?.headers).get("X-Tamp-Project-Key") });
        return new Response(JSON.stringify(policy.body), { status: policy.status, headers: { "Content-Type": "application/json" } });
      }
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

  it("masks at the default level, states its attributes and records console and network until stopped", async () => {
    const { startRecording, currentSessionId } = await import("./recorder");
    const rec = startRecording("key", { environment: "prod", version: "0.1.0" });

    expect(currentSessionId()).toBe(rec.sessionId);
    expect(await rec.ready).toBe("default");
    expect(policyAsks).toEqual([{ url: "/ingest/replay/policy", key: "key" }]);
    expect(rr.state.options).toMatchObject({ maskAllInputs: true, maskTextSelector: "*", recordCanvas: false });

    console.warn("cache stale for", "someone@example.com");
    await fetch(`${ORIGIN}/api/me?x=1`);
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    // After stop, nothing is recorded any more.
    console.warn("after stop");
    await fetch(`${ORIGIN}/api/me`);

    const body = posted[0].body;
    expect(body.attributes).toEqual({
      "tamp.masking.level": "default",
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
    // This stub cannot answer the policy fetch (it parses every body as JSON): the recorder fails closed to strict.
    expect(await rec.ready).toBe("strict");
    await fetch(`${other}/ingest/client`, { method: "POST", body: "{}" });
    await fetch(`${other}/ingest/replay`, { method: "POST", body: "{}" });
    await fetch(`${ORIGIN}/api/me`);
    rec.stop();
    await vi.waitFor(() => expect(posted.filter((p) => p.url === `${other}/ingest/replay` && p.body.sessionId)).toHaveLength(1));

    const chunk = posted.find((p) => p.body.sessionId)!;
    const rows = (chunk.body.events as { data: { tag: string; payload: { url: string } } }[]).map((e) => e.data.payload.url);
    // One row, its path masked segment by segment because this recording is strict.
    expect(rows).toEqual(["/***/**"]);
  });

  it("scrubs the query string from startUrl and rrweb Meta hrefs", async () => {
    vi.stubGlobal("location", { href: `${ORIGIN}/p/x/issues?token=abc#frag`, origin: ORIGIN });
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key");
    await rec.ready;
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
    await rec.ready;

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

  it("never records below the project's floor and states the level it applied", async () => {
    policy = { status: 200, body: { minimumMaskingLevel: "strict", enforced: true } };
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key", {}, { maskingLevel: "inputs" });

    expect(await rec.ready).toBe("strict");
    expect(rr.state.options).toMatchObject({ maskTextSelector: "*", blockSelector: expect.stringContaining("img") });
    // Strict also masks text-bearing attributes and console text before they are buffered.
    rr.state.emit?.({ type: 2, timestamp: 1, data: { node: { type: 2, tagName: "img", attributes: { alt: "Jane" }, childNodes: [] } } });
    console.warn("hello jane");
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    const body = posted[0].body;
    expect((body.attributes as Record<string, string>)["tamp.masking.level"]).toBe("strict");
    const events = body.events as { type: number; data: { node?: { attributes: Record<string, string> }; payload?: { message: string } } }[];
    expect(events[0].data.node!.attributes.alt).toBe("****");
    expect(events[1].data.payload!.message).toBe("***** ****");
  });

  it("under strict masks every path it records and keeps link state across events (TOBS-108)", async () => {
    vi.stubGlobal("location", { href: `${ORIGIN}/customers/jane-doe?tab=1`, origin: ORIGIN });
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key", {}, { maskingLevel: "strict" });
    expect(await rec.ready).toBe("strict");

    rr.state.emit?.({ type: 4, timestamp: 1, data: { href: `${ORIGIN}/customers/jane-doe?tab=1`, width: 1, height: 1 } });
    rr.state.emit?.({
      type: 2,
      timestamp: 2,
      data: {
        node: {
          type: 0,
          childNodes: [
            { type: 2, id: 3, tagName: "link", attributes: { rel: "stylesheet", href: `${ORIGIN}/customers/jane.css` }, childNodes: [] },
            { type: 2, id: 4, tagName: "a", attributes: { href: `${ORIGIN}/customers/jane-doe`, style: "background: url(/avatars/jane.png)" }, childNodes: [] },
          ],
        },
      },
    });
    rr.state.emit?.({ type: 3, timestamp: 3, data: { source: 0, attributes: [{ id: 3, attributes: { href: `${ORIGIN}/customers/jane-2.css` } }] } });
    await fetch(`${ORIGIN}/api/customers/jane-doe?x=1`);
    rec.stop();
    await vi.waitFor(() => expect(posted).toHaveLength(1));

    const body = posted[0].body;
    expect(body.startUrl).toBe("/*********/********");
    const events = body.events as { type: number; data: Record<string, unknown> }[];
    expect(events[0].data.href).toBe("/*********/********");
    const [link, anchor] = (events[1].data.node as { childNodes: { attributes: Record<string, string> }[] }).childNodes;
    expect(link.attributes).toEqual({ rel: "stylesheet" });
    expect(anchor.attributes).toEqual({ href: `${ORIGIN}/`, style: 'background: url("data:,")' });
    expect(events[2].data.attributes).toEqual([{ id: 3, attributes: {} }]);
    expect((events[3].data.payload as { url: string }).url).toBe("/***/*********/********");
    expect(JSON.stringify(body)).not.toMatch(/jane|customers|avatars/);
  });

  it("keeps the level asked for when the floor is lower, and asks nothing when strict was asked for", async () => {
    const { startRecording } = await import("./recorder");
    const inputs = startRecording("key", {}, { maskingLevel: "inputs" });
    expect(await inputs.ready).toBe("inputs");
    expect(rr.state.options).not.toHaveProperty("maskTextSelector");
    inputs.stop();

    const strict = startRecording("key", {}, { maskingLevel: "strict" });
    expect(await strict.ready).toBe("strict");
    expect(policyAsks).toHaveLength(1);
    strict.stop();
  });

  it("fails closed to strict when the policy cannot be read", async () => {
    policy = { status: 404, body: {} };
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key", {}, { policyUrl: "/elsewhere/ingest/replay/policy" });

    expect(await rec.ready).toBe("strict");
    expect(policyAsks[0].url).toBe("/elsewhere/ingest/replay/policy");
    rec.stop();
  });

  it("records nothing when stopped before the policy answered", async () => {
    const { startRecording, currentSessionId } = await import("./recorder");
    const rec = startRecording("key");
    rec.stop();

    expect(await rec.ready).toBeNull();
    expect(rr.record).not.toHaveBeenCalled();
    expect(currentSessionId()).toBeNull();
    await fetch(`${ORIGIN}/api/me`);
    expect(posted).toEqual([]);
  });

  it("stops recording when the front door refuses its masking level", async () => {
    const { startRecording } = await import("./recorder");
    const rec = startRecording("key");
    await rec.ready;
    vi.stubGlobal("fetch", async () => new Response("{}", { status: 403 }));
    const interval = (window.setInterval as unknown as { mock: { calls: [() => void][] } }).mock.calls[0][0];

    rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
    interval();
    await vi.waitFor(() => expect(rr.state.stopped).toBe(true));
    expect(window.clearInterval).toHaveBeenCalled();
    rec.stop();
  });
  // Delivery (TOBS-125): a chunk the front door could not take is retried with capped backoff, never one it refused
  // for good, and a backlog that cannot be delivered is bounded, dropping its oldest chunks and counting them.
  describe("delivery", () => {
    type Mock = { mock: { calls: unknown[][] } };
    const intervalTick = () => (window.setInterval as unknown as Mock).mock.calls[0][0] as () => void;
    const timeouts = () => (window.setTimeout as unknown as Mock).mock.calls as [() => void, number][];
    const lastTimeout = () => timeouts()[timeouts().length - 1];
    let answer: (keepalive: boolean) => Response;
    let replayPosts: number[][];
    let keepalives: boolean[];

    function event(n: number): void {
      rr.state.emit?.({ type: 3, timestamp: n, data: { source: 2, n } });
    }

    async function started() {
      const { startRecording, MAX_PENDING_CHUNKS, RETRY_BASE_MS, RETRY_MAX_MS } = await import("./recorder");
      const rec = startRecording("key", {}, { maskingLevel: "strict" });
      await rec.ready;
      replayPosts = [];
      keepalives = [];
      // Every post from here on (the recorder's own fetch goes through the network hook, so it may be a Request).
      vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
        const text = input instanceof Request ? await input.text() : String(init?.body ?? "");
        const keepalive = input instanceof Request ? input.keepalive : init?.keepalive === true;
        const body = JSON.parse(text) as { events: { data: { n: number } }[] };
        replayPosts.push(body.events.map((e) => e.data.n));
        keepalives.push(keepalive);
        return answer(keepalive);
      });
      const { KEEPALIVE_BUDGET_BYTES } = await import("./recorder");
      return { rec, MAX_PENDING_CHUNKS, RETRY_BASE_MS, RETRY_MAX_MS, KEEPALIVE_BUDGET_BYTES };
    }

    it.each([408, 429, 500, 502, 503])("retries a chunk answered %i and delivers it before newer events", async (status) => {
      const { rec, RETRY_BASE_MS } = await started();
      answer = () => new Response("{}", { status });

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toHaveLength(1));
      await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
      expect(lastTimeout()[1]).toBeLessThanOrEqual(RETRY_BASE_MS);

      // While backing off, the timer only seals what was captured; nothing is sent.
      answer = () => new Response("{}", { status: 202 });
      event(2);
      intervalTick()();
      await Promise.resolve();
      expect(replayPosts).toHaveLength(1);

      lastTimeout()[0]();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1], [2]]));
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    it("retries a network failure", async () => {
      const { rec } = await started();
      let fail = true;
      answer = () => {
        if (fail) throw new TypeError("network down");
        return new Response("{}", { status: 202 });
      };

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
      fail = false;
      lastTimeout()[0]();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1]]));
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    it.each([400, 401, 404, 413, 422])("never retries a chunk answered %i, and counts it as dropped", async (status) => {
      const { rec } = await started();
      answer = () => new Response("{}", { status });

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(rec.droppedChunks).toBe(1));
      expect(timeouts()).toHaveLength(0);

      answer = () => new Response("{}", { status: 202 });
      event(2);
      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [2]]));
      expect(rr.state.stopped).toBe(false);
      rec.stop();
    });

    it("backs off exponentially, capped, and honours Retry-After", async () => {
      const { rec, RETRY_BASE_MS, RETRY_MAX_MS } = await started();
      answer = () => new Response("{}", { status: 503 });

      event(1);
      intervalTick()();
      for (let attempt = 1; attempt <= 12; attempt++) {
        await vi.waitFor(() => expect(timeouts()).toHaveLength(attempt));
        const delay = lastTimeout()[1];
        const ceiling = Math.min(RETRY_MAX_MS, RETRY_BASE_MS * 2 ** (attempt - 1));
        expect(delay).toBeGreaterThanOrEqual(ceiling / 2);
        expect(delay).toBeLessThanOrEqual(ceiling);
        lastTimeout()[0]();
      }

      answer = () => new Response("{}", { status: 429, headers: { "Retry-After": "7" } });
      await vi.waitFor(() => expect(timeouts()).toHaveLength(13));
      lastTimeout()[0]();
      await vi.waitFor(() => expect(timeouts()).toHaveLength(14));
      expect(lastTimeout()[1]).toBeGreaterThanOrEqual(7000);
      rec.stop();
    });

    it("keeps a bounded backlog while delivery fails, dropping the oldest chunks and counting them", async () => {
      const { rec, MAX_PENDING_CHUNKS } = await started();
      answer = () => {
        throw new TypeError("network down");
      };
      const total = MAX_PENDING_CHUNKS + 7;

      // One chunk per timer tick. The first is in flight when it fails, then waits at the head of the backlog.
      for (let n = 1; n <= total; n++) {
        event(n);
        intervalTick()();
        await Promise.resolve();
      }
      await vi.waitFor(() => expect(rec.droppedChunks).toBe(total - MAX_PENDING_CHUNKS));

      answer = () => new Response("{}", { status: 202 });
      replayPosts = [];
      lastTimeout()[0]();
      await vi.waitFor(() => expect(replayPosts).toHaveLength(MAX_PENDING_CHUNKS));
      // The newest chunks survive, in capture order.
      expect(replayPosts.flat()).toEqual(Array.from({ length: MAX_PENDING_CHUNKS }, (_, i) => total - MAX_PENDING_CHUNKS + 1 + i));
      rec.stop();
    });

    it("stops retrying once stopped, sending what is left in one final flush", async () => {
      const { rec } = await started();
      answer = () => new Response("{}", { status: 503 });

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
      event(2);
      answer = () => new Response("{}", { status: 202 });
      rec.stop();

      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1, 2]]));
      expect(window.clearTimeout).toHaveBeenCalled();
    });

    // Leaving the page (TOBS-220): a navigation aborts a plain fetch still in flight, and the next tick never comes.
    const listener = (target: unknown, type: string) =>
      ((target as { addEventListener: Mock }).addEventListener.mock.calls as [string, () => void][]).find(([t]) => t === type)![1];
    const bigEvent = (n: number, bytes: number) => rr.state.emit?.({ type: 3, timestamp: n, data: { source: 2, n, pad: "x".repeat(bytes) } });

    it("sends each chunk keepalive while it fits, so a navigation mid-upload cannot abort it", async () => {
      const { rec } = await started();
      answer = () => new Response("{}", { status: 202 });

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1]]));
      expect(keepalives).toEqual([true]);
      rec.stop();
    });

    it.each([
      ["pagehide", () => listener(window, "pagehide")()],
      [
        "visibilitychange to hidden",
        () => {
          (document as { visibilityState: string }).visibilityState = "hidden";
          listener(document, "visibilitychange")();
        },
      ],
    ])("on %s flushes the pending chunk at once, keepalive", async (_label, hide) => {
      const { rec } = await started();
      answer = () => new Response("{}", { status: 202 });

      event(1);
      event(2);
      hide();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1, 2]]));
      expect(keepalives).toEqual([true]);
      // Nothing is left for the next tick.
      intervalTick()();
      await Promise.resolve();
      expect(replayPosts).toHaveLength(1);
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    it("ignores a visibilitychange to visible", async () => {
      const { rec } = await started();
      answer = () => new Response("{}", { status: 202 });
      event(1);
      listener(document, "visibilitychange")();
      await Promise.resolve();
      expect(replayPosts).toEqual([]);
      rec.stop();
    });

    it("sends on hide only what fits the keepalive budget, oldest first, and keeps the rest for the pump", async () => {
      const { rec, KEEPALIVE_BUDGET_BYTES } = await started();
      answer = () => new Response("{}", { status: 202 });
      const third = Math.floor(KEEPALIVE_BUDGET_BYTES / 3);

      // Three events of about a third of the budget each: with the envelope, only two fit one keepalive body.
      bigEvent(1, third);
      bigEvent(2, third);
      bigEvent(3, third);
      listener(window, "pagehide")();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1, 2]]));
      expect(keepalives).toEqual([true]);

      // The page lived on (the hide was a tab switch): the remainder goes with the next tick.
      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1, 2], [3]]));
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    it("never skips past an event too big for any keepalive body, and the pump still delivers it plain", async () => {
      const { rec, KEEPALIVE_BUDGET_BYTES } = await started();
      answer = () => new Response("{}", { status: 202 });

      bigEvent(1, KEEPALIVE_BUDGET_BYTES);
      event(2);
      listener(window, "pagehide")();
      await Promise.resolve();
      expect(replayPosts).toEqual([]);

      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1, 2]]));
      expect(keepalives).toEqual([false]);
      rec.stop();
    });

    it("retries a chunk the hide flush could not deliver once the page lives on", async () => {
      const { rec } = await started();
      answer = () => new Response("{}", { status: 503 });

      event(1);
      listener(window, "pagehide")();
      await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
      answer = () => new Response("{}", { status: 202 });
      lastTimeout()[0]();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1]]));
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    it("falls back to plain sends where keepalive is refused, so delivery never stalls on it", async () => {
      const { rec } = await started();
      // An engine that refuses a preflighted keepalive request fails it at the network level, every time.
      answer = (keepalive) => {
        if (keepalive) throw new TypeError("Failed to fetch");
        return new Response("{}", { status: 202 });
      };

      event(1);
      intervalTick()();
      await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
      lastTimeout()[0]();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1]]));
      expect(keepalives).toEqual([true, false]);

      // From then on the regular sends go plain at once.
      event(2);
      intervalTick()();
      await vi.waitFor(() => expect(replayPosts).toEqual([[1], [1], [2]]));
      expect(keepalives).toEqual([true, false, false]);
      expect(rec.droppedChunks).toBe(0);
      rec.stop();
    });

    // Retry-After as an HTTP date (TOBS-222): the wait is the time until that date, capped like any other, and a date
    // already past (or unreadable) leaves the ordinary backoff in charge.
    it.each([
      ["30 s ahead", 30_000, 30_000],
      ["beyond the cap", 10 * 60_000, "max"],
      ["already past", -30_000, "base"],
    ] as const)("honours a Retry-After HTTP date %s", async (_label, aheadMs, expected) => {
      vi.useFakeTimers({ toFake: ["Date"] });
      try {
        vi.setSystemTime(new Date("2026-12-09T12:00:00.000Z"));
        const { rec, RETRY_BASE_MS, RETRY_MAX_MS } = await started();
        const retryAt = new Date(Date.now() + aheadMs).toUTCString();
        answer = () => new Response("{}", { status: 503, headers: { "Retry-After": retryAt } });

        event(1);
        intervalTick()();
        await vi.waitFor(() => expect(timeouts()).toHaveLength(1));
        const delay = lastTimeout()[1];
        if (expected === "max") expect(delay).toBe(RETRY_MAX_MS);
        else if (expected === "base") expect(delay).toBeLessThanOrEqual(RETRY_BASE_MS);
        else {
          // The time left until that date. Waiting for the send moves the fake clock on a little (vi.waitFor advances
          // fake timers as it polls), so allow for it; the ordinary backoff alone could not exceed RETRY_BASE_MS.
          expect(delay).toBeLessThanOrEqual(expected);
          expect(delay).toBeGreaterThan(expected - 1000);
        }
        rec.stop();
      } finally {
        vi.useRealTimers();
      }
    });

    // Deadlines (TOBS-222): a send is bounded by a deadline scaled to its body, not the fetch patch's flat 15 s, and a
    // chunk that keeps missing it is not resent forever.
    describe("deadlines", () => {
      let aborted: number;
      let hanging: boolean;

      /** A front door that never answers while `hanging`: each send hangs until its deadline aborts it. */
      function hang(): void {
        aborted = 0;
        hanging = true;
        vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
          const text = input instanceof Request ? await input.text() : String(init?.body ?? "");
          const signal = input instanceof Request ? input.signal : init?.signal;
          replayPosts.push((JSON.parse(text) as { events: { data: { n: number } }[] }).events.map((e) => e.data.n));
          keepalives.push(input instanceof Request ? input.keepalive : init?.keepalive === true);
          if (!hanging) return new Response("{}", { status: 202 });
          return new Promise<Response>((_resolve, reject) =>
            signal!.addEventListener("abort", () => {
              aborted += 1;
              reject(new DOMException("aborted", "AbortError"));
            }),
          );
        });
      }

      beforeEach(() => {
        vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
      });
      afterEach(() => {
        vi.useRealTimers();
      });

      it("scales the deadline to the chunk, so a large chunk is not cut off at the flat default", async () => {
        const { rec } = await started();
        const { INGEST_TIMEOUT_FLOOR_MS, ingestTimeoutMs } = await import("../ingestBudget");
        hang();

        bigEvent(1, 512 * 1024);
        intervalTick()();
        await vi.advanceTimersByTimeAsync(0);
        expect(replayPosts).toHaveLength(1);
        expect(keepalives).toEqual([false]); // far over the keepalive share

        await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_FLOOR_MS);
        expect(aborted).toBe(0);
        await vi.advanceTimersByTimeAsync(ingestTimeoutMs(512 * 1024 + 1024) - INGEST_TIMEOUT_FLOOR_MS);
        expect(aborted).toBe(1);
        // A missed deadline is a retry with the usual backoff, never an immediate resend.
        await vi.advanceTimersByTimeAsync(0);
        expect(timeouts()).toHaveLength(1);
        expect(replayPosts).toHaveLength(1);
        rec.stop();
      });

      it("drops a chunk that misses its deadline MAX_CHUNK_TIMEOUTS times, backing off between tries", async () => {
        const { rec, RETRY_BASE_MS } = await started();
        const { MAX_CHUNK_TIMEOUTS } = await import("./recorder");
        const { INGEST_TIMEOUT_CEILING_MS } = await import("../ingestBudget");
        hang();

        event(1);
        intervalTick()();
        for (let attempt = 1; attempt <= MAX_CHUNK_TIMEOUTS; attempt++) {
          await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_CEILING_MS);
          expect(aborted).toBe(attempt);
          // Every miss, the last one too, waits out the backoff before the next send.
          expect(timeouts()).toHaveLength(attempt);
          expect(lastTimeout()[1]).toBeLessThanOrEqual(Math.min(60_000, RETRY_BASE_MS * 2 ** (attempt - 1)));
          expect(replayPosts).toHaveLength(attempt);
          if (attempt < MAX_CHUNK_TIMEOUTS) lastTimeout()[0]();
        }
        expect(rec.droppedChunks).toBe(1);
        // A slow link is not a keepalive refusal: the sends stayed keepalive throughout.
        expect(keepalives).toEqual(Array(MAX_CHUNK_TIMEOUTS).fill(true));

        // The front door answers again: the next chunk goes, the dropped one is not resent.
        hanging = false;
        event(2);
        lastTimeout()[0]();
        await vi.advanceTimersByTimeAsync(0);
        expect(replayPosts).toEqual([...Array(MAX_CHUNK_TIMEOUTS).fill([1]), [2]]);
        expect(rec.droppedChunks).toBe(1);
        rec.stop();
      });

      it("starts the count afresh for each chunk", async () => {
        const { rec } = await started();
        const { MAX_CHUNK_TIMEOUTS } = await import("./recorder");
        const { INGEST_TIMEOUT_CEILING_MS } = await import("../ingestBudget");
        hang();

        // Two chunks each one miss short of the cap: together over it, yet neither is dropped.
        const missShortOfCap = async () => {
          for (let attempt = 1; attempt < MAX_CHUNK_TIMEOUTS; attempt++) {
            await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_CEILING_MS);
            hanging = attempt < MAX_CHUNK_TIMEOUTS - 1;
            lastTimeout()[0]();
          }
          await vi.advanceTimersByTimeAsync(0);
        };
        event(1);
        intervalTick()();
        await missShortOfCap();
        hanging = true;
        event(2);
        intervalTick()();
        await missShortOfCap();

        expect(aborted).toBe(2 * (MAX_CHUNK_TIMEOUTS - 1));
        expect(rec.droppedChunks).toBe(0);
        expect(replayPosts).toEqual([...Array(MAX_CHUNK_TIMEOUTS).fill([1]), ...Array(MAX_CHUNK_TIMEOUTS).fill([2])]);
        rec.stop();
      });
    });

    it("stops listening for hide once stopped", async () => {
      const { rec } = await started();
      rec.stop();
      const removed = (window.removeEventListener as unknown as Mock).mock.calls.map((c) => c[0]);
      expect(removed).toContain("pagehide");
      expect((document.removeEventListener as unknown as Mock).mock.calls.map((c) => c[0])).toContain("visibilitychange");
    });
  });
});
