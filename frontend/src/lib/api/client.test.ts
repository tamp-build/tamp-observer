import { beforeEach, describe, expect, it, vi } from "vitest";

// The typed client's middleware: it attaches the bearer, stamps the replay session id for correlation, and
// hands a 401 to the re-auth handler. Exercised through a real request with fetch replaced, so what is
// asserted is the request that would actually leave the browser.

const { sessionId } = vi.hoisted(() => ({ sessionId: { current: null as string | null } }));
vi.mock("../replay/recorder", () => ({ currentSessionId: () => sessionId.current }));

let mod: typeof import("./client");
const fetchMock = vi.fn();

beforeEach(async () => {
  sessionId.current = null;
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response("{}", { status: 200, headers: { "Content-Type": "application/json" } }));
  vi.stubGlobal("fetch", fetchMock);
  vi.resetModules();
  mod = await import("./client");
});

function sent(): Request {
  expect(fetchMock).toHaveBeenCalledTimes(1);
  return fetchMock.mock.calls[0][0] as Request;
}

describe("bearer token", () => {
  it("is absent until set, and trimmed when set", async () => {
    expect(mod.hasToken()).toBe(false);
    mod.setToken("  abc  ");
    expect(mod.hasToken()).toBe(true);

    await mod.api.GET("/api/me");

    expect(sent().headers.get("Authorization")).toBe("Bearer abc");
  });

  it("treats a blank token as signed out rather than sending 'Bearer '", async () => {
    mod.setToken("   ");
    expect(mod.hasToken()).toBe(false);

    await mod.api.GET("/api/me");

    expect(sent().headers.has("Authorization")).toBe(false);
  });

  it("can be cleared", () => {
    mod.setToken("abc");
    mod.setToken(null);
    expect(mod.hasToken()).toBe(false);
  });
});

describe("session correlation", () => {
  it("stamps the active replay session id on every request", async () => {
    sessionId.current = "sess-1";
    await mod.api.GET("/api/me");
    expect(sent().headers.get("X-Tamp-Session-Id")).toBe("sess-1");
  });

  it("sends no session header when nothing is recording", async () => {
    await mod.api.GET("/api/me");
    expect(sent().headers.has("X-Tamp-Session-Id")).toBe(false);
  });
});

describe("unauthorized handling", () => {
  it("calls the registered handler on a 401", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 401 }));
    const handler = vi.fn();
    mod.setUnauthorizedHandler(handler);

    await mod.api.GET("/api/me");

    expect(handler).toHaveBeenCalledTimes(1);
  });

  it("leaves a 403 to the session store: not admitted is not signed out", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 403 }));
    const handler = vi.fn();
    mod.setUnauthorizedHandler(handler);

    await mod.api.GET("/api/me");

    expect(handler).not.toHaveBeenCalled();
  });

  it("tolerates a 401 with no handler registered", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 401 }));
    mod.setUnauthorizedHandler(null);
    const { response } = await mod.api.GET("/api/me");
    expect(response.status).toBe(401);
  });
});
