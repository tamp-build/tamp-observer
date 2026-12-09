import { describe, expect, it } from "vitest";
import {
  UNATTRIBUTED_ENV,
  buildBreadcrumbs,
  crumbOffset,
  deployMarker,
  environmentRows,
  environmentTags,
  versionLabel,
  versionRange,
  versionText,
  type VersionLike,
} from "./issueDetail";

// The issue detail side reads (TOBS-26). Each function shapes data the API already returned, so the cases pinned
// here are the edges of that data: versions outside the window or of another service, environments with no
// occurrences, occurrences with no environment, logs that arrive by both the trace and the session route.

const MS = 1_000_000;
const SVC = "svc-a";
const t0 = Date.parse("2026-12-01T00:00:00Z");
const iso = (ms: number) => new Date(ms).toISOString();

describe("deployMarker", () => {
  const start = t0 * MS;
  const end = (t0 + 24_000) * MS;
  const versions: VersionLike[] = [
    { serviceId: SVC, versionString: "1.0.0", sequence: 1, firstSeenAtUtc: iso(t0 - 5000) }, // before the window
    { serviceId: SVC, versionString: "1.1.0", sequence: 2, firstSeenAtUtc: iso(t0 + 6000) },
    { serviceId: SVC, versionString: "1.2.0", sequence: "3", firstSeenAtUtc: iso(t0 + 15_500) },
    { serviceId: "svc-b", versionString: "9.9.9", sequence: 9, firstSeenAtUtc: iso(t0 + 20_000) }, // another service
  ];

  it("marks the newest version of the service first seen in the window", () => {
    const m = deployMarker(versions, SVC, start, end, 24);
    expect(m?.version).toBe("1.2.0");
    expect(m?.atMs).toBe(t0 + 15_500);
    expect(m?.fraction).toBeCloseTo(15.5 / 24);
    // The deploy lands mid bar 15, so bar 16 is the first wholly after it.
    expect(m?.firstPostBucket).toBe(16);
  });

  it("is null when no version of the service appeared in the window", () => {
    expect(deployMarker(versions, "svc-none", start, end, 24)).toBeNull();
    expect(deployMarker(versions.slice(0, 1), SVC, start, end, 24)).toBeNull();
  });

  it("is null for an empty window or no bars, and ignores unparseable times", () => {
    expect(deployMarker(versions, SVC, end, start, 24)).toBeNull();
    expect(deployMarker(versions, SVC, start, end, 0)).toBeNull();
    expect(deployMarker([{ serviceId: SVC, versionString: "x", sequence: 1, firstSeenAtUtc: "nope" }], SVC, start, end, 24)).toBeNull();
  });

  it("a deploy on a bar boundary tints from that bar", () => {
    const m = deployMarker(versions.slice(1, 2), SVC, start, end, 24);
    expect(m?.firstPostBucket).toBe(6);
  });
});

describe("versionLabel", () => {
  const versions: VersionLike[] = [{ serviceId: SVC, versionString: "1.8.2", sequence: "7", firstSeenAtUtc: iso(t0) }];
  it("names a known sequence and falls back to v<sequence>", () => {
    expect(versionLabel(versions, SVC, 7)).toBe("1.8.2");
    expect(versionLabel(versions, "other", 7)).toBe("v7");
    expect(versionLabel(versions, SVC, null)).toBe("v0");
  });
});

// TOBS-147: the issue list and the overview showed "since v1" and "1 → 2" for releases 1.2.0 and 1.3.0.
describe("versionText and versionRange", () => {
  it("shows the version string, and v<sequence> only when the string is unknown", () => {
    expect(versionText("1.2.0", 1)).toBe("1.2.0");
    expect(versionText(null, "4")).toBe("v4");
    expect(versionText("  ", 4)).toBe("v4");
  });

  it("spans first to last seen by string, or names one version when they are the same", () => {
    expect(versionRange({ firstSeenVersion: "1.2.0", lastSeenVersion: "1.3.0", firstSeenVersionSequence: 1, lastSeenVersionSequence: "2" })).toBe(
      "1.2.0 → 1.3.0",
    );
    expect(versionRange({ firstSeenVersion: "1.2.0", lastSeenVersion: "1.2.0", firstSeenVersionSequence: 1, lastSeenVersionSequence: 1 })).toBe("1.2.0");
    expect(versionRange({ firstSeenVersion: null, lastSeenVersion: "1.3.0", firstSeenVersionSequence: 1, lastSeenVersionSequence: 2 })).toBe("v1 → 1.3.0");
    // Never the bare sequence numbers.
    expect(versionRange({ firstSeenVersion: "1.2.0", lastSeenVersion: "1.3.0", firstSeenVersionSequence: 1, lastSeenVersionSequence: 2 })).not.toMatch(/^1 /);
  });
});

