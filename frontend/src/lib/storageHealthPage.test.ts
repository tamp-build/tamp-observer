import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";

// The Storage & health page against one report (TOBS-147). On the Postgres floor it said DuckDB was off in the
// pipeline but "Healthy / standby" in the tier list, that "Postgres and DuckDB are serving every query", showed a
// Valkey tile with Valkey off, put "Dropped 24h: 0" beside "rejected 2", and read "All systems healthy" over an open
// warning. Every panel now reads the report's one tier record and its overall status.

const { GET, POST } = vi.hoisted(() => ({ GET: vi.fn(), POST: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, POST } }));

type EvaluatorTiers = { sink: string; rawBucket: string; telemetryWritesOwed: number | null; reportedAt: string | null; status: string; warnings: string[]; note: string | null };
type Tiers = { valkey: boolean; readStore: string; duckDb: boolean; clickHouse: boolean; evaluator?: EvaluatorTiers | null };

function overview(tiers: Tiers, overallStatus = "healthy", overallMessage: string | null = null) {
  return {
    overallStatus,
    overallMessage,
    kpis: { ingestRatePerSec: 1.5, freshnessP95Sec: 0.4, bufferedPending: 0, dominantStream: null, rejected24h: 2, deadLetters: 7, rejectedRecords24h: 5 },
    pipeline: [
      { name: "DuckDB", status: tiers.duckDb ? "ok" : "off", facts: [tiers.duckDb ? "read store · in-process" : "not configured"], tag: "read", reason: tiers.duckDb ? null : "not-configured" },
    ],
    valkey: null,
    postgres: { connections: 3, maxConnections: 100, dbSizeBytes: 1000, cacheHitRatio: 0.99, version: "17", largestTables: [] },
    tiers,
    components: [],
    history: null,
    retention: { status: "off", note: null, intervalMinutes: null, lastPurgeAt: null, nextPurgeAt: null, lastPurgeRemoved: null, types: [], volumeNote: "" },
  };
}

function backend(view: ReturnType<typeof overview>): void {
  GET.mockImplementation(async (path: string) => {
    const data =
      path === "/api/health/overview"
        ? view
        : path === "/api/health/events"
          ? { watcherEnabled: true, intervalSec: 30, openAfterSec: 60, closeAfterSec: 60, hours: 24, events: [] }
          : undefined;
    return data === undefined
      ? { data: undefined, response: { ok: false, status: 404, statusText: "Not Found" } }
      : { data, response: { ok: true, status: 200, statusText: "OK" } };
  });
}

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

async function render(): Promise<HTMLElement> {
  const StorageHealth = (await import("./routes/admin/StorageHealth.svelte")).default;
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(StorageHealth, { target: host, props: {} });
  return vi.waitFor(() => {
    flushSync();
    if (!host.querySelector(".tiles")) throw new Error("not rendered yet");
    return host;
  });
}

const text = (el: Element | null) => (el?.textContent ?? "").replace(/\s+/g, " ").trim();

beforeEach(() => {
  GET.mockReset();
  POST.mockReset();
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
});

describe("Storage & health page tiers", () => {
  it("on the Postgres floor, no panel claims DuckDB or Valkey is running", async () => {
    backend(overview({ valkey: false, readStore: "postgres", duckDb: false, clickHouse: false }));
    const page = await render();

    const duck = page.querySelector('[data-tier="duckdb"]');
    expect(text(duck?.querySelector(".pill") ?? null)).toBe("Not configured");
    expect(text(duck)).not.toMatch(/Healthy|standby/);
    expect(text(page.querySelector('[data-tier="clickhouse"]'))).toContain("Postgres is serving every query.");
    expect(text(page)).not.toContain("Postgres and DuckDB");
    expect(page.querySelector('[data-kpi="buffered"]')).toBeNull();
    expect(page.querySelector("#streams")).toBeNull();
  });

  it("labels rejected and quarantined events and shows no dropped figure", async () => {
    backend(overview({ valkey: false, readStore: "postgres", duckDb: false, clickHouse: false }));
    const page = await render();

    const tile = (key: string) => [...(page.querySelector(`[data-kpi="${key}"]`)?.children ?? [])].map((c) => text(c));
    expect(tile("rejected").slice(0, 2)).toEqual(["Rejected · 24h", "2"]);
    expect(tile("rejected")[2]).toMatch(/^quarantined by the evaluator/);
    expect(tile("rejected")[2]).toMatch(/ · 5 records$/);
    expect(tile("quarantined").slice(0, 2)).toEqual(["Quarantined · held", "7"]);
    expect(text(page.querySelector(".tiles"))).not.toMatch(/dropped/i);
  });

  it("with DuckDB and Valkey configured, shows them as running", async () => {
    backend(overview({ valkey: true, readStore: "duckdb", duckDb: true, clickHouse: false }));
    const page = await render();

    expect(text(page.querySelector('[data-tier="duckdb"] .pill'))).toBe("Healthy");
    expect(text(page.querySelector('[data-tier="clickhouse"]'))).toContain("DuckDB is serving every query");
    expect(page.querySelector('[data-kpi="buffered"]')).not.toBeNull();
  });

  it("states what the evaluator reports it writes to, and its abandoned telemetry (TOBS-206)", async () => {
    const warning = "2 admitted items still owed a ClickHouse write at the last retention pass, and the evaluator runs without the telemetry tier.";
    backend(
      overview({
        valkey: false, readStore: "postgres", duckDb: false, clickHouse: false,
        evaluator: { sink: "postgres", rawBucket: "file", telemetryWritesOwed: 2, reportedAt: new Date().toISOString(), status: "warn", warnings: [warning], note: null },
      }),
    );
    const page = await render();

    const card = page.querySelector('[data-tier="evaluator"]');
    expect(text(card?.querySelector(".pill") ?? null)).toBe("Attention");
    expect(text(card?.querySelector('[data-kv="writes"]') ?? null)).toBe("Postgres only");
    expect(text(card?.querySelector('[data-kv="raw-bucket"]') ?? null)).toBe("file spool");
    expect([...(card?.querySelectorAll("[data-evaluator-warning]") ?? [])].map((w) => text(w))).toEqual([warning]);
  });

  it("says when the evaluator has not reported its tiers", async () => {
    backend(overview({ valkey: false, readStore: "postgres", duckDb: false, clickHouse: false }));
    const page = await render();

    const card = page.querySelector('[data-tier="evaluator"]');
    expect(text(card?.querySelector(".pill") ?? null)).toBe("Not reported");
    expect(text(card)).toContain("none has reported them yet");
    expect(card?.querySelector("[data-evaluator-warning]")).toBeNull();
  });

  it("shows the API's overall status, not 'All systems healthy', while a warning is open", async () => {
    backend(
      overview(
        { valkey: false, readStore: "postgres", duckDb: false, clickHouse: false },
        "degraded",
        "Open health event: Ingest, freshness p95 over target. Freshness p95 is 40 s, over the 10 s target.",
      ),
    );
    const page = await render();

    expect(page.querySelector(".all-ok")).toBeNull();
    const banner = page.querySelector(".banner");
    expect(text(banner)).toContain("Freshness p95 is 40 s");
    expect(banner?.querySelector("a")?.getAttribute("href")).toBe("#health-events");
  });
});
