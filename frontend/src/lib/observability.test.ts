import { beforeEach, describe, expect, it, vi } from "vitest";

// The observability adapter patches fetch, XHR, console.error and the window error hooks so every failure
// lands in the error store without per-call-site code. Each test installs it over fakes (a scripted fetch,
// a scripted XHR) into a fresh error store, then asserts what was captured and what the caller got back.

const fetchMock = vi.fn();
let errors: typeof import("./stores/errors.svelte").errors;
// The console.error underneath the patch: what "the native console" means for these tests.
let nativeConsole: ReturnType<typeof vi.fn<(...args: unknown[]) => void>>;

// A minimal XMLHttpRequest stand-in: records listeners and lets the test fire load/error/timeout.
class FakeXhr {
  status = 0;
  statusText = "";
  listeners: Record<string, (() => void)[]> = {};
  opened: unknown[] = [];
  sent: unknown[] = [];
  open(...args: unknown[]) {
    this.opened = args;
  }
  send(...args: unknown[]) {
    this.sent = args;
  }
  addEventListener(type: string, fn: () => void) {
    (this.listeners[type] ??= []).push(fn);
  }
  fire(type: string, status = 0, statusText = "") {
    this.status = status;
    this.statusText = statusText;
    for (const fn of this.listeners[type] ?? []) fn();
  }
}

beforeEach(async () => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("XMLHttpRequest", class extends FakeXhr {});
  nativeConsole = vi.fn<(...args: unknown[]) => void>();
  vi.spyOn(console, "error").mockImplementation(nativeConsole);
  vi.resetModules();
  errors = (await import("./stores/errors.svelte")).errors;
  (await import("./observability")).installClientObservability();
});

const captured = () => errors.recent.map(({ kind, context, message, status }) => ({ kind, context, message, status }));

