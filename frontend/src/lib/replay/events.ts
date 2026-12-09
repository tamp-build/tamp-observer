// Session-replay event list (README 7.4, TOBS-30): turns the raw rrweb event stream plus the session's correlated
// server errors into the rows the right-hand list shows, the filter-chip counts, and the "which row is current"
// answer as the playhead moves. Pure, so it is unit tested without a DOM or a Replayer.
//
// What is in the stream depends on what the capture recorded. rrweb records DOM + interactions by default;
// console and network rows exist only when the recorder ran rrweb's console/network plugins or emitted the
// equivalent custom events. The list shows what is there and never invents rows.

import { issueKey, issuePath } from "../issueKey";

/** The subset of an rrweb event this module reads. */
export interface RrEvent {
  type: number;
  timestamp: number;
  data?: any;
}

/** rrweb EventType values. */
export const EventType = { FullSnapshot: 2, IncrementalSnapshot: 3, Meta: 4, Custom: 5, Plugin: 6 } as const;
/** rrweb IncrementalSource values used here. */
export const Source = { Mutation: 0, MouseMove: 1, MouseInteraction: 2, Input: 5, Log: 11 } as const;
const CLICK = 2;
const DBLCLICK = 4;

/** A correlated server-side error, as the session detail endpoint returns it. */
export interface ServerError {
  atUnixNano: number | string;
  source?: string;
  issueId?: string | null;
  /** The Issue's per-project number (TOBS-65), shown as ISS-1042; null until it has one. */
  issueShortId?: number | string | null;
  errorType?: string | null;
  traceId?: string | null;
}

export type RowKind = "nav" | "click" | "console" | "network" | "server" | "custom";
export type Tone = "nav" | "click" | "info" | "warn" | "error" | "ok" | "server";
export type Filter = "all" | "console" | "network" | "errors";

export interface EventRow {
  /** Offset from the session start, ms. */
  atMs: number;
  kind: RowKind;
  /** The short kind column: "nav", "click", "console", "GET 200", "server". */
  label: string;
  /** The message column. A trace id, when present, is in `traceId` (rendered as a link), not in the text. */
  text: string;
  tone: Tone;
  isError: boolean;
  method?: string;
  status?: number;
  path?: string;
  durationMs?: number;
  traceId?: string;
  issueId?: string;
  /** ISS-1042 for a server row whose Issue has a number (TOBS-65). */
  issueKey?: string;
  /** The project-relative link to the row's Issue: by its short id when it has one, else by id. */
  issuePath?: string;
}

const MAX_TEXT = 300;

function clip(s: string): string {
  return s.length > MAX_TEXT ? s.slice(0, MAX_TEXT - 1) + "…" : s;
}

/** The path of a URL (absolute or relative), without origin or query. A non-http URL is shown as recorded: the
 *  capture already reduced it to its scheme and media type or origin (`data:image/png`, `blob:https://app.example`),
 *  and its "path" would read as something else (TOBS-111). */
export function pathOf(url: string | undefined | null): string {
  if (!url) return "";
  try {
    const u = new URL(url, "http://localhost");
    return u.protocol === "http:" || u.protocol === "https:" ? u.pathname : url;
  } catch {
    return url;
  }
}

/** "84 ms" under a second, "1.21 s" from there. */
export function fmtDuration(ms: number): string {
  if (!Number.isFinite(ms) || ms < 0) return "";
  return ms < 1000 ? `${Math.round(ms)} ms` : `${(ms / 1000).toFixed(2)} s`;
}

/** mm:ss.s, the event list and readout format. */
export function fmtOffset(ms: number): string {
  const t = Math.max(0, ms) / 1000;
  const m = Math.floor(t / 60);
  const s = t - m * 60;
  return `${String(m).padStart(2, "0")}:${s.toFixed(1).padStart(4, "0")}`;
}

const TRACEPARENT = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
const TRACE_ID = /^[\da-f]{32}$/i;

/** A trace id safe to put in a /traces/... link: exactly 32 hex chars (any case, normalized to lower), else undefined.
 *  Client-sent custom events carry attacker-controllable values, so nothing else may reach a link path. */
export function validTraceId(v: unknown): string | undefined {
  return typeof v === "string" && TRACE_ID.test(v) ? v.toLowerCase() : undefined;
}

/** The checked pieces of a trace link: the normalized id and its path, or undefined when the id is not a trace id
 *  (the link is then not rendered). */
