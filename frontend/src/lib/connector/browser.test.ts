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

import {
  normalizeConfig,
  onRecordingRequested,
  replayState,
  reportError,
  sessionId,
  start,
  stop,
  type RecordingRequest,
} from "./browser";
import { SESSION_COOKIE, SESSION_STORAGE_KEY } from "./session";

const ENDPOINT = "https://observer.example";
const CONFIG = { projectKey: "blazor", endpoint: `${ENDPOINT}/`, serviceName: "shop-web", environment: "test", version: "1.2.3" };
/** The host consents by its own policy (ADR 0011): every triggered session streams. */
const PREAPPROVED = { ...CONFIG, replayConsent: "preapproved" };

interface Posted {
  url: string;
  headers: Headers;
  body: Record<string, unknown>;
}

describe("the browser connector", () => {
  let posted: Posted[];
  let floor: string;
  let triggered: boolean;

  beforeEach(() => {
    posted = [];
    floor = "inputs";
    // The server has triggered every session unless a test says otherwise (ADR 0011).
    triggered = true;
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
      // The recorder's directive poll (it passes through the recorder's network hook, so it arrives as a Request).
      const url = input instanceof Request ? input.url : String(input);
      if (url.startsWith(`${ENDPOINT}/ingest/replay/policy?session=`)) {
        return new Response(JSON.stringify({ minimumMaskingLevel: floor, enforced: floor === "strict", record: triggered }), { status: 200 });
      }
      const req = input instanceof Request ? input : new Request(String(input), init);
      const text = await req.text();
      posted.push({ url: req.url, headers: req.headers, body: text ? JSON.parse(text) : {} });
      return new Response(null, { status: 202 });
    });
  });

  afterEach(() => {
    stop();
    onRecordingRequested(null);
    vi.useRealTimers();
  });

  const toReplay = () => posted.filter((p) => p.url === `${ENDPOINT}/ingest/replay`);
  // rrweb starts once the project's masking floor is known, a few microtasks after start().
  const recording = (n = 1) => vi.waitFor(() => expect(rr.state.starts).toBe(n));
  const toClient = () => posted.filter((p) => p.url === `${ENDPOINT}/ingest/client`);
  const inState = (state: string) => vi.waitFor(() => expect(replayState()).toBe(state));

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
      replayConsent: "callback",
      onRecordingRequested: null,
    });
    // Only an explicit pre-approval skips the host's handler.
    expect(normalizeConfig({ projectKey: "k", endpoint: "", replayConsent: "preapproved" })?.replayConsent).toBe("preapproved");
    expect(normalizeConfig({ projectKey: "k", endpoint: "", replayConsent: "yes" })?.replayConsent).toBe("callback");
    expect(normalizeConfig({ projectKey: "k", endpoint: "", replayConsent: true })?.replayConsent).toBe("callback");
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
    const id = start(PREAPPROVED);
    await recording();
    await inState("streaming");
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
      "tamp.replay.consent": "granted",
    });
    expect(rr.state.stopped).toBe(1);
  });

  it("ships reported errors to the client relay, never recording its own posts as network rows", async () => {
    vi.useFakeTimers();
    const id = start(PREAPPROVED);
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
    start({ ...PREAPPROVED, maskingLevel: "inputs" });
    await recording(2);
    await inState("streaming");
    expect(rr.state.options).toMatchObject({ maskTextSelector: "*", blockSelector: expect.any(String) });
    rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
    stop();

    await vi.waitFor(() => expect(toReplay()).toHaveLength(1));
    expect(toReplay()[0].body.attributes).toMatchObject({ "tamp.masking.level": "strict" });
  });
  // Consent is the host's (ADR 0011 section 4): the connector renders nothing, asks the host's handler, and sends
  // nothing of a session the host has not approved.
  describe("replay consent", () => {
    const emitAndStop = async () => {
      rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
      stop();
      for (let i = 0; i < 10; i++) await Promise.resolve();
    };

    it("by default waits for a handler and sends nothing", async () => {
      start(CONFIG);
      await recording();
      await inState("requested");
      await emitAndStop();
      expect(toReplay()).toEqual([]);
    });

    it("sends nothing and asks nothing while the server has not triggered the session", async () => {
      triggered = false;
      const handler = vi.fn();
      start({ ...PREAPPROVED, replayConsent: "callback", onRecordingRequested: handler });
      await recording();
      await inState("buffering");
      await emitAndStop();
      expect(handler).not.toHaveBeenCalled();
      expect(toReplay()).toEqual([]);
    });

    it("asks the handler passed with the config, and an approval streams the session with its verdict", async () => {
      const requests: RecordingRequest[] = [];
      const id = start({ ...CONFIG, onRecordingRequested: (r: RecordingRequest) => requests.push(r) });
      await recording();
      await vi.waitFor(() => expect(requests).toHaveLength(1));
      expect(requests[0].sessionId).toBe(id);
      rr.state.emit?.({ type: 3, timestamp: 1, data: { source: 2 } });
      expect(toReplay()).toEqual([]);

      requests[0].approve();
      requests[0].deny(); // the first answer wins
      await inState("streaming");
      stop();
      await vi.waitFor(() => expect(toReplay()).toHaveLength(1));
      expect(toReplay()[0].body.attributes).toMatchObject({ "tamp.replay.consent": "granted" });
    });

    it("hands a waiting request to a handler registered later", async () => {
      start(CONFIG);
      await recording();
      await inState("requested");

      onRecordingRequested((r) => r.approve());
      await inState("streaming");
    });

    it.each([
      ["denies", (r: RecordingRequest) => r.deny()],
      [
        "throws",
        () => {
          throw new Error("host bug");
        },
      ],
    ])("stops recording and sends nothing when the handler %s", async (_label, handler) => {
      start({ ...CONFIG, onRecordingRequested: handler });
      await recording();
      await inState("stopped");
      expect(rr.state.stopped).toBe(1);
      await emitAndStop();
      expect(toReplay()).toEqual([]);
    });

    it("needs no handler when the host pre-approves by policy", async () => {
      const handler = vi.fn();
      onRecordingRequested(handler);
      start(PREAPPROVED);
      await recording();
      await inState("streaming");
      expect(handler).not.toHaveBeenCalled();
    });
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
