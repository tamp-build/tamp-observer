import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// Session recording: rrweb is replaced with a fake that hands us its emit callback, so the test decides
// which events were "recorded" and asserts what is shipped, when, and what happens when shipping fails.

const rr = vi.hoisted(() => ({
  emit: null as ((e: unknown) => void) | null,
  stop: vi.fn(),
  options: null as Record<string, unknown> | null,
}));
vi.mock("rrweb", () => ({
  record: (opts: { emit: (e: unknown) => void }) => {
    rr.emit = opts.emit;
    rr.options = opts;
    return rr.stop;
  },
}));

let mod: typeof import("./recorder");
const fetchMock = vi.fn();

beforeEach(async () => {
  vi.useFakeTimers();
  rr.emit = null;
  rr.stop.mockReset();
  fetchMock.mockReset();
  fetchMock.mockResolvedValue(new Response(null, { status: 202 }));
  vi.stubGlobal("fetch", fetchMock);
  vi.resetModules();
  mod = await import("./recorder");
});

afterEach(() => vi.useRealTimers());

function body(call: number): { sessionId: string; events: unknown[]; startUrl: string } {
  return JSON.parse(fetchMock.mock.calls[call][1].body as string);
}

describe("startRecording", () => {
  it("publishes its session id for correlation until stopped", () => {
    expect(mod.currentSessionId()).toBeNull();

    const rec = mod.startRecording("key-1");
    expect(mod.currentSessionId()).toBe(rec.sessionId);
    expect(rec.sessionId).toMatch(/^[0-9a-f-]{36}$/);

    rec.stop();
    expect(mod.currentSessionId()).toBeNull();
  });

  it("masks all inputs at record time", () => {
    mod.startRecording("key-1").stop();
    expect(rr.options?.maskAllInputs).toBe(true);
  });

  it("ships buffered events on the flush interval, under the project key", async () => {
    const rec = mod.startRecording("key-1");
    rr.emit?.({ type: 1 });
    rr.emit?.({ type: 2 });

    await vi.advanceTimersByTimeAsync(5000);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe("/ingest/replay");
    expect(init.headers["X-Tamp-Project-Key"]).toBe("key-1");
    expect(init.keepalive).toBe(false);
    expect(body(0).sessionId).toBe(rec.sessionId);
    expect(body(0).events).toEqual([{ type: 1 }, { type: 2 }]);
    rec.stop();
  });

  it("sends nothing when nothing was recorded", async () => {
    const rec = mod.startRecording("key-1");
    await vi.advanceTimersByTimeAsync(15000);
    expect(fetchMock).not.toHaveBeenCalled();
    rec.stop();
  });

  it("requeues a chunk that failed to send, ahead of newer events", async () => {
    fetchMock.mockRejectedValueOnce(new TypeError("offline"));
    const rec = mod.startRecording("key-1");
    rr.emit?.({ n: 1 });
    await vi.advanceTimersByTimeAsync(5000);

    rr.emit?.({ n: 2 });
    await vi.advanceTimersByTimeAsync(5000);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(body(1).events).toEqual([{ n: 1 }, { n: 2 }]);
    rec.stop();
  });

  it("flushes with keepalive when the page unloads", async () => {
    const rec = mod.startRecording("key-1");
    rr.emit?.({ n: 1 });

    window.dispatchEvent(new Event("beforeunload"));
    await vi.advanceTimersByTimeAsync(0);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][1].keepalive).toBe(true);
    rec.stop();
  });

  it("on stop: stops rrweb, flushes the tail and stops the timer and unload hook", async () => {
    const rec = mod.startRecording("key-1");
    rr.emit?.({ n: 1 });

    rec.stop();
    await vi.advanceTimersByTimeAsync(0);
    expect(rr.stop).toHaveBeenCalledTimes(1);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][1].keepalive).toBe(true);

    rr.emit?.({ n: 2 });
    window.dispatchEvent(new Event("beforeunload"));
    await vi.advanceTimersByTimeAsync(20000);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