export function traceLink(v: unknown): { id: string; path: string } | undefined {
  const id = validTraceId(v);
  return id ? { id, path: `/traces/${id}` } : undefined;
}

function header(headers: unknown, name: string): string | undefined {
  if (!headers || typeof headers !== "object") return undefined;
  for (const [k, v] of Object.entries(headers as Record<string, unknown>)) {
    if (k.toLowerCase() === name && typeof v === "string") return v.trim();
  }
  return undefined;
}

/** The W3C trace id carried by a request/response (traceparent, traceresponse, or an explicit trace id header). */
export function traceIdFrom(requestHeaders: unknown, responseHeaders?: unknown): string | undefined {
  for (const [h, name] of [
    [requestHeaders, "traceparent"],
    [responseHeaders, "traceresponse"],
    [responseHeaders, "traceparent"],
  ] as const) {
    const m = header(h, name)?.match(TRACEPARENT);
    if (m) return m[1].toLowerCase();
  }
  for (const h of [responseHeaders, requestHeaders]) {
    const v = header(h, "x-trace-id");
    if (v && TRACE_ID.test(v)) return v.toLowerCase();
  }
  return undefined;
}

// ----- node descriptions for click rows -----

interface NodeInfo {
  tag: string;
  id?: string;
  cls?: string;
}

const ELEMENT_NODE = 2;

function indexNode(node: any, into: Map<number, NodeInfo>): void {
  if (!node || typeof node !== "object") return;
  if (node.type === ELEMENT_NODE && typeof node.id === "number" && typeof node.tagName === "string") {
    const attrs = node.attributes ?? {};
    const cls = typeof attrs.class === "string" ? attrs.class.trim().split(/\s+/)[0] : undefined;
    into.set(node.id, {
      tag: node.tagName.toLowerCase(),
      id: typeof attrs.id === "string" && attrs.id ? attrs.id : undefined,
      cls: cls || undefined,
    });
  }
  if (Array.isArray(node.childNodes)) for (const c of node.childNodes) indexNode(c, into);
}

/** Map rrweb node ids to tag/id/class from the full snapshots and added-node mutations. */
export function buildNodeIndex(events: RrEvent[]): Map<number, NodeInfo> {
  const index = new Map<number, NodeInfo>();
  for (const e of events) {
    if (e.type === EventType.FullSnapshot) indexNode(e.data?.node, index);
    else if (e.type === EventType.IncrementalSnapshot && e.data?.source === Source.Mutation && Array.isArray(e.data.adds)) {
      for (const a of e.data.adds) indexNode(a?.node, index);
    }
  }
  return index;
}

/** A CSS-ish label for a node: button#save, a.nav-link, div, or "node 42" when it was never seen. */
export function describeNode(index: Map<number, NodeInfo>, id: unknown): string {
  const n = typeof id === "number" ? index.get(id) : undefined;
  if (!n) return typeof id === "number" ? `node ${id}` : "unknown element";
  if (n.id) return `${n.tag}#${n.id}`;
  if (n.cls) return `${n.tag}.${n.cls}`;
  return n.tag;
}

// ----- row builders -----

function consoleArg(a: unknown): string {
  if (typeof a !== "string") return JSON.stringify(a) ?? "";
  // rrweb's console plugin JSON-stringifies each argument; unwrap plain strings for display.
  if (a.startsWith('"') && a.endsWith('"')) {
    try {
      return String(JSON.parse(a));
    } catch {
      return a;
    }
  }
  return a;
}

function consoleRow(atMs: number, level: unknown, args: unknown): EventRow {
  const lvl = typeof level === "string" && level ? level.toLowerCase() : "log";
  const parts = Array.isArray(args) ? args.map(consoleArg) : [consoleArg(args)];
  const isError = lvl === "error" || lvl === "assert";
  return {
    atMs,
    kind: "console",
    label: "console",
    text: clip(`${lvl}: ${parts.join(" ")}`),
    tone: isError ? "error" : lvl === "warn" ? "warn" : "info",
    isError,
  };
}

interface NetworkInput {
  method?: unknown;
  url?: unknown;
  status?: unknown;
  durationMs?: unknown;
  traceId?: unknown;
}

