import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// rrweb needs a real layout engine; the connector's wiring (session id, cookie, endpoints, idempotence) does not, so
// rrweb is replaced by a recorder double, as in recorder.test.ts.
const rr = vi.hoisted(() => {
  const state = { emit: null as null | ((e: unknown) => void), starts: 0, stopped: 0, options: null as unknown };
  const record = Object.assign(
    vi.fn((opts: { emit: (e: unknown) => void }) => {
      state.emit = opts.emit;
      state.options = opts;
      state.starts++;
      return () => {
        state.stopped++;
      };
    }),
    { addCustomEvent: vi.fn((tag: string, payload: unknown) => state.emit?.({ type: 5, data: { tag, payload } })) },
  );
  return { state, record };
});
vi.mock("rrweb", () => ({ record: rr.record }));

import { normalizeConfig, reportError, sessionId, start, stop } from "./browser";
import { SESSION_COOKIE, SESSION_STORAGE_KEY } from "./session";

const ENDPOINT = "https://observer.example";
const CONFIG = { projectKey: "blazor", endpoint: `${ENDPOINT}/`, serviceName: "shop-web", environment: "test", version: "1.2.3" };

interface Posted {
  url: string;
  headers: Headers;
  body: Record<string, unknown>;
}

describe("the browser connector", () => {
  let posted: Posted[];
  let floor: string;

  beforeEach(() => {
    posted = [];
    floor = "inputs";
    sessionStorage.clear();
    document.cookie = `${SESSION_COOKIE}=; Path=/; Max-Age=0`;
    rr.state.starts = 0;
    rr.state.stopped = 0;
    rr.state.options = null;
    vi.stubGlobal("fetch", async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input) === `${ENDPOINT}/ingest/replay/policy`) {
        if (floor === "pending") return new Promise<Response>(() => {});
        return new Response(JSON.stringify({ minimumMaskingLevel: floor, enforced: floor === "strict" }), { status: 200 });
      }
      const req = input instanceof Request ? input : new Request(String(input), init);
      const text = await req.text();
      posted.push({ url: req.url, headers: req.headers, body: text ? JSON.parse(text) : {} });
      return new Response(null, { status: 202 });
    });
  });

  afterEach(() => {
    stop();
    vi.useRealTimers();
  });

  const toReplay = () => posted.filter((p) => p.url === `${ENDPOINT}/ingest/replay`);
  // rrweb starts once the project's masking floor is known, a few microtasks after start().
  const recording = (n = 1) => vi.waitFor(() => expect(rr.state.starts).toBe(n));
  const toClient = () => posted.filter((p) => p.url === `${ENDPOINT}/ingest/client`);

  it.each([[null], [undefined], ["text"], [{}], [{ projectKey: " " , endpoint: "/" }], [{ projectKey: "k" }], [{ projectKey: "k", endpoint: 3 }]])(
    "does nothing for an unusable config: %j",
    (config) => {
      expect(start(config)).toBeNull();
      expect(sessionId()).toBeNull();
      expect(rr.state.starts).toBe(0);
    },
  );

  it("normalizes the config", () => {
    expect(normalizeConfig({ projectKey: " k ", endpoint: " /observer// ", serviceName: 3, environment: " ", version: 7, replay: false })).toEqual({
      projectKey: "k",
      endpoint: "/observer",
      serviceName: null,
      environment: null,
      version: null,
      replay: false,
      errors: true,
      maskingLevel: "default",
    });
    expect(normalizeConfig({ projectKey: "k", endpoint: "", maskingLevel: " Inputs " })?.maskingLevel).toBe("inputs");
    expect(normalizeConfig({ projectKey: "k", endpoint: "", maskingLevel: null })?.maskingLevel).toBe("default");
    // Present but unknown fails closed.
    expect(normalizeConfig({ projectKey: "k", endpoint: "", maskingLevel: "none" })?.maskingLevel).toBe("strict");
    expect(normalizeConfig({ projectKey: "k", endpoint: "", maskingLevel: 0 })?.maskingLevel).toBe("strict");
  });

  it("starts once per page, keeps the tab's session and sets the cookie", async () => {
    const id = start(CONFIG)!;

    expect(id).toMatch(/^[\da-f-]{36}$/);
    expect(sessionId()).toBe(id);
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBe(id);
    expect(document.cookie).toContain(`${SESSION_COOKIE}=${id}`);
    // A second start (the component after the JS initializer) changes nothing.
    expect(start({ ...CONFIG, projectKey: "other" })).toBe(id);
    await recording(1);

    // Stopped and started again in the same tab: the same session continues.
    stop();
    expect(sessionId()).toBeNull();
    expect(start(CONFIG)).toBe(id);
    await recording(2);
  });

  it("ships replay chunks to the configured front door under the session", async () => {
    const id = start(CONFIG);
    await recording();
    rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
    stop();

    await vi.waitFor(() => expect(toReplay()).toHaveLength(1));
    const chunk = toReplay()[0];
    expect(chunk.headers.get("X-Tamp-Project-Key")).toBe("blazor");
    expect(chunk.body.sessionId).toBe(id);
    expect(chunk.body.attributes).toMatchObject({
      "tamp.masking.level": "default",
      "deployment.environment": "test",
      "service.version": "1.2.3",
    });
    expect(rr.state.stopped).toBe(1);
  });

  it("ships reported errors to the client relay, never recording its own posts as network rows", async () => {
    vi.useFakeTimers();
    const id = start(CONFIG);
    reportError({ kind: "dotnet", message: "System.Exception: boom", type: "System.Exception" });
    reportError(null as never);

    // Both timers fire while recording: the error post goes through the recorder's fetch hook.
    await vi.advanceTimersByTimeAsync(5000);
    stop();
    await vi.waitFor(() => expect(toClient()).toHaveLength(1));

    const batch = toClient()[0];
    expect(batch.headers.get("X-Tamp-Project-Key")).toBe("blazor");
    expect(batch.body.sessionId).toBe(id);
    expect(batch.body.events).toEqual([
      expect.objectContaining({ kind: "dotnet", message: "System.Exception: boom", exceptionType: "System.Exception" }),
    ]);
    // The app's identity from the rendered config (TOBS-104), so its errors land under its own service.
    expect(batch.body).toMatchObject({ serviceName: "shop-web", serviceVersion: "1.2.3", deploymentEnvironment: "test" });
    const network = toReplay()
      .flatMap((p) => p.body.events as { type: number; data: { tag?: string } }[])
      .filter((e) => e.type === 5 && e.data.tag === "tamp.network");
    expect(network).toEqual([]);
  });

  it("re-asserts its cookie when the tab becomes active again", () => {
    const id = start(CONFIG);
    document.cookie = `${SESSION_COOKIE}=another-tab-session; Path=/`;

    window.dispatchEvent(new Event("focus"));
    expect(document.cookie).toContain(`${SESSION_COOKIE}=${id}`);

    document.cookie = `${SESSION_COOKIE}=another-tab-session; Path=/`;
    document.dispatchEvent(new Event("visibilitychange"));
    expect(document.cookie).toContain(`${SESSION_COOKIE}=${id}`);

    stop();
    document.cookie = `${SESSION_COOKIE}=another-tab-session; Path=/`;
    window.dispatchEvent(new Event("focus"));
    expect(document.cookie).toContain(`${SESSION_COOKIE}=another-tab-session`);
  });

  it("honours replay and errors being switched off", async () => {
    start({ ...CONFIG, replay: false, errors: false });
    reportError({ message: "dropped" });
    stop();

    expect(rr.state.starts).toBe(0);
    await Promise.resolve();
    expect(posted).toEqual([]);
  });

  it("records at the masking level the host asked for, raised to the project's floor", async () => {
    start({ ...CONFIG, maskingLevel: "inputs" });
    await recording();
    expect(rr.state.options).not.toHaveProperty("maskTextSelector");
    stop();

    floor = "strict";
    start({ ...CONFIG, maskingLevel: "inputs" });
    await recording(2);
    expect(rr.state.options).toMatchObject({ maskTextSelector: "*", blockSelector: expect.any(String) });
    rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
    stop();

    await vi.waitFor(() => expect(toReplay()).toHaveLength(1));
    expect(toReplay()[0].body.attributes).toMatchObject({ "tamp.masking.level": "strict" });
  });
  describe("error URLs follow the level the recorder resolved (TOBS-109)", () => {
    const errorUrls = () => toClient().flatMap((p) => (p.body.events as { url?: string }[]).map((e) => e.url));
    const reportAndStop = async () => {
      reportError({ kind: "dotnet", message: "m", url: `${location.origin}/customers/jane-doe?x=1` });
      stop();
      await vi.waitFor(() => expect(toClient()).toHaveLength(1));
    };

    it("masks paths when the project's floor raised the recording to strict, without asking the policy twice", async () => {
      floor = "strict";
      const policyAsks: string[] = [];
      const inner = globalThis.fetch;
      vi.stubGlobal("fetch", (input: RequestInfo | URL, init?: RequestInit) => {
        if (String(input).endsWith("/policy")) policyAsks.push(String(input));
        return inner(input, init);
      });
      start({ ...CONFIG, maskingLevel: "default" });
      await recording();
      await reportAndStop();
      expect(errorUrls()).toEqual(["/*********/********"]);
      expect(policyAsks).toHaveLength(1);
    });

    it.each(["default", "inputs"] as const)("keeps today's paths when the recording runs at %s", async (level) => {
      start({ ...CONFIG, maskingLevel: level });
      await recording();
      await reportAndStop();
      expect(errorUrls()).toEqual(["/customers/jane-doe"]);
    });

    it("masks while the level is not yet known", async () => {
      floor = "pending";
      start(CONFIG);
      await reportAndStop();
      expect(rr.state.starts).toBe(0);
      expect(errorUrls()).toEqual(["/*********/********"]);
    });

    it("stays masked when the recorder fails to start", async () => {
      rr.record.mockImplementationOnce(() => {
        throw new Error("no recorder here");
      });
      const calls = rr.record.mock.calls.length;
      start({ ...CONFIG, maskingLevel: "inputs" });
      await vi.waitFor(() => expect(rr.record.mock.calls.length).toBe(calls + 1));
      await reportAndStop();
      expect(errorUrls()).toEqual(["/*********/********"]);
    });

    it("uses the configured level when replay is off, since nothing resolves another", async () => {
      start({ ...CONFIG, replay: false, maskingLevel: "strict" });
      await reportAndStop();
      expect(errorUrls()).toEqual(["/*********/********"]);
      posted = [];
      start({ ...CONFIG, replay: false });
      await reportAndStop();
      expect(errorUrls()).toEqual(["/customers/jane-doe"]);
    });
  });
});