describe("environmentRows", () => {
  const names = { "env-prod": "prod", "env-stg": "staging", "env-qa": "qa" };

  it("keeps every known environment, zeros included, largest first", () => {
    const rows = environmentRows(
      [
        { environmentId: "env-stg", count: "83" },
        { environmentId: "env-prod", count: 1201 },
      ],
      names,
    );
    expect(rows.map((r) => [r.name, r.count])).toEqual([
      ["prod", 1201],
      ["staging", 83],
      ["qa", 0],
    ]);
    expect(rows[0].pct).toBe(100);
    expect(rows[1].pct).toBeCloseTo((83 / 1201) * 100);
    expect(rows[2].pct).toBe(0);
    expect(environmentTags(rows)).toEqual(["prod", "staging"]);
  });

  it("shows unattributed occurrences and environments the name list has not caught up with", () => {
    const rows = environmentRows(
      [
        { environmentId: null, count: 2 },
        { environmentId: "0123456789abcdef", count: 5 },
      ],
      {},
    );
    expect(rows.map((r) => [r.name, r.count])).toEqual([
      ["01234567", 5],
      [UNATTRIBUTED_ENV, 2],
    ]);
    // Unattributed is not an environment tag.
    expect(environmentTags(rows)).toEqual(["01234567"]);
  });

  it("drops an empty unattributed bucket and has no bars when nothing happened", () => {
    const rows = environmentRows([{ environmentId: null, count: 0 }], { a: "dev" });
    expect(rows).toEqual([{ id: "a", name: "dev", count: 0, pct: 0 }]);
  });
});

