import { describe, expect, it } from "vitest";
import { age, mixedStores, storeName, bucketAt, bucketStartMs, chartMax, componentLabel, eventDuration, eventStatus, eventTime, hasValues, keep, latest, num, rate, seconds, segments, sendableChannels, severityName, stageClass, stageLabel, thresholdY, until, servingSentence, duckDbCard, clickHouseCard, evaluatorCard, kpiTiles, bannerLink, type StorageTiers } from "./health";

// The Storage & health shaping (TOBS-33). The honest-gap rule is the one that matters most: a bucket the API
// sends as null has no samples, and drawing it as zero would chart a fake "perfect freshness" dip.

describe("num", () => {
  it("accepts both int64 shapes and maps absent or junk to null", () => {
    expect(num(3)).toBe(3);
    expect(num("2.5")).toBe(2.5);
    expect(num(null)).toBeNull();
    expect(num(undefined)).toBeNull();
    expect(num("")).toBeNull();
    expect(num("abc")).toBeNull();
  });
});

describe("chartMax", () => {
  it("leaves headroom above the largest value", () => {
    expect(chartMax([1, "4", null])).toBeCloseTo(4.4);
  });
  it("raises the scale to keep a threshold line visible", () => {
    expect(chartMax([1, 2], 10)).toBeCloseTo(11);
  });
  it("gives an all-zero or empty series a scale", () => {
    expect(chartMax([0, 0])).toBe(1);
    expect(chartMax([])).toBe(1);
  });
});

describe("segments", () => {
  it("splits at nulls so unknown buckets are gaps, not zeros", () => {
    const s = segments([1, 1, null, 0, 0], 102, 22, 1, 1);
    expect(s).toEqual(["1.0,1.0 26.0,1.0", "76.0,21.0 101.0,21.0"]);
  });
  it("keeps a lone point and clamps values above the scale", () => {
    expect(segments([null, 5], 10, 10, 1, 0)).toEqual(["10.0,0.0"]);
  });
  it("is empty for an empty series", () => {
    expect(segments([], 10, 10, 1)).toEqual([]);
  });
  it("puts a single value at the left edge", () => {
    expect(segments([0.5], 10, 10, 1, 0)).toEqual(["0.0,5.0"]);
  });
});

describe("thresholdY and bucketAt", () => {
  it("places the threshold on the same scale as the data", () => {
    expect(thresholdY(5, 10, 10, 0)).toBe(5);
    expect(thresholdY(50, 10, 10, 0)).toBe(0);
  });
  it("maps a pointer x to the nearest bucket, clamped", () => {
    expect(bucketAt(0, 100, 5, 0)).toBe(0);
    expect(bucketAt(51, 100, 5, 0)).toBe(2);
    expect(bucketAt(500, 100, 5, 0)).toBe(4);
    expect(bucketAt(-9, 100, 5, 0)).toBe(0);
    expect(bucketAt(40, 100, 1, 0)).toBe(0);
  });
  it("computes a bucket's start time", () => {
    expect(bucketStartMs("1000000000", 60, 2)).toBe(1000 + 120_000);
    expect(bucketStartMs(null, null, 3)).toBe(0);
  });
});

describe("rate and seconds", () => {
  it("formats rates by magnitude", () => {
    expect(rate(1234.4)).toBe("1,234");
    expect(rate(12.34)).toBe("12.3");
    expect(rate(0.125)).toBe("0.13");
    expect(rate(2)).toBe("2");
    expect(rate(0)).toBe("0");
    expect(rate(null)).toBe("n/a");
  });
  it("formats seconds compactly", () => {
    expect(seconds(0.42)).toBe("420ms");
    expect(seconds(3.25)).toBe("3.3s");
    expect(seconds(125)).toBe("2m 5s");
    expect(seconds(120)).toBe("2m");
    expect(seconds(undefined)).toBe("n/a");
  });
});

describe("latest and hasValues", () => {
  it("finds the latest known value", () => {
    expect(latest([1, 2, null])).toBe(2);
    expect(latest([null, null])).toBeNull();
  });
  it("knows when a series has nothing to draw", () => {
    expect(hasValues([null, null])).toBe(false);
    expect(hasValues([null, 0])).toBe(true);
    expect(hasValues(null)).toBe(false);
  });
});

