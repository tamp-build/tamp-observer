import { describe, expect, it } from "vitest";
import {
  Attr,
  filterSessions,
  fmtClock,
  headerFacts,
  identityPill,
  issueCountLabel,
  maskingNote,
  maskingPill,
  sessionUser,
  sessionDurationMs,
  spanMs,
  summarizeUserAgent,
  viewportOf,
  type SessionListRow,
} from "./session-meta";

const CHROME_WIN =
  "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0.0.0 Safari/537.36";
const EDGE =
  "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0.0.0 Safari/537.36 Edg/129.0.2792.52";
const FIREFOX_LINUX = "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0";
const SAFARI_MAC =
  "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_6) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15";
const SAFARI_IOS =
  "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";
const CHROME_ANDROID =
  "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0.0.0 Mobile Safari/537.36";
const OPERA_CROS =
  "Mozilla/5.0 (X11; CrOS x86_64 14541.0.0) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0.0.0 Safari/537.36 OPR/114.0.0.0";

describe("summarizeUserAgent", () => {
  it("names browser and OS", () => {
    expect(summarizeUserAgent(CHROME_WIN)).toBe("Chrome 129 on Windows");
    expect(summarizeUserAgent(EDGE)).toBe("Edge 129 on Windows");
    expect(summarizeUserAgent(FIREFOX_LINUX)).toBe("Firefox 131 on Linux");
    expect(summarizeUserAgent(SAFARI_MAC)).toBe("Safari 18 on macOS");
    expect(summarizeUserAgent(SAFARI_IOS)).toBe("Safari 18 on iOS");
    expect(summarizeUserAgent(CHROME_ANDROID)).toBe("Chrome 129 on Android");
    expect(summarizeUserAgent(OPERA_CROS)).toBe("Opera 114 on ChromeOS");
  });
  it("degrades for partial or missing agents", () => {
    expect(summarizeUserAgent(null)).toBe("Unknown browser");
    expect(summarizeUserAgent("curl/8.0")).toBe("Unknown browser");
    expect(summarizeUserAgent("SomeBot (Windows)")).toBe("Windows");
    expect(summarizeUserAgent("Firefox/1.0")).toBe("Firefox 1");
  });
});

describe("privacy pills", () => {
  it("reports masking from metadata, unknown otherwise", () => {
    expect(maskingPill({ [Attr.Masking]: "Strict" })).toMatchObject({ known: true, value: "strict · text and images obfuscated at capture" });
    expect(maskingPill({ [Attr.Masking]: "default" }).value).toMatch(/^default/);
    expect(maskingPill({ [Attr.Masking]: "inputs" })).toMatchObject({ known: true, value: "inputs \u00b7 input values masked at capture" });
    expect(maskingPill({ [Attr.Masking]: "none" })).toMatchObject({ known: true, value: "none" });
    expect(maskingPill({ [Attr.Masking]: "custom-x" })).toMatchObject({ known: true, value: "custom-x" });
    expect(maskingPill({})).toMatchObject({ known: false, value: "not recorded" });
    expect(maskingPill(null).known).toBe(false);
    expect(maskingPill({ [Attr.Masking]: " " }).known).toBe(false);
  });
  it("summarizes masking for the overlay", () => {
    expect(maskingNote({ [Attr.Masking]: "strict" })).toBe("strict masking: layout and interactions only");
    expect(maskingNote({ [Attr.Masking]: "default" })).toBe("inputs and PII masked at capture");
    expect(maskingNote({ [Attr.Masking]: "inputs" })).toBe("input values masked at capture");
    expect(maskingNote({ [Attr.Masking]: "none" })).toBe("no masking applied");
    expect(maskingNote({ [Attr.Masking]: "Custom" })).toBe("custom masking");
    expect(maskingNote({})).toBe("masking level not recorded");
  });
  it("reports identity mode from metadata, unknown otherwise", () => {
    expect(identityPill({ [Attr.Identity]: "off" })).toMatchObject({ known: true, value: "off" });
    expect(identityPill({ [Attr.Identity]: "pseudonymous-hash" }).value).toBe("pseudonymous");
    expect(identityPill({ [Attr.Identity]: "pseudonymous" }).value).toBe("pseudonymous");
    expect(identityPill({ [Attr.Identity]: "FULL" }).value).toBe("full");
    expect(identityPill({ [Attr.Identity]: "other" })).toMatchObject({ known: true, value: "other" });
    expect(identityPill(undefined)).toMatchObject({ known: false, value: "unknown" });
    expect(identityPill({ [Attr.Identity]: "" }).known).toBe(false);
  });
  it("shows a user only when identity capture was on", () => {
    expect(sessionUser({ [Attr.Identity]: "full", [Attr.User]: "u-42" })).toBe("u-42");
    expect(sessionUser({ [Attr.Identity]: "off", [Attr.User]: "u-42" })).toBeNull();
    expect(sessionUser({ [Attr.User]: "u-42" })).toBeNull();
    expect(sessionUser({ [Attr.Identity]: "full", [Attr.User]: " " })).toBeNull();
    expect(sessionUser({ [Attr.Identity]: "full" })).toBeNull();
  });
});

