import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";

// Channel config validation on save (TOBS-148). The API answers a bad write with a 400 ValidationProblem keyed by
// field and stores nothing; the admin page shows each message next to its field and a notice, and keeps what the
// admin typed. The typed client is replaced with a fake, so each test states what the backend answered.

const { GET, PUT, POST } = vi.hoisted(() => ({ GET: vi.fn(), PUT: vi.fn(), POST: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, PUT, POST } }));

import { INVALID_NOTICE, chatIdRefused, errorKey, refusedUnder, routingOutcome, saveOutcome, validationErrors } from "./channels";

type ViewOptions = {
  username?: string | null;
  passwordSet?: boolean;
  useSsl?: boolean;
  webhookSet?: boolean;
  botTokenSet?: boolean;
  // Mode refuses reachback; the reachback channels are shown unavailable, enabled as stored.
  enforcing?: boolean;
  reachbackEnabled?: boolean;
};

function view(login: ViewOptions = {}) {
  const f = (key: string, value: string | null, secret = false, set = false) => ({
    key,
    label: key,
    value,
    secret,
    set,
    placeholder: null,
  });
  const ch = (type: string, reachback: boolean, fields: ReturnType<typeof f>[], useSsl: boolean | null = null) => ({
    type,
    label: type,
    reachback,
    outsideHost: null,
    allowedUnderMode: !(reachback && login.enforcing),
    enabled: reachback ? (login.reachbackEnabled ?? false) : false,
    configured: false,
    fields,
    lastTest: null,
    useSsl,
  });
  return {
    mode: login.enforcing ? "Enforcing" : "Advisory",
    reachbackAllowed: !login.enforcing,
    channels: [
      ch("smtp", false, [
        f("host", "relay.internal"),
        f("from", "o@x.internal"),
        f("to", "ops@x.internal"),
        f("username", login.username ?? null, false, !!login.username),
        f("password", null, true, login.passwordSet ?? false),
      ], login.useSsl ?? true),
      ch("slack", true, [f("webhookUrl", null, true, login.webhookSet ?? false)]),
      ch("telegram", true, [f("botToken", null, true, login.botTokenSet ?? false), f("chatId", login.botTokenSet ? "-100123" : null)]),
    ],
    alertKinds: [],
    routing: [],
  };
}

const ok = (data: unknown) => ({ data, error: undefined, response: { ok: true, status: 200, statusText: "OK" } });
const refused = (errors: Record<string, string[]>) => ({
  data: undefined,
  error: { title: "The channel configuration was not saved.", status: 400, errors },
  response: { ok: false, status: 400, statusText: "Bad Request" },
});

describe("validationErrors", () => {
  it("reads the first message of each field", () => {
    expect(validationErrors({ errors: { "smtp.host": ["bad host", "ignored"], "slack.webhookUrl": ["bad url"] } })).toEqual({
      "smtp.host": "bad host",
      "slack.webhookUrl": "bad url",
    });
  });

  it("is null for anything that is not a ValidationProblem with a message", () => {
    for (const body of [undefined, null, "oops", {}, { errors: null }, { errors: {} }, { errors: { a: [] } }, { errors: { a: ["  "] } }])
      expect(validationErrors(body)).toBeNull();
  });

  it("keys a channel field as type.field", () => {
    expect(errorKey("telegram", "chatId")).toBe("telegram.chatId");
  });
});

describe("saveOutcome", () => {
  it("reports a save", () => {
    expect(saveOutcome(null, undefined)).toEqual({ errors: {}, notice: "Configuration saved." });
  });

  it("reports a refusal with its field errors", () => {
    expect(saveOutcome("400 Bad Request", { errors: { "smtp.to": ["bad"] } })).toEqual({
      errors: { "smtp.to": "bad" },
      notice: INVALID_NOTICE,
    });
  });

  it("reports any other failure by status", () => {
    expect(saveOutcome("500 Internal Server Error", { title: "boom" })).toEqual({
      errors: {},
      notice: "Could not save (500 Internal Server Error).",
    });
  });
});

