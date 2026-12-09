import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// The recorded alert history on its three surfaces (TOBS-99): the Alerts page lists each fired alert with what every
// enabled channel did and pages older alerts in by cursor; the Overview rail sums up where each alert went; and the
// issue detail shows the Issue's last alert in place of the old "Not recorded". The typed client is replaced with a
// fake keyed on the OpenAPI path, so each test states what the backend answered.

const { GET } = vi.hoisted(() => ({ GET: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET } }));

const PROJECT = "p1";
const ISSUE = "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d";
const SERVICE = "8a1d6c2e-0b3f-4e5a-9c7d-1f2e3a4b5c6d";

type Init = { params?: { query?: Record<string, unknown> } };
type Answer = unknown | ((init: Init) => unknown);

/** Answer each path from the map (data, 200), or from a function of the request; anything else is an empty 404. */
function backend(answers: Record<string, Answer>): void {
  GET.mockImplementation(async (path: string, init: Init = {}) => {
    const a = answers[path];
    const data = typeof a === "function" ? (a as (i: Init) => unknown)(init) : a;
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

async function find(selector: string, all = false): Promise<HTMLElement[]> {
  return vi.waitFor(() => {
    flushSync();
    const els = [...host.querySelectorAll<HTMLElement>(selector)];
    if (els.length === 0) throw new Error(`no ${selector} yet`);
    return all ? els : [els[0]];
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

interface Delivery {
  channel: string;
  outcome: string;
  reason: string | null;
}

function fired(id: number, deliveries: Delivery[], kind = "NewIssue", title = "Boom") {
  return {
    id,
    kind,
    issueId: ISSUE,
    issueShortId: 42,
    title,
    errorType: "TimeoutException",
    atUtc: new Date(Date.now() - id * 60_000).toISOString(),
    serviceId: SERVICE,
    serviceName: "checkout-api",
    versionSequence: 3,
    version: "1.4.2",
    count: 7,
    deliveries,
  };
}

const SENT_AND_FAILED: Delivery[] = [
  { channel: "smtp", outcome: "sent", reason: null },
  { channel: "slack", outcome: "failed", reason: "Response status code does not indicate success: 502." },
  { channel: "telegram", outcome: "skipped", reason: "Reachback channel refused under Enforcing mode." },
];

describe("Alerts page", () => {
  const load = async () => (await import("./routes/Alerts.svelte")).default;

  it("lists each alert with its service, version and every channel's outcome", async () => {
    backend({
      "/api/projects/{projectId}/alerts": {
        rules: [],
        history: [fired(1, SENT_AND_FAILED, "RegressedIssue"), fired(2, [])],
        nextCursor: null,
      },
    });
    render(await load(), { projectId: PROJECT });

    const rows = await find("a.event", true);
    expect(rows).toHaveLength(2);
    expect(rows[0].querySelector(".tag")?.textContent).toBe("Regressed");
    expect(rows[0].querySelector(".meta")?.textContent).toBe("checkout-api · 1.4.2");
    const chips = [...rows[0].querySelectorAll<HTMLElement>(".delivery")];
    expect(chips.map((c) => c.textContent)).toEqual(["smtp: Sent", "slack: Failed", "telegram: Skipped"]);
    expect(chips[1].getAttribute("title")).toBe("Failed: Response status code does not indicate success: 502.");
    expect(chips[1].classList.contains("err")).toBe(true);
    expect(rows[1].querySelector(".delivery")?.textContent).toBe("No channel enabled");
    expect(host.querySelector(".more")).toBeNull(); // no cursor, no "load older"
  });

  it("pages older alerts in by the cursor the history handed out", async () => {
    backend({
      "/api/projects/{projectId}/alerts": (init: Init) =>
        init.params?.query?.cursor === "c1"
          ? { rules: [], history: [fired(3, [], "NewIssue", "Older")], nextCursor: null }
          : { rules: [], history: [fired(1, []), fired(2, [])], nextCursor: "c1" },
    });
    render(await load(), { projectId: PROJECT });

    const [more] = await find(".more button");
    more.click();
    await vi.waitFor(() => {
      flushSync();
      expect(host.querySelectorAll("a.event")).toHaveLength(3);
    });
    expect(host.querySelectorAll("a.event")[2].querySelector(".title")?.textContent).toBe("ISS-42 · Older");
    expect(host.querySelector(".more")).toBeNull();
    expect(GET).toHaveBeenLastCalledWith("/api/projects/{projectId}/alerts", {
      params: { path: { projectId: PROJECT }, query: { limit: 50, cursor: "c1" } },
    });
  });

  it("says nothing was recorded when the history is empty", async () => {
    backend({ "/api/projects/{projectId}/alerts": { rules: [], history: [], nextCursor: null } });
    render(await load(), { projectId: PROJECT });

    await vi.waitFor(() => {
      flushSync();
      expect(host.textContent).toContain("No alerts recorded yet.");
    });
  });
});

describe("Overview alerts rail", () => {
  it("sums up where each alert went", async () => {
    backend({
      "/api/projects/{projectId}/alerts": { rules: [], history: [fired(1, SENT_AND_FAILED)], nextCursor: null },
    });
    render((await import("./routes/Overview.svelte")).default, { projectId: PROJECT });

    const [row] = await find("a.srow[href*='/issues/']");
    const summary = row.querySelector<HTMLElement>(".adeliv");
    expect(summary?.textContent).toBe("Sent smtp · Failed slack · Skipped telegram");
    expect(summary?.classList.contains("err")).toBe(true);
    expect(row.textContent).toContain("New issue · ");
    expect(GET).toHaveBeenCalledWith("/api/projects/{projectId}/alerts", { params: { path: { projectId: PROJECT }, query: { limit: 5 } } });
  });
});

describe("Issue detail last alert", () => {
  const issue = {
    id: ISSUE,
    projectId: PROJECT,
    serviceId: SERVICE,
    fingerprint: "fp",
    title: "Boom",
    errorType: "TimeoutException",
    status: 0,
    count: 7,
    firstSeenAtUtc: "2026-12-01T10:00:00Z",
    lastSeenAtUtc: "2026-12-09T10:00:00Z",
    firstSeenVersionSequence: 1,
    lastSeenVersionSequence: 3,
    affectedVersionSequences: [1, 3],
    resolvedInVersionSequence: null,
    shortId: 42,
  };

  function lastAlertCell(): HTMLElement | null {
    const dt = [...host.querySelectorAll("dt")].find((d) => d.textContent === "Last alert");
    return (dt?.nextElementSibling as HTMLElement | null) ?? null;
  }

  it("shows when the Issue last alerted and where the alert went", async () => {
    backend({
      "/api/projects/{projectId}/issues/{issueId}": issue,
      "/api/projects/{projectId}/issues/{issueId}/last-alert": {
        issueId: ISSUE,
        latest: fired(5, [{ channel: "smtp", outcome: "sent", reason: null }], "RegressedIssue"),
      },
    });
    render((await import("./routes/IssueDetail.svelte")).default, { projectId: PROJECT, issueId: "ISS-42" });

    await vi.waitFor(() => {
      flushSync();
      expect(lastAlertCell()?.textContent).toContain("Regressed · 5m ago");
    });
    expect(lastAlertCell()?.querySelector(".adeliv")?.textContent).toBe("Sent smtp");
    expect(host.textContent).not.toContain("Not recorded");
  });

  it("says none was recorded when the Issue never alerted", async () => {
    backend({
      "/api/projects/{projectId}/issues/{issueId}": issue,
      "/api/projects/{projectId}/issues/{issueId}/last-alert": { issueId: ISSUE, latest: null },
    });
    render((await import("./routes/IssueDetail.svelte")).default, { projectId: PROJECT, issueId: ISSUE });

    await vi.waitFor(() => {
      flushSync();
      expect(lastAlertCell()?.textContent).toBe("None recorded");
    });
  });
});
