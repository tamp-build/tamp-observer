import { beforeEach, describe, expect, it, vi } from "vitest";

// The API-backed stores: services and entities resolve GUIDs to human labels, instance holds the project
// list and enforcement posture, session holds the backend's view of the signed-in user. The typed client is
// replaced with a fake keyed on the OpenAPI path, so each test states exactly what the backend answered.

const { GET } = vi.hoisted(() => ({ GET: vi.fn() }));
vi.mock("../api/client", () => ({ api: { GET } }));

type Answer = { data?: unknown; response?: { status: number } };

function backend(answers: Record<string, Answer>): void {
  GET.mockImplementation(async (path: string) => {
    const a = answers[path];
    if (!a) throw new Error(`unexpected request ${path}`);
    return { data: a.data, response: a.response ?? { status: a.data ? 200 : 500 } };
  });
}

beforeEach(() => {
  GET.mockReset();
  vi.resetModules();
});

describe("services store", () => {
  const load = async () => (await import("./services.svelte")).services;

  it("resolves a service id to its name once loaded", async () => {
    backend({ "/api/projects/{projectId}/services": { data: [{ id: "s1", serviceName: "checkout" }] } });
    const services = await load();

    await services.loadFor("p1");

    expect(GET).toHaveBeenCalledWith("/api/projects/{projectId}/services", { params: { path: { projectId: "p1" } } });
    expect(services.name("p1", "s1")).toBe("checkout");
  });

  it("shows a dash for an unknown id, a missing id, or a project not loaded", async () => {
    backend({ "/api/projects/{projectId}/services": { data: [{ id: "s1", serviceName: "checkout" }] } });
    const services = await load();
    await services.loadFor("p1");

    expect(services.name("p1", "nope")).toBe("-");
    expect(services.name("p1", undefined)).toBe("-");
    expect(services.name("p1", null)).toBe("-");
    expect(services.name("other", "s1")).toBe("-");
  });

  it("caches per project and refetches only when forced", async () => {
    backend({ "/api/projects/{projectId}/services": { data: [] } });
    const services = await load();

    await services.loadFor("p1");
    await services.loadFor("p1");
    expect(GET).toHaveBeenCalledTimes(1);

    await services.loadFor("p1", true);
    expect(GET).toHaveBeenCalledTimes(2);
  });

  it("does not cache a failed load, so the next call retries", async () => {
    backend({ "/api/projects/{projectId}/services": {} });
    const services = await load();

    await services.loadFor("p1");
    await services.loadFor("p1");
    expect(GET).toHaveBeenCalledTimes(2);
    expect(services.list("p1")).toEqual([]);
  });

  it("lists a project's services sorted by name for the filter dropdown", async () => {
    backend({
      "/api/projects/{projectId}/services": {
        data: [
          { id: "b", serviceName: "worker" },
          { id: "a", serviceName: "api" },
          { id: "c", serviceName: "gateway" },
        ],
      },
    });
    const services = await load();
    expect(services.list("p1")).toEqual([]);

    await services.loadFor("p1");

    expect(services.list("p1").map((s) => s.name)).toEqual(["api", "gateway", "worker"]);
    expect(services.list("p1")[0]).toEqual({ id: "a", name: "api" });
  });
});

describe("entities store", () => {
  const load = async () => (await import("./entities.svelte")).entities;
  const both = {
    "/api/projects/{projectId}/environments": { data: [{ id: "e1", name: "production" }] },
    "/api/projects/{projectId}/versions": { data: [{ id: "v1", versionString: "1.4.2" }] },
  };

  it("resolves environment and version ids to labels", async () => {
    backend(both);
    const entities = await load();

    await entities.loadFor("p1");

    expect(entities.envName("p1", "e1")).toBe("production");
    expect(entities.versionName("p1", "v1")).toBe("1.4.2");
  });

  it("answers null (tag hidden) for unknown or missing ids", async () => {
    backend(both);
    const entities = await load();
    await entities.loadFor("p1");

    expect(entities.envName("p1", "zz")).toBeNull();
    expect(entities.envName("p1", undefined)).toBeNull();
    expect(entities.versionName("p1", null)).toBeNull();
    expect(entities.versionName("other", "v1")).toBeNull();
  });

  it("lists the discovered environments and versions in the API's order, for the filter bar (TOBS-141)", async () => {
    backend({
      "/api/projects/{projectId}/environments": { data: [{ id: "e2", name: "prod" }, { id: "e1", name: "staging" }] },
      "/api/projects/{projectId}/versions": { data: [{ id: "v2", versionString: "2.0.0" }, { id: "v1", versionString: "1.0.0" }] },
    });
    const entities = await load();
    expect(entities.loaded("p1")).toBe(false);
    expect(entities.environments("p1")).toEqual([]);

    await entities.loadFor("p1");

    expect(entities.loaded("p1")).toBe(true);
    expect(entities.environments("p1").map((e) => e.name)).toEqual(["prod", "staging"]);
    expect(entities.versions("p1").map((v) => v.id)).toEqual(["v2", "v1"]);
    expect(entities.environments("other")).toEqual([]);
  });

  it("caches only once both maps have loaded", async () => {
    backend(both);
    const entities = await load();

    await entities.loadFor("p1");
    await entities.loadFor("p1");
    expect(GET).toHaveBeenCalledTimes(2); // one environments + one versions call

    await entities.loadFor("p1", true);
    expect(GET).toHaveBeenCalledTimes(4);
  });

  it("keeps the half that loaded and retries when the other half failed", async () => {
    backend({ ...both, "/api/projects/{projectId}/versions": {} });
    const entities = await load();

    await entities.loadFor("p1");
    expect(entities.envName("p1", "e1")).toBe("production");
    expect(entities.versionName("p1", "v1")).toBeNull();

    await entities.loadFor("p1");
    expect(GET).toHaveBeenCalledTimes(4);
  });
});