describe("routingOutcome", () => {
  it("reports a save", () => {
    expect(routingOutcome(null, undefined)).toEqual({ notice: "Routing saved.", bad: false });
  });

  it("names what the server refused (TOBS-153)", () => {
    const outcome = routingOutcome("400 Bad Request", {
      errors: { "rows[1].kind": ["unknown alert kind 'Pager'"], "rows[0].channels": ["unknown channel type 'fax'"] },
    });
    expect(outcome.bad).toBe(true);
    expect(outcome.notice).toContain("Routing not saved:");
    expect(outcome.notice).toContain("unknown alert kind 'Pager'");
    expect(outcome.notice).toContain("unknown channel type 'fax'");
    expect(outcome.notice).toContain("The stored routing is unchanged.");
  });

  it("reports any other failure by status", () => {
    expect(routingOutcome("500 Internal Server Error", { title: "boom" })).toEqual({
      notice: "Could not save routing (500 Internal Server Error).",
      bad: true,
    });
  });
});

// TOBS-223: the form decides a chat id under enforcement as ChannelMapper.Validate does with the mode.
describe("chatIdRefused", () => {
  it("refuses nothing while the mode allows reachback", () => {
    expect(chatIdRefused(true, "@new", "-100123")).toBe(false);
    expect(chatIdRefused(true, "@new", null)).toBe(false);
  });

  it("passes a blank chat id under a refusing mode: clearing is a tightening", () => {
    expect(chatIdRefused(false, "", "-100123")).toBe(false);
    expect(chatIdRefused(false, "   ", "-100123")).toBe(false);
    expect(chatIdRefused(false, "", null)).toBe(false);
  });

  it("passes the stored chat id, compared trimmed", () => {
    expect(chatIdRefused(false, "-100123", "-100123")).toBe(false);
    expect(chatIdRefused(false, "  -100123 ", "-100123")).toBe(false);
  });

  it("refuses a changed or new chat id under a refusing mode, compared exactly", () => {
    expect(chatIdRefused(false, "-1001234", "-100123")).toBe(true);
    expect(chatIdRefused(false, "@Channel", "@channel")).toBe(true);
    expect(chatIdRefused(false, "@channel", null)).toBe(true);
    expect(chatIdRefused(false, "@channel", undefined)).toBe(true);
  });

  it("words the refusal as the server does", () => {
    expect(refusedUnder("Enforcing")).toBe("Refused under Enforcing mode: reachback channel.");
  });
});

