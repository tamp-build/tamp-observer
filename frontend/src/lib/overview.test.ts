import { describe, expect, it } from "vitest";
import {
  finiteSeries,
  metricCombination,
  metricReading,
  overviewTotals,
  requestFailed,
  requestTotals,
  sessionsHitLabel,
  seriesTotals,
  topIssueCell,
} from "./overview";

describe("topIssueCell", () => {
  it("reads not grouped / none on a successful load", () => {
    expect(topIssueCell(3, false)).toBe("not grouped");
    expect(topIssueCell(0, false)).toBe("none");
  });
  it("reads unavailable on a failed load, whatever the error count", () => {
    expect(topIssueCell(3, true)).toBe("unavailable");
    expect(topIssueCell(0, true)).toBe("unavailable");
  });
});

describe("requestFailed", () => {
  it("is false for a successful response with data, including an empty list", () => {
    expect(requestFailed({ data: [], response: { ok: true } })).toBe(false);
  });
  it("is true for an error body, a non-ok status or no data", () => {
    expect(requestFailed({ error: { title: "x" }, response: { ok: false } })).toBe(true);
    expect(requestFailed({ data: [], response: { ok: false } })).toBe(true);
    expect(requestFailed({})).toBe(true);
  });
});

// TOBS-140: the live hunt saw "REQUESTS 564" beside "ERROR RATE 31.1%, 168 failed of 541" (true: 169 of 564), because
// the rate summed the top-10 operations; and "12 sessions hit an error" for 6 distinct, because it summed per-issue
// session counts.
describe("requestTotals", () => {
  it("takes requests and failures from the one all-traffic read", () => {
    const t = requestTotals({ count: "564", errorCount: 169 });
    expect(t.requests).toBe(564);
    expect(t.errors).toBe(169);
    expect(t.ratePct.toFixed(1)).toBe("30.0");
  });
  it("is zero, not NaN, with no traffic or no read", () => {
    expect(requestTotals({ count: 0, errorCount: 0 })).toEqual({ requests: 0, errors: 0, ratePct: 0 });
    expect(requestTotals(null)).toEqual({ requests: 0, errors: 0, ratePct: 0 });
    expect(requestTotals({ count: 10 })).toEqual({ requests: 10, errors: 0, ratePct: 0 });
  });
});

// TOBS-166: the tiles read the raw latency read, windowed on each span's own time, while the charts read the rollup at
// chart time, so for an agent whose clock is off the tiles and the chart totals counted different spans.
describe("overviewTotals", () => {
  const series = [
    { count: 3, errorCount: 1 },
    { count: "7", errorCount: "2" },
    { count: 0, errorCount: 0 },
  ];
  const latency = { count: 4, errorCount: 1 };

  it("sums the chart's series when the Overview is not scoped", () => {
    expect(seriesTotals(series)).toEqual({ count: 10, errorCount: 3 });
    expect(overviewTotals(false, latency, series)).toEqual({ requests: 10, errors: 3, ratePct: 30 });
  });
  it("takes the latency read when scoped, which the rollup cannot narrow", () => {
    expect(overviewTotals(true, latency, series)).toEqual({ requests: 4, errors: 1, ratePct: 25 });
  });
  it("takes the latency read when the series read failed", () => {
    expect(overviewTotals(false, latency, null)).toEqual({ requests: 4, errors: 1, ratePct: 25 });
  });
  it("is zero for an empty series", () => {
    expect(overviewTotals(false, latency, [])).toEqual({ requests: 0, errors: 0, ratePct: 0 });
  });
});

describe("sessionsHitLabel", () => {
  it("shows the distinct count the API sends", () => {
    expect(sessionsHitLabel(6)).toBe("6 sessions hit an error");
    expect(sessionsHitLabel("1")).toBe("1 session hit an error");
    expect(sessionsHitLabel(0)).toBe("0 sessions hit an error");
  });
  it("says nothing when the tier cannot answer", () => {
    expect(sessionsHitLabel(null)).toBeNull();
    expect(sessionsHitLabel(undefined)).toBeNull();
    expect(sessionsHitLabel("x")).toBeNull();
  });
});

// TOBS-149: an SDK exports NaN from a gauge with no defined value; the API names non-finite values as strings.
describe("metricReading", () => {
  it("prints a finite value, whether it arrives as a number or a string", () => {
    expect(metricReading(42.5)).toEqual({ text: "42.5", finite: true });
    expect(metricReading("7")).toEqual({ text: "7", finite: true });
    expect(metricReading(0)).toEqual({ text: "0", finite: true });
  });
  it("names NaN and the infinities instead of printing a number", () => {
    expect(metricReading("NaN")).toMatchObject({ text: "NaN", finite: false });
    expect(metricReading("Infinity")).toMatchObject({ text: "+Inf", finite: false });
    expect(metricReading("-Infinity")).toMatchObject({ text: "-Inf", finite: false });
    expect(metricReading(Number.NaN).title).toContain("no defined value");
    expect(metricReading(null)).toMatchObject({ text: "NaN", finite: false });
  });
});

describe("finiteSeries", () => {
  it("reads each bucket's value as a number", () => {
    expect(finiteSeries([{ value: 1 }, { value: "2.5" }, { value: 0 }])).toEqual([1, 2.5, 0]);
  });
  it("keeps an empty bucket a gap, distinct from a real 0 (TOBS-155)", () => {
    expect(finiteSeries([{ value: null }, { value: 0 }, { value: undefined }, { value: 4 }])).toEqual([null, 0, null, 4]);
  });
  it("reads anything non-finite as a gap, so the sparkline never gets NaN", () => {
    expect(finiteSeries([{ value: "NaN" }, { value: "Infinity" }, { value: 3 }])).toEqual([null, null, 3]);
    expect(finiteSeries(undefined)).toEqual([]);
  });
});

describe("metricCombination", () => {
  it("names the rule when a reading combined several attribute sets", () => {
    expect(metricCombination("sum", 3)).toBe("sum of 3 series");
    expect(metricCombination("gauge", "2")).toBe("mean of 2 series");
  });
  it("says nothing for a single point", () => {
    expect(metricCombination("sum", 1)).toBeNull();
    expect(metricCombination("gauge", undefined)).toBeNull();
    expect(metricCombination("gauge", "x")).toBeNull();
  });
});
