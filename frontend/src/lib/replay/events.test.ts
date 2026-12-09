import { describe, expect, it } from "vitest";
import {
  buildNodeIndex,
  buildRows,
  currentRowIndex,
  describeNode,
  filterCounts,
  filterRows,
  fmtDuration,
  fmtOffset,
  matchesFilter,
  pathOf,
  recordingProblem,
  traceLink,
  validTraceId,
  serverErrorOffset,
  sessionStart,
  traceIdFrom,
  upcomingLabel,
  upcomingServerError,
  upcomingText,
  serverErrorIssuePath,
  type RrEvent,
  type ServerError,
} from "./events";

const T0 = 1_700_000_000_000;
const TRACE = "4bf92f3577b34da6a3ce929d0e0e4736";

const fullSnapshot: RrEvent = {
  type: 2,
  timestamp: T0 + 10,
  data: {
    node: {
      type: 0,
      id: 1,
      childNodes: [
        {
          type: 2,
          id: 2,
          tagName: "HTML",
          attributes: {},
          childNodes: [
            { type: 2, id: 10, tagName: "button", attributes: { id: "save" }, childNodes: [{ type: 3, id: 11, textContent: "***" }] },
            { type: 2, id: 12, tagName: "a", attributes: { class: "nav-link  active" }, childNodes: [] },
            { type: 2, id: 13, tagName: "DIV", attributes: { class: "  " }, childNodes: [] },
          ],
        },
      ],
    },
  },
};

const stream: RrEvent[] = [
  { type: 4, timestamp: T0, data: { href: "https://app.example/dashboard?x=1", width: 1920, height: 1080 } },
  fullSnapshot,
  { type: 3, timestamp: T0 + 500, data: { source: 1, positions: [] } }, // mouse move: not a row
  { type: 3, timestamp: T0 + 1000, data: { source: 2, type: 2, id: 10 } }, // click
  { type: 3, timestamp: T0 + 1100, data: { source: 2, type: 0, id: 10 } }, // mouse up: not a row
  { type: 3, timestamp: T0 + 1200, data: { source: 0, adds: [{ parentId: 2, node: { type: 2, id: 20, tagName: "span", attributes: {} } }] } },
  { type: 3, timestamp: T0 + 1300, data: { source: 2, type: 4, id: 20 } }, // dblclick on an added node
  { type: 6, timestamp: T0 + 2000, data: { plugin: "rrweb/console@1", payload: { level: "warn", payload: ['"units cache stale"', "3"] } } },
  {
    type: 6,
    timestamp: T0 + 3000,
    data: {
      plugin: "rrweb/network@1",
      payload: {
        requests: [
          { method: "post", url: "https://app.example/api/save", status: 500, startTime: 10, endTime: 1220, requestHeaders: { TraceParent: `00-${TRACE}-00f067aa0ba902b7-01` } },
          { name: "/api/units/14", status: 200, startTime: 5, endTime: 89 },
        ],
      },
    },
  },
  { type: 5, timestamp: T0 + 4000, data: { tag: "checkout-started", payload: {} } },
  { type: 3, timestamp: T0 + 4500, data: { source: 11, level: "error", payload: ['"Save failed"'] } },
];

const serverErrors: ServerError[] = [
  { atUnixNano: String((T0 + 2900) * 1_000_000), issueId: "issue-1", errorType: "NullReferenceException", traceId: TRACE },
];

describe("formatting", () => {
  it("formats offsets as mm:ss.s", () => {
    expect(fmtOffset(0)).toBe("00:00.0");
    expect(fmtOffset(43_250)).toBe("00:43.3");
    expect(fmtOffset(118_900)).toBe("01:58.9");
    expect(fmtOffset(-5)).toBe("00:00.0");
  });
  it("formats durations in ms or s", () => {
    expect(fmtDuration(84)).toBe("84 ms");
    expect(fmtDuration(1210)).toBe("1.21 s");
    expect(fmtDuration(-1)).toBe("");
    expect(fmtDuration(Number.NaN)).toBe("");
  });
  it("takes the path of absolute and relative urls", () => {
    expect(pathOf("https://x.example/api/a?b=1")).toBe("/api/a");
    expect(pathOf("/api/b")).toBe("/api/b");
    expect(pathOf("")).toBe("");
    expect(pathOf(undefined)).toBe("");
    expect(pathOf("http://[bad")).toBe("http://[bad");
    expect(pathOf("data:image/png")).toBe("data:image/png");
    expect(pathOf("blob:https://app.example")).toBe("blob:https://app.example");
    expect(pathOf("wss://push.example")).toBe("wss://push.example");
  });
});