describe("retention labels", () => {
  const now = Date.parse("2026-12-08T12:00:00Z");
  it("says when the next purge is due", () => {
    expect(until("2026-12-08T12:40:00Z", now)).toBe("in 40m");
    expect(until("2026-12-08T14:05:00Z", now)).toBe("in 2h 5m");
    expect(until("2026-12-08T14:00:00Z", now)).toBe("in 2h");
    expect(until("2026-12-08T11:00:00Z", now)).toBe("due now");
    expect(until(null, now)).toBe("n/a");
    expect(until("nope", now)).toBe("n/a");
  });
  it("says how old the oldest record is", () => {
    expect(age("2026-12-08T09:00:00Z", now)).toBe("3h old");
    expect(age("2026-11-28T12:00:00Z", now)).toBe("10d old");
    expect(age(undefined, now)).toBe("n/a");
    expect(age("nope", now)).toBe("n/a");
  });
  it("labels a keep window, or says it was not reported", () => {
    expect(keep(30)).toBe("30 days");
    expect(keep("1")).toBe("1 day");
    expect(keep(null)).toBe("not reported");
  });
  it("names the store a row is held in, and tags rows only when they span stores (TOBS-173)", () => {
    expect(storeName("clickhouse")).toBe("ClickHouse");
    expect(storeName("postgres")).toBe("Postgres");
    expect(storeName(undefined)).toBe("Postgres");
    expect(mixedStores([{ store: "postgres" }, {}])).toBe(false);
    expect(mixedStores([{ store: "clickhouse" }, { store: "postgres" }])).toBe(true);
    expect(mixedStores([])).toBe(false);
  });
});

describe("health-event log", () => {
  const now = Date.UTC(2026, 11, 9, 15, 0, 0);

  it("labels an event by state and severity", () => {
    expect(eventStatus({ severity: "info", ongoing: false })).toEqual({ label: "Info", pill: "off" });
    expect(eventStatus({ severity: "warn", ongoing: false, endedAt: "x" })).toEqual({ label: "Resolved", pill: "ok" });
    expect(eventStatus({ severity: "crit", ongoing: false })).toEqual({ label: "Resolved", pill: "ok" });
    expect(eventStatus({ severity: "warn", ongoing: true })).toEqual({ label: "Warning", pill: "warn" });
    expect(eventStatus({ severity: "crit", ongoing: true })).toEqual({ label: "Critical", pill: "crit" });
  });

  it("names severities", () => {
    expect(severityName("crit")).toBe("Critical");
    expect(severityName("warn")).toBe("Warning");
    expect(severityName("info")).toBe("Info");
    expect(severityName("other")).toBe("other");
  });

  it("shows the time alone today and the date otherwise, in UTC", () => {
    expect(eventTime("2026-12-09T14:02:00Z", now)).toBe("14:02");
    expect(eventTime("2026-12-08T09:05:00Z", now)).toBe("Dec 8 09:05");
    expect(eventTime("2025-01-31T00:00:00Z", now)).toBe("Jan 31 00:00");
    expect(eventTime(null, now)).toBe("n/a");
    expect(eventTime("garbage", now)).toBe("n/a");
  });

  it("formats durations and leaves instants empty", () => {
    expect(eventDuration(null)).toBe("");
    expect(eventDuration(-3)).toBe("0s");
    expect(eventDuration(45)).toBe("45s");
    expect(eventDuration("270")).toBe("4m 30s");
    expect(eventDuration(7500)).toBe("2h 5m");
    expect(eventDuration(273600)).toBe("3d 4h");
  });

  it("offers only enabled, configured and allowed channels", () => {
    const c = (type: string, enabled: boolean, configured: boolean, allowedUnderMode: boolean) => ({ type, label: type.toUpperCase(), enabled, configured, allowedUnderMode });
    expect(sendableChannels([c("smtp", true, true, true), c("slack", true, true, false), c("telegram", false, true, true), c("x", true, false, true)])).toEqual([{ type: "smtp", label: "SMTP" }]);
    expect(sendableChannels(null)).toEqual([]);
  });
});

