import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// The filter bar's environment and version (TOBS-141). It used to offer a fixed prod/staging/qa/dev and a free-text
// version, and no read used either: switching to staging showed identical numbers. It now offers the project's
// discovered environments and versions, and every read sends them: the rollup-backed reads too, since the rollup is
// keyed by the environment and version (TOBS-161), so no panel says "all environments" any more. The typed client is a
// fake keyed on the OpenAPI path.

const { GET } = vi.hoisted(() => ({ GET: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET } }));

const PROJECT = "p1";
const STAGING = "6f1c2d3e-0000-4000-8000-00000000e001";
const PROD = "6f1c2d3e-0000-4000-8000-00000000e002";
const V2 = "6f1c2d3e-0000-4000-8000-00000000f002";
const V1 = "6f1c2d3e-0000-4000-8000-00000000f001";
const SVC = "6f1c2d3e-0000-4000-8000-00000000a001";

const replies: Record<string, unknown> = {
  "/api/projects/{projectId}/environments": [{ id: PROD, name: "prod" }, { id: STAGING, name: "staging" }],
  "/api/projects/{projectId}/versions": [
    { id: V2, serviceId: SVC, versionString: "2.0.0", sequence: 2, firstSeenAtUtc: "2026-12-01T00:00:00Z" },
    { id: V1, serviceId: SVC, versionString: "1.0.0", sequence: 1, firstSeenAtUtc: "2026-11-01T00:00:00Z" },
  ],
  "/api/projects/{projectId}/services": [{ id: SVC, serviceName: "checkout" }],
};

beforeEach(() => {
  GET.mockReset();
  GET.mockImplementation(async (path: string) => ({
    data: replies[path] ?? undefined,
    response: { ok: true, status: 200, statusText: "OK" },
  }));
});

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
  window.history.replaceState({}, "", "/");
});

/** Open the app at a URL with the scope it carries, then mount the component. (The store is a module singleton; the
 *  modules are not reset between tests, since a second copy of the Svelte runtime cannot mount components.) */
async function open<P extends Record<string, unknown>>(url: string, load: () => Promise<Component<P>>, props: P) {
  window.history.replaceState({}, "", url);
  const { filters } = await import("./stores/filters.svelte");
  const q = new URLSearchParams(window.location.search);
  filters.setEnv(q.get("env"));
  filters.setVersion(q.get("version"));
  const c = await load();
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(c, { target: host, props });
  flushSync();
  return filters;
}

/** The query of the last request to a path, once it has been made. */
async function lastQuery(path: string): Promise<Record<string, unknown>> {
  return vi.waitFor(() => {
    flushSync();
    const calls = GET.mock.calls.filter((c) => c[0] === path);
    if (calls.length === 0) throw new Error(`no ${path} yet`);
    return (calls.at(-1)![1]?.params?.query ?? {}) as Record<string, unknown>;
  });
}

const filterBar = async () => (await import("./components/shell/FilterBar.svelte")).default;

describe("filter bar", () => {
  it("offers All plus the project's discovered environments, not a fixed list", async () => {
    await open(`/p/${PROJECT}/issues`, filterBar, { projectId: PROJECT });

    const envs = await vi.waitFor(() => {
      flushSync();
      const names = [...host.querySelectorAll('[aria-label="Environment"] button')].map((b) => b.textContent?.trim());
      if (names.length < 3) throw new Error("environments not loaded yet");
      return names;
    });
    expect(envs).toEqual(["All", "prod", "staging"]);
    expect(host.textContent).not.toContain("qa");
    expect(host.querySelector('[aria-label="Environment"] button.on')?.textContent).toBe("All");
  });

  it("offers each discovered version with its service, newest first, after All versions", async () => {
    await open(`/p/${PROJECT}/issues`, filterBar, { projectId: PROJECT });

    const options = await vi.waitFor(() => {
      flushSync();
      const opts = [...host.querySelectorAll<HTMLOptionElement>("select.version option")];
      if (opts.length < 3 || !opts[1].textContent?.includes("checkout")) throw new Error("versions not loaded yet");
      return opts.map((o) => [o.value, o.textContent]);
    });
    expect(options).toEqual([["", "All versions"], [V2, "checkout 2.0.0"], [V1, "checkout 1.0.0"]]);
  });

  it("puts the picked environment and version in the store and the address, by id", async () => {
    const filters = await open(`/p/${PROJECT}/issues`, filterBar, { projectId: PROJECT });
    const staging = await vi.waitFor(() => {
      flushSync();
      const b = host.querySelector<HTMLButtonElement>(`[data-env="${STAGING}"]`);
      if (!b) throw new Error("no staging yet");
      return b;
    });

    staging.click();
    const select = host.querySelector<HTMLSelectElement>("select.version")!;
    select.value = V1;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    flushSync();

    expect(filters.scope).toEqual({ environment: STAGING, version: V1 });
    const q = new URLSearchParams(window.location.search);
    expect(q.get("env")).toBe(STAGING);
    expect(q.get("version")).toBe(V1);
    expect(staging.classList.contains("on")).toBe(true);
  });

  it("drops a selection the project does not list (another project's id) once the lists load", async () => {
    const foreign = "6f1c2d3e-0000-4000-8000-0000000000ff";
    const filters = await open(`/p/${PROJECT}/issues?env=${foreign}&version=${V2}`, filterBar, { projectId: PROJECT });

    await vi.waitFor(() => {
      flushSync();
      if (filters.env !== null) throw new Error("not dropped yet");
    });
    expect(filters.version).toBe(V2);
    expect(new URLSearchParams(window.location.search).has("env")).toBe(false);
  });
});