describe("traceIdFrom", () => {
  it("reads traceparent case-insensitively", () => {
    expect(traceIdFrom({ TRACEPARENT: `00-${TRACE.toUpperCase()}-00f067aa0ba902b7-01` })).toBe(TRACE);
  });
  it("falls back to traceresponse and x-trace-id", () => {
    expect(traceIdFrom({}, { traceresponse: `00-${TRACE}-00f067aa0ba902b7-01` })).toBe(TRACE);
    expect(traceIdFrom(undefined, { "X-Trace-Id": TRACE })).toBe(TRACE);
  });
  it("ignores malformed values", () => {
    expect(traceIdFrom({ traceparent: "nope" }, { "x-trace-id": "short" })).toBeUndefined();
    expect(traceIdFrom(null, "not-headers")).toBeUndefined();
    expect(traceIdFrom({ traceparent: 42 })).toBeUndefined();
  });
});

describe("node descriptions", () => {
  const index = buildNodeIndex(stream);
  it("describes by id, then class, then tag", () => {
    expect(describeNode(index, 10)).toBe("button#save");
    expect(describeNode(index, 12)).toBe("a.nav-link");
    expect(describeNode(index, 13)).toBe("div");
    expect(describeNode(index, 20)).toBe("span");
  });
  it("says so when the node was never seen", () => {
    expect(describeNode(index, 999)).toBe("node 999");
    expect(describeNode(index, undefined)).toBe("unknown element");
  });
  it("tolerates junk snapshots", () => {
    expect(buildNodeIndex([{ type: 2, timestamp: 0, data: { node: null } }, { type: 3, timestamp: 0, data: { source: 0, adds: [null] } }]).size).toBe(0);
  });
});