describe("componentLabel", () => {
  it("reads an unconfigured optional component as not configured, never as down", () => {
    expect(componentLabel("ok")).toBe("Healthy");
    expect(componentLabel("warn")).toBe("Degraded");
    expect(componentLabel("off")).toBe("Not configured");
    expect(componentLabel("crit")).toBe("Down");
  });
});

describe("stageLabel", () => {
  // TOBS-119: a warn stage is not always lagging. The API sends a reason code and each code reads as its own label.
  it("renders each reason code the API sends as its label", () => {
    expect(stageLabel("warn", "lagging")).toBe("Lagging");
    expect(stageLabel("warn", "delete-failing")).toBe("Delete failing");
    expect(stageLabel("warn", "admission-paused")).toBe("Admission paused");
    expect(stageLabel("crit", "admission-paused")).toBe("Admission paused");
    expect(stageLabel("warn", "read-failing")).toBe("Read failing");
    expect(stageLabel("warn", "orphans-undeletable")).toBe("Orphans not removable");
    expect(stageLabel("crit", "spool-unlistable")).toBe("Spool unlistable");
    expect(stageLabel("warn", "malformed-envelopes")).toBe("Malformed envelopes");
    expect(stageLabel("warn", "payload-path-rejected")).toBe("Payload path rejected");
    expect(stageLabel("crit", "unreachable")).toBe("Unreachable");
  });
  it("reads ok and off the same whatever the reason", () => {
    expect(stageLabel("ok")).toBe("OK");
    expect(stageLabel("ok", null)).toBe("OK");
    expect(stageLabel("off", "not-configured")).toBe("Off");
    expect(stageLabel("off")).toBe("Off");
  });
  it("falls back to a generic label, never Lagging, when there is no reason", () => {
    expect(stageLabel("warn")).toBe("Degraded");
    expect(stageLabel("warn", null)).toBe("Degraded");
    expect(stageLabel("warn", "")).toBe("Degraded");
    expect(stageLabel("crit")).toBe("Down");
    expect(stageLabel("crit", null)).toBe("Down");
  });
  it("falls back to a generic label for a reason code it does not know yet", () => {
    expect(stageLabel("warn", "some-future-fault")).toBe("Degraded");
    expect(stageLabel("crit", "something-new")).toBe("Down");
    expect(stageLabel("warn", "toString")).toBe("Degraded");
  });
});

describe("stageClass", () => {
  it("gives warn, crit and off stages their own card style and ok none", () => {
    expect(stageClass("warn")).toBe("w");
    expect(stageClass("crit")).toBe("c");
    expect(stageClass("off")).toBe("x");
    expect(stageClass("ok")).toBe("");
    expect(stageClass("unknown")).toBe("");
  });
});

