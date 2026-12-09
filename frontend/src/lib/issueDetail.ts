import { canonicalExceptionType } from "./exceptionType";
import { int64 } from "./format";
import { compareNanos, nanos, nanosBetween, nanosToMs, type Nanos } from "./nanos";

// Pure shaping for the issue detail side reads (README 7.2, TOBS-26): the deploy marker on the occurrences chart,
// the environment breakdown rows, version labels and the breadcrumbs timeline. Every input is something the API
// already returns; nothing here invents data, so an absent input yields an absent marker / an empty list.

type Int64 = number | string;

export interface VersionLike {
  serviceId: string;
  versionString: string;
  sequence: Int64;
  firstSeenAtUtc: string;
}

export interface DeployMarker {
  /** The version's display string. */
  version: string;
  /** When the collector first saw it (epoch ms). */
  atMs: number;
  /** Position across the chart window, 0..1. */
  fraction: number;
  /** The first bar that lies wholly after the deploy; bars from here on are post-deploy. */
  firstPostBucket: number;
}

/**
 * The deploy to mark on an issue's occurrences chart: the newest version of the issue's service that was first seen
 * inside the chart window. A version's first sighting at the collector is the honest stand-in for its deploy time
 * (tamp-observer has no deploy events). Null when no version of the service appeared in the window.
 */
export function deployMarker(
  versions: readonly VersionLike[],
  serviceId: string,
  startNanos: Nanos,
  endNanos: Nanos,
  buckets: number,
): DeployMarker | null {
  const startMs = nanosToMs(startNanos);
  const endMs = nanosToMs(endNanos);
  if (!(endMs > startMs) || buckets <= 0) return null;

  let best: { v: VersionLike; at: number } | null = null;
  for (const v of versions) {
    if (v.serviceId !== serviceId) continue;
    const at = new Date(v.firstSeenAtUtc).getTime();
    if (Number.isNaN(at) || at < startMs || at >= endMs) continue;
    if (!best || int64(v.sequence) > int64(best.v.sequence)) best = { v, at };
  }
  if (!best) return null;

  const fraction = (best.at - startMs) / (endMs - startMs);
  return {
    version: best.v.versionString,
    atMs: best.at,
    fraction,
    firstPostBucket: Math.min(buckets, Math.ceil(fraction * buckets)),
  };
}

/** The display label for a version sequence of a service: its version string when known, else `v<sequence>`. */
export function versionLabel(versions: readonly VersionLike[], serviceId: string, sequence: Int64 | null | undefined): string {
  const seq = int64(sequence);
  const hit = versions.find((v) => v.serviceId === serviceId && int64(v.sequence) === seq);
  return hit ? hit.versionString : `v${seq}`;
}

/** A version for display (TOBS-147): its version string when known, else `v<sequence>`, never a bare number. */
export function versionText(text: string | null | undefined, sequence: Int64 | null | undefined): string {
  return text?.trim() ? text : `v${int64(sequence)}`;
}

/** The version fields the issue list carries for each issue (TOBS-147). */
export interface ListVersionsLike {
  firstSeenVersion?: string | null;
  lastSeenVersion?: string | null;
  firstSeenVersionSequence?: Int64;
  lastSeenVersionSequence?: Int64;
}

/** An issue's version span, first to last seen: "1.2.0 → 1.3.0", or one version when it was only seen in one. */
export function versionRange(issue: ListVersionsLike): string {
  const first = versionText(issue.firstSeenVersion, issue.firstSeenVersionSequence);
  const last = versionText(issue.lastSeenVersion, issue.lastSeenVersionSequence);
  return int64(issue.firstSeenVersionSequence) === int64(issue.lastSeenVersionSequence) ? last : `${first} → ${last}`;
}

export interface EnvCountLike {
  environmentId: string | null;
  count: Int64;
}

export interface EnvRow {
  id: string | null;
  name: string;
  count: number;
  /** Bar width relative to the largest row, 0..100. */
  pct: number;
}

/** Label for occurrences that arrived with no deployment.environment. */
export const UNATTRIBUTED_ENV = "(no environment)";

/**
 * Environment breakdown rows: every environment the project knows, with this issue's occurrence count in the window
 * (zero rows included, so "never seen in qa" is visible), plus a row for unattributed occurrences when there are
 * any. Largest first, then by name.
 */
