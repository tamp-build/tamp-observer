import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// "Record this session" (TOBS-230): an Editor asks for a session to be recorded, and every surface shows where the
// request stands (requested, recording, expired; consent denial is not knowable, so it is not claimed). The typed
// client is replaced with a fake, so each test states what the backend answered.

const { GET, POST } = vi.hoisted(() => ({ GET: vi.fn(), POST: vi.fn() }));
vi.mock("../api/client", () => ({ api: { GET, POST } }));

import RecordSession from "./RecordSession.svelte";
import RecordingRequests from "./RecordingRequests.svelte";
import {
  canRequest,
  normalizeSessionId,
  RECORD_EDITOR_REASON,
  requestState,
  stateBadge,
  type RecordingRequest,
} from "./recordingRequest";

const PROJECT = "p1";
const SESSION = "0f8fad5b-d9cb-469f-a165-70867728950e";

function req(state: string, extra: Partial<RecordingRequest> = {}): RecordingRequest {
  return {
    sessionId: SESSION,
    state,
    requestedAtUtc: "2026-12-10T12:00:00Z",
    requestedBy: "lead@example.com",
    expiresAtUtc: "2026-12-10T13:00:00Z",
    recordingStartedAtUtc: state === "recording" ? "2026-12-10T12:00:20Z" : null,
    reason: "requested by an operator",
    ...extra,
  };
}

const ok = (data: unknown, status = 200) => ({ data, error: undefined, response: { ok: true, status, statusText: "OK" } });
const fail = (status: number, error?: unknown) => ({ data: undefined, error, response: { ok: false, status, statusText: "" } });

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

function render<P extends Record<string, unknown>>(c: Component<P>, props: P): HTMLElement {
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(c, { target: host, props });
  flushSync();
  return host;
}

async function until(check: () => boolean, what: string): Promise<void> {
  await vi.waitFor(() => {
    flushSync();
    if (!check()) throw new Error(`not yet: ${what}`);
  });
}

function click(el: Element): void {
  el.dispatchEvent(new MouseEvent("click", { bubbles: true }));
  flushSync();
}

const stateOf = (root: ParentNode = host) => root.querySelector("[data-recording-state]")?.getAttribute("data-recording-state");
const button = (root: ParentNode = host) => root.querySelector<HTMLButtonElement>(".record button");

beforeEach(() => {
  GET.mockReset();
  POST.mockReset();
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
});

describe("request state", () => {
  it("reads none without a request and the server's state otherwise", () => {
    expect(requestState(null)).toBe("none");
    expect(requestState(undefined)).toBe("none");
    expect(requestState(req("requested"))).toBe("requested");
    expect(requestState(req("recording"))).toBe("recording");
    expect(requestState(req("expired"))).toBe("expired");
    // An unknown state claims the least.
    expect(requestState(req("something-new"))).toBe("requested");
  });

  it("allows asking only when nothing stands", () => {
    expect(canRequest("none")).toBe(true);
    expect(canRequest("expired")).toBe(true);
    expect(canRequest("requested")).toBe(false);
    expect(canRequest("recording")).toBe(false);
  });

  it("labels each state and never claims a consent denial it cannot know", () => {
    expect(stateBadge(req("recording"))).toMatchObject({ label: "Recording", tone: "res" });
    const requested = stateBadge(req("requested"));
    expect(requested).toMatchObject({ label: "Recording requested", tone: "unres" });
    expect(requested.detail).toContain("lead@example.com");
    expect(requested.detail).toContain("declined");
    expect(stateBadge(req("expired"))).toMatchObject({ label: "Request expired", tone: "muted-pill" });
    expect(stateBadge(req("expired", { requestedBy: null })).detail).not.toContain(" by ");
    expect(stateBadge(null).label).toBe("Not recorded");
  });

  it("normalizes a pasted session id to the form the browser mints", () => {
    expect(normalizeSessionId(` ${SESSION.toUpperCase()} `)).toBe(SESSION);
    expect(normalizeSessionId(`{${SESSION}}`)).toBe(SESSION);
    expect(normalizeSessionId("not-a-session")).toBeNull();
    expect(normalizeSessionId("")).toBeNull();
    expect(normalizeSessionId(null)).toBeNull();
  });
});

