import { beforeEach, describe, expect, it, vi } from "vitest";

// Runtime config comes from GET /config.json so one build serves every deployment. loadConfig must never
// throw (the app boots on its answer) and must cache, so each test starts from a fresh module.

let mod: typeof import("./config");
const fetchMock = vi.fn();

beforeEach(async () => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  vi.resetModules();
  mod = await import("./config");
});

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });

describe("loadConfig", () => {
  it("overlays the served values on the defaults", async () => {
    fetchMock.mockResolvedValue(json({ oidcAuthority: "https://idp.example.invalid", clientProjectKey: "k1" }));

    const cfg = await mod.loadConfig();

    expect(fetchMock).toHaveBeenCalledWith("/config.json", { cache: "no-store" });
    expect(cfg).toEqual({
      oidcAuthority: "https://idp.example.invalid",
      oidcClientId: "tamp-observer",
      clientProjectKey: "k1",
      environment: "dev",
    });
  });

  it("fetches once and serves the cached copy afterwards", async () => {
    fetchMock.mockResolvedValue(json({ environment: "prod" }));

    const first = await mod.loadConfig();
    const second = await mod.loadConfig();

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(second).toBe(first);
  });

  it("falls back to the defaults on a non-ok answer", async () => {
    fetchMock.mockResolvedValue(json({ environment: "prod" }, 404));
    const cfg = await mod.loadConfig();
    expect(cfg.environment).toBe("dev");
    expect(cfg.clientProjectKey).toBe("");
  });

  it("falls back to the defaults instead of throwing when the request fails", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    await expect(mod.loadConfig()).resolves.toMatchObject({ oidcClientId: "tamp-observer" });
  });

  it("falls back to the defaults when the body is not JSON", async () => {
    fetchMock.mockResolvedValue(new Response("<html>", { status: 200 }));
    await expect(mod.loadConfig()).resolves.toMatchObject({ environment: "dev" });
  });
});

describe("config", () => {
  it("is null until loadConfig has resolved, then the loaded value", async () => {
    fetchMock.mockResolvedValue(json({ environment: "staging" }));
    expect(mod.config()).toBeNull();

    await mod.loadConfig();

    expect(mod.config()?.environment).toBe("staging");
  });
});