export function environmentRows(counts: readonly EnvCountLike[], envNames: Readonly<Record<string, string>>): EnvRow[] {
  const byId = new Map<string | null, number>();
  for (const c of counts) byId.set(c.environmentId, (byId.get(c.environmentId) ?? 0) + int64(c.count));

  const rows: EnvRow[] = [];
  for (const [id, name] of Object.entries(envNames)) rows.push({ id, name, count: byId.get(id) ?? 0, pct: 0 });
  for (const [id, count] of byId) {
    if (id === null) {
      if (count > 0) rows.push({ id: null, name: UNATTRIBUTED_ENV, count, pct: 0 });
    } else if (!(id in envNames)) {
      // An environment the list has not caught up with yet: show it by a short id rather than drop the count.
      rows.push({ id, name: id.slice(0, 8), count, pct: 0 });
    }
  }

  const max = Math.max(0, ...rows.map((r) => r.count));
  for (const r of rows) r.pct = max > 0 ? (r.count / max) * 100 : 0;
  return rows.sort((a, b) => b.count - a.count || a.name.localeCompare(b.name));
}

/** The environment names an issue actually occurred in (for the tags under the title), largest first. */
export function environmentTags(rows: readonly EnvRow[]): string[] {
  return rows.filter((r) => r.count > 0 && r.id !== null).map((r) => r.name);
}

// ---- Breadcrumbs ----

export interface SpanLike {
  spanId: string;
  name: string;
  startUnixNano?: Int64;
  durationNano?: Int64;
  statusCode?: Int64;
  statusMessage?: string | null;
  attributes?: Record<string, string>;
}

export interface LogLike {
  id?: string;
  timeUnixNano?: Int64;
  severityNumber?: Int64;
  body?: string | null;
  spanId?: string | null;
  attributes?: Record<string, string>;
}

export type CrumbTone = "exception" | "error" | "warn" | "info";

export interface Breadcrumb {
  /** Exact Unix nanoseconds (TOBS-139): crumbs a few hundred nanoseconds apart must still order correctly. */
  atNanos: bigint;
  source: "browser" | "server";
  kind: string;
  message: string;
  tone: CrumbTone;
  /** This is the occurrence itself (highlighted on the timeline). */
  current: boolean;
}

// Browser events reach the store as OTLP logs carrying the capture kind (sink.ts); map that kind to the timeline's.
const BROWSER_KIND: Record<string, { kind: string; tone: CrumbTone }> = {
  server: { kind: "fetch", tone: "error" },
  client: { kind: "fetch", tone: "warn" },
  network: { kind: "fetch", tone: "error" },
  timeout: { kind: "fetch", tone: "error" },
  console: { kind: "console", tone: "error" },
  script: { kind: "exception", tone: "exception" },
  unhandled: { kind: "exception", tone: "exception" },
};

function logTone(severity: number): CrumbTone {
  if (severity >= 17) return "error";
  if (severity >= 13) return "warn";
  return "info";
}

function logLevel(severity: number): string {
  if (severity >= 21) return "fatal";
  if (severity >= 17) return "error";
  if (severity >= 13) return "warn";
  if (severity >= 9) return "info";
  return "debug";
}

function fromLog(l: LogLike, occurrenceSpanId: string | null): Breadcrumb {
  const attrs = l.attributes ?? {};
  const browserKind = attrs["client.kind"];
  const at = nanos(l.timeUnixNano);
  const body = l.body ?? "";
  if (browserKind !== undefined) {
    const mapped = BROWSER_KIND[browserKind] ?? { kind: browserKind, tone: logTone(int64(l.severityNumber)) };
    const url = attrs["url.full"];
    const status = attrs["http.response.status_code"];
    const detail = mapped.kind === "fetch" && url ? `${url}${status ? ` -> ${status}` : ""}` : "";
    return {
      atNanos: at,
      source: "browser",
      kind: mapped.kind,
      message: detail && !body.includes(url) ? `${body} ${detail}`.trim() : body,
      tone: mapped.tone,
      current: false,
    };
  }
  // The type as the Issue names it (TOBS-120): the log exporter stores only the short name.
  const exType = canonicalExceptionType(attrs["exception.type"], attrs["exception.stacktrace"]);
  const isException = exType !== undefined;
  const sev = int64(l.severityNumber);
  return {
    atNanos: at,
    source: "server",
    kind: isException ? "exception" : `log.${logLevel(sev)}`,
    message: isException ? `${exType}: ${attrs["exception.message"] ?? body}` : body,
    tone: isException ? "exception" : logTone(sev),
    current: occurrenceSpanId !== null && isException && l.spanId === occurrenceSpanId,
  };
}