describe("fetch patch", () => {
  it("passes a successful response through untouched and captures nothing", async () => {
    const res = new Response("ok", { status: 200 });
    fetchMock.mockResolvedValue(res);

    expect(await fetch("/api/projects")).toBe(res);
    expect(errors.recent).toHaveLength(0);
  });

  it("captures a 5xx as a server error and a 4xx as a client error", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 503, statusText: "Service Unavailable" }));
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 404, statusText: "Not Found" }));

    await fetch("/api/projects");
    await fetch("http://localhost:3000/api/issues?x=1", { method: "post" });

    expect(captured()).toEqual([
      { kind: "client", context: "POST /api/issues", message: "404 Not Found", status: 404 },
      { kind: "server", context: "GET /api/projects", message: "503 Service Unavailable", status: 503 },
    ]);
  });

  it("reads the method and url from a Request object", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 500 }));
    await fetch(new Request("http://localhost:3000/api/x", { method: "DELETE" }));
    expect(captured()[0].context).toBe("DELETE /api/x");
  });

  it.each([
    ["a 401 (pre-auth)", "/api/projects", 401],
    ["the admission 403 on /api/me", "/api/me", 403],
    ["a failure of the client relay", "/ingest/client", 500],
    ["a failure of the replay relay", "/ingest/replay", 500],
  ])("does not capture %s, which is expected control flow", async (_label, url, status) => {
    fetchMock.mockResolvedValue(new Response(null, { status }));
    await fetch(url);
    expect(errors.recent).toHaveLength(0);
  });

  it("still captures a 403 on any endpoint other than /api/me", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 403 }));
    await fetch("/api/admin/users");
    expect(captured()[0].kind).toBe("client");
  });

  it("applies a default timeout signal, but keeps a caller's own signal", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 200 }));
    const own = new AbortController().signal;

    await fetch("/api/a");
    await fetch("/api/b", { signal: own });

    expect(fetchMock.mock.calls[0][1].signal).toBeInstanceOf(AbortSignal);
    expect(fetchMock.mock.calls[1][1].signal).toBe(own);
  });

  // TOBS-222: a flat 15 s timed a large replay chunk out on every attempt. The app's own uploads carry a deadline scaled
  // to their body, set by the sender, which the patch must neither replace nor shorten.
  it("adds no default timeout to the app's own telemetry, leaving the sender's deadline in place", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 202 }));
    const deadline = new AbortController().signal;
    const chunk = new Request("http://localhost:3000/ingest/replay", { method: "POST", body: "{}", signal: deadline });

    await fetch(chunk);
    await fetch("/ingest/client", { method: "POST", body: "{}", keepalive: true });
    await fetch("/ingest/client", { method: "POST", body: "{}", signal: deadline });

    expect(fetchMock.mock.calls[0][0]).toBe(chunk);
    expect(fetchMock.mock.calls[0][1]).toBeUndefined();
    expect(fetchMock.mock.calls[1][1]).not.toHaveProperty("signal");
    expect(fetchMock.mock.calls[2][1].signal).toBe(deadline);
  });

  it("turns a same-origin API network failure into a 503 so callers never hang on a throw", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));

    const res = await fetch("/api/projects");

    expect(res.status).toBe(503);
    expect(res.statusText).toBe("Service Unavailable");
    expect(captured()).toEqual([
      { kind: "network", context: "GET /api/projects", message: "Failed to fetch", status: undefined },
    ]);
  });

  it("turns a same-origin API timeout into a 504 and captures it as a timeout", async () => {
    fetchMock.mockRejectedValue(new DOMException("signal timed out", "TimeoutError"));

    const res = await fetch("/api/slow");

    expect(res.status).toBe(504);
    expect(captured()[0].kind).toBe("timeout");
  });

  it("captures but rethrows failures of other origins, which keep their own throw-based handling", async () => {
    const boom = new TypeError("Failed to fetch");
    fetchMock.mockRejectedValue(boom);

    await expect(fetch("https://idp.example.invalid/.well-known/openid-configuration")).rejects.toBe(boom);
    expect(captured()[0]).toMatchObject({ kind: "network", context: "GET /.well-known/openid-configuration" });
  });

  it("keeps the raw url as the context when it cannot be parsed, and does not mask the failure", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    await expect(fetch("http://[bad/api/x")).rejects.toThrow("Failed to fetch");
    expect(captured()[0].context).toBe("GET http://[bad/api/x");
  });

  // TOBS-220: a navigation aborts a replay chunk upload still in flight. That is the sender's business (the recorder
  // retries, the sink requeues), never an application error: no capture, no toast, the rejection passed through.
  it.each([
    ["an aborted replay upload", "/ingest/replay", new TypeError("Failed to fetch")],
    ["a replay upload aborted with an AbortError", "https://api.example.invalid/ingest/replay", new DOMException("aborted", "AbortError")],
    ["a timed-out replay upload", "/ingest/replay", new DOMException("signal timed out", "TimeoutError")],
    ["a failed client relay batch", "/ingest/client", new TypeError("Failed to fetch")],
    ["a failed masking policy read", "/observer/ingest/replay/policy?x=1", new TypeError("Failed to fetch")],
  ])("never reports %s as an error, and rethrows it untouched", async (_label, url, failure) => {
    fetchMock.mockRejectedValue(failure);

    await expect(fetch(url, { method: "POST", body: "{}", keepalive: true })).rejects.toBe(failure);
    await expect(fetch(new Request(new URL(url, "http://localhost:3000"), { method: "POST", body: "{}" }))).rejects.toBe(failure);

    expect(errors.recent).toHaveLength(0);
    expect(errors.last).toBeNull();
    expect(nativeConsole).not.toHaveBeenCalled();
  });

  it("still reports a network failure of an app route that merely mentions ingest", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    await fetch("/api/ingest/replay-sessions");
    expect(captured()[0]).toMatchObject({ kind: "network", context: "GET /api/ingest/replay-sessions" });
  });

  it("rethrows a same-origin failure outside /api", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    await expect(fetch("/config.json")).rejects.toThrow("Failed to fetch");
  });
});

