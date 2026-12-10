import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { MAX_MESSAGE, MAX_STACK, toPayload } from "./sink";
import { byteLength, ingestTimeoutMs, RELAY_KEEPALIVE_BUDGET_BYTES } from "./ingestBudget";
import type { AppError, ErrorKind } from "./stores/errors.svelte";

const cfg = vi.hoisted(() => ({ clientProjectKey: "" }));
vi.mock("./config", () => ({ loadConfig: async () => ({ ...cfg }) }));
vi.mock("./replay/recorder", () => ({ currentSessionId: () => "sess-1" }));

// tamp-observer#14: this function had `level: e.kind === "console" ? "error" : "error"` -- a
// conditional that returned the same value whichever way it went, so every client event reached the
// server as ERROR and the server's WARN path was unreachable.
//
// An exhaustive Record<ErrorKind, ...> now makes a missing kind a compile error, but that only
// catches an OMISSION. It would not catch someone setting every value to "error" again, which is
// precisely the original bug. These assert the actual values.

const error = (kind: ErrorKind, over: Partial<AppError> = {}): AppError => ({
  kind,
  context: "test",
  message: "boom",
  at: "2026-11-25T12:00:00.000Z",
  ...over,
});

describe("toPayload level mapping", () => {
  it("reports console-sourced events at warn", () => {
    // Only console.error is patched, so a "console" event is app code choosing to log --
    // not a failure the app suffered. Reporting it as ERROR made log noise indistinguishable
    // from a real fault, which is the thing this product exists to prevent.
    expect(toPayload(error("console")).level).toBe("warn");
  });

  it("reports every other kind at error", () => {
    const kinds: ErrorKind[] = [
      "network", "timeout", "server", "client", "render", "script", "unhandled",
    ];
    for (const kind of kinds) {
      expect(toPayload(error(kind)).level, kind).toBe("error");
    }
  });

  it("does not collapse to a single level (the #14 regression)", () => {
    // The guard with teeth: if someone sets every entry to the same value again, this fails.
    const levels = new Set(
      (["console", "network", "server", "unhandled"] as ErrorKind[]).map((k) => toPayload(error(k)).level),
    );
    expect(levels.size).toBeGreaterThan(1);
  });
});

describe("toPayload passthrough", () => {
  it("carries the discriminator and the diagnostic fields through", () => {
    const p = toPayload(error("server", { url: "/api/x", status: 503, stack: "at foo" }));

    expect(p.kind).toBe("server");
    expect(p.message).toBe("boom");
    expect(p.url).toBe("/api/x");
    expect(p.status).toBe(503);
    expect(p.stack).toBe("at foo");
  });

  it("scrubs the url before it leaves: no query string or fragment, same-origin as a path (TOBS-110)", () => {
    const same = toPayload(error("client", { url: `${location.origin}/api/issues?q=jane%40example.com#top` }));
    const relative = toPayload(error("client", { url: "/callback?code=abc&state=xyz" }));
    const cross = toPayload(error("network", { url: "https://idp.example/token?client_secret=s" }));
    const none = toPayload(error("script"));

    expect(same.url).toBe("/api/issues");
    expect(relative.url).toBe("/callback");
    expect(cross.url).toBe("https://idp.example/token");
    expect(none.url).toBeUndefined();
  });

  it("never sends an exceptionType, so the UI's own errors keep grouping by message (TOBS-104)", () => {
    for (const kind of ["render", "script", "unhandled", "server"] as ErrorKind[]) {
      expect(toPayload(error(kind, { stack: "TypeError: x\n    at f" })), kind).not.toHaveProperty("exceptionType");
    }
  });

  it("clips a long message and stack to their documented limits, marking the cut (TOBS-222)", () => {
    const p = toPayload(error("script", { message: "m".repeat(MAX_MESSAGE * 3), stack: "s".repeat(MAX_STACK * 3) }));

    expect(p.message).toHaveLength(MAX_MESSAGE);
    expect(p.message.endsWith("\u2026")).toBe(true);
    expect(p.stack).toHaveLength(MAX_STACK);
    expect(p.stack!.endsWith("\u2026")).toBe(true);
    // At the limit nothing is cut.
    const exact = toPayload(error("script", { message: "m".repeat(MAX_MESSAGE), stack: "s".repeat(MAX_STACK) }));
    expect(exact.message).toBe("m".repeat(MAX_MESSAGE));
    expect(exact.stack).toBe("s".repeat(MAX_STACK));
  });

  it("parses the captured timestamp", () => {
    expect(toPayload(error("render")).atUnixMs).toBe(Date.parse("2026-11-25T12:00:00.000Z"));
  });

  it("falls back to now when the timestamp is unparseable rather than sending NaN", () => {
    const before = Date.now();
    const p = toPayload(error("render", { at: "not a date" }));

    expect(Number.isNaN(p.atUnixMs)).toBe(false);
    expect(p.atUnixMs).toBeGreaterThanOrEqual(before);
  });
});

