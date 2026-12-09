import { afterEach, describe, expect, it, vi } from "vitest";

// config.ts caches per module instance, so each case loads a fresh copy.
async function fresh(body: unknown, ok = true) {
  vi.resetModules();
  vi.stubGlobal("fetch", vi.fn(async () => ({ ok, json: async () => body })));
  return import("./config");
}

afterEach(() => vi.unstubAllGlobals());

describe("environmentFromServer", () => {
  it("is true only when the server named an environment", async () => {
    const m = await fresh({ environment: "prod", clientProjectKey: "k" });
    expect((await m.loadConfig()).environment).toBe("prod");
    expect(m.environmentFromServer()).toBe(true);
  });

  it("is false when the environment is the built-in default", async () => {
    const m = await fresh({ clientProjectKey: "k" });
    expect((await m.loadConfig()).environment).toBe("dev");
    expect(m.environmentFromServer()).toBe(false);
  });

  it("is false when config.json could not be loaded", async () => {
    const m = await fresh({}, false);
    await m.loadConfig();
    expect(m.environmentFromServer()).toBe(false);
    expect(m.config()?.environment).toBe("dev");
  });
});
