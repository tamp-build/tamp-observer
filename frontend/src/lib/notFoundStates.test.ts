import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// Not-found states (TOBS-146). The API now answers 404 for a trace with nothing stored, a replay session with nothing
// stored, and every read under a project that does not exist. Each page says so plainly, with a way back, instead of
// rendering an empty trace as "OK · 0 spans", a retry button for something that will never load, or an empty project.
// The typed client is replaced with a fake keyed on the OpenAPI path, so each test states what the backend answered.

const { GET } = vi.hoisted(() => ({ GET: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET } }));

const PROJECT = "p1";
const SESSION = "5d3c2b1a-0000-4000-8000-000000000001";

type Reply = { status: number; data?: unknown };

/** Answer each path with its reply; anything not listed is a 404 with no body. */
function backend(replies: Record<string, Reply>): void {
  GET.mockImplementation(async (path: string) => {
    const r = replies[path] ?? { status: 404 };
    const ok = r.status >= 200 && r.status < 300;
    return {
      data: ok ? r.data : undefined,
      error: ok ? undefined : { status: r.status, title: "Not Found" },
      response: { ok, status: r.status, statusText: ok ? "OK" : r.status === 404 ? "Not Found" : "Internal Server Error" },
    };
  });
}

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

function render<P extends Record<string, unknown>>(c: Component<P>, props: P): HTMLElement {
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(c, { target: host, props });
  flushSync();
  return host;
}

async function find(selector: string): Promise<HTMLElement> {
  return vi.waitFor(() => {
    flushSync();
    const el = host.querySelector<HTMLElement>(selector);
    if (!el) throw new Error(`no ${selector} yet`);
    return el;
  });
}

beforeEach(() => {
  GET.mockReset();
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
});

describe("trace page", () => {
  const load = async () => (await import("./routes/Trace.svelte")).default;

  it("says the trace was not found instead of drawing an empty OK trace", async () => {
    backend({});
    render(await load(), { projectId: PROJECT, traceId: "abc123" });

    const state = await find("[data-not-found]");
    expect(state.querySelector("h1")?.textContent).toBe("Trace not found");
    expect(state.textContent).toContain("abc123");
    expect(state.querySelector("a")?.getAttribute("href")).toBe(`/p/${PROJECT}/logs`);
    expect(host.querySelector(".pill.ok")).toBeNull();
    expect(host.textContent).not.toContain("0 spans");
    expect(host.querySelector("button")?.textContent ?? "").not.toContain("Retry");
  });

  it("still offers a retry for a failure that is not a 404", async () => {
    backend({ "/api/projects/{projectId}/traces/{traceId}": { status: 500 } });
    render(await load(), { projectId: PROJECT, traceId: "abc123" });

    await vi.waitFor(() => {
      flushSync();
      expect(host.textContent).toContain("Could not load trace (500");
    });
    expect(host.querySelector("[data-not-found]")).toBeNull();
  });
});

describe("replay session page", () => {
  const load = async () => (await import("./routes/Replay.svelte")).default;

  it("says the session was not found and links back to the session list", async () => {
    backend({});
    render(await load(), { projectId: PROJECT, sessionId: SESSION });

    const state = await find("[data-not-found]");
    expect(state.querySelector("h1")?.textContent).toBe("Session not found");
    expect(state.textContent).toContain(SESSION);
    expect(state.querySelector("a")?.getAttribute("href")).toBe(`/p/${PROJECT}/replay`);
    expect(host.textContent).not.toContain("Could not load session");
  });
});

describe("project not found", () => {
  const loadStore = async () => (await import("./stores/instance.svelte")).instance;
  const load = async () => (await import("./components/shell/ProjectNotFound.svelte")).default;

  it("names the missing project and offers one the viewer has", async () => {
    backend({
      "/api/projects": { status: 200, data: [{ id: "p-real", key: "real", name: "Storefront" }] },
      "/api/enforcement": { status: 200, data: { mode: "Advisory", locked: false } },
    });
    const instance = await loadStore();
    await instance.load();
    await instance.checkProject("p-gone");
    expect(instance.isUnknownProject("p-gone")).toBe(true);

    render(await load(), { projectId: "p-gone" });

    const state = await find("[data-not-found]");
    expect(state.querySelector("h1")?.textContent).toBe("Project not found");
    expect(state.textContent).toContain("p-gone");
    const link = state.querySelector("a");
    expect(link?.getAttribute("href")).toBe("/p/p-real/issues");
    expect(link?.textContent).toBe("Go to Storefront");
  });
});