// The transport half: installClientSink wires the store to /ingest/client. Each test gets fresh sink and
// error-store modules (both hold module state), a fake fetch, and fake timers for the flush interval.
describe("installClientSink", () => {
  const fetchMock = vi.fn();
  let sink: typeof import("./sink");
  let errors: typeof import("./stores/errors.svelte").errors;

  beforeEach(async () => {
    vi.useFakeTimers();
    vi.spyOn(console, "error").mockImplementation(() => {});
    cfg.clientProjectKey = "client-key";
    fetchMock.mockReset();
    fetchMock.mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    vi.resetModules();
    sink = await import("./sink");
    errors = (await import("./stores/errors.svelte")).errors;
  });

  afterEach(() => {
    sink.stopClientSink();
    vi.useRealTimers();
  });

  const capture = (message: string, over: Partial<AppError> = {}) =>
    errors.capture({ kind: "server", context: "test", message, ...over }, { echo: false });
  const sentEvents = (call: number): { message: string }[] =>
    JSON.parse(fetchMock.mock.calls[call][1].body as string).events;

  it("stays unregistered when the deployment has no client project key", async () => {
    cfg.clientProjectKey = "";
    await sink.installClientSink();

    capture("boom");
    await vi.advanceTimersByTimeAsync(10000);

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("forwards errors captured before it installed, oldest first", async () => {
    capture("first");
    capture("second");

    await sink.installClientSink();
    await vi.advanceTimersByTimeAsync(0);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe("/ingest/client");
    expect(init.headers["X-Tamp-Project-Key"]).toBe("client-key");
    const body = JSON.parse(init.body as string);
    expect(body.sessionId).toBe("sess-1");
    expect(body.events.map((e: { message: string }) => e.message)).toEqual(["first", "second"]);
  });

  it("states no service, version or environment, so the relay files the observer's own UI as before", async () => {
    await sink.installClientSink();
    capture("typed", { kind: "script", stack: "TypeError: typed" });
    await vi.advanceTimersByTimeAsync(5000);

    const body = JSON.parse(fetchMock.mock.calls[0][1].body as string);
    expect(body).not.toHaveProperty("serviceName");
    expect(body).not.toHaveProperty("serviceVersion");
    expect(body).not.toHaveProperty("deploymentEnvironment");
    expect(body.events[0]).toMatchObject({ message: "typed" });
    expect(body.events[0]).not.toHaveProperty("exceptionType");
  });

  it("batches captures and ships them on the flush interval", async () => {
    await sink.installClientSink();
    capture("a");
    capture("b");
    expect(fetchMock).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(5000);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(sentEvents(0).map((e) => e.message)).toEqual(["a", "b"]);
  });

  it("flushes early once a full batch of 25 is queued, and never sends more than 25 at once", async () => {
    await sink.installClientSink();
    for (let i = 0; i < 30; i++) capture(`m${i}`);
    await vi.advanceTimersByTimeAsync(0);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(sentEvents(0)).toHaveLength(25);

    await vi.advanceTimersByTimeAsync(5000);
    expect(sentEvents(1).map((e) => e.message)).toEqual(["m25", "m26", "m27", "m28", "m29"]);
  });

  it("never forwards failures of its own relays, which would feed the sink", async () => {
    await sink.installClientSink();
    capture("relay", { url: "/ingest/client" });
    capture("replay", { url: "https://host.invalid/ingest/replay" });
    capture("real", { url: "/api/issues" });

    await vi.advanceTimersByTimeAsync(5000);

    expect(sentEvents(0).map((e) => e.message)).toEqual(["real"]);
  });

  it("requeues a batch that failed to send and retries it on the next flush", async () => {
    fetchMock.mockRejectedValueOnce(new TypeError("offline"));
    await sink.installClientSink();
    capture("kept");

    await vi.advanceTimersByTimeAsync(5000);
    await vi.advanceTimersByTimeAsync(5000);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(sentEvents(1).map((e) => e.message)).toEqual(["kept"]);
  });

  it("flushes with keepalive when the page is hidden or unloaded", async () => {
    await sink.installClientSink();

    capture("on hide");
    vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    await vi.advanceTimersByTimeAsync(0);

    capture("on pagehide");
    window.dispatchEvent(new Event("pagehide"));
    await vi.advanceTimersByTimeAsync(0);

    expect(fetchMock.mock.calls.map((c) => c[1].keepalive)).toEqual([true, true]);
    expect(sentEvents(0).map((e) => e.message)).toEqual(["on hide"]);
    expect(sentEvents(1).map((e) => e.message)).toEqual(["on pagehide"]);
  });

  // TOBS-222: the browser refuses a keepalive request whole once the page's keepalive bodies pass 64 KiB, and the
  // replay recorder takes 48 KiB of that. A hide-time batch is cut to the relay's share; the rest waits in memory.
  describe("on the way out", () => {
    const hide = () => {
      vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
      document.dispatchEvent(new Event("visibilitychange"));
    };
    const bodyBytes = (call: number) => byteLength(fetchMock.mock.calls[call][1].body as string);
    // Under MAX_BATCH events, so no early regular flush; together far over the relay's share.
    const captureMany = (n: number) => {
      for (let i = 0; i < n; i++) capture(`m${i}`, { kind: "script", stack: `${i}`.padEnd(3000, "x") });
    };

    it("sends only what fits the relay's keepalive share, oldest first, and the rest with the next flush", async () => {
      await sink.installClientSink();
      captureMany(20);

      hide();
      await vi.advanceTimersByTimeAsync(0);

      expect(fetchMock).toHaveBeenCalledTimes(1);
      expect(fetchMock.mock.calls[0][1].keepalive).toBe(true);
      expect(bodyBytes(0)).toBeLessThanOrEqual(RELAY_KEEPALIVE_BUDGET_BYTES);
      const first = sentEvents(0).map((e) => e.message);
      expect(first.length).toBeGreaterThan(0);
      expect(first.length).toBeLessThan(20);
      // The body is exactly what the relay expects, just shorter.
      expect(JSON.parse(fetchMock.mock.calls[0][1].body as string)).toMatchObject({ sessionId: "sess-1" });

      // The page lived on (a tab switch): the remainder goes with the regular flush, in order, nothing lost.
      await vi.advanceTimersByTimeAsync(5000);
      const rest = fetchMock.mock.calls.slice(1).flatMap((_, i) => sentEvents(i + 1).map((e) => e.message));
      expect([...first, ...rest]).toEqual(Array.from({ length: 20 }, (_, i) => `m${i}`));
    });

    it("keeps two hide-time batches in flight within the share together, sending nothing it cannot fit", async () => {
      fetchMock.mockImplementation(() => new Promise(() => {})); // the first batch is still in flight
      await sink.installClientSink();
      captureMany(20);

      hide();
      window.dispatchEvent(new Event("pagehide"));
      await vi.advanceTimersByTimeAsync(0);

      const sent = fetchMock.mock.calls.map((_, i) => bodyBytes(i));
      expect(sent.reduce((a, b) => a + b, 0)).toBeLessThanOrEqual(RELAY_KEEPALIVE_BUDGET_BYTES);
      expect(fetchMock.mock.calls.every((c) => c[1].keepalive === true)).toBe(true);
    });

    it("bounds every relay post by a deadline scaled to its body, and requeues a batch that misses it", async () => {
      fetchMock.mockImplementationOnce(
        (_url: string, init: RequestInit) =>
          new Promise((_resolve, reject) => init.signal!.addEventListener("abort", () => reject(init.signal!.reason))),
      );
      await sink.installClientSink();
      capture("slow");

      await vi.advanceTimersByTimeAsync(5000);
      expect(fetchMock.mock.calls[0][1].signal).toBeInstanceOf(AbortSignal);
      await vi.advanceTimersByTimeAsync(ingestTimeoutMs(bodyBytes(0)));
      expect(fetchMock.mock.calls[0][1].signal.aborted).toBe(true);

      await vi.advanceTimersByTimeAsync(5000);
      expect(sentEvents(fetchMock.mock.calls.length - 1).map((e) => e.message)).toEqual(["slow"]);
    });
  });

  it("ignores a visibility change that is not a hide", async () => {
    await sink.installClientSink();
    capture("x");
    document.dispatchEvent(new Event("visibilitychange"));
    await vi.advanceTimersByTimeAsync(0);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("stops forwarding and flushing once stopped", async () => {
    await sink.installClientSink();
    sink.stopClientSink();

    capture("after stop");
    await vi.advanceTimersByTimeAsync(20000);

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("sends nothing on pagehide or a hide once stopped, even with events still queued (TOBS-223)", async () => {
    await sink.installClientSink();
    capture("queued before stop");
    sink.stopClientSink();

    window.dispatchEvent(new Event("pagehide"));
    vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    await vi.advanceTimersByTimeAsync(20000);

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("does not finish an install that was stopped while its config was loading (TOBS-224)", async () => {
    const pending = sink.installClientSink();
    sink.stopClientSink();
    await pending;

    capture("after a stop during load");
    window.dispatchEvent(new Event("pagehide"));
    await vi.advanceTimersByTimeAsync(20000);

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("keeps a single flush timer when installed twice without a stop (TOBS-224)", async () => {
    const live = new Set<number>();
    const set = window.setInterval.bind(window);
    const clear = window.clearInterval.bind(window);
    vi.spyOn(window, "setInterval").mockImplementation(((handler: TimerHandler, ms?: number) => {
      const id = set(handler, ms);
      live.add(id);
      return id;
    }) as typeof window.setInterval);
    vi.spyOn(window, "clearInterval").mockImplementation(((id?: number) => {
      if (id !== undefined) live.delete(id);
      clear(id);
    }) as typeof window.clearInterval);

    await sink.installClientSink();
    await sink.installClientSink();
    expect(live.size).toBe(1);

    sink.stopClientSink();
    expect(live.size).toBe(0);
  });

  it("leaves exactly one pagehide and one visibilitychange listener after start, stop, start (TOBS-223)", async () => {
    // Tracks what is registered right now, by the same rules as the DOM: one entry per (type, listener) pair.
    const live = new Map<string, Set<unknown>>();
    const track = (target: Window | Document) => {
      const add = target.addEventListener.bind(target);
      const remove = target.removeEventListener.bind(target);
      vi.spyOn(target, "addEventListener").mockImplementation((type: string, listener: unknown, options?: unknown) => {
        if (!live.has(type)) live.set(type, new Set());
        live.get(type)!.add(listener);
        add(type, listener as EventListener, options as AddEventListenerOptions);
      });
      vi.spyOn(target, "removeEventListener").mockImplementation((type: string, listener: unknown, options?: unknown) => {
        live.get(type)?.delete(listener);
        remove(type, listener as EventListener, options as EventListenerOptions);
      });
    };
    track(window);
    track(document);

    await sink.installClientSink();
    sink.stopClientSink();
    expect(live.get("pagehide")?.size ?? 0).toBe(0);
    expect(live.get("visibilitychange")?.size ?? 0).toBe(0);

    await sink.installClientSink();
    expect(live.get("pagehide")?.size).toBe(1);
    expect(live.get("visibilitychange")?.size).toBe(1);

    // And the one pair still works: a hide after the restart flushes once.
    capture("after restart");
    window.dispatchEvent(new Event("pagehide"));
    await vi.advanceTimersByTimeAsync(0);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][1].keepalive).toBe(true);
  });
});