describe("scoped pages", () => {
  it("overview sends the scope to every read, the rollup-backed ones included, and labels nothing", async () => {
    await open(`/p/${PROJECT}?env=${STAGING}&version=${V2}`, async () => (await import("./routes/Overview.svelte")).default, { projectId: PROJECT });
    const scope = { environment: STAGING, version: V2 };

    for (const path of [
      "latency", "issues", "issues/counts", "sessions", "metrics",
      "operations", "series", "issues/series", "operations/series", "operations/issues", "releases", "issues/sessions",
    ])
      expect(await lastQuery(`/api/projects/{projectId}/${path}`), path).toMatchObject(scope);
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector(".tiles")) throw new Error("not rendered yet");
    });
    // Every tile draws its trend, scoped (TOBS-161), and no panel calls itself unscoped.
    expect(host.textContent).not.toContain("all environments");
    expect(host.textContent).not.toContain("no trend");
    expect(host.querySelector("[data-unscoped]")).toBeNull();
  });

  it("overview sends nothing when no scope is picked", async () => {
    await open(`/p/${PROJECT}`, async () => (await import("./routes/Overview.svelte")).default, { projectId: PROJECT });

    const q = await lastQuery("/api/projects/{projectId}/latency");
    expect(q.environment).toBeUndefined();
    expect(q.version).toBeUndefined();
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector(".tiles")) throw new Error("not rendered yet");
    });
    expect(host.querySelector("[data-unscoped]")).toBeNull();
  });

  it("issues sends the scope with the list and the tab counts, and reloads when it changes", async () => {
    const filters = await open(`/p/${PROJECT}/issues?env=${STAGING}`, async () => (await import("./routes/Issues.svelte")).default, { projectId: PROJECT });

    expect(await lastQuery("/api/projects/{projectId}/issues")).toMatchObject({ environment: STAGING });
    expect(await lastQuery("/api/projects/{projectId}/issues/counts")).toEqual({ environment: STAGING });
    expect(await lastQuery("/api/projects/{projectId}/issues/series")).toMatchObject({ environment: STAGING });

    filters.setEnv(PROD);
    await vi.waitFor(async () => {
      expect(await lastQuery("/api/projects/{projectId}/issues")).toMatchObject({ environment: PROD });
    });
  });

  it("issues names the release behind its regressions from the same scope", async () => {
    replies["/api/projects/{projectId}/issues/counts"] = { unresolved: 1, regressed: 1, resolved: 0, muted: 0 };
    try {
      await open(`/p/${PROJECT}/issues?env=${PROD}&version=${V2}`, async () => (await import("./routes/Issues.svelte")).default, { projectId: PROJECT });
      expect(await lastQuery("/api/projects/{projectId}/releases")).toMatchObject({ environment: PROD, version: V2 });
    } finally {
      delete replies["/api/projects/{projectId}/issues/counts"];
    }
  });

  it("logs sends the scope with the window read", async () => {
    await open(`/p/${PROJECT}/logs?version=${V1}`, async () => (await import("./routes/Logs.svelte")).default, { projectId: PROJECT });

    expect(await lastQuery("/api/projects/{projectId}/logs")).toMatchObject({ version: V1 });
  });

  it("the session list sends the scope and shows the filter bar without a time window", async () => {
    await open(`/p/${PROJECT}/replay?env=${PROD}`, async () => (await import("./routes/Replay.svelte")).default, { projectId: PROJECT });

    expect(await lastQuery("/api/projects/{projectId}/sessions")).toEqual({ environment: PROD });
    expect(host.querySelector('[aria-label="Environment"]')).not.toBeNull();
    expect(host.querySelector('[aria-label="Time window"]')).toBeNull();
  });
});

describe("scope rules", () => {
  it("labels a version with its service, since version strings repeat across services", async () => {
    const { versionLabel } = await import("./scope");
    expect(versionLabel({ id: V1, serviceId: SVC, versionString: "1.0.0" }, "checkout")).toBe("checkout 1.0.0");
    expect(versionLabel({ id: V1, serviceId: SVC, versionString: "1.0.0" }, "-")).toBe("1.0.0");
  });

  it("calls a selection stale only once the list has loaded without it", async () => {
    const { isStale } = await import("./scope");
    expect(isStale(STAGING, null)).toBe(false);
    expect(isStale(null, [])).toBe(false);
    expect(isStale(STAGING, [{ id: STAGING }])).toBe(false);
    expect(isStale(STAGING, [{ id: PROD }])).toBe(true);
  });

  it("reads env: terms in the issue query, the filter bar's environment by name", async () => {
    const { termValues, setTerm } = await import("./issueQuery");
    expect(termValues("is:open env:staging,prod", "env")).toEqual(["staging", "prod"]);
    expect(setTerm("is:open", "env", "staging")).toBe("is:open env:staging");
  });
});