function fromSpan(s: SpanLike, occurrenceSpanId: string | null): Breadcrumb {
  const attrs = s.attributes ?? {};
  const error = int64(s.statusCode) === 2;
  const exType = canonicalExceptionType(attrs["exception.type"], attrs["exception.stacktrace"]);
  const ms = int64(s.durationNano) / 1_000_000;
  const dur = ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${ms.toFixed(1)} ms`;
  return {
    atNanos: nanos(s.startUnixNano),
    source: "server",
    kind: exType ? "exception" : error ? "span.error" : "span",
    message: exType
      ? `${exType}${attrs["exception.message"] ? `: ${attrs["exception.message"]}` : ""} in ${s.name}`
      : `${s.name} · ${dur}${error && s.statusMessage ? ` · ${s.statusMessage}` : ""}`,
    tone: exType ? "exception" : error ? "error" : "info",
    current: occurrenceSpanId !== null && s.spanId === occurrenceSpanId,
  };
}

export interface BreadcrumbInput {
  /** Spans on the occurrence's trace. */
  spans?: readonly SpanLike[];
  /** Logs on the occurrence's trace. */
  traceLogs?: readonly LogLike[];
  /** Logs carrying the occurrence's session id (browser events and server logs stamped with it). */
  sessionLogs?: readonly LogLike[];
  /** When the occurrence happened (Unix nanos). Events more than `afterMs` later are cut. */
  occurrenceNanos: Nanos;
  /** The occurrence's span, when it is a span, so its row is marked as the error itself. */
  occurrenceSpanId?: string | null;
  /** Most rows to keep, nearest the occurrence. Default 40. */
  limit?: number;
  /** Keep events up to this long after the occurrence (the failed response lands just after it). Default 5000. */
  afterMs?: number;
}

/**
 * One timeline of what led up to an occurrence, built ONLY from telemetry already captured: the spans and logs on
 * its trace and the logs stamped with its session id. Logs that arrive by both routes appear once. Oldest first,
 * trimmed to the `limit` events nearest the occurrence.
 */
export function buildBreadcrumbs(input: BreadcrumbInput): Breadcrumb[] {
  const occSpan = input.occurrenceSpanId ?? null;
  const cutoff = nanos(input.occurrenceNanos) + BigInt(Math.trunc(input.afterMs ?? 5000)) * 1_000_000n;
  const limit = input.limit ?? 40;

  const crumbs: Breadcrumb[] = [];
  for (const s of input.spans ?? []) crumbs.push(fromSpan(s, occSpan));
  const seen = new Set<string>();
  for (const l of [...(input.traceLogs ?? []), ...(input.sessionLogs ?? [])]) {
    if (l.id) {
      if (seen.has(l.id)) continue;
      seen.add(l.id);
    }
    crumbs.push(fromLog(l, occSpan));
  }

  const kept = crumbs.filter((c) => c.atNanos > 0n && c.atNanos <= cutoff).sort((a, b) => compareNanos(a.atNanos, b.atNanos));
  return kept.slice(Math.max(0, kept.length - limit));
}

/** An offset from the timeline origin as `mm:ss.s` (negative offsets get a leading minus). */
export function crumbOffset(atNanos: Nanos, originNanos: Nanos): string {
  const totalMs = nanosBetween(originNanos, atNanos) / 1_000_000;
  const sign = totalMs < 0 ? "-" : "";
  const abs = Math.abs(totalMs);
  const mins = Math.floor(abs / 60_000);
  const secs = (abs - mins * 60_000) / 1000;
  return `${sign}${String(mins).padStart(2, "0")}:${secs.toFixed(1).padStart(4, "0")}`;
}