function networkRow(atMs: number, r: NetworkInput): EventRow {
  const method = typeof r.method === "string" && r.method ? r.method.toUpperCase() : "GET";
  const status = typeof r.status === "number" ? r.status : undefined;
  const durationMs = typeof r.durationMs === "number" && r.durationMs >= 0 ? r.durationMs : undefined;
  const traceId = validTraceId(r.traceId);
  const path = pathOf(typeof r.url === "string" ? r.url : "");
  // status 0 is how a browser reports a request that never got a response (network/CORS failure).
  const isError = status !== undefined && (status === 0 || status >= 400);
  const bits = [path || "(unknown url)"];
  if (durationMs !== undefined) bits.push(fmtDuration(durationMs));
  return {
    atMs,
    kind: "network",
    label: status === undefined ? method : `${method} ${status}`,
    text: bits.join(" · "),
    tone: isError ? "error" : "ok",
    isError,
    method,
    status,
    path,
    durationMs,
    traceId,
  };
}

function pluginRows(atMs: number, data: any): EventRow[] {
  const plugin = typeof data?.plugin === "string" ? data.plugin : "";
  const payload = data?.payload;
  if (plugin.startsWith("rrweb/console")) return [consoleRow(atMs, payload?.level, payload?.payload)];
  if (plugin.startsWith("rrweb/network") && Array.isArray(payload?.requests)) {
    return payload.requests.map((q: any) =>
      networkRow(atMs, {
        method: q?.method,
        url: q?.url ?? q?.name,
        status: q?.status,
        durationMs: typeof q?.endTime === "number" && typeof q?.startTime === "number" ? q.endTime - q.startTime : undefined,
        traceId: traceIdFrom(q?.requestHeaders, q?.responseHeaders),
      }),
    );
  }
  return [];
}

function customRow(atMs: number, data: any): EventRow {
  const tag = typeof data?.tag === "string" ? data.tag : "custom";
  const p = data?.payload ?? {};
  if (tag === "console" || tag === "tamp.console") return consoleRow(atMs, p.level, p.message ?? p.args);
  if (tag === "network" || tag === "tamp.network") return networkRow(atMs, p);
  return { atMs, kind: "custom", label: "event", text: clip(tag), tone: "info", isError: false };
}

/** Offset (ms from session start) of a server error. */
export function serverErrorOffset(e: ServerError, startMs: number): number {
  const nanos = typeof e.atUnixNano === "string" ? Number(e.atUnixNano) : e.atUnixNano;
  return nanos / 1_000_000 - startMs;
}

function serverRow(e: ServerError, startMs: number): EventRow {
  const traceId = validTraceId(e.traceId);
  const key = e.issueId ? issueKey(e.issueShortId) : null;
  return {
    atMs: Math.max(0, serverErrorOffset(e, startMs)),
    kind: "server",
    label: "server",
    text: clip(key ? `${e.errorType || "Server error"} · ${key}` : e.errorType || "Server error"),
    tone: "server",
    isError: true,
    traceId,
    issueId: e.issueId ?? undefined,
    issueKey: key ?? undefined,
    issuePath: serverErrorIssuePath(e) ?? undefined,
  };
}

/** rrweb serialized node types this module reads. */
const NodeType = { Document: 0, Element: 2 } as const;

/**
 * Why a recording cannot be replayed, or null when it can (TOBS-147). rrweb's player rebuilds the page from the
 * recording's full snapshot, so there must be one, its root must be a document, and that document must hold an
 * element to be the page's document element: a document with no children made the player throw "Cannot read
 * properties of null (reading 'insertBefore')". Checked before the player is built, so a malformed recording shows
 * this reason instead of an error.
 */
export function recordingProblem(events: RrEvent[]): string | null {
  const snapshot = events.find((e) => e?.type === EventType.FullSnapshot);
  if (!snapshot) return "it has no full snapshot of the page to rebuild from.";
  const root = snapshot.data?.node;
  if (!root || root.type !== NodeType.Document || !Array.isArray(root.childNodes))
    return "its snapshot does not start with a page document.";
  if (!root.childNodes.some((c: { type?: unknown } | null) => c?.type === NodeType.Element))
    return "its snapshot has an empty document, with no page element to rebuild.";
  return null;
}

/** The session start (ms): the earliest event timestamp, or 0 for an empty stream. */
export function sessionStart(events: RrEvent[]): number {
  let min = Infinity;
  for (const e of events) if (typeof e.timestamp === "number" && e.timestamp < min) min = e.timestamp;
  return Number.isFinite(min) ? min : 0;
}