describe("XHR patch", () => {
  function request(method = "get", url = "/api/legacy"): FakeXhr {
    const xhr = new XMLHttpRequest() as unknown as FakeXhr;
    (xhr as unknown as XMLHttpRequest).open(method, url);
    (xhr as unknown as XMLHttpRequest).send("payload");
    return xhr;
  }

  it("still calls the original open and send", () => {
    const xhr = request("post", "/api/x");
    expect(xhr.opened).toEqual(["post", "/api/x"]);
    expect(xhr.sent).toEqual(["payload"]);
  });

  it("captures network errors and timeouts", () => {
    request().fire("error");
    request().fire("timeout");
    expect(captured()).toEqual([
      { kind: "timeout", context: "GET /api/legacy", message: "XHR timeout", status: undefined },
      { kind: "network", context: "GET /api/legacy", message: "XHR network error", status: undefined },
    ]);
  });

  it("captures error statuses on load, split into server and client", () => {
    request().fire("load", 502, "Bad Gateway");
    request().fire("load", 400, "Bad Request");
    request().fire("load", 200, "OK");
    expect(captured().map((c) => [c.kind, c.message])).toEqual([
      ["client", "400 Bad Request"],
      ["server", "502 Bad Gateway"],
    ]);
  });

  it("never reports a failure of the app's own telemetry endpoints", () => {
    request("post", "/ingest/replay").fire("error");
    request("post", "/ingest/client").fire("timeout");
    request("post", "/ingest/client").fire("load", 503);
    expect(errors.recent).toHaveLength(0);
  });

  it("applies the same expected-status rules as fetch", () => {
    request("get", "/api/me").fire("load", 403);
    request("get", "/api/x").fire("load", 401);
    expect(errors.recent).toHaveLength(0);
  });

  it("labels a request that was sent without open() generically", () => {
    const xhr = new XMLHttpRequest() as unknown as FakeXhr;
    (xhr as unknown as XMLHttpRequest).send();
    xhr.fire("error");
    expect(captured()[0].context).toBe("xhr");
  });
});

describe("console patch", () => {
  it("captures console.error as a console event and still logs the original arguments", () => {
    const err = new Error("bad thing");
    console.error("failed:", err, { id: 7 }, 3);

    expect(captured()[0]).toEqual({
      kind: "console",
      context: "console.error",
      message: 'failed: bad thing {"id":7} 3',
      status: undefined,
    });
    expect(nativeConsole).toHaveBeenCalledWith("failed:", err, { id: 7 }, 3);
  });

  it("logs the original call exactly once, without a second echo line", () => {
    nativeConsole.mockClear();
    console.error("once");
    // One call: the original arguments. capture() is told not to echo, so no "[tamp-observer]" line.
    expect(nativeConsole).toHaveBeenCalledTimes(1);
    expect(nativeConsole).toHaveBeenCalledWith("once");
  });

  it("formats an argument JSON cannot serialize instead of failing", () => {
    const cyclic: Record<string, unknown> = {};
    cyclic.self = cyclic;
    console.error(cyclic);
    expect(captured()[0].message).toBe("[object Object]");
  });

  it("names an Error with no message by its type", () => {
    console.error(new RangeError(""));
    expect(captured()[0].message).toBe("RangeError");
  });
});

describe("global hooks", () => {
  it("captures an uncaught script error with its stack", () => {
    const err = new Error("kaboom");
    window.dispatchEvent(new ErrorEvent("error", { error: err, message: "Uncaught Error: kaboom" }));

    expect(errors.recent[0]).toMatchObject({ kind: "script", context: "window.error", message: "kaboom", stack: err.stack });
  });

  it("falls back to the event message when there is no error object", () => {
    window.dispatchEvent(new ErrorEvent("error", { message: "Script error." }));
    expect(errors.recent[0].message).toBe("Script error.");
  });

  it("captures a resource load failure against the element that failed", () => {
    const img = document.createElement("img");
    img.src = "http://localhost:3000/missing.png";
    document.body.appendChild(img);

    img.dispatchEvent(new Event("error"));

    expect(errors.recent[0]).toMatchObject({
      kind: "script",
      context: "resource img",
      message: "Failed to load http://localhost:3000/missing.png",
      url: "http://localhost:3000/missing.png",
    });
  });

  it("captures an unhandled promise rejection", () => {
    const reason = new Error("nobody awaited me");
    const e = new Event("unhandledrejection") as Event & { reason: unknown };
    e.reason = reason;
    window.dispatchEvent(e);

    expect(errors.recent[0]).toMatchObject({ kind: "unhandled", message: "nobody awaited me", stack: reason.stack });
  });

  it("captures a rejection with a non-Error reason without a stack", () => {
    const e = new Event("unhandledrejection") as Event & { reason: unknown };
    e.reason = "plain string";
    window.dispatchEvent(e);

    expect(errors.recent[0]).toMatchObject({ kind: "unhandled", message: "plain string", stack: undefined });
  });
});