describe("buildRows", () => {
  const rows = buildRows(stream, serverErrors);

  it("emits rows oldest first with offsets from the session start", () => {
    expect(rows.map((r) => [r.atMs, r.kind])).toEqual([
      [0, "nav"],
      [1000, "click"],
      [1300, "click"],
      [2000, "console"],
      [2900, "server"],
      [3000, "network"],
      [3000, "network"],
      [4000, "custom"],
      [4500, "console"],
    ]);
  });

  it("shapes nav, click and console rows", () => {
    expect(rows[0]).toMatchObject({ label: "nav", text: "/dashboard", tone: "nav", isError: false });
    expect(rows[1]).toMatchObject({ label: "click", text: "button#save" });
    expect(rows[2]).toMatchObject({ label: "dblclick", text: "span" });
    expect(rows[3]).toMatchObject({ text: "warn: units cache stale 3", tone: "warn", isError: false });
    expect(rows[8]).toMatchObject({ text: "error: Save failed", tone: "error", isError: true });
  });

  it("shapes network rows with method, status, path, duration and trace", () => {
    expect(rows[5]).toMatchObject({
      label: "POST 500",
      method: "POST",
      status: 500,
      path: "/api/save",
      durationMs: 1210,
      traceId: TRACE,
      isError: true,
      tone: "error",
      text: "/api/save · 1.21 s",
    });
    expect(rows[6]).toMatchObject({ label: "GET 200", path: "/api/units/14", durationMs: 84, isError: false, tone: "ok" });
    expect(rows[6].traceId).toBeUndefined();
  });

  it("merges correlated server errors with their issue and trace", () => {
    expect(rows[4]).toMatchObject({
      kind: "server",
      label: "server",
      issueId: "issue-1",
      traceId: TRACE,
      isError: true,
      text: "NullReferenceException",
    });
  });

  it("keeps unknown custom events as plain rows", () => {
    expect(rows[7]).toMatchObject({ kind: "custom", label: "event", text: "checkout-started", isError: false });
  });

  it("reads console and network custom events", () => {
    const r = buildRows([
      { type: 5, timestamp: 0, data: { tag: "tamp.console", payload: { level: "assert", message: "bad" } } },
      { type: 5, timestamp: 1, data: { tag: "network", payload: { method: "GET", url: "/a", status: 0, durationMs: 12, traceId: TRACE } } },
      { type: 5, timestamp: 2, data: { tag: "network", payload: { url: "/b" } } },
      { type: 5, timestamp: 3, data: { payload: {} } },
      { type: 6, timestamp: 4, data: { plugin: "rrweb/console@1", payload: { payload: { a: 1 } } } },
      { type: 6, timestamp: 5, data: { plugin: "something/else", payload: {} } },
      { type: 4, timestamp: 6, data: {} },
    ]);
    expect(r[0]).toMatchObject({ kind: "console", text: "assert: bad", isError: true });
    expect(r[1]).toMatchObject({ label: "GET 0", isError: true, text: "/a · 12 ms", traceId: TRACE });
    expect(r[2]).toMatchObject({ label: "GET", isError: false, text: "/b" });
    expect(r[3]).toMatchObject({ kind: "custom", text: "custom" });
    expect(r[4]).toMatchObject({ text: 'log: {"a":1}' });
    expect(r[5]).toMatchObject({ kind: "nav", text: "(page)" });
    expect(r).toHaveLength(6);
  });

  it("clips very long messages and keeps malformed console args", () => {
    const long = "x".repeat(500);
    const r = buildRows([{ type: 3, timestamp: 0, data: { source: 11, level: "", payload: [`"${long}"`, '"unterminated'] } }]);
    expect(r[0].text.length).toBe(300);
    expect(r[0].text.startsWith("log: ")).toBe(true);
    const bad = buildRows([{ type: 3, timestamp: 0, data: { source: 11, payload: ['"a\\q"'] } }]);
    expect(bad[0].text).toBe('log: "a\\q"');
    const unknownUrl = buildRows([{ type: 6, timestamp: 0, data: { plugin: "rrweb/network@1", payload: { requests: [{ status: 404 }] } } }]);
    expect(unknownUrl[0]).toMatchObject({ text: "(unknown url)", isError: true });
  });

  it("handles an empty stream", () => {
    expect(sessionStart([])).toBe(0);
    expect(buildRows([])).toEqual([]);
    expect(buildRows([], [{ atUnixNano: 5_000_000, errorType: null }], 0)[0]).toMatchObject({ atMs: 5, text: "Server error" });
  });
});

describe("filters", () => {
  const rows = buildRows(stream, serverErrors);
  it("counts per chip", () => {
    expect(filterCounts(rows)).toEqual({ all: 9, console: 2, network: 2, errors: 3 });
  });
  it("filters rows", () => {
    expect(filterRows(rows, "all")).toBe(rows);
    expect(filterRows(rows, "console").every((r) => r.kind === "console")).toBe(true);
    expect(filterRows(rows, "network")).toHaveLength(2);
    expect(filterRows(rows, "errors").map((r) => r.kind)).toEqual(["server", "network", "console"]);
    expect(matchesFilter(rows[0], "all")).toBe(true);
  });
});

describe("playhead following", () => {
  const rows = buildRows(stream, serverErrors);
  it("finds the last row at or before the playhead", () => {
    expect(currentRowIndex(rows, -1)).toBe(-1);
    expect(currentRowIndex(rows, 0)).toBe(0);
    expect(currentRowIndex(rows, 1299)).toBe(1);
    expect(currentRowIndex(rows, 3000)).toBe(6);
    expect(currentRowIndex(rows, 99_999)).toBe(8);
    expect(currentRowIndex([], 10)).toBe(-1);
  });
});