describe("instance store", () => {
  const load = async () => (await import("./instance.svelte")).instance;

  it("loads the accessible projects and the enforcement posture", async () => {
    backend({
      "/api/projects": { data: [{ id: "p1", name: "One" }, { id: "p2", name: "Two" }] },
      "/api/enforcement": { data: { mode: "Enforce" } },
    });
    const instance = await load();
    expect(instance.loaded).toBe(false);

    await instance.load();

    expect(instance.loaded).toBe(true);
    expect(instance.projects).toHaveLength(2);
    expect(instance.enforcement).toEqual({ mode: "Enforce" });
    expect(instance.project("p2")?.name).toBe("Two");
    expect(instance.project("missing")).toBeUndefined();
  });

  it("still marks itself loaded when the calls fail, so the shell does not spin forever", async () => {
    backend({ "/api/projects": {}, "/api/enforcement": {} });
    const instance = await load();

    await instance.load();

    expect(instance.loaded).toBe(true);
    expect(instance.projects).toEqual([]);
    expect(instance.enforcement).toBeNull();
    // A list that never loaded cannot say a project is unknown.
    await instance.checkProject("p1");
    expect(instance.isUnknownProject("p1")).toBe(false);
  });

  it("settles an id the project list lacks as unknown, after reading the list again (TOBS-146)", async () => {
    backend({
      "/api/projects": { data: [{ id: "p1", name: "One" }] },
      "/api/enforcement": { data: { mode: "Enforce" } },
    });
    const instance = await load();
    await instance.load();
    GET.mockClear();

    await instance.checkProject("p1");
    expect(GET).not.toHaveBeenCalled();
    expect(instance.isUnknownProject("p1")).toBe(false);

    await instance.checkProject("nope");
    expect(GET).toHaveBeenCalledWith("/api/projects");
    expect(instance.isUnknownProject("nope")).toBe(true);

    // Settled once: no further reads for the same id.
    await instance.checkProject("nope");
    expect(GET).toHaveBeenCalledTimes(1);
  });

  it("finds a project created since sign-in on the second read", async () => {
    backend({
      "/api/projects": { data: [{ id: "p1", name: "One" }] },
      "/api/enforcement": { data: { mode: "Enforce" } },
    });
    const instance = await load();
    await instance.load();
    backend({ "/api/projects": { data: [{ id: "p1", name: "One" }, { id: "p2", name: "Two" }] } });

    await instance.checkProject("p2");

    expect(instance.isUnknownProject("p2")).toBe(false);
    expect(instance.project("p2")?.name).toBe("Two");
  });
});

describe("session store", () => {
  const load = async () => (await import("./session.svelte")).session;
  const me = { email: "dev@example.invalid", role: "Admin", capabilities: ["ViewErrors", "ManageUsers"] };

  it("adopts the backend identity and its capabilities", async () => {
    backend({ "/api/me": { data: me } });
    const session = await load();

    await session.loadMe();

    expect(session.me).toEqual(me);
    expect(session.notAdmitted).toBe(false);
    expect(session.role).toBe("Admin");
    expect(session.email).toBe("dev@example.invalid");
    expect(session.can("ViewErrors")).toBe(true);
    expect(session.can("ViewLogs")).toBe(false);
  });

  it("treats a 403 as signed in but not admitted", async () => {
    backend({ "/api/me": { response: { status: 403 } } });
    const session = await load();

    await session.loadMe();

    expect(session.notAdmitted).toBe(true);
    expect(session.me).toBeNull();
    expect(session.can("ViewErrors")).toBe(false);
  });

  it("treats any other failure as unknown, not as a denial", async () => {
    backend({ "/api/me": { response: { status: 500 } } });
    const session = await load();
    session.notAdmitted = true;

    await session.loadMe();

    expect(session.notAdmitted).toBe(false);
    expect(session.me).toBeNull();
    expect(session.role).toBeNull();
  });

  it("opens the admin surface for either admin capability, and only those", async () => {
    const session = await load();
    const as = (capabilities: string[]) => {
      session.me = { ...me, capabilities } as typeof session.me;
      return session.isAdminSurface;
    };

    expect(as(["ManageUsers"])).toBe(true);
    expect(as(["AdministerInstance"])).toBe(true);
    expect(as(["ViewErrors", "EditCapturePolicy"])).toBe(false);
    expect(as([])).toBe(false);
  });

  it("falls back from the backend email to the IdP profile email, then the subject", async () => {
    const session = await load();
    const user = (profile: Record<string, string>) => ({ profile }) as unknown as NonNullable<typeof session.user>;

    expect(session.email).toBe("");
    session.user = user({ sub: "subject-1" });
    expect(session.email).toBe("subject-1");
    session.user = user({ sub: "subject-1", email: "idp@example.invalid" });
    expect(session.email).toBe("idp@example.invalid");
    session.me = me as typeof session.me;
    expect(session.email).toBe("dev@example.invalid");
  });

  it("forgets everything on reset", async () => {
    backend({ "/api/me": { response: { status: 403 } } });
    const session = await load();
    await session.loadMe();
    session.user = { profile: { sub: "x" } } as unknown as NonNullable<typeof session.user>;

    session.reset();

    expect(session.user).toBeNull();
    expect(session.me).toBeNull();
    expect(session.notAdmitted).toBe(false);
  });
});