describe("header facts", () => {
  it("lists what is known in design order", () => {
    expect(
      headerFacts({
        attrs: { [Attr.Environment]: "prod", [Attr.Version]: "web 1.8.2" },
        userAgent: CHROME_WIN,
        viewport: "1920×1080",
        startUrl: "/dashboard",
        durationMs: 198_000,
        eventCount: 2140,
      }),
    ).toEqual(["prod", "web 1.8.2", "Chrome 129 on Windows", "1920×1080", "started at /dashboard", "3:18", "2,140 events"]);
  });
  it("omits what is missing", () => {
    expect(headerFacts({ attrs: null })).toEqual([]);
  });
  it("reads the viewport from the meta event", () => {
    expect(viewportOf([{ type: 3, timestamp: 0 }, { type: 4, timestamp: 1, data: { width: 800, height: 600 } }])).toBe("800×600");
    expect(viewportOf([{ type: 4, timestamp: 1, data: {} }])).toBeNull();
    expect(viewportOf(null)).toBeNull();
    expect(viewportOf([], { [Attr.Viewport]: "1280x720" })).toBe("1280\u00d7720");
    expect(viewportOf([], { [Attr.Viewport]: "huge" })).toBeNull();
  });
  it("formats clocks and spans", () => {
    expect(fmtClock(0)).toBe("0:00");
    expect(fmtClock(65_400)).toBe("1:05");
    expect(spanMs("2026-12-01T00:00:00Z", "2026-12-01T00:03:18Z")).toBe(198_000);
    expect(spanMs("2026-12-01T00:03:18Z", "2026-12-01T00:00:00Z")).toBe(0);
    expect(spanMs(undefined, "2026-12-01T00:00:00Z")).toBe(0);
    expect(spanMs("nope", "")).toBe(0);
  });
});

describe("session list", () => {
  const rows: SessionListRow[] = [
    { sessionId: "aaa", startUrl: "/dashboard", userAgent: CHROME_WIN, attributes: { [Attr.Environment]: "prod" }, issueCount: 2 },
    { sessionId: "bbb", startUrl: "/settings", userAgent: FIREFOX_LINUX, attributes: {}, issueCount: 0 },
    { sessionId: "ccc", startUrl: null, userAgent: null, attributes: null, issueCount: null },
    { sessionId: "ddd", issueCount: "1" },
  ];
  it("filters by free text across id, url, browser and attributes", () => {
    expect(filterSessions(rows, { query: "", errorsOnly: false })).toHaveLength(4);
    expect(filterSessions(rows, { query: "  PROD ", errorsOnly: false }).map((r) => r.sessionId)).toEqual(["aaa"]);
    expect(filterSessions(rows, { query: "firefox", errorsOnly: false }).map((r) => r.sessionId)).toEqual(["bbb"]);
    expect(filterSessions(rows, { query: "ccc", errorsOnly: false }).map((r) => r.sessionId)).toEqual(["ccc"]);
  });
  it("filters to sessions with errors", () => {
    expect(filterSessions(rows, { query: "", errorsOnly: true }).map((r) => r.sessionId)).toEqual(["aaa", "ddd"]);
  });
  it("labels the issue column honestly", () => {
    expect(rows.map(issueCountLabel)).toEqual(["2 issues", "none", "unknown", "1 issue"]);
    expect(issueCountLabel({ sessionId: "x", issueCount: "nan" })).toBe("unknown");
  });
});

// TOBS-147: one session read 0:00 in the list and 0:02 on its detail page. Both now read event time.
describe("sessionDurationMs", () => {
  const t0 = Date.parse("2026-12-01T00:00:00Z");
  const events = [
    { type: 4, timestamp: t0 },
    { type: 2, timestamp: t0 + 20 },
    { type: 3, timestamp: t0 + 2000 },
  ];

  it("agrees with the list, whose metadata is the first and last event time", () => {
    const started = new Date(t0).toISOString();
    const last = new Date(t0 + 2000).toISOString();
    expect(sessionDurationMs(events, started, last)).toBe(2000);
    expect(spanMs(started, last)).toBe(2000);
    expect(fmtClock(sessionDurationMs(events, started, last))).toBe(fmtClock(spanMs(started, last)));
  });

  it("reads the events in any order, and the metadata when there are too few events", () => {
    expect(sessionDurationMs([events[2], events[0]])).toBe(2000);
    expect(sessionDurationMs([events[0]], "2026-12-01T00:00:00Z", "2026-12-01T00:00:05Z")).toBe(5000);
    expect(sessionDurationMs([])).toBe(0);
  });
});
