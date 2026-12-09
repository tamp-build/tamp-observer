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

describe("reading the URL", () => {
  it("defaults to prod over the last 24h with no version", async () => {
    const { filters } = await load("/p/1/issues");
    expect(filters.env).toBe("prod");
    expect(filters.window).toBe("24h");
    expect(filters.version).toBeNull();
  });

  it("restores env, window and version from a shared link", async () => {
    const { filters } = await load("/p/1/issues?env=staging&window=7d&version=1.2.3");
    expect(filters.env).toBe("staging");
    expect(filters.window).toBe("7d");
    expect(filters.version).toBe("1.2.3");
  });

  it("ignores a window value it does not know instead of propagating it to the API", async () => {
    const { filters } = await load("/?window=99y");
    expect(filters.window).toBe("24h");
  });
});

describe("writing the URL", () => {
  it("writes each change back to the query string without leaving the page", async () => {
    const { filters } = await load("/p/1/logs?other=keep");
    filters.setEnv("staging");
    filters.setWindow("1h");
    filters.setVersion("2.0.0");

    expect(window.location.pathname).toBe("/p/1/logs");
    const q = new URLSearchParams(window.location.search);
    expect(q.get("env")).toBe("staging");
    expect(q.get("window")).toBe("1h");
    expect(q.get("version")).toBe("2.0.0");
    // Unrelated query parameters survive a filter change.
    expect(q.get("other")).toBe("keep");
  });

  it("removes the version parameter when the version filter is cleared", async () => {
    const { filters } = await load("/?version=1.0.0");
    filters.setVersion(null);

    expect(filters.version).toBeNull();
    expect(new URLSearchParams(window.location.search).has("version")).toBe(false);
  });

  it("replaces history rather than pushing, so filter tweaks do not flood the back button", async () => {
    const { filters } = await load("/");
    const push = vi.spyOn(window.history, "pushState");
    filters.setEnv("dev");
    expect(push).not.toHaveBeenCalled();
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