describe("buildBreadcrumbs", () => {
  const occ = t0 * MS;

  it("merges trace spans, trace logs and session logs into one ordered timeline", () => {
    const crumbs = buildBreadcrumbs({
      occurrenceNanos: occ,
      occurrenceSpanId: "s-err",
      spans: [
        { spanId: "s-root", name: "POST /api/orders", startUnixNano: occ - 50 * MS, durationNano: 1_210 * MS, statusCode: 2, statusMessage: "500" },
        {
          spanId: "s-err",
          name: "OrderService.Build",
          startUnixNano: occ,
          durationNano: 2 * MS,
          statusCode: 2,
          attributes: { "exception.type": "NullReferenceException", "exception.message": "boom" },
        },
      ],
      traceLogs: [{ id: "l1", timeUnixNano: occ - 10 * MS, severityNumber: 13, body: "unit 14B not found" }],
      sessionLogs: [
        { id: "l1", timeUnixNano: occ - 10 * MS, severityNumber: 13, body: "unit 14B not found" }, // same log again
        {
          id: "b1",
          timeUnixNano: occ + 100 * MS,
          severityNumber: 17,
          body: "HTTP 500",
          attributes: { "client.kind": "server", "url.full": "/api/orders", "http.response.status_code": "500" },
        },
        { id: "b0", timeUnixNano: occ - 3000 * MS, severityNumber: 17, body: "x is undefined", attributes: { "client.kind": "script" } },
      ],
    });

    expect(crumbs.map((c) => [c.source, c.kind, c.tone])).toEqual([
      ["browser", "exception", "exception"],
      ["server", "span.error", "error"],
      ["server", "log.warn", "warn"],
      ["server", "exception", "exception"],
      ["browser", "fetch", "error"],
    ]);
    expect(crumbs[1].message).toBe("POST /api/orders · 1.21 s · 500");
    expect(crumbs[3].message).toBe("NullReferenceException: boom in OrderService.Build");
    expect(crumbs[3].current).toBe(true);
    expect(crumbs.filter((c) => c.current)).toHaveLength(1);
    expect(crumbs[4].message).toBe("HTTP 500 /api/orders -> 500");
  });

  it("maps server logs by severity and marks an exception log on the occurrence span", () => {
    const crumbs = buildBreadcrumbs({
      occurrenceNanos: occ,
      occurrenceSpanId: "s1",
      traceLogs: [
        { timeUnixNano: occ - 4 * MS, severityNumber: 5, body: "debug" },
        { timeUnixNano: occ - 3 * MS, severityNumber: 9, body: "info" },
        { timeUnixNano: occ - 2 * MS, severityNumber: 21, body: "fatal" },
        { timeUnixNano: occ, severityNumber: 17, body: "b", spanId: "s1", attributes: { "exception.type": "E" } },
        { timeUnixNano: occ + MS, severityNumber: 13, body: "w", attributes: { "client.kind": "mystery" } },
      ],
    });
    expect(crumbs.map((c) => c.kind)).toEqual(["log.debug", "log.info", "log.fatal", "exception", "mystery"]);
    expect(crumbs[2].tone).toBe("error");
    expect(crumbs[3].message).toBe("E: b");
    expect(crumbs[3].current).toBe(true);
    expect(crumbs[4]).toMatchObject({ source: "browser", tone: "warn", message: "w" });
  });

  it("names an exception by the full type its Issue groups by, not the exporter's short name (TOBS-120)", () => {
    const stack = "App.Errors.BoomException: it broke\n   at App.Orders.Place()";
    const crumbs = buildBreadcrumbs({
      occurrenceNanos: occ,
      spans: [
        {
          spanId: "s1",
          name: "Place",
          startUnixNano: occ - 2 * MS,
          durationNano: MS,
          statusCode: 2,
          attributes: { "exception.type": "App.Failure`1[System.String]", "exception.message": "generic" },
        },
      ],
      traceLogs: [
        {
          timeUnixNano: occ,
          severityNumber: 17,
          body: "b",
          attributes: { "exception.type": "BoomException", "exception.message": "it broke", "exception.stacktrace": stack },
        },
      ],
    });
    expect(crumbs.map((c) => c.message)).toEqual(["App.Failure`1: generic in Place", "App.Errors.BoomException: it broke"]);
  });

  it("cuts events well after the occurrence, drops untimed ones, and keeps the nearest `limit`", () => {
    const logs = Array.from({ length: 10 }, (_, i) => ({ timeUnixNano: occ - (10 - i) * MS, severityNumber: 9, body: `e${i}` }));
    const crumbs = buildBreadcrumbs({
      occurrenceNanos: occ,
      limit: 3,
      traceLogs: [...logs, { timeUnixNano: occ + 60_000 * MS, severityNumber: 9, body: "later" }, { severityNumber: 9, body: "untimed" }],
      spans: [{ spanId: "x", name: "fast", startUnixNano: occ, durationNano: 500_000 }],
    });
    expect(crumbs.map((c) => c.message)).toEqual(["e8", "e9", "fast · 0.5 ms"]);
  });

  it("is empty with nothing captured", () => {
    expect(buildBreadcrumbs({ occurrenceNanos: occ })).toEqual([]);
  });

  it("orders and cuts exactly above 2^53, where 100 ns apart is one Number (TOBS-139)", () => {
    const at = "1796822528155327100";
    const crumbs = buildBreadcrumbs({
      occurrenceNanos: at,
      afterMs: 0,
      traceLogs: [
        { timeUnixNano: "1796822528155327101", severityNumber: 9, body: "1 ns after: cut" },
        { timeUnixNano: "1796822528155327100", severityNumber: 9, body: "at" },
        { timeUnixNano: "1796822528155327000", severityNumber: 9, body: "100 ns before" },
      ],
    });
    expect(crumbs.map((c) => c.message)).toEqual(["100 ns before", "at"]);
    expect(crumbs[1].atNanos - crumbs[0].atNanos).toBe(100n);
  });
});

describe("crumbOffset", () => {
  it("formats offsets from the origin as mm:ss.s", () => {
    expect(crumbOffset(43_200 * MS, 0)).toBe("00:43.2");
    expect(crumbOffset(125_060 * MS, 0)).toBe("02:05.1");
    expect(crumbOffset(0, 1500 * MS)).toBe("-00:01.5");
    expect(crumbOffset("1796822571355327100", "1796822528155327100")).toBe("00:43.2");
  });
});
