// Session metadata presentation (README 7.4 header + session list, TOBS-30). Reads only what the session's
// metadata actually carries; anything the capture did not stamp is reported as unknown rather than guessed.
import type { RrEvent } from "./events";

/** Metadata attribute keys the capture may stamp on a session. */
export const Attr = {
  Masking: "tamp.masking.level",
  Identity: "tamp.identity.mode",
  Environment: "deployment.environment",
  Version: "service.version",
  User: "enduser.id",
  Viewport: "browser.viewport",
} as const;

export type Attributes = Record<string, string> | null | undefined;

export interface PrivacyPill {
  /** Text after the "Masking: " / "Identity: " prefix. */
  value: string;
  known: boolean;
  title: string;
}

/** The masking level pill (ADR 0010 section 5): masking is applied in the browser and is irreversible. */
export function maskingPill(attrs: Attributes): PrivacyPill {
  const raw = attrs?.[Attr.Masking]?.trim().toLowerCase();
  switch (raw) {
    case "strict":
      return {
        value: "strict · text and images obfuscated at capture",
        known: true,
        title: "Text and images were obfuscated in the browser before upload and cannot be recovered.",
      };
    case "default":
      return {
        value: "default · inputs and PII masked at capture",
        known: true,
        title: "Inputs and pattern-matched PII were masked in the browser before upload and cannot be recovered.",
      };
    case "inputs":
      return {
        value: "inputs \u00b7 input values masked at capture",
        known: true,
        title: "Input values were masked in the browser before upload and cannot be recovered. Page text and images were not masked.",
      };
    case "none":
      return { value: "none", known: true, title: "The capture states that no masking was applied." };
    case undefined:
    case "":
      return {
        value: "not recorded",
        known: false,
        title: "This session's metadata does not record its masking level. Whatever masking ran happened in the browser and is irreversible.",
      };
    default:
      return { value: raw, known: true, title: "Masking was applied in the browser before upload and cannot be recovered." };
  }
}

/** The short masking summary for the player overlay, next to "reconstructed DOM, not video". */
export function maskingNote(attrs: Attributes): string {
  const raw = attrs?.[Attr.Masking]?.trim().toLowerCase();
  if (raw === "strict") return "strict masking: layout and interactions only";
  if (raw === "default") return "inputs and PII masked at capture";
  if (raw === "inputs") return "input values masked at capture";
  if (raw === "none") return "no masking applied";
  if (raw) return `${raw} masking`;
  return "masking level not recorded";
}

/** The identity-mode pill (ADR 0013 section 4: off / pseudonymous-hash / full, default off). */
export function identityPill(attrs: Attributes): PrivacyPill {
  const raw = attrs?.[Attr.Identity]?.trim().toLowerCase();
  switch (raw) {
    case "off":
      return { value: "off", known: true, title: "No user identity was captured; the session is linked by its opaque id only." };
    case "pseudonymous-hash":
    case "pseudonymous":
      return { value: "pseudonymous", known: true, title: "The user is identified by a one-way hash, not a readable id." };
    case "full":
      return { value: "full", known: true, title: "The user's identity was captured with this session." };
    case undefined:
    case "":
      return { value: "unknown", known: false, title: "This session's metadata does not record an identity mode." };
    default:
      return { value: raw, known: true, title: "Identity mode as recorded by the capture." };
  }
}

/** The user to show, only when identity capture was on and an id was stamped. */
export function sessionUser(attrs: Attributes): string | null {
  const mode = identityPill(attrs);
  if (!mode.known || mode.value === "off") return null;
  const u = attrs?.[Attr.User]?.trim();
  return u ? u : null;
}

/** "Chrome 129 on Windows", from a user-agent string. Best effort; "Unknown browser" when unrecognized. */
export function summarizeUserAgent(ua: string | null | undefined): string {
  if (!ua) return "Unknown browser";
  const pick = (re: RegExp) => ua.match(re)?.[1]?.split(".")[0];
  let browser: string | null = null;
  const edge = pick(/Edg(?:e|A|iOS)?\/([\d.]+)/);
  const opera = pick(/OPR\/([\d.]+)/);
  const firefox = pick(/(?:Firefox|FxiOS)\/([\d.]+)/);
  const chrome = pick(/(?:Chrome|CriOS)\/([\d.]+)/);
  const safari = /Safari\//.test(ua) ? pick(/Version\/([\d.]+)/) : undefined;
  if (edge) browser = `Edge ${edge}`;
  else if (opera) browser = `Opera ${opera}`;
  else if (firefox) browser = `Firefox ${firefox}`;
  else if (chrome) browser = `Chrome ${chrome}`;
  else if (safari) browser = `Safari ${safari}`;

  let os: string | null = null;
  if (/Windows/.test(ua)) os = "Windows";
  else if (/Android/.test(ua)) os = "Android";
  else if (/iPhone|iPad|iPod/.test(ua)) os = "iOS";
  else if (/CrOS/.test(ua)) os = "ChromeOS";
  else if (/Mac OS X|Macintosh/.test(ua)) os = "macOS";
  else if (/Linux/.test(ua)) os = "Linux";

  if (browser && os) return `${browser} on ${os}`;
  return browser ?? os ?? "Unknown browser";
}

