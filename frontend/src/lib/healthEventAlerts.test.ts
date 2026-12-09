import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";
import { eventTime } from "./health";

// The health-event log's delivery outcomes (TOBS-101): each event on the Storage & health page lists the alerts it
// raised with what every channel did, rendered with the same chips the Alerts page uses for issue alerts. The typed
// client is replaced with a fake keyed on the OpenAPI path, so each test states what the backend answered.

const { GET, POST } = vi.hoisted(() => ({ GET: vi.fn(), POST: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, POST } }));

/** The least health report the page renders: healthy, nothing collected. */
const OVERVIEW = {
  overallStatus: "healthy",
  overallMessage: null,
  kpis: { ingestRatePerSec: null, freshnessP95Sec: null, bufferedPending: 0, dominantStream: null, dropped24h: 0, rejected24h: 0, deadLetters: 0 },
  pipeline: [],
  valkey: null,
  postgres: null,
  duck: { enabled: false, store: "postgres" },
  clickHouseConfigured: false,
  components: [],
  history: null,
  retention: { status: "off", note: null, intervalMinutes: null, lastPurgeAt: null, nextPurgeAt: null, lastPurgeRemoved: null, types: [], volumeNote: "" },
};

interface Delivery {
  channel: string;
  outcome: string;
  reason: string | null;
}

const FIRED = "2026-12-09T10:01:00Z";

function alert(id: number, resolved: boolean, severity: string, deliveries: Delivery[]) {
  return { id, atUtc: FIRED, resolved, severity, deliveries };
}

function event(id: number, alerts: ReturnType<typeof alert>[], severity = "crit") {
  return {
    id,
    component: "Valkey",
    rule: "status",
    ruleLabel: "Valkey status",
    severity,
    message: "Valkey is down.",
    startedAt: "2026-12-09T10:00:00Z",
    endedAt: "2026-12-09T10:05:00Z",
    ongoing: false,
    durationSec: 300,
    alerts,
  };
}

function backend(events: unknown[]): void {
  GET.mockImplementation(async (path: string) => {
    const data =
      path === "/api/health/overview"
        ? OVERVIEW
        : path === "/api/health/events"
          ? { watcherEnabled: true, intervalSec: 30, openAfterSec: 60, closeAfterSec: 90, hours: 24, events }
          : undefined;
    return data === undefined
      ? { data: undefined, response: { ok: false, status: 404, statusText: "Not Found" } }
      : { data, response: { ok: true, status: 200, statusText: "OK" } };
  });
}

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

async function render(): Promise<void> {
  const StorageHealth = (await import("./routes/admin/StorageHealth.svelte")).default;
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(StorageHealth, { target: host, props: {} });
  flushSync();
}

async function rows(): Promise<HTMLElement[]> {
  return vi.waitFor(() => {
    flushSync();
    const els = [...host.querySelectorAll<HTMLElement>(".ev:not(.th)")];
    if (els.length === 0 || !els[0].querySelector(".evrule")) throw new Error("no events yet");
    return els;
  });
}

beforeEach(() => {
  GET.mockReset();
  POST.mockReset();
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
});

describe("Storage & health event log", () => {
  it("shows each alert an event raised with every channel's outcome", async () => {
    backend([
      event(1, [
        alert(10, false, "crit", [
          { channel: "smtp", outcome: "sent", reason: null },
          { channel: "slack", outcome: "failed", reason: "Response status code does not indicate success: 502." },
          { channel: "telegram", outcome: "skipped", reason: "Reachback channel refused under Enforcing mode." },
          { channel: "webhook", outcome: "not-routed", reason: "Not routed to this channel for this alert kind." },
        ]),
        alert(11, true, "crit", [{ channel: "smtp", outcome: "sent", reason: null }]),
      ]),
    ]);
    await render();

    const [row] = await rows();
    const alerts = [...row.querySelectorAll<HTMLElement>(".evalert")];
    expect(alerts.map((a) => a.dataset.alertId)).toEqual(["10", "11"]);
    expect(alerts[0].querySelector(".tiny")?.textContent).toBe(`Critical alert · ${eventTime(FIRED, Date.now())}`);
    expect(alerts[1].querySelector(".tiny")?.textContent).toBe(`Resolved alert · ${eventTime(FIRED, Date.now())}`);

    const chips = [...alerts[0].querySelectorAll<HTMLElement>(".delivery")];
    expect(chips.map((c) => c.textContent)).toEqual(["smtp: Sent", "slack: Failed", "telegram: Skipped", "webhook: Not routed"]);
    expect(chips.map((c) => c.dataset.outcome)).toEqual(["sent", "failed", "skipped", "not-routed"]);
    expect(chips[1].getAttribute("title")).toBe("Failed: Response status code does not indicate success: 502.");
    expect(chips[1].classList.contains("err")).toBe(true);
    expect(chips[2].getAttribute("title")).toBe("Skipped: Reachback channel refused under Enforcing mode.");
    expect(chips[3].classList.contains("muted")).toBe(true);
  });

  it("says no channel was enabled when an alert went nowhere", async () => {
    backend([event(1, [alert(10, false, "warn", [])], "warn")]);
    await render();

    const [row] = await rows();
    expect(row.querySelector(".evalert .tiny")?.textContent).toContain("Warning alert");
    expect(row.querySelector(".delivery")?.textContent).toBe("No channel enabled");
  });

  it("shows no delivery line for an event that raised no recorded alert", async () => {
    backend([event(1, []), event(2, [], "info")]);
    await render();

    const found = await rows();
    expect(found).toHaveLength(2);
    expect(host.querySelector(".evalert")).toBeNull();
    expect(host.querySelector(".delivery")).toBeNull();
  });
});
