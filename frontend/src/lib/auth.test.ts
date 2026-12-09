import { beforeEach, describe, expect, it, vi } from "vitest";

// Browser OIDC: oidc-client-ts is replaced with a fake UserManager so the tests pin what this module decides
// (which authority and client id to use, when a stored session counts as signed in, where the user lands
// after re-auth) without talking to an identity provider.

const oidc = vi.hoisted(() => ({
  settings: null as Record<string, unknown> | null,
  signinRedirectCallback: vi.fn(),
  getUser: vi.fn(),
  signinRedirect: vi.fn(),
  removeUser: vi.fn(),
}));
vi.mock("oidc-client-ts", () => ({
  UserManager: class {
    constructor(settings: Record<string, unknown>) {
      oidc.settings = settings;
    }
    signinRedirectCallback = oidc.signinRedirectCallback;
    getUser = oidc.getUser;
    signinRedirect = oidc.signinRedirect;
    removeUser = oidc.removeUser;
  },
  WebStorageStateStore: class {
    constructor(public opts: unknown) {}
  },
}));

let auth: typeof import("./auth");
const fetchMock = vi.fn();

beforeEach(async () => {
  for (const fn of [oidc.signinRedirectCallback, oidc.getUser, oidc.signinRedirect, oidc.removeUser]) fn.mockReset();
  oidc.settings = null;
  fetchMock.mockReset();
  fetchMock.mockResolvedValue(new Response(JSON.stringify({}), { status: 200 }));
  vi.stubGlobal("fetch", fetchMock);
  vi.stubEnv("VITE_OIDC_AUTHORITY", "");
  vi.stubEnv("VITE_OIDC_CLIENT_ID", "");
  sessionStorage.clear();
  window.history.replaceState({}, "", "/");
  vi.resetModules();
  auth = await import("./auth");
});

const served = (body: unknown, status = 200) => fetchMock.mockResolvedValue(new Response(JSON.stringify(body), { status }));

describe("initAuth", () => {
  it("uses the authority and client id served at runtime", async () => {
    served({ oidcAuthority: "https://idp.example.invalid", oidcClientId: "spa" });

    await auth.initAuth();

    expect(oidc.settings).toMatchObject({
      authority: "https://idp.example.invalid",
      client_id: "spa",
      redirect_uri: "http://localhost:3000/",
      response_type: "code",
      scope: "openid profile email",
      automaticSilentRenew: false,
    });
    expect(auth.isBundledDevAuth()).toBe(false);
  });

  it("lets a build-time authority win and skips the runtime fetch", async () => {
    vi.stubEnv("VITE_OIDC_AUTHORITY", "https://build.example.invalid");
    vi.stubEnv("VITE_OIDC_CLIENT_ID", "built");

    await auth.initAuth();

    expect(fetchMock).not.toHaveBeenCalled();
    expect(oidc.settings).toMatchObject({ authority: "https://build.example.invalid", client_id: "built" });
  });

  it("falls back to the bundled dev issuer when nothing is configured, and says so", async () => {
    fetchMock.mockRejectedValue(new TypeError("no backend"));

    await auth.initAuth();

    expect(oidc.settings).toMatchObject({ authority: "http://id.localhost:5556/dex", client_id: "tamp-observer" });
    expect(auth.isBundledDevAuth()).toBe(true);
  });

  it("ignores a non-ok config answer", async () => {
    served({ oidcAuthority: "https://ignored.example.invalid" }, 500);
    await auth.initAuth();
    expect(oidc.settings?.authority).toBe("http://id.localhost:5556/dex");
  });

  it("builds the manager once", async () => {
    await auth.initAuth();
    await auth.initAuth();
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

describe("before initAuth", () => {
  it("refuses to resolve a user rather than failing obscurely inside the OIDC library", async () => {
    await expect(auth.resolveUser()).rejects.toThrow("initAuth() must be called before using auth");
  });
});

describe("resolveUser", () => {
  const user = (expired: boolean) => ({ expired, profile: { sub: "u1" } });

  beforeEach(async () => {
    await auth.initAuth();
  });

  it("returns a stored, unexpired session", async () => {
    oidc.getUser.mockResolvedValue(user(false));
    expect(await auth.resolveUser()).toEqual(user(false));
  });

  it("treats a stored but expired session as signed out (no refresh tokens to renew it)", async () => {
    oidc.getUser.mockResolvedValue(user(true));
    expect(await auth.resolveUser()).toBeNull();
  });

  it("returns null when nothing is stored", async () => {
    oidc.getUser.mockResolvedValue(null);
    expect(await auth.resolveUser()).toBeNull();
  });

  it("completes the redirect callback and strips the code and state from the URL", async () => {
    window.history.replaceState({}, "", "/?code=abc&state=xyz");
    oidc.signinRedirectCallback.mockResolvedValue(user(false));

    expect(await auth.resolveUser()).toEqual(user(false));
    expect(oidc.getUser).not.toHaveBeenCalled();
    expect(window.location.search).toBe("");
  });

  it("strips the callback parameters even when the callback fails", async () => {
    window.history.replaceState({}, "", "/?code=abc&state=xyz");
    oidc.signinRedirectCallback.mockRejectedValue(new Error("state mismatch"));

    expect(await auth.resolveUser()).toBeNull();
    expect(window.location.search).toBe("");
  });

  it("does not treat a lone code parameter as a callback", async () => {
    window.history.replaceState({}, "", "/?code=abc");
    oidc.getUser.mockResolvedValue(null);

    await auth.resolveUser();

    expect(oidc.signinRedirectCallback).not.toHaveBeenCalled();
  });
});

describe("login and the return route", () => {
  beforeEach(async () => {
    await auth.initAuth();
  });

  it("remembers the current route so re-auth lands the user where they were", async () => {
    window.history.replaceState({}, "", "/p/x/issues?env=staging#row-3");

    await auth.login();

    expect(oidc.signinRedirect).toHaveBeenCalledTimes(1);
    expect(auth.takeReturnTo()).toBe("/p/x/issues?env=staging#row-3");
  });

  it("prefers an explicit return target", async () => {
    await auth.login("/admin/users");
    expect(auth.takeReturnTo()).toBe("/admin/users");
  });

  it("never stashes a callback URL as the return target", async () => {
    await auth.login("/?code=abc&state=xyz");
    expect(auth.takeReturnTo()).toBeNull();
  });

  it("hands the return target out once", async () => {
    await auth.login("/p/x");
    expect(auth.takeReturnTo()).toBe("/p/x");
    expect(auth.takeReturnTo()).toBeNull();
  });

  it("still redirects when sessionStorage is unavailable", async () => {
    vi.stubGlobal("sessionStorage", {
      setItem: () => {
        throw new DOMException("denied", "SecurityError");
      },
    });
    await auth.login("/p/x");
    expect(oidc.signinRedirect).toHaveBeenCalledTimes(1);
  });

  it("answers null when sessionStorage cannot be read", () => {
    vi.stubGlobal("sessionStorage", {
      getItem: () => {
        throw new DOMException("denied", "SecurityError");
      },
    });
    expect(auth.takeReturnTo()).toBeNull();
  });
});

describe("logout", () => {
  it("clears the stored session locally", async () => {
    await auth.initAuth();
    await auth.logout();
    expect(oidc.removeUser).toHaveBeenCalledTimes(1);
  });
});