/** The recorded viewport ("1920×1080") from the first rrweb meta event, else from the session's stated
 *  browser.viewport attribute, or null. */
export function viewportOf(events: RrEvent[] | null | undefined, attrs?: Attributes): string | null {
  const m = events?.find((e) => e.type === 4 && typeof e.data?.width === "number" && typeof e.data?.height === "number");
  if (m) return `${m.data.width}\u00d7${m.data.height}`;
  const v = attrs?.[Attr.Viewport]?.match(/^(\d+)x(\d+)$/);
  return v ? `${v[1]}\u00d7${v[2]}` : null;
}

/** m:ss for a duration in ms. */
export function fmtClock(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
}

/** Duration between two ISO timestamps, ms (0 when either is missing or out of order). */
export function spanMs(startIso: string | undefined, endIso: string | undefined): number {
  const a = startIso ? Date.parse(startIso) : NaN;
  const b = endIso ? Date.parse(endIso) : NaN;
  return Number.isFinite(a) && Number.isFinite(b) && b > a ? b - a : 0;
}

/**
 * A session's duration on the detail page, from its first to its last event (TOBS-147): the loaded events when there
 * are at least two, else the metadata. The list reads the metadata, which the API keeps in event time too, so a
 * session shows the same duration on both (it showed 0:00 in the list and 0:02 on the detail when the metadata was
 * the chunk's arrival time).
 */
export function sessionDurationMs(events: RrEvent[], startedAtUtc?: string, lastEventAtUtc?: string): number {
  const times = events.map((e) => e?.timestamp).filter((t): t is number => typeof t === "number" && Number.isFinite(t));
  if (times.length < 2) return spanMs(startedAtUtc, lastEventAtUtc);
  return Math.max(...times) - Math.min(...times);
}

/** The header's fact line: env, version, browser/OS, viewport, start URL, duration, event count. */
export function headerFacts(input: {
  attrs: Attributes;
  userAgent?: string | null;
  viewport?: string | null;
  startUrl?: string | null;
  durationMs?: number;
  eventCount?: number;
}): string[] {
  const facts: string[] = [];
  const env = input.attrs?.[Attr.Environment];
  const ver = input.attrs?.[Attr.Version];
  if (env) facts.push(env);
  if (ver) facts.push(ver);
  if (input.userAgent) facts.push(summarizeUserAgent(input.userAgent));
  if (input.viewport) facts.push(input.viewport);
  if (input.startUrl) facts.push(`started at ${input.startUrl}`);
  if (input.durationMs) facts.push(fmtClock(input.durationMs));
  if (typeof input.eventCount === "number") facts.push(`${input.eventCount.toLocaleString()} events`);
  return facts;
}

// ----- session list -----

export interface SessionListRow {
  sessionId: string;
  startUrl?: string | null;
  userAgent?: string | null;
  attributes?: Record<string, string> | null;
  issueCount?: number | string | null;
}

export interface SessionFilter {
  query: string;
  errorsOnly: boolean;
}

function issueCountOf(s: SessionListRow): number | null {
  if (s.issueCount == null) return null;
  const n = typeof s.issueCount === "string" ? Number(s.issueCount) : s.issueCount;
  return Number.isFinite(n) ? n : null;
}

/** Client-side filter over the loaded list: free text over id, start URL, browser and attribute values; and
 *  "with errors" (sessions whose Issue count is known and above zero). */
export function filterSessions<T extends SessionListRow>(rows: T[], f: SessionFilter): T[] {
  const q = f.query.trim().toLowerCase();
  return rows.filter((s) => {
    if (f.errorsOnly && !((issueCountOf(s) ?? 0) > 0)) return false;
    if (!q) return true;
    const hay = [s.sessionId, s.startUrl ?? "", s.userAgent ?? "", summarizeUserAgent(s.userAgent), ...Object.values(s.attributes ?? {})]
      .join(" ")
      .toLowerCase();
    return hay.includes(q);
  });
}

/** The error column: "2 issues", "1 issue", "none", or "unknown" when the read tier could not answer. */
export function issueCountLabel(s: SessionListRow): string {
  const n = issueCountOf(s);
  if (n == null) return "unknown";
  if (n === 0) return "none";
  return n === 1 ? "1 issue" : `${n} issues`;
}
