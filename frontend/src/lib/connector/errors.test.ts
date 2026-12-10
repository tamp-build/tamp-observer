import { afterEach, describe, expect, it, vi } from "vitest";
import {
  ERROR_FLUSH_MS,
  MAX_BATCH,
  MAX_MESSAGE,
  MAX_QUEUE,
  MAX_TYPE,
  fromErrorEvent,
  fromRejection,
  installErrorCapture,
  toClientEvent,
  type ErrorCaptureOptions,
  type ListenerTarget,
} from "./errors";
import { byteLength, RELAY_KEEPALIVE_BUDGET_BYTES } from "../ingestBudget";

const ORIGIN = "https://app.example";

/** A listener target that keeps its listeners so a test can fire events. */
function target(): ListenerTarget & { fire: (type: string, e: unknown) => void; count: () => number; visibilityState?: string } {
  const listeners = new Map<string, Set<(e: never) => void>>();
  return {
    addEventListener: (type, l) => {
      if (!listeners.has(type)) listeners.set(type, new Set());
      listeners.get(type)!.add(l);
    },
    removeEventListener: (type, l) => listeners.get(type)?.delete(l),
    fire: (type, e) => listeners.get(type)?.forEach((l) => l(e as never)),
    count: () => [...listeners.values()].reduce((n, s) => n + s.size, 0),
  };
}

describe("toClientEvent", () => {
  it("scrubs and bounds the message, scrubs the stack and strips the url", () => {
    const e = toClientEvent(
      { kind: "dotnet", message: "failed for someone@example.com", stack: "at https://app.example/x.js?token=abc:1:2", url: `${ORIGIN}/page?q=1` },
      ORIGIN,
      1234,
    );
    expect(e).toEqual({
      kind: "dotnet",
      level: "error",
      message: "failed for [email]",
      stack: "at https://app.example/x.js?[query]",
      url: "/page",
      atUnixMs: 1234,
    });
  });

  it("defaults the kind, keeps warn, and clips long messages", () => {
    const e = toClientEvent({ message: "word ".repeat(MAX_MESSAGE), level: "warn", kind: "  " }, ORIGIN, 1);
    expect(e.kind).toBe("script");
    expect(e.level).toBe("warn");
    expect(e.message).toHaveLength(MAX_MESSAGE);
    expect(toClientEvent({ message: "" }, ORIGIN, 1).message).toBe("Unknown error");
  });

  it("sends the error's class as exceptionType, trimmed, and leaves out a blank or overlong one", () => {
    expect(toClientEvent({ message: "m", type: " System.InvalidOperationException " }, ORIGIN, 1).exceptionType)
      .toBe("System.InvalidOperationException");
    expect(toClientEvent({ message: "m", type: "E".repeat(MAX_TYPE) }, ORIGIN, 1).exceptionType).toHaveLength(MAX_TYPE);
    expect(toClientEvent({ message: "m", type: "E".repeat(MAX_TYPE + 1) }, ORIGIN, 1)).not.toHaveProperty("exceptionType");
    expect(toClientEvent({ message: "m", type: "  " }, ORIGIN, 1)).not.toHaveProperty("exceptionType");
    expect(toClientEvent({ message: "m", type: null }, ORIGIN, 1)).not.toHaveProperty("exceptionType");
    expect(toClientEvent({ message: "m" }, ORIGIN, 1)).not.toHaveProperty("exceptionType");
  });
});

describe("fromErrorEvent", () => {
  const win = {};

  it("reads a script error with its stack and file", () => {
    const err = new TypeError("x is undefined");
    expect(fromErrorEvent({ message: "Uncaught TypeError", filename: `${ORIGIN}/app.js`, error: err, target: win }, win)).toEqual({
      kind: "script",
      message: "x is undefined",
      stack: err.stack,
      url: `${ORIGIN}/app.js`,
    });
  });

  it("reads a thrown non-error and a message-only event", () => {
    expect(fromErrorEvent({ error: { code: 7 }, target: win }, win)).toMatchObject({ message: '{"code":7}', stack: null });
    expect(fromErrorEvent({ message: "Script error.", target: win }, win)).toMatchObject({ message: "Script error.", url: null });
  });

  it("reads a failed resource load from its element", () => {
    expect(fromErrorEvent({ target: { tagName: "IMG", src: `${ORIGIN}/logo.png` } }, win)).toEqual({
      kind: "script",
      message: "Failed to load img",
      url: `${ORIGIN}/logo.png`,
    });
    expect(fromErrorEvent({ target: { href: `${ORIGIN}/site.css` } }, win)).toMatchObject({ message: "Failed to load resource" });
  });

  it("ignores an event with nothing to report", () => {
    expect(fromErrorEvent({ target: win }, win)).toBeNull();
    expect(fromErrorEvent({ target: { tagName: "DIV" } }, win)).toBeNull();
  });
});