describe("upcoming server error", () => {
  const start = T0;
  it("computes offsets from nanos given as number or string", () => {
    expect(serverErrorOffset({ atUnixNano: (T0 + 1500) * 1_000_000 }, start)).toBe(1500);
    expect(serverErrorOffset(serverErrors[0], start)).toBe(2900);
    // The API's exact decimal string (TOBS-139).
    expect(serverErrorOffset({ atUnixNano: `${T0 + 1500}000000` }, start)).toBe(1500);
  });
  it("shows within the window ahead and briefly after", () => {
    expect(upcomingServerError(serverErrors, start, 0)).not.toBeNull(); // 2.9 s ahead: inside the 5 s window
    expect(upcomingServerError(serverErrors, start, 0, 2000)).toBeNull();
    const u = upcomingServerError(serverErrors, start, 1700)!;
    expect(u.inMs).toBe(1200);
    expect(upcomingLabel(u)).toBe("Server error in 1.2 s");
    const now = upcomingServerError(serverErrors, start, 3200)!;
    expect(now.inMs).toBe(0);
    expect(upcomingLabel(now)).toBe("Server error now");
    expect(upcomingServerError(serverErrors, start, 3500)).toBeNull();
  });
  it("picks the nearest of several", () => {
    const many: ServerError[] = [
      { atUnixNano: (T0 + 4000) * 1_000_000, errorType: "B" },
      { atUnixNano: (T0 + 3000) * 1_000_000, errorType: "A" },
    ];
    expect(upcomingServerError(many, start, 2000)!.error.errorType).toBe("A");
  });
});

describe("trace link validation (TOBS-82)", () => {
  const custom = (traceId: unknown): RrEvent => ({
    type: 5,
    timestamp: T0 + 1,
    data: { tag: "tamp.network", payload: { method: "GET", url: "/api/x", status: 200, traceId } },
  });
  const trace = (traceId: unknown) => buildRows([{ type: 4, timestamp: T0, data: {} }, custom(traceId)], [], T0).find((r) => r.kind === "network")?.traceId;

  it("keeps a valid 32-hex trace id, case-insensitively", () => {
    expect(trace(TRACE)).toBe(TRACE);
    expect(trace(TRACE.toUpperCase())).toBe(TRACE);
  });

  it("drops anything that is not 32 hex chars", () => {
    expect(trace("../../issues/1")).toBeUndefined();
    expect(trace(`${TRACE}/x`)).toBeUndefined();
    expect(trace(TRACE.slice(1))).toBeUndefined();
    expect(trace("g".repeat(32))).toBeUndefined();
    expect(trace(42)).toBeUndefined();
  });

  it("applies to server error rows too", () => {
    const rows = buildRows([{ type: 4, timestamp: T0, data: {} }], [{ atUnixNano: T0 * 1_000_000, traceId: "../evil" }], T0);
    expect(rows.find((r) => r.kind === "server")?.traceId).toBeUndefined();
  });
});

describe("traceLink", () => {
  const id = "0af7651916cd43dd8448eb211c80319c";
  it("builds the /traces path for a valid id, normalized to lower case", () => {
    expect(traceLink(id.toUpperCase())).toEqual({ id, path: `/traces/${id}` });
  });
  it("renders no link for anything that is not a 32-hex trace id", () => {
    for (const bad of ["../admin", `${id}/../x`, "abc", `${id}0`, "", null, undefined, 42, { a: 1 }]) {
      expect(traceLink(bad)).toBeUndefined();
    }
  });
  it("drops an invalid server-error trace id from the replay rows' link", () => {
    expect(validTraceId("javascript:alert(1)")).toBeUndefined();
  });
});

