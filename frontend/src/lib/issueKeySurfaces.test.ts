import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// Issue short ids on the remaining surfaces (TOBS-98): the correlation walk (issue, trace and replay pages), the
// trace page's exception link, and the Overview and Alerts links that used to carry only an issue id. Each shows a
// numbered Issue as ISS-n and links to /issues/ISS-n; an Issue with no number yet keeps its old text and its id link.
// The typed client is replaced with a fake keyed on the OpenAPI path, so each test states what the backend answered.

const { GET } = vi.hoisted(() => ({ GET: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET } }));

const PROJECT = "p1";
const ISSUE = "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d";

type Answers = Record<string, unknown>;

/** Answer each path from the map (data, 200); anything else is an empty 404, which every surface tolerates. */
function backend(answers: Answers): void {
  GET.mockImplementation(async (path: string) => {
    const data = answers[path];
    return data === undefined
      ? { data: undefined, response: { ok: false, status: 404, statusText: "Not Found" } }
      : { data, response: { ok: true, status: 200, statusText: "OK" } };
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

/** Wait until a selector appears (the surfaces load asynchronously), then return it. */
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

function correlation(issueShortId: number | null) {
  return { issueId: ISSUE, errorType: "TimeoutException", traceId: null, sessionId: null, issueShortId };
}

describe("correlation walk", () => {
  const load = async () => (await import("./components/CorrelationWalk.svelte")).default;

  it("names a numbered Issue by its short id and links the Error card by it", async () => {
    backend({ "/api/projects/{projectId}/traces/{traceId}/correlation": correlation(42) });
    render(await load(), { projectId: PROJECT, current: "trace" as const, traceId: "t-1" });

    const card = await find("a.card.linked");
    expect(card.getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
    expect(card.querySelector("[data-issue-key]")?.textContent).toBe("ISS-42");
    expect(card.textContent).toContain("TimeoutException");
  });

  it("keeps linking an unnumbered Issue by its id, with no key", async () => {
    backend({ "/api/projects/{projectId}/sessions/{sessionId}/correlation": correlation(null) });
    render(await load(), { projectId: PROJECT, current: "replay" as const, sessionId: "sess-1" });

    const card = await find("a.card.linked");
    expect(card.getAttribute("href")).toBe(`/p/${PROJECT}/issues/${ISSUE}`);
    expect(card.querySelector("[data-issue-key]")).toBeNull();
    expect(card.querySelector(".sub")?.textContent).toBe("Open issue");
  });

  it("shows the key on the issue page's own card, which is not a link", async () => {
    backend({ "/api/projects/{projectId}/issues/{issueId}/correlation": correlation(42) });
    render(await load(), { projectId: PROJECT, current: "issue" as const, issueId: ISSUE });

    const card = await find(".card.current");
    expect(card.tagName).toBe("DIV");
    expect(card.querySelector(".sub")?.textContent).toBe("ISS-42 · Latest occurrence");
  });

  it("leaves the issue page's card as it was for an unnumbered Issue", async () => {
    backend({ "/api/projects/{projectId}/issues/{issueId}/correlation": correlation(null) });
    render(await load(), { projectId: PROJECT, current: "issue" as const, issueId: ISSUE });

    const card = await find(".card.current");
    expect(card.querySelector(".sub")?.textContent).toBe("Latest occurrence");
  });
});

describe("trace page", () => {
  const load = async () => (await import("./routes/Trace.svelte")).default;

  function traceAnswers(shortId: number | null): Answers {
    return {
      "/api/projects/{projectId}/traces/{traceId}": {
        spans: [
          {
            traceId: "t-1", spanId: "s-1", name: "GET /checkout", serviceId: "svc", startUnixNano: 100, endUnixNano: 500,
            durationNano: 400, statusCode: 2, fingerprint: "fp-1", attributes: { "exception.type": "TimeoutException" },
          },
        ],
        logs: [],
      },
      "/api/projects/{projectId}/traces/{traceId}/correlation": { ...correlation(shortId), traceId: "t-1" },
      "/api/projects/{projectId}/issues/by-fingerprint": { id: ISSUE, shortId },
    };
  }

  it("links the selected exception to its Issue by short id and shows the key", async () => {
    backend(traceAnswers(42));
    render(await load(), { projectId: PROJECT, traceId: "t-1" });

    (await find("button.span-row")).click();
    const link = await find("a.exc-issue");
    expect(link.getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
    expect(link.textContent).toBe("ISS-42 · View issue");
    expect(GET).toHaveBeenCalledWith("/api/projects/{projectId}/issues/by-fingerprint", {
      params: { path: { projectId: PROJECT }, query: { fingerprint: "fp-1" } },
    });

    // The page's correlation walk links its Error card the same way.
    expect((await find("a.card.linked")).getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
  });

  it("falls back to the id link and the old text for an unnumbered Issue", async () => {
    backend(traceAnswers(null));
    render(await load(), { projectId: PROJECT, traceId: "t-1" });

    (await find("button.span-row")).click();
    const link = await find("a.exc-issue");
    expect(link.getAttribute("href")).toBe(`/p/${PROJECT}/issues/${ISSUE}`);
    expect(link.textContent).toBe("View issue");
  });
});

describe("overview and alerts links", () => {
  const history = (issueShortId: number | null) => ({
    rules: [],
    history: [{ id: 1, kind: "NewIssue", issueId: ISSUE, title: "Boom", atUtc: "2026-12-09T10:00:00Z", issueShortId, deliveries: [] }],
  });

  function overviewAnswers(issueShortId: number | null): Answers {
    return {
      "/api/projects/{projectId}/operations": [{ operation: "GET /a", count: 10, errorCount: 2 }],
      "/api/projects/{projectId}/operations/issues": [
        { operation: "GET /a", issueId: ISSUE, title: "Boom", errorType: "TimeoutException", status: 0, count: 2, issueShortId },
      ],
      "/api/projects/{projectId}/alerts": history(issueShortId),
    };
  }

  it("Overview links the top issue and the alert rows by short id", async () => {
    backend(overviewAnswers(42));
    render((await import("./routes/Overview.svelte")).default, { projectId: PROJECT });

    const top = await find("a.topiss");
    expect(top.getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
    expect(top.querySelector("[data-issue-key]")?.textContent).toBe("ISS-42");

    const alert = await find("a.srow[href*='/issues/']");
    expect(alert.getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
    expect(alert.querySelector(".atitle")?.textContent).toBe("ISS-42 · Boom");
  });

  it("Overview links an unnumbered Issue by id, with no key", async () => {
    backend(overviewAnswers(null));
    render((await import("./routes/Overview.svelte")).default, { projectId: PROJECT });

    const top = await find("a.topiss");
    expect(top.getAttribute("href")).toBe(`/p/${PROJECT}/issues/${ISSUE}`);
    expect(top.querySelector("[data-issue-key]")).toBeNull();
    const alert = await find("a.srow[href*='/issues/']");
    expect(alert.getAttribute("href")).toBe(`/p/${PROJECT}/issues/${ISSUE}`);
    expect(alert.querySelector(".atitle")?.textContent).toBe("Boom");
  });

  it("Alerts links each fired alert by short id, else by id", async () => {
    backend({ "/api/projects/{projectId}/alerts": history(42) });
    render((await import("./routes/Alerts.svelte")).default, { projectId: PROJECT });

    const row = await find("a.event");
    expect(row.getAttribute("href")).toBe(`/p/${PROJECT}/issues/ISS-42`);
    expect(row.querySelector(".title")?.textContent).toBe("ISS-42 · Boom");

    unmount(component!);
    component = null;
    host.remove();
    backend({ "/api/projects/{projectId}/alerts": history(null) });
    render((await import("./routes/Alerts.svelte")).default, { projectId: PROJECT });

    const old = await find("a.event");
    expect(old.getAttribute("href")).toBe(`/p/${PROJECT}/issues/${ISSUE}`);
    expect(old.querySelector(".title")?.textContent).toBe("Boom");
  });
});