describe("fromRejection", () => {
  it("reads errors and other reasons", () => {
    const err = new Error("nope");
    expect(fromRejection(err)).toEqual({ kind: "unhandled", message: "nope", stack: err.stack });
    expect(fromRejection("plain")).toEqual({ kind: "unhandled", message: "plain", stack: null });
    expect(fromRejection(undefined).message).toBe("undefined");
    const cyclic: Record<string, unknown> = {};
    cyclic.self = cyclic;
    expect(fromRejection(cyclic).message).toBe("[object Object]");
    expect(fromRejection(Object.assign(new Error(""), { name: "AbortError" })).message).toBe("AbortError");
  });
});

describe("installErrorCapture", () => {
  afterEach(() => vi.useRealTimers());

  function setup(overrides: Partial<ErrorCaptureOptions> = {}) {
    const win = target();
    const doc = target();
    const sent: { url: string; init: RequestInit; body: { sessionId: string | null; userAgent: string; events: { kind: string; message: string }[] } }[] = [];
    let timer: (() => void) | null = null;
    const capture = installErrorCapture({
      target: win,
      doc,
      ingestUrl: "https://observer.example/ingest/client",
      projectKey: "blazor",
      sessionId: () => "session-1234",
      origin: ORIGIN,
      userAgent: "test-agent",
      now: () => 1000,
      send: async (url, init) => {
        sent.push({ url, init, body: JSON.parse(String(init.body)) });
      },
      setInterval: (fn, ms) => {
        expect(ms).toBe(ERROR_FLUSH_MS);
        timer = fn;
        return 7;
      },
      clearInterval: vi.fn(),
      ...overrides,
    });
    return { win, doc, sent, capture, tick: () => timer?.() };
  }

  it("captures script errors and rejections and posts them with the session id", async () => {
    const { win, sent, capture, tick } = setup();
    win.fire("error", { message: "boom", error: new Error("boom"), target: win });
    win.fire("unhandledrejection", { reason: new Error("rejected") });
    expect(capture.pending()).toBe(2);

    tick();
    await vi.waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].url).toBe("https://observer.example/ingest/client");
    expect(sent[0].init.method).toBe("POST");
    expect(sent[0].init.headers).toEqual({ "Content-Type": "application/json", "X-Tamp-Project-Key": "blazor" });
    expect(sent[0].body.sessionId).toBe("session-1234");
    expect(sent[0].body.userAgent).toBe("test-agent");
    expect(sent[0].body.events.map((e) => [e.kind, e.message])).toEqual([
      ["script", "boom"],
      ["unhandled", "rejected"],
    ]);
    expect(capture.pending()).toBe(0);
  });

  it("accepts reported errors, ignores an error event with nothing in it, and does not post an empty queue", async () => {
    const { win, sent, capture } = setup();
    win.fire("error", { target: win });
    await capture.flush();
    expect(sent).toHaveLength(0);

    capture.report({ kind: "dotnet", message: "System.InvalidOperationException: bad" });
    await capture.flush();
    expect(sent[0].body.events[0]).toMatchObject({ kind: "dotnet", message: "System.InvalidOperationException: bad" });
  });

  it("states the host app's service, version and environment on every batch (TOBS-104)", async () => {
    const { win, sent, capture } = setup({ serviceName: "shop-web", serviceVersion: "1.4.2", environment: "production" });
    win.fire("error", { message: "boom", error: new TypeError("boom"), target: win });
    await capture.flush();

    const body = sent[0].body as unknown as Record<string, unknown>;
    expect(body).toMatchObject({ serviceName: "shop-web", serviceVersion: "1.4.2", deploymentEnvironment: "production" });
    expect(sent[0].body.events[0]).toMatchObject({ message: "boom" });
  });

  it("sends no exceptionType for a JavaScript error, so it keeps grouping by message (TOBS-104)", async () => {
    const { win, sent, capture } = setup();
    win.fire("error", { message: "x is undefined", error: new TypeError("x is undefined"), target: win });
    win.fire("unhandledrejection", { reason: new RangeError("out of range") });
    await capture.flush();

    expect(sent[0].body.events).toHaveLength(2);
    for (const e of sent[0].body.events) expect(e).not.toHaveProperty("exceptionType");
    expect(fromErrorEvent({ error: new TypeError("t"), target: {} }, {})).not.toHaveProperty("type");
    expect(fromRejection(new TypeError("t"))).not.toHaveProperty("type");
  });

  it("leaves an unstated identity out of the body rather than sending null", async () => {
    const { sent, capture } = setup({ serviceName: null, serviceVersion: "", environment: undefined });
    capture.report({ message: "m" });
    await capture.flush();

    expect(Object.keys(sent[0].body).sort()).toEqual(["events", "sessionId", "userAgent"]);
  });

  it("sends a full batch at once and keeps the queue bounded", async () => {
    let fail = true;
    const sent: unknown[] = [];
    const { capture } = setup({
      send: async (_u, init) => {
        if (fail) throw new Error("offline");
        sent.push(JSON.parse(String(init.body)));
      },
    });
    for (let i = 0; i < MAX_QUEUE + 30; i++) capture.report({ message: `e${i}` });
    await vi.waitFor(() => expect(capture.pending()).toBe(MAX_QUEUE));

    fail = false;
    await capture.flush();
    expect(sent).toHaveLength(1);
    expect((sent[0] as { events: unknown[] }).events).toHaveLength(MAX_BATCH);
    expect(capture.pending()).toBe(MAX_QUEUE - MAX_BATCH);
  });

  it("requeues a failed send for the next flush", async () => {
    let calls = 0;
    const { capture } = setup({
      send: async () => {
        calls++;
        if (calls === 1) throw new Error("offline");
      },
    });
    capture.report({ message: "kept" });
    await capture.flush();
    expect(capture.pending()).toBe(1);
    await capture.flush();
    expect(capture.pending()).toBe(0);
  });

  it("flushes with keepalive when the page hides", async () => {
    const { win, doc, sent, capture } = setup();
    capture.report({ message: "a" });
    win.fire("pagehide", {});
    await vi.waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].init.keepalive).toBe(true);

    capture.report({ message: "b" });
    doc.visibilityState = "visible";
    doc.fire("visibilitychange", {});
    expect(capture.pending()).toBe(1);
    doc.visibilityState = "hidden";
    doc.fire("visibilitychange", {});
    await vi.waitFor(() => expect(sent).toHaveLength(2));
  });

  // TOBS-222: the replay recorder takes 48 KiB of the page's 64 KiB keepalive allowance, and a keepalive request over
  // what is left is refused whole. A hide-time batch is cut to the relay's share; the rest waits for a regular flush.
  it("sends on hide only what fits the relay's keepalive share, and the rest with the next flush", async () => {
    const { win, sent, capture, tick } = setup();
    for (let i = 0; i < 20; i++) capture.report({ message: `m${i}`, stack: `${i}`.padEnd(3000, "x") });

    win.fire("pagehide", {});
    await vi.waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].init.keepalive).toBe(true);
    expect(byteLength(String(sent[0].init.body))).toBeLessThanOrEqual(RELAY_KEEPALIVE_BUDGET_BYTES);
    const first = sent[0].body.events.map((e) => e.message);
    expect(first.length).toBeGreaterThan(0);
    expect(capture.pending()).toBe(20 - first.length);

    tick();
    await vi.waitFor(() => expect(capture.pending()).toBe(0));
    expect(sent.flatMap((s) => s.body.events.map((e) => e.message))).toEqual(Array.from({ length: 20 }, (_, i) => `m${i}`));
  });

  it("keeps two hide-time batches in flight within the share together", async () => {
    const posted: string[] = [];
    const { win, doc, capture } = setup({
      send: (_url, init) => {
        posted.push(String(init.body));
        return new Promise(() => {}); // still in flight
      },
    });
    for (let i = 0; i < 20; i++) capture.report({ message: `m${i}`, stack: `${i}`.padEnd(3000, "x") });

    doc.visibilityState = "hidden";
    doc.fire("visibilitychange", {});
    win.fire("pagehide", {});
    await vi.waitFor(() => expect(posted.length).toBeGreaterThan(0));
    expect(posted.reduce((n, b) => n + byteLength(b), 0)).toBeLessThanOrEqual(RELAY_KEEPALIVE_BUDGET_BYTES);
  });

  it("bounds every post by a deadline, requeuing a batch that misses it", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    let signal: AbortSignal | undefined;
    const { capture } = setup({
      send: (_url, init) =>
        new Promise((_resolve, reject) => {
          signal = init.signal ?? undefined;
          signal?.addEventListener("abort", () => reject(signal!.reason));
        }),
    });
    capture.report({ message: "slow" });
    const flushed = capture.flush();
    expect(signal).toBeInstanceOf(AbortSignal);
    await vi.advanceTimersByTimeAsync(120_000);
    await flushed;
    expect(signal!.aborted).toBe(true);
    expect(capture.pending()).toBe(1);
  });

  it("unhooks on stop, flushes once and ignores later reports", async () => {
    const { win, doc, sent, capture } = setup();
    expect(win.count()).toBe(3);
    expect(doc.count()).toBe(1);
    capture.report({ message: "last" });
    capture.stop();
    capture.stop();
    expect(win.count()).toBe(0);
    expect(doc.count()).toBe(0);
    await vi.waitFor(() => expect(sent).toHaveLength(1));

    capture.report({ message: "after" });
    win.fire("error", { message: "after", target: win });
    expect(capture.pending()).toBe(0);
  });

  describe("error URLs under the replay's masking level (TOBS-109)", () => {
    // A script error's file, a failed resource and a host-reported error, each with a path worth hiding.
    function reportAll(capture: ReturnType<typeof setup>["capture"], win: ReturnType<typeof setup>["win"]) {
      win.fire("error", { message: "boom", error: new Error("boom"), filename: `${ORIGIN}/customers/jane-doe/app.js?v=3`, target: win });
      win.fire("error", { target: { tagName: "IMG", src: "https://cdn.example/avatars/jane.png?sig=1" } });
      capture.report({ kind: "dotnet", message: "m", url: "/orders/42#top" });
      capture.report({ message: "no url" });
    }
    const urls = (sent: ReturnType<typeof setup>["sent"], i = 0) => (sent[i].body.events as unknown as { url?: string }[]).map((e) => e.url);

    it("masks every path segment under strict, exactly as the replay masks paths", async () => {
      const { win, sent, capture } = setup({ maskingLevel: () => "strict" });
      reportAll(capture, win);
      await capture.flush();
      expect(urls(sent)).toEqual(["/*********/********/******", "https://cdn.example/*******/********", "/******/**", undefined]);
    });

    it.each(["default", "inputs"] as const)("keeps today's paths at %s (query strings and fragments dropped)", async (level) => {
      const { win, sent, capture } = setup({ maskingLevel: () => level });
      reportAll(capture, win);
      await capture.flush();
      expect(urls(sent)).toEqual(["/customers/jane-doe/app.js", "https://cdn.example/avatars/jane.png", "/orders/42", undefined]);
    });

    it("keeps today's paths when no level is wired (the option is absent)", async () => {
      const { win, sent, capture } = setup();
      reportAll(capture, win);
      await capture.flush();
      expect(urls(sent)).toEqual(["/customers/jane-doe/app.js", "https://cdn.example/avatars/jane.png", "/orders/42", undefined]);
    });

    it("masks as strict while the level is not yet known, and applies the level in force when each batch is sent", async () => {
      let level: "inputs" | null = null;
      const { sent, capture } = setup({ maskingLevel: () => level });
      capture.report({ message: "early", url: "/customers/42" });
      await capture.flush();
      level = "inputs";
      capture.report({ message: "later", url: "/customers/43" });
      await capture.flush();
      expect([urls(sent, 0), urls(sent, 1)]).toEqual([["/*********/**"], ["/customers/43"]]);
    });

    it("decides per batch, so an error queued before the level resolved is sent at the level resolved", async () => {
      let level: "default" | "strict" | null = null;
      const { sent, capture } = setup({ maskingLevel: () => level });
      capture.report({ message: "queued", url: "/customers/42" });
      level = "default";
      await capture.flush();
      level = "strict";
      capture.report({ message: "raised", url: "/customers/42" });
      await capture.flush();
      expect([urls(sent, 0), urls(sent, 1)]).toEqual([["/customers/42"], ["/*********/**"]]);
    });

    it("records a data: URL as its media type alone at every level", async () => {
      for (const level of ["strict", "default", "inputs"] as const) {
        const { win, sent, capture } = setup({ maskingLevel: () => level });
        win.fire("error", { target: { tagName: "IMG", src: "data:image/png;base64,iVBORw0KGgoAAAANSUhEUg" } });
        await capture.flush();
        expect(urls(sent)).toEqual(["data:image/png"]);
      }
    });
  });

  it("uses the global fetch and timers by default", async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn(async () => new Response(null, { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    const win = target();
    const capture = installErrorCapture({
      target: win,
      ingestUrl: "/ingest/client",
      projectKey: "k",
      sessionId: () => null,
      origin: ORIGIN,
      userAgent: "ua",
    });
    capture.report({ message: "via fetch" });
    await vi.advanceTimersByTimeAsync(ERROR_FLUSH_MS);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    capture.stop();
  });
});