describe("Record this session", () => {
  it("lets an Editor request a session nobody asked for, and shows it requested", async () => {
    GET.mockResolvedValue(fail(404));
    POST.mockResolvedValue(ok(req("requested"), 201));
    const onrequested = vi.fn();
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true, onrequested });
    await until(() => stateOf() === "none", "loaded");
    expect(button()!.textContent).toContain("Record this session");
    expect(button()!.disabled).toBe(false);

    click(button()!);

    await until(() => stateOf() === "requested", "requested");
    expect(POST).toHaveBeenCalledWith("/api/projects/{projectId}/sessions/{sessionId}/recording", {
      params: { path: { projectId: PROJECT, sessionId: SESSION } },
    });
    expect(host.querySelector(".pill")!.textContent).toBe("Recording requested");
    // An open request stands: nothing more to press.
    expect(button()).toBeNull();
    expect(onrequested).toHaveBeenCalledWith(req("requested"));
  });

  it("shows a Viewer the action disabled with the reason, and asks nothing", async () => {
    GET.mockResolvedValue(fail(404));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: false });
    await until(() => stateOf() === "none", "loaded");

    expect(button()!.disabled).toBe(true);
    expect(host.textContent).toContain(RECORD_EDITOR_REASON);
    click(button()!);
    expect(POST).not.toHaveBeenCalled();
  });

  it("shows a recording session as recording with no action", async () => {
    GET.mockResolvedValue(ok(req("recording")));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true });
    await until(() => stateOf() === "recording", "loaded");

    expect(host.querySelector(".pill")!.textContent).toBe("Recording");
    expect(host.querySelector(".pill")!.getAttribute("title")).toContain("first chunk arrived");
    expect(button()).toBeNull();
  });

  it("offers to ask again once a request expired", async () => {
    GET.mockResolvedValue(ok(req("expired")));
    POST.mockResolvedValue(ok(req("requested", { requestedBy: "me@example.com" }), 201));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true });
    await until(() => stateOf() === "expired", "loaded");
    expect(host.querySelector(".pill")!.textContent).toBe("Request expired");
    expect(button()!.textContent).toContain("Request again");

    click(button()!);

    await until(() => stateOf() === "requested", "renewed");
  });

  it("says why a request was refused and keeps the action", async () => {
    GET.mockResolvedValue(fail(404));
    POST.mockResolvedValue(fail(403, { title: "Forbidden" }));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true });
    await until(() => stateOf() === "none", "loaded");

    click(button()!);

    await until(() => !!host.querySelector('[role="alert"]'), "failure shown");
    expect(host.querySelector('[role="alert"]')!.textContent).toBe("Could not request recording (Forbidden).");
    expect(stateOf()).toBe("none");
    expect(button()!.disabled).toBe(false);
  });

  it("says when the state could not be read, and still offers the action", async () => {
    GET.mockResolvedValue(fail(500));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true });
    await until(() => stateOf() === "none", "loaded");

    expect(host.querySelector('[role="status"]')!.textContent).toBe("Recording state unavailable (HTTP 500).");
    expect(button()!.disabled).toBe(false);
  });

  it("reads a network failure as a failure, not as a request", async () => {
    GET.mockRejectedValue(new TypeError("offline"));
    POST.mockRejectedValue(new TypeError("offline"));
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true });
    await until(() => stateOf() === "none", "loaded");
    expect(host.querySelector('[role="status"]')!.textContent).toContain("network error");

    click(button()!);

    await until(() => !!host.querySelector('[role="alert"]'), "failure shown");
    expect(host.querySelector('[role="alert"]')!.textContent).toBe("Could not request recording (network error).");
  });

  it("uses a request the caller already has instead of fetching it", () => {
    render(RecordSession, { projectId: PROJECT, sessionId: SESSION, canEdit: true, initial: req("requested") });

    expect(stateOf()).toBe("requested");
    expect(GET).not.toHaveBeenCalled();
  });
});

