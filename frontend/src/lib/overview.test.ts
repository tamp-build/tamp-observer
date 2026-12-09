import { describe, expect, it } from "vitest";
import { requestFailed, requestTotals, sessionsHitLabel, topIssueCell } from "./overview";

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