describe("storage tiers (TOBS-147)", () => {
  const floor: StorageTiers = { valkey: false, readStore: "postgres", duckDb: false, clickHouse: false };
  const duck: StorageTiers = { valkey: true, readStore: "duckdb", duckDb: true, clickHouse: false };
  const click: StorageTiers = { valkey: false, readStore: "clickhouse", duckDb: false, clickHouse: true };

  it("says which store serves the queries", () => {
    expect(servingSentence(floor)).toBe("Postgres is serving every query.");
    expect(servingSentence(duck)).toBe("DuckDB is serving every query, reading Postgres in-process.");
    expect(servingSentence(click)).toBe("ClickHouse is serving every query.");
  });

  it("never calls DuckDB healthy on the Postgres floor, and never says it serves queries there", () => {
    const card = duckDbCard(floor);
    expect(card).toMatchObject({ pill: "off", label: "Not configured", dashed: true });
    expect(card.note).toContain("Postgres is serving every query.");
    expect(card.note).not.toMatch(/DuckDB is serving/);
    expect(duckDbCard(duck)).toMatchObject({ pill: "ok", label: "Healthy", dashed: false });
  });

  it("describes ClickHouse from the same tier record", () => {
    expect(clickHouseCard(floor).note).toBe("Not needed at this volume. Postgres is serving every query.");
    expect(clickHouseCard(duck).note).toBe("Not needed at this volume. DuckDB is serving every query, reading Postgres in-process.");
    expect(clickHouseCard(click)).toMatchObject({ pill: "ok", label: "Configured", note: "ClickHouse is serving every query." });
    expect(clickHouseCard({ ...floor, clickHouse: true }).note).toBe("Configured, but not the read store. Postgres is serving every query.");
  });

  it("states the evaluator's own tiers, and never assumes the floor when it has not reported them (TOBS-206)", () => {
    expect(evaluatorCard(floor)).toMatchObject({ pill: "off", label: "Not reported", writes: "not reported", warnings: [] });
    expect(evaluatorCard({ ...floor, evaluator: null }).label).toBe("Not reported");

    const reported = { sink: "clickhouse", rawBucket: "valkey", telemetryWritesOwed: "0", reportedAt: "2026-12-09T10:00:00Z", status: "ok", warnings: [], note: null };
    expect(evaluatorCard({ ...click, evaluator: reported })).toEqual({
      pill: "ok",
      label: "Reported",
      writes: "Postgres, spans and logs to ClickHouse",
      rawBucket: "Valkey streams",
      reportedAt: "2026-12-09T10:00:00Z",
      warnings: [],
      note: null,
    });

    const abandoned = { ...reported, sink: "postgres", rawBucket: "file", telemetryWritesOwed: 3, status: "warn", warnings: ["3 admitted items still owed a ClickHouse write"] };
    expect(evaluatorCard({ ...floor, evaluator: abandoned })).toMatchObject({
      pill: "warn",
      label: "Attention",
      writes: "Postgres only",
      rawBucket: "file spool",
      warnings: ["3 admitted items still owed a ClickHouse write"],
    });
  });

  it("shows the Valkey tile only with Valkey, and defines rejected and quarantined with no dropped figure", () => {
    const kpis = { ingestRatePerSec: 2, freshnessP95Sec: 0.4, bufferedPending: "12", dominantStream: "raw", rejected24h: 2, deadLetters: "5", rejectedRecords24h: "7" };
    const onFloor = kpiTiles(kpis, floor, 10);
    expect(onFloor.map((t) => t.key)).toEqual(["ingest", "freshness", "rejected", "quarantined"]);
    expect(onFloor.some((t) => /valkey|dropped/i.test(t.label))).toBe(false);
    expect(onFloor.find((t) => t.key === "rejected")).toMatchObject({ label: "Rejected · 24h", value: "2" });
    expect(onFloor.find((t) => t.key === "rejected")?.note).toMatch(/ · 7 records$/);
    expect(kpiTiles({ ...kpis, rejectedRecords24h: undefined }, floor, 10).find((t) => t.key === "rejected")?.note).toMatch(/ · 0 records$/);
    expect(onFloor.find((t) => t.key === "quarantined")).toMatchObject({ label: "Quarantined · held", value: "5" });
    // Quarantine records have a keep window (TOBS-154): the held count is what that window still holds.
    expect(onFloor.find((t) => t.key === "quarantined")?.note).toMatch(/inside the quarantine keep window/);
    expect(onFloor.find((t) => t.key === "freshness")?.note).toBe("received → queryable · target under 10s");

    const withValkey = kpiTiles(kpis, duck, 10);
    expect(withValkey.find((t) => t.key === "buffered")).toMatchObject({ label: "Buffered in Valkey", value: "12", note: "in raw" });
    expect(kpiTiles({ ...kpis, ingestRatePerSec: null }, floor, null)[0].note).toBe("rollup not collected yet");
  });

  it("points the banner at the streams only when Valkey lags", () => {
    expect(bannerLink(duck, 1)).toEqual({ href: "#streams", label: "View stream" });
    expect(bannerLink(duck, 0).href).toBe("#health-events");
    expect(bannerLink(floor, 1).href).toBe("#health-events");
  });
});
