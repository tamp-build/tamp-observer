import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AppError } from "./errors.svelte";

// The error store is the one place every captured failure lands, so its rules decide what the user is
// shown (the toast) and what is forwarded (the sink). Each test gets a fresh store: it is a module
// singleton, and leaking `last` or `recent` between tests would make the surfacing rules look right by
// accident.

let mod: typeof import("./errors.svelte");

beforeEach(async () => {
  vi.resetModules();
  // capture() echoes through the native console; keep the test output clean without hiding the call.
  vi.spyOn(console, "error").mockImplementation(() => {});
  mod = await import("./errors.svelte");
});

describe("errorMessage", () => {
  it("reads an Error's message, falling back to its name when the message is empty", () => {
    expect(mod.errorMessage(new Error("boom"))).toBe("boom");
    const unnamed = new TypeError("");
    expect(mod.errorMessage(unnamed)).toBe("TypeError");
  });

  it("passes strings through and serializes plain objects", () => {
    expect(mod.errorMessage("plain")).toBe("plain");
    expect(mod.errorMessage({ code: 7 })).toBe('{"code":7}');
  });

  it("names absent values instead of rendering 'null' or 'undefined'", () => {
    expect(mod.errorMessage(null)).toBe("Unknown error");
    expect(mod.errorMessage(undefined)).toBe("Unknown error");
  });

  it("falls back to String() for a value JSON cannot serialize", () => {
    const cyclic: Record<string, unknown> = {};
    cyclic.self = cyclic;
    expect(mod.errorMessage(cyclic)).toBe("[object Object]");
  });
});

describe("ErrorLog.capture", () => {
  it("stamps the capture time and keeps the newest first", () => {
    const { errors } = mod;
    errors.capture({ kind: "server", context: "a", message: "first" });
    errors.capture({ kind: "server", context: "b", message: "second" });

    expect(errors.recent.map((e) => e.message)).toEqual(["second", "first"]);
    expect(Number.isNaN(Date.parse(errors.recent[0].at))).toBe(false);
  });

  it("keeps only the 50 most recent errors", () => {
    const { errors } = mod;
    for (let i = 0; i < 60; i++) errors.capture({ kind: "server", context: "c", message: `m${i}` }, { echo: false });

    expect(errors.recent).toHaveLength(50);
    expect(errors.recent[0].message).toBe("m59");
    expect(errors.recent[49].message).toBe("m10");
  });

  it("does not toast a 4xx client error, which the component renders itself", () => {
    const { errors } = mod;
    errors.capture({ kind: "client", context: "GET /api/x", message: "404", status: 404 });
    expect(errors.last).toBeNull();
  });

  it("toasts server, network and other loud kinds by default", () => {
    const { errors } = mod;
    errors.capture({ kind: "network", context: "GET /api/x", message: "offline" });
    expect(errors.last?.message).toBe("offline");
  });

  it("lets the caller force or suppress the toast", () => {
    const { errors } = mod;
    errors.capture({ kind: "client", context: "c", message: "forced", status: 400 }, { surface: true });
    expect(errors.last?.message).toBe("forced");

    errors.capture({ kind: "server", context: "c", message: "quiet" }, { surface: false });
    expect(errors.last?.message).toBe("forced");
  });

  it("does not replace the toast with a repeat of the same failure", () => {
    const { errors } = mod;
    vi.useFakeTimers();
    vi.setSystemTime(Date.UTC(2026, 0, 1, 0, 0, 0));
    const first = errors.capture({ kind: "server", context: "GET /api/x", message: "503" });
    vi.setSystemTime(Date.UTC(2026, 0, 1, 0, 0, 5));
    errors.capture({ kind: "server", context: "GET /api/x", message: "503" });
    vi.useRealTimers();

    // Still the first capture, so the toast does not re-animate on every retry of a failing poll.
    expect(errors.last?.at).toBe(first.at);
    // Both are still recorded: deduplication is a display rule, not a data rule.
    expect(errors.recent).toHaveLength(2);
  });

  it("echoes to the console unless told not to", () => {
    const { errors } = mod;
    const spy = vi.mocked(console.error);
    spy.mockClear();

    errors.capture({ kind: "server", context: "ctx", message: "loud", status: 500 });
    expect(spy).toHaveBeenCalledWith("[tamp-observer] ctx: loud", 500);

    spy.mockClear();
    errors.capture({ kind: "server", context: "ctx", message: "silent" }, { echo: false });
    expect(spy).not.toHaveBeenCalled();
  });

  it("forwards every capture to the registered sink, surfaced or not", () => {
    const { errors } = mod;
    const seen: AppError[] = [];
    errors.setSink((e) => seen.push(e));

    errors.capture({ kind: "client", context: "c", message: "not toasted", status: 404 }, { echo: false });
    expect(seen.map((e) => e.message)).toEqual(["not toasted"]);

    errors.setSink(null);
    errors.capture({ kind: "server", context: "c", message: "after unregister" }, { echo: false });
    expect(seen).toHaveLength(1);
  });

  it("survives a sink that throws", () => {
    const { errors } = mod;
    errors.setSink(() => {
      throw new Error("sink down");
    });

    expect(() => errors.capture({ kind: "server", context: "c", message: "m" }, { echo: false })).not.toThrow();
    expect(errors.recent).toHaveLength(1);
  });

  it("clears the toast on dismiss", () => {
    const { errors } = mod;
    errors.capture({ kind: "server", context: "c", message: "m" }, { echo: false });
    errors.dismiss();
    expect(errors.last).toBeNull();
  });
});