describe("Channels page", () => {
  let host: HTMLElement;
  let component: ReturnType<typeof mount> | null = null;

  async function render(): Promise<void> {
    const Channels = (await import("./routes/admin/Channels.svelte")).default;
    host = document.createElement("div");
    document.body.appendChild(host);
    component = mount(Channels, { target: host, props: {} });
    flushSync();
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector('input[name="smtp.host"]')) throw new Error("not loaded yet");
    });
  }

  const input = (name: string) => host.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;

  function type(name: string, value: string): void {
    const el = input(name);
    el.value = value;
    el.dispatchEvent(new Event("input", { bubbles: true }));
    flushSync();
  }

  async function save(): Promise<void> {
    const button = [...host.querySelectorAll("button")].find((b) => b.textContent?.includes("Save configuration"))!;
    button.click();
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector(".notice")) throw new Error("no notice yet");
    });
  }

  beforeEach(() => {
    GET.mockReset();
    PUT.mockReset();
    POST.mockReset();
    GET.mockResolvedValue(ok(view()));
  });

  afterEach(() => {
    if (component) unmount(component);
    component = null;
    host?.remove();
  });

  it("shows each refused field's message next to it and keeps what was typed", async () => {
    PUT.mockResolvedValue(
      refused({
        "smtp.host": ["The port must be a number from 1 to 65535."],
        "smtp.to": ["Enter email addresses separated by commas."],
        "slack.webhookUrl": ["Enter an absolute http or https URL."],
      }),
    );
    await render();

    type("smtp.host", "relay.internal:");
    type("smtp.to", "not-an-email");
    type("slack.webhookUrl", "not a url");
    type("telegram.chatId", "-100123");
    await save();

    const notice = host.querySelector(".notice")!;
    expect(notice.textContent).toBe(INVALID_NOTICE);
    expect(notice.classList.contains("bad")).toBe(true);

    const hostError = host.querySelector('[data-field-error="smtp.host"]')!;
    expect(hostError.textContent).toContain("1 to 65535");
    // The message sits in the same field label as its input, and the input points at it.
    expect(hostError.closest("label")?.querySelector('input[name="smtp.host"]')).not.toBeNull();
    expect(input("smtp.host").getAttribute("aria-invalid")).toBe("true");
    expect(input("smtp.host").getAttribute("aria-describedby")).toBe(hostError.id);
    expect(host.querySelector('[data-field-error="smtp.to"]')?.textContent).toContain("separated by commas");
    expect(host.querySelector('[data-field-error="slack.webhookUrl"]')?.textContent).toContain("http or https");
    expect(host.querySelector('[data-field-error="smtp.from"]')).toBeNull();
    expect(input("smtp.from").getAttribute("aria-invalid")).toBeNull();

    // Nothing the admin typed is cleared, the secret included.
    expect(input("smtp.host").value).toBe("relay.internal:");
    expect(input("smtp.to").value).toBe("not-an-email");
    expect(input("slack.webhookUrl").value).toBe("not a url");
    expect(input("telegram.chatId").value).toBe("-100123");

    expect(PUT).toHaveBeenCalledTimes(1);
    expect(PUT.mock.calls[0][1].body.smtp.host).toBe("relay.internal:");
  });

  it("shows an enabled-but-unconfigured refusal beside the toggle", async () => {
    PUT.mockResolvedValue(refused({ "telegram.enabled": ["Enter a bot token and chat id before enabling Telegram."] }));
    await render();

    await save();

    const err = host.querySelector('[data-field-error="telegram.enabled"]')!;
    expect(err.textContent).toContain("before enabling Telegram");
    expect(err.closest("section")?.querySelector('input[name="telegram.chatId"]')).not.toBeNull();
  });

  it("clears the field errors once a save goes through", async () => {
    const saved = view();
    saved.channels[0].fields[0].value = "relay.internal:587";
    PUT.mockResolvedValueOnce(refused({ "smtp.host": ["bad"] })).mockResolvedValueOnce(ok(saved));
    await render();

    type("smtp.host", "relay.internal:");
    await save();
    expect(host.querySelector('[data-field-error="smtp.host"]')).not.toBeNull();

    type("smtp.host", "relay.internal:587");
    await save();
    await vi.waitFor(() => {
      flushSync();
      if (host.querySelector(".notice")?.textContent !== "Configuration saved.") throw new Error("not saved yet");
    });

    expect(host.querySelector("[data-field-error]")).toBeNull();
    expect(host.querySelector(".notice")?.classList.contains("bad")).toBe(false);
    expect(input("smtp.host").value).toBe("relay.internal:587");
  });

  it("names the status for a failure that is not a validation problem", async () => {
    PUT.mockResolvedValue({ data: undefined, error: undefined, response: { ok: false, status: 503, statusText: "Service Unavailable" } });
    await render();

    await save();

    expect(host.querySelector(".notice")?.textContent).toBe("Could not save (503 Service Unavailable).");
    expect(host.querySelector("[data-field-error]")).toBeNull();
  });
  async function saveRouting(): Promise<HTMLElement> {
    const button = [...host.querySelectorAll("button")].find((b) => b.textContent?.includes("Save routing"))!;
    button.click();
    await vi.waitFor(() => {
      flushSync();
      if (!host.querySelector(".routing-notice")) throw new Error("no routing notice yet");
    });
    return host.querySelector<HTMLElement>(".routing-notice")!;
  }

  it("shows the kinds and channels a routing save was refused for, beside its button (TOBS-153)", async () => {
    const withKinds = { ...view(), alertKinds: [{ key: "NewIssue", name: "New issue", planned: false }], routing: [{ kind: "NewIssue", channels: ["smtp"] }] };
    GET.mockResolvedValue(ok(withKinds));
    PUT.mockResolvedValue({
      data: undefined,
      error: { title: "The routing was not saved.", status: 400, errors: { "rows[0].channels": ["unknown channel type 'fax' (known: smtp, slack, telegram)"] } },
      response: { ok: false, status: 400, statusText: "Bad Request" },
    });
    await render();

    const notice = await saveRouting();

    expect(notice.textContent).toContain("Routing not saved:");
    expect(notice.textContent).toContain("unknown channel type 'fax'");
    expect(notice.classList.contains("bad")).toBe(true);
    expect(notice.closest(".routing-foot")).not.toBeNull();
    expect(PUT.mock.calls[0][0]).toBe("/api/channels/routing");
    expect(PUT.mock.calls[0][1].body).toEqual({ rows: [{ kind: "NewIssue", channels: ["smtp"] }] });
    // The matrix keeps what the admin ticked.
    expect(host.querySelector<HTMLInputElement>('input[aria-label="Send New issue by smtp"]')!.checked).toBe(true);
  });

  it("reports a routing save that went through", async () => {
    PUT.mockResolvedValue(ok(view()));
    await render();

    const notice = await saveRouting();

    expect(notice.textContent).toBe("Routing saved.");
    expect(notice.classList.contains("bad")).toBe(false);
  });

  // ---- SMTP login (TOBS-219) ----

  it("shows the saved SMTP username and only whether a password is set", async () => {
    GET.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    await render();

    expect(input("smtp.username").value).toBe("alerts");
    const password = input("smtp.password");
    expect(password.type).toBe("password");
    expect(password.value).toBe("");
    expect(password.placeholder).toContain("leave blank to keep");
    expect(password.closest("label")?.querySelector(".tag")?.textContent).toBe("configured");
    expect(input("smtp.clearPassword")).not.toBeNull();
  });

  it("offers no clear control and no configured tag while no password is stored", async () => {
    await render();

    expect(host.querySelector('input[name="smtp.clearPassword"]')).toBeNull();
    expect(input("smtp.password").closest("label")?.querySelector(".tag")).toBeNull();
  });

  it("posts the username, a blank password as null to keep the stored one, and no clear", async () => {
    GET.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    PUT.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    await render();

    await save();

    expect(PUT.mock.calls[0][1].body.smtp).toMatchObject({ username: "alerts", password: null, clearPassword: false });
  });

  it("posts a typed password", async () => {
    PUT.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    await render();

    type("smtp.username", "alerts");
    type("smtp.password", "s3cret");
    await save();

    expect(PUT.mock.calls[0][1].body.smtp).toMatchObject({ username: "alerts", password: "s3cret", clearPassword: false });
  });

  it("clears the stored password only when asked, and sends no password with the clear", async () => {
    GET.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    PUT.mockResolvedValue(ok(view()));
    await render();

    type("smtp.password", "typed-then-cleared");
    const clear = input("smtp.clearPassword");
    clear.click();
    flushSync();
    expect(input("smtp.password").disabled).toBe(true);
    type("smtp.username", "");
    await save();

    expect(PUT.mock.calls[0][1].body.smtp).toMatchObject({ username: "", password: null, clearPassword: true });
  });

  it("shows a refused login next to its field", async () => {
    PUT.mockResolvedValue(refused({ "smtp.username": ["Enter the username for this password, or clear the password."] }));
    await render();

    type("smtp.password", "pw");
    await save();

    const err = host.querySelector('[data-field-error="smtp.username"]')!;
    expect(err.textContent).toContain("clear the password");
    expect(input("smtp.username").getAttribute("aria-describedby")).toBe(err.id);
    // What was typed is kept for another try.
    expect(input("smtp.password").value).toBe("pw");
  });

  // ---- SMTP TLS (TOBS-221) ----

  function tick(name: string): void {
    input(name).click();
    flushSync();
  }

  it("shows TLS on by default and posts it with the SMTP section", async () => {
    PUT.mockResolvedValue(ok(view()));
    await render();

    expect(input("smtp.useSsl").checked).toBe(true);
    expect(host.querySelector(".hint")).toBeNull();
    await save();

    expect(PUT.mock.calls[0][1].body.smtp).toMatchObject({ useSsl: true });
  });

  it("shows a saved TLS-off relay as off and warns about it", async () => {
    GET.mockResolvedValue(ok(view({ useSsl: false })));
    await render();

    expect(input("smtp.useSsl").checked).toBe(false);
    expect(host.querySelector(".hint")?.textContent).toContain("A login is refused");
  });

  it("posts TLS off when the admin turns it off", async () => {
    PUT.mockResolvedValue(ok(view({ useSsl: false })));
    await render();

    tick("smtp.useSsl");
    await save();

    expect(PUT.mock.calls[0][1].body.smtp).toMatchObject({ useSsl: false });
    expect(input("smtp.useSsl").checked).toBe(false);
  });

  it("shows a refused TLS change next to the TLS control and keeps it off for another try", async () => {
    GET.mockResolvedValue(ok(view({ username: "alerts", passwordSet: true })));
    PUT.mockResolvedValue(refused({ "smtp.useSsl": ["TLS cannot be turned off while a login is set."] }));
    await render();

    tick("smtp.useSsl");
    await save();

    const err = host.querySelector('[data-field-error="smtp.useSsl"]')!;
    expect(err.textContent).toContain("while a login is set");
    expect(input("smtp.useSsl").getAttribute("aria-describedby")).toBe(err.id);
    expect(input("smtp.useSsl").checked).toBe(false);
  });

  // ---- clearing a reachback secret (TOBS-221) ----

  it("offers no clear control for a webhook URL or bot token that is not stored", async () => {
    await render();

    expect(host.querySelector('input[name="slack.clearWebhookUrl"]')).toBeNull();
    expect(host.querySelector('input[name="telegram.clearBotToken"]')).toBeNull();
  });

  it("keeps the stored webhook URL and bot token unless a clear is ticked", async () => {
    GET.mockResolvedValue(ok(view({ webhookSet: true, botTokenSet: true })));
    PUT.mockResolvedValue(ok(view({ webhookSet: true, botTokenSet: true })));
    await render();

    await save();

    const body = PUT.mock.calls[0][1].body;
    expect(body.slack).toEqual({ enabled: false, webhookUrl: null, clearWebhookUrl: false });
    expect(body.telegram).toEqual({ enabled: false, botToken: null, chatId: "-100123", clearBotToken: false });
  });

  it("clears the stored webhook URL and bot token when asked, and sends no new value with the clear", async () => {
    GET.mockResolvedValue(ok(view({ webhookSet: true, botTokenSet: true })));
    PUT.mockResolvedValue(ok(view()));
    await render();

    type("slack.webhookUrl", "https://typed-then-cleared");
    type("telegram.botToken", "1:typed-then-cleared");
    tick("slack.clearWebhookUrl");
    tick("telegram.clearBotToken");
    expect(input("slack.webhookUrl").disabled).toBe(true);
    expect(input("slack.webhookUrl").value).toBe("");
    expect(input("telegram.botToken").disabled).toBe(true);
    await save();

    const body = PUT.mock.calls[0][1].body;
    expect(body.slack).toMatchObject({ webhookUrl: null, clearWebhookUrl: true });
    expect(body.telegram).toMatchObject({ botToken: null, clearBotToken: true });
  });

  it("lets a refused-mode channel be cleared and turned off, but not turned on", async () => {
    // Under enforcing the reachback cards are unavailable; clearing a secret and switching an enabled channel off are
    // tightenings the server accepts, so those controls stay live while the destination inputs stay locked.
    GET.mockResolvedValue(ok(view({ enforcing: true, reachbackEnabled: true, webhookSet: true, botTokenSet: true })));
    PUT.mockResolvedValue(ok(view({ enforcing: true })));
    await render();

    expect(input("slack.webhookUrl").disabled).toBe(true);
    expect(input("slack.clearWebhookUrl").disabled).toBe(false);
    expect(input("telegram.clearBotToken").disabled).toBe(false);
    expect(input("slack.enabled").disabled).toBe(false);
    expect(input("smtp.useSsl").disabled).toBe(false);

    tick("slack.enabled");
    tick("slack.clearWebhookUrl");
    await save();

    expect(PUT.mock.calls[0][1].body.slack).toEqual({ enabled: false, webhookUrl: null, clearWebhookUrl: true });
    // Saved, the channel is off under a refusing mode, so it cannot be switched back on.
    await vi.waitFor(() => {
      flushSync();
      if (!input("slack.enabled").disabled) throw new Error("not re-hydrated yet");
    });
  });

  // ---- the Telegram chat id under enforcement (TOBS-223) ----

  it("lets the chat id be blanked under a refusing mode and posts it blank", async () => {
    GET.mockResolvedValue(ok(view({ enforcing: true, reachbackEnabled: true, botTokenSet: true })));
    PUT.mockResolvedValue(ok(view({ enforcing: true })));
    await render();

    expect(input("telegram.chatId").disabled).toBe(false);
    expect(input("telegram.chatId").value).toBe("-100123");
    tick("telegram.enabled");
    type("telegram.chatId", "");
    expect(host.querySelector('[data-field-error="telegram.chatId"]')).toBeNull();
    await save();

    expect(PUT).toHaveBeenCalledTimes(1);
    expect(PUT.mock.calls[0][1].body.telegram).toMatchObject({ enabled: false, chatId: "" });
  });

  it("refuses a changed chat id under a refusing mode beside the field, and sends nothing", async () => {
    GET.mockResolvedValue(ok(view({ enforcing: true, reachbackEnabled: true, botTokenSet: true })));
    await render();

    type("telegram.chatId", "@elsewhere");
    const err = host.querySelector('[data-field-error="telegram.chatId"]')!;
    expect(err.textContent).toBe(refusedUnder("Enforcing"));
    expect(input("telegram.chatId").getAttribute("aria-invalid")).toBe("true");
    expect(input("telegram.chatId").getAttribute("aria-describedby")).toBe(err.id);
    await save();

    expect(PUT).not.toHaveBeenCalled();
    expect(host.querySelector(".notice")!.textContent).toBe(INVALID_NOTICE);
    expect(input("telegram.chatId").value).toBe("@elsewhere");

    // Putting the stored value back (spaces aside) lifts the refusal, and the save goes through.
    PUT.mockResolvedValue(ok(view({ enforcing: true, reachbackEnabled: true, botTokenSet: true })));
    type("telegram.chatId", " -100123 ");
    expect(host.querySelector('[data-field-error="telegram.chatId"]')).toBeNull();
    await save();
    await vi.waitFor(() => expect(PUT).toHaveBeenCalledTimes(1));
    expect(PUT.mock.calls[0][1].body.telegram).toMatchObject({ chatId: " -100123 " });
  });

  it("refuses a new chat id under a refusing mode when none is stored", async () => {
    GET.mockResolvedValue(ok(view({ enforcing: true })));
    await render();

    type("telegram.chatId", "-100999");
    expect(host.querySelector('[data-field-error="telegram.chatId"]')!.textContent).toBe(refusedUnder("Enforcing"));
    await save();
    expect(PUT).not.toHaveBeenCalled();
  });

  it("does not refuse a changed chat id while the mode allows reachback", async () => {
    GET.mockResolvedValue(ok(view({ botTokenSet: true })));
    PUT.mockResolvedValue(ok(view({ botTokenSet: true })));
    await render();

    type("telegram.chatId", "@elsewhere");
    expect(host.querySelector('[data-field-error="telegram.chatId"]')).toBeNull();
    await save();
    expect(PUT.mock.calls[0][1].body.telegram).toMatchObject({ chatId: "@elsewhere" });
  });
});