describe("Recording requests panel", () => {
  const input = () => host.querySelector<HTMLInputElement>('input[name="sessionId"]')!;

  function submit(value: string): void {
    input().value = value;
    input().dispatchEvent(new Event("input", { bubbles: true }));
    flushSync();
    host.querySelector("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    flushSync();
  }

  it("lists each request with its state", async () => {
    const other = "1b4e28ba-2fa1-11d2-883f-0016d3cca427";
    GET.mockResolvedValue(ok([req("recording"), req("expired", { sessionId: other })]));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });

    await until(() => host.querySelectorAll("li.row").length === 2, "listed");
    expect(GET).toHaveBeenCalledWith("/api/projects/{projectId}/recording-requests", { params: { path: { projectId: PROJECT } } });
    const rows = [...host.querySelectorAll("li.row")];
    expect(rows.map((r) => [r.getAttribute("data-session"), stateOf(r)])).toEqual([
      [SESSION, "recording"],
      [other, "expired"],
    ]);
    // Only the expired one can be asked again.
    expect(button(rows[0])).toBeNull();
    expect(button(rows[1])!.textContent).toContain("Request again");
  });

  it("says when the requests could not be loaded", async () => {
    GET.mockResolvedValue(fail(503));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });
    await until(() => host.textContent!.includes("Could not load recording requests (HTTP 503)"), "error shown");
  });

  it("says when the requests could not be reached", async () => {
    GET.mockRejectedValue(new TypeError("offline"));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });
    await until(() => host.textContent!.includes("Could not load recording requests (network error)"), "error shown");
  });

  it("says why the server refused a pasted id", async () => {
    GET.mockResolvedValue(ok([]));
    POST.mockResolvedValueOnce(fail(404, { title: "project not found" })).mockRejectedValueOnce(new TypeError("offline"));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });
    await until(() => host.textContent!.includes("No session has been asked for"), "empty");

    submit(SESSION);
    await until(() => !!host.querySelector('[role="alert"]'), "refusal shown");
    expect(host.querySelector('[role="alert"]')!.textContent).toBe("Could not request recording (project not found).");
    submit(SESSION);
    await until(() => host.querySelector('[role="alert"]')!.textContent!.includes("network error"), "network failure shown");
    expect(host.querySelectorAll("li.row")).toHaveLength(0);
  });

  it("records a session by its pasted id and adds it to the list", async () => {
    GET.mockResolvedValue(ok([]));
    POST.mockResolvedValue(ok(req("requested"), 201));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });
    await until(() => host.textContent!.includes("No session has been asked for"), "empty");

    submit(SESSION.toUpperCase());

    await until(() => host.querySelectorAll("li.row").length === 1, "added");
    expect(POST.mock.calls[0][1]).toEqual({ params: { path: { projectId: PROJECT, sessionId: SESSION } } });
    expect(stateOf(host.querySelector("li.row")!)).toBe("requested");
    expect(input().value).toBe("");
  });

  it("refuses a session id that is not one, without asking the server", async () => {
    GET.mockResolvedValue(ok([]));
    render(RecordingRequests, { projectId: PROJECT, canEdit: true });
    await until(() => host.textContent!.includes("No session has been asked for"), "empty");

    submit("checkout page");

    expect(host.querySelector('[role="alert"]')!.textContent).toContain("Enter a session id");
    expect(input().getAttribute("aria-invalid")).toBe("true");
    expect(POST).not.toHaveBeenCalled();
  });

  it("disables the form for a Viewer and says why", async () => {
    GET.mockResolvedValue(ok([]));
    render(RecordingRequests, { projectId: PROJECT, canEdit: false });
    await until(() => !host.textContent!.includes("Loading"), "loaded");

    expect(input().disabled).toBe(true);
    expect(host.querySelector<HTMLButtonElement>("form button")!.disabled).toBe(true);
    expect(host.textContent).toContain(RECORD_EDITOR_REASON);
  });
});
