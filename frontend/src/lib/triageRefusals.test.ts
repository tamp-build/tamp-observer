import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount, type Component } from "svelte";

// The issue detail page's triage menus (TOBS-160). Adding an Area name the API refuses, or assigning someone it does
// not admit, is a 400 ValidationProblem keyed by the request field (`name`, `email`); the menus show the API's
// message instead of a bare status. The typed client is replaced with a fake, so each test states what the backend
// answered.

const { GET, POST, PUT, DELETE } = vi.hoisted(() => ({ GET: vi.fn(), POST: vi.fn(), PUT: vi.fn(), DELETE: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, POST, PUT, DELETE } }));

import AreaMenu from "./components/issue/AreaMenu.svelte";
import AssignMenu from "./components/issue/AssignMenu.svelte";

const PROJECT = "p1";
const ISSUE = "11111111-0000-0000-0000-000000000000";

const ok = (data: unknown) => ({ data, error: undefined, response: { ok: true, status: 200, statusText: "OK" } });
const refused = (errors: Record<string, string[]>) => ({
  data: undefined,
  error: { title: "One or more validation errors occurred.", status: 400, errors },
  response: { ok: false, status: 400, statusText: "Bad Request" },
});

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

beforeEach(() => {
  for (const f of [GET, POST, PUT, DELETE]) f.mockReset();
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
});

describe("Area menu", () => {
  const nameInput = () => host.querySelector<HTMLInputElement>('input[name="name"]')!;

  async function openAndAdd(name: string): Promise<void> {
    click(host.querySelector("button.btn")!);
    await until(() => !!host.querySelector('input[name="name"]') && !host.textContent!.includes("Loading"), "menu open");
    nameInput().value = name;
    nameInput().dispatchEvent(new Event("input", { bubbles: true }));
    flushSync();
    host.querySelector("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    await until(() => POST.mock.calls.length > 0, "area posted");
  }

  it("shows the API's reason for refusing a name beside the input", async () => {
    GET.mockResolvedValue(ok([]));
    POST.mockResolvedValue(refused({ name: ["an area name must be 1-64 characters of letters, digits, '.', '_', '-' or '/'"] }));
    const onchange = vi.fn();
    render(AreaMenu, { projectId: PROJECT, issueId: ISSUE, triage: null, canEdit: true, onchange });

    await openAndAdd("has space");

    await until(() => !!host.querySelector('[data-field-error="name"]'), "field error");
    const err = host.querySelector('[data-field-error="name"]')!;
    expect(err.textContent).toContain("an area name must be 1-64 characters");
    expect(nameInput().getAttribute("aria-invalid")).toBe("true");
    expect(nameInput().getAttribute("aria-describedby")).toBe(err.id);
    expect(nameInput().value).toBe("has space");
    expect(PUT).not.toHaveBeenCalled();
    expect(onchange).not.toHaveBeenCalled();
  });

  it("clears the refusal once a name is accepted, and tags the issue with it", async () => {
    const area = { id: "a1", name: "billing" };
    GET.mockResolvedValue(ok([]));
    POST.mockResolvedValueOnce(refused({ name: ["bad"] })).mockResolvedValueOnce(ok(area));
    PUT.mockResolvedValue(ok({ issueId: ISSUE, assigneeEmail: null, areas: [area], updatedAtUtc: null, updatedBy: null }));
    const onchange = vi.fn();
    render(AreaMenu, { projectId: PROJECT, issueId: ISSUE, triage: null, canEdit: true, onchange });

    await openAndAdd("bad name");
    await until(() => !!host.querySelector('[data-field-error="name"]'), "field error");
    nameInput().value = "billing";
    nameInput().dispatchEvent(new Event("input", { bubbles: true }));
    flushSync();
    host.querySelector("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));

    await until(() => onchange.mock.calls.length > 0, "tagged");
    expect(host.querySelector('[data-field-error="name"]')).toBeNull();
    expect(nameInput().getAttribute("aria-invalid")).toBeNull();
  });
});

describe("Assign menu", () => {
  it("says why the API refused the assignee", async () => {
    GET.mockResolvedValue(ok([{ email: "dev@example.com" }]));
    PUT.mockResolvedValue(refused({ email: ["the assignee must be an admitted user"] }));
    const onchange = vi.fn();
    render(AssignMenu, { projectId: PROJECT, issueId: ISSUE, triage: null, canEdit: true, onchange });

    click(host.querySelector("button.btn")!);
    await until(() => !!host.querySelector('[role="option"] .mono'), "people loaded");
    click(host.querySelector('[role="option"] .mono')!.closest("button")!);

    await until(() => !!host.querySelector(".err"), "error shown");
    expect(host.querySelector(".err")!.textContent).toBe("Could not assign: the assignee must be an admitted user.");
    expect(PUT.mock.calls[0][1].body).toEqual({ email: "dev@example.com" });
    expect(onchange).not.toHaveBeenCalled();
  });

  it("falls back to the status when the API names no field", async () => {
    GET.mockResolvedValue(ok([{ email: "dev@example.com" }]));
    PUT.mockResolvedValue({
      data: undefined,
      error: { title: "issue not found", status: 404 },
      response: { ok: false, status: 404, statusText: "Not Found" },
    });
    render(AssignMenu, { projectId: PROJECT, issueId: ISSUE, triage: null, canEdit: true, onchange: vi.fn() });

    click(host.querySelector("button.btn")!);
    await until(() => !!host.querySelector('[role="option"] .mono'), "people loaded");
    click(host.querySelector('[role="option"] .mono')!.closest("button")!);

    await until(() => !!host.querySelector(".err"), "error shown");
    expect(host.querySelector(".err")!.textContent).toBe("Could not assign (issue not found).");
  });
});