/** Build the event list rows, oldest first. Server errors are merged in by time. */
export function buildRows(events: RrEvent[], serverErrors: ServerError[] = [], startMs = sessionStart(events)): EventRow[] {
  const index = buildNodeIndex(events);
  const rows: EventRow[] = [];
  for (const e of events) {
    const at = e.timestamp - startMs;
    switch (e.type) {
      case EventType.Meta:
        rows.push({ atMs: at, kind: "nav", label: "nav", text: pathOf(e.data?.href) || "(page)", tone: "nav", isError: false });
        break;
      case EventType.IncrementalSnapshot: {
        const src = e.data?.source;
        if (src === Source.MouseInteraction && (e.data.type === CLICK || e.data.type === DBLCLICK)) {
          rows.push({
            atMs: at,
            kind: "click",
            label: e.data.type === DBLCLICK ? "dblclick" : "click",
            text: describeNode(index, e.data.id),
            tone: "click",
            isError: false,
          });
        } else if (src === Source.Log) {
          rows.push(consoleRow(at, e.data.level, e.data.payload));
        }
        break;
      }
      case EventType.Custom:
        rows.push(customRow(at, e.data));
        break;
      case EventType.Plugin:
        rows.push(...pluginRows(at, e.data));
        break;
    }
  }
  for (const s of serverErrors) rows.push(serverRow(s, startMs));
  // Stable sort keeps capture order for same-millisecond rows.
  return rows.map((r, i) => ({ r, i })).sort((a, b) => a.r.atMs - b.r.atMs || a.i - b.i).map((x) => x.r);
}

export function matchesFilter(row: EventRow, filter: Filter): boolean {
  switch (filter) {
    case "console":
      return row.kind === "console";
    case "network":
      return row.kind === "network";
    case "errors":
      return row.isError;
    default:
      return true;
  }
}

export function filterRows(rows: EventRow[], filter: Filter): EventRow[] {
  return filter === "all" ? rows : rows.filter((r) => matchesFilter(r, filter));
}

export function filterCounts(rows: EventRow[]): Record<Filter, number> {
  const c: Record<Filter, number> = { all: rows.length, console: 0, network: 0, errors: 0 };
  for (const r of rows) {
    if (r.kind === "console") c.console++;
    else if (r.kind === "network") c.network++;
    if (r.isError) c.errors++;
  }
  return c;
}

/** Index of the row the playhead is on: the last row at or before it, or -1 before the first row. */
export function currentRowIndex(rows: EventRow[], currentMs: number): number {
  let lo = 0;
  let hi = rows.length - 1;
  let found = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (rows[mid].atMs <= currentMs) {
      found = mid;
      lo = mid + 1;
    } else hi = mid - 1;
  }
  return found;
}

export interface UpcomingError {
  inMs: number;
  error: ServerError;
}

/** The correlated server error the playhead is about to reach (within windowMs ahead, or just reached). */
export function upcomingServerError(
  serverErrors: ServerError[],
  startMs: number,
  currentMs: number,
  windowMs = 5000,
  graceMs = 500,
): UpcomingError | null {
  let best: UpcomingError | null = null;
  for (const e of serverErrors) {
    const delta = serverErrorOffset(e, startMs) - currentMs;
    if (delta < -graceMs || delta > windowMs) continue;
    if (!best || delta < best.inMs) best = { inMs: delta, error: e };
  }
  return best ? { inMs: Math.max(0, best.inMs), error: best.error } : null;
}

/** "Server error in 1.2 s" or "Server error now". */
export function upcomingLabel(u: UpcomingError): string {
  return u.inMs < 100 ? "Server error now" : `Server error in ${(u.inMs / 1000).toFixed(1)} s`;
}

/** The overlay pill's whole text: the countdown, then what the error is. An error resolved to a numbered Issue
 *  names it by its short id (TOBS-65, "Server error in 1.2 s · ISS-1042"); otherwise its error type, when known. */
export function upcomingText(u: UpcomingError): string {
  const what = (u.error.issueId ? issueKey(u.error.issueShortId) : null) ?? u.error.errorType;
  return what ? `${upcomingLabel(u)} · ${what}` : upcomingLabel(u);
}

/** The project-relative link to a server error's Issue (by its short id when it has one), or null when the error
 *  did not resolve to an Issue. */
export function serverErrorIssuePath(e: ServerError): string | null {
  return e.issueId ? issuePath({ id: e.issueId, shortId: e.issueShortId }) : null;
}
