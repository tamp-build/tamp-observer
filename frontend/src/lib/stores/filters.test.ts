import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// The global filters round-trip through the query string so a shared link reproduces what the sender saw.
// The store reads the URL once at construction, so each test sets the URL first and then imports a fresh
// copy of the module.

async function load(url: string) {
  window.history.replaceState({}, "", url);
  vi.resetModules();
  return import("./filters.svelte");
}

beforeEach(() => window.history.replaceState({}, "", "/"));

describe("windowMs", () => {
  it("converts each window key to milliseconds", async () => {
    const { windowMs } = await load("/");
    const hour = 60 * 60 * 1000;
    expect(windowMs("1h")).toBe(hour);
    expect(windowMs("24h")).toBe(24 * hour);
    expect(windowMs("7d")).toBe(7 * 24 * hour);
    expect(windowMs("30d")).toBe(30 * 24 * hour);
  });
});

// Environment and version are the project's entity ids (TOBS-141).
const ENV = "6f1c2d3e-0000-4000-8000-00000000e001";
const ENV2 = "6f1c2d3e-0000-4000-8000-00000000e002";
const VER = "6f1c2d3e-0000-4000-8000-00000000f001";

describe("reading the URL", () => {
  it("defaults to every environment over the last 24h with no version", async () => {
    const { filters } = await load("/p/1/issues");
    expect(filters.env).toBeNull();
    expect(filters.window).toBe("24h");
    expect(filters.version).toBeNull();
    expect(filters.scoped).toBe(false);
    expect(filters.scope).toEqual({});
  });

  it("restores env, window and version from a shared link", async () => {
    const { filters } = await load(`/p/1/issues?env=${ENV}&window=7d&version=${VER}`);
    expect(filters.env).toBe(ENV);
    expect(filters.window).toBe("7d");
    expect(filters.version).toBe(VER);
    expect(filters.scope).toEqual({ environment: ENV, version: VER });
  });

  it("drops an environment or version that is not an id (an old ?env=prod link) from the store and the address", async () => {
    const { filters } = await load("/p/1/issues?env=prod&version=1.2.3&window=7d");
    expect(filters.env).toBeNull();
    expect(filters.version).toBeNull();
    const q = new URLSearchParams(window.location.search);
    expect(q.has("env")).toBe(false);
    expect(q.has("version")).toBe(false);
    expect(q.get("window")).toBe("7d");
  });

  it("ignores a window value it does not know instead of propagating it to the API", async () => {
    const { filters } = await load("/?window=99y");
    expect(filters.window).toBe("24h");
  });
});

describe("writing the URL", () => {
  it("writes each change back to the query string without leaving the page", async () => {
    const { filters } = await load("/p/1/logs?other=keep");
    filters.setEnv(ENV);
    filters.setWindow("1h");
    filters.setVersion(VER);

    expect(window.location.pathname).toBe("/p/1/logs");
    const q = new URLSearchParams(window.location.search);
    expect(q.get("env")).toBe(ENV);
    expect(q.get("window")).toBe("1h");
    expect(q.get("version")).toBe(VER);
    // Unrelated query parameters survive a filter change.
    expect(q.get("other")).toBe("keep");
  });

  it("removes the version parameter when the version filter is cleared", async () => {
    const { filters } = await load(`/?version=${VER}`);
    filters.setVersion(null);

    expect(filters.version).toBeNull();
    expect(new URLSearchParams(window.location.search).has("version")).toBe(false);
  });

  it("replaces history rather than pushing, so filter tweaks do not flood the back button", async () => {
    const { filters } = await load("/");
    const push = vi.spyOn(window.history, "pushState");
    filters.setEnv(ENV2);
    expect(push).not.toHaveBeenCalled();
  });

  it("removes the env parameter when every environment is picked again", async () => {
    const { filters } = await load(`/?env=${ENV}`);
    filters.setEnv(null);
    expect(new URLSearchParams(window.location.search).has("env")).toBe(false);
  });
});

describe("switching project", () => {
  it("clears the environment and version, which belong to the project being left, and keeps the window", async () => {
    const { filters } = await load(`/p/1/issues?env=${ENV}&version=${VER}&window=7d`);
    window.history.replaceState({}, "", `/p/2/issues?env=${ENV}&version=${VER}&window=7d`);

    expect(filters.forProject("2")).toBe(true);

    expect(filters.env).toBeNull();
    expect(filters.version).toBeNull();
    expect(filters.window).toBe("7d");
    const q = new URLSearchParams(window.location.search);
    expect(q.has("env")).toBe(false);
    expect(q.has("version")).toBe(false);
    expect(q.get("window")).toBe("7d");
  });

  it("keeps the scope on the project the link was for, and across pages of one project", async () => {
    const { filters } = await load(`/p/1/issues?env=${ENV}`);
    expect(filters.forProject("1")).toBe(false);
    expect(filters.forProject(undefined)).toBe(false);
    expect(filters.env).toBe(ENV);
  });

  it("keeps a shared link's scope when the app opens outside a project and then lands in one", async () => {
    const { filters } = await load(`/?env=${ENV}`);
    expect(filters.forProject("1")).toBe(false);
    expect(filters.env).toBe(ENV);
    expect(filters.forProject("2")).toBe(true);
    expect(filters.env).toBeNull();
  });
});

describe("scopeQuery", () => {
  it("sends only what is set, so an unscoped read carries no parameter", async () => {
    const { scopeQuery } = await load("/");
    expect(scopeQuery(null, null)).toEqual({});
    expect(scopeQuery(ENV, null)).toEqual({ environment: ENV });
    expect(scopeQuery(null, VER)).toEqual({ version: VER });
  });
});

describe("rangeNanos", () => {
  afterEach(() => vi.useRealTimers());

  it("ends now and spans exactly the selected window, in nanoseconds", async () => {
    vi.useFakeTimers();
    const now = Date.UTC(2026, 11, 1, 12, 0, 0);
    vi.setSystemTime(now);
    const { filters } = await load("/?window=1h");

    const { start, end } = filters.rangeNanos;
    // Exact decimal strings: now * 1e6 is past 2^53, where a Number would round (TOBS-139).
    expect(end).toBe(`${now}000000`);
    expect(BigInt(end) - BigInt(start)).toBe(60n * 60n * 1000n * 1_000_000n);
  });
});
