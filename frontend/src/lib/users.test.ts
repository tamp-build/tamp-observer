import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";

// Admitting an account (TOBS-153). POST /api/users/allow refuses a missing email (and, by name, a role it does not
// know) with a 400 ValidationProblem keyed by the field; the Users page shows each message beside its input. The typed
// client is replaced with a fake, so each test states what the backend answered.

const { GET, POST } = vi.hoisted(() => ({ GET: vi.fn(), POST: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, POST } }));

import { addOutcome } from "./users";

const ok = (data: unknown) => ({ data, error: undefined, response: { ok: true, status: 200, statusText: "OK" } });
const refused = (errors: Record<string, string[]>) => ({
  data: undefined,
  error: { title: "One or more validation errors occurred.", status: 400, errors },
  response: { ok: false, status: 400, statusText: "Bad Request" },
});

describe("addOutcome", () => {
  it("reports nothing for an add that went through", () => {
    expect(addOutcome(null, undefined)).toEqual({ errors: {}, message: null });
  });

  it("puts email and role errors beside their fields", () => {
    expect(addOutcome("400 Bad Request", { errors: { email: ["email is required"], role: ["role must be one of: viewer"] } })).toEqual({
      errors: { email: "email is required", role: "role must be one of: viewer" },
      message: null,
    });
  });

  it("reports an error the form has no field for under the form", () => {
    expect(addOutcome("400 Bad Request", { errors: { body: ["body is required"] } })).toEqual({
      errors: {},
      message: "Could not add: body is required.",
    });
  });

  it("reports any other failure by status", () => {
    expect(addOutcome("500 Internal Server Error", { title: "boom" })).toEqual({
      errors: {},
      message: "Could not add (500 Internal Server Error).",
    });
  });
});

describe("Users page", () => {
  let host: HTMLElement;
  let component: ReturnType<typeof mount> | null = null;

  async function render(): Promise<void> {
    const Users = (await import("./routes/admin/Users.svelte")).default;
    host = document.createElement("div");
    document.body.appendChild(host);
    component = mount(Users, { target: host, props: {} });
    flushSync();
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector('input[name="email"]')) throw new Error("not loaded yet");
    });
  }

  const email = () => host.querySelector<HTMLInputElement>('input[name="email"]')!;
  const role = () => host.querySelector<HTMLSelectElement>('select[name="role"]')!;

  async function add(value: string): Promise<void> {
    email().value = value;
    email().dispatchEvent(new Event("input", { bubbles: true }));
    flushSync();
    const before = POST.mock.calls.length;
    host.querySelector("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    await vi.waitFor(() => {
      if (POST.mock.calls.length === before) throw new Error("not sent yet");
    });
  }

  beforeEach(() => {
    GET.mockReset();
    POST.mockReset();
    GET.mockResolvedValue(ok([]));
  });

  afterEach(() => {
    if (component) unmount(component);
    component = null;
    host?.remove();
  });

  it("shows a refused email beside the email input and keeps what was typed", async () => {
    POST.mockResolvedValue(refused({ email: ["email is required"] }));
    await render();

    await add("someone@example.test");

    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector('[data-field-error="email"]')) throw new Error("no field error yet");
    });
    const err = host.querySelector('[data-field-error="email"]')!;
    expect(err.textContent).toBe("email is required");
    expect(email().getAttribute("aria-invalid")).toBe("true");
    expect(email().getAttribute("aria-describedby")).toBe(err.id);
    expect(email().value).toBe("someone@example.test");
    expect(host.querySelector('[data-field-error="role"]')).toBeNull();
    expect(host.querySelector(".err")).toBeNull();
  });

  it("shows a refused role beside the role picker", async () => {
    POST.mockResolvedValue(refused({ role: ["role must be one of: viewer, editor, admin"] }));
    await render();

    await add("someone@example.test");

    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector('[data-field-error="role"]')) throw new Error("no field error yet");
    });
    expect(host.querySelector('[data-field-error="role"]')!.textContent).toContain("viewer, editor, admin");
    expect(role().getAttribute("aria-invalid")).toBe("true");
    expect(email().getAttribute("aria-invalid")).toBeNull();
  });

  it("clears the field errors and the form once an add goes through", async () => {
    POST.mockResolvedValueOnce(refused({ email: ["email is required"] })).mockResolvedValueOnce(
      ok({ email: "someone@example.test", role: "Viewer", createdAtUtc: "2026-12-09T00:00:00Z" }),
    );
    await render();

    await add("someone@example.test");
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector('[data-field-error="email"]')) throw new Error("no field error yet");
    });
    await add("someone@example.test");

    await vi.waitFor(() => {
      flushSync();
      if (email().value !== "") throw new Error("not added yet");
    });
    expect(host.querySelector('[data-field-error="email"]')).toBeNull();
    expect(email().getAttribute("aria-invalid")).toBeNull();
    expect(POST).toHaveBeenCalledTimes(2);
    expect(POST.mock.calls[0][1].body).toEqual({ email: "someone@example.test", role: "Viewer" });
  });
});