describe("issue short ids on server errors (TOBS-65)", () => {
  const start = T0;
  const numbered: ServerError = {
    atUnixNano: (T0 + 2900) * 1_000_000,
    issueId: "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d",
    issueShortId: "1042",
    errorType: "NullReferenceException",
  };

  it("the overlay pill names the Issue by its short id", () => {
    const u = upcomingServerError([numbered], start, 1700)!;
    expect(upcomingText(u)).toBe("Server error in 1.2 s · ISS-1042");
  });

  it("falls back to the error type, then to the bare countdown", () => {
    const unnumbered = upcomingServerError([{ ...numbered, issueShortId: null }], start, 1700)!;
    expect(upcomingText(unnumbered)).toBe("Server error in 1.2 s · NullReferenceException");
    const unknown = upcomingServerError([{ atUnixNano: (T0 + 2900) * 1_000_000 }], start, 1700)!;
    expect(upcomingText(unknown)).toBe("Server error in 1.2 s");
  });

  it("does not show a number for an error that did not resolve to an Issue", () => {
    const orphan = upcomingServerError([{ ...numbered, issueId: null }], start, 1700)!;
    expect(upcomingText(orphan)).toBe("Server error in 1.2 s · NullReferenceException");
    expect(serverErrorIssuePath({ ...numbered, issueId: null })).toBeNull();
  });

  it("links to the Issue by its short id, else by its id", () => {
    expect(serverErrorIssuePath(numbered)).toBe("/issues/ISS-1042");
    expect(serverErrorIssuePath({ ...numbered, issueShortId: undefined })).toBe(`/issues/${numbered.issueId}`);
  });

  it("the event list row carries the key in its text and link", () => {
    const row = buildRows([], [numbered], start).find((r) => r.kind === "server")!;
    expect(row).toMatchObject({ text: "NullReferenceException · ISS-1042", issueKey: "ISS-1042", issuePath: "/issues/ISS-1042" });
    const plain = buildRows([], [{ ...numbered, issueShortId: null }], start).find((r) => r.kind === "server")!;
    expect(plain.text).toBe("NullReferenceException");
    expect(plain.issueKey).toBeUndefined();
  });
});

// TOBS-147: the player threw "Cannot read properties of null (reading 'insertBefore')" on the repo's own synthetic
// sessions, whose snapshot was an empty document. The recording is checked before the player is built.
describe("recordingProblem", () => {
  const meta: RrEvent = { type: 4, timestamp: 1, data: { href: "https://demo.local/checkout", width: 1280, height: 800 } };
  const snapshot = (node: unknown): RrEvent => ({ type: 2, timestamp: 2, data: { node, initialOffset: { top: 0, left: 0 } } });
  // The shape the test ingestor now sends: doctype, then html with a head and a body.
  const page = {
    type: 0,
    id: 1,
    childNodes: [
      { type: 1, id: 2, name: "html", publicId: "", systemId: "" },
      {
        type: 2,
        id: 3,
        tagName: "html",
        attributes: { lang: "en" },
        childNodes: [
          { type: 2, id: 4, tagName: "head", attributes: {}, childNodes: [] },
          { type: 2, id: 7, tagName: "body", attributes: {}, childNodes: [{ type: 3, id: 9, textContent: "Checkout" }] },
        ],
      },
    ],
  };

  it("accepts a snapshot of a real document", () => {
    expect(recordingProblem([meta, snapshot(page)])).toBeNull();
  });

  it("names the empty document the old synthetic sessions carried", () => {
    expect(recordingProblem([meta, snapshot({ type: 0, id: 1, childNodes: [] })])).toBe(
      "its snapshot has an empty document, with no page element to rebuild.",
    );
    // A doctype alone is still no page.
    expect(recordingProblem([meta, snapshot({ type: 0, id: 1, childNodes: [{ type: 1, id: 2, name: "html" }] })])).toMatch(/empty document/);
  });

  it("names a recording with no snapshot, or one that is not a document", () => {
    expect(recordingProblem([meta, { type: 3, timestamp: 3, data: { source: 1 } }])).toBe("it has no full snapshot of the page to rebuild from.");
    expect(recordingProblem([meta, snapshot({ type: 2, id: 1, tagName: "div", childNodes: [] })])).toBe(
      "its snapshot does not start with a page document.",
    );
    expect(recordingProblem([meta, snapshot(null)])).toBe("its snapshot does not start with a page document.");
  });
});
