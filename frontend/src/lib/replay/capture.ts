// What the replay recorder captures besides the DOM (TOBS-64), and how it keeps that masked.
//
// - Network: method, status, path, duration and the trace id. Never bodies, headers or query strings. Under strict
//   masking every path segment is masked too (TOBS-108). A data: URL keeps only its media type, and any other URL that
//   is not http(s) only its scheme and origin (TOBS-109).
// - Console: level plus the arguments, rendered to text, scrubbed of secret-shaped values and truncated.
//
// The hooks take their target (the fetch holder, the console) and an emit callback as parameters, so the
// capture rules are unit tested without a browser or a live rrweb recorder.

/** Custom-event tags the replay event list reads (see events.ts). */
export const CONSOLE_TAG = "tamp.console";
export const NETWORK_TAG = "tamp.network";

// ----- network -----

export interface NetworkRecord {
  method: string;
  /** Same-origin: the path only. Cross-origin: origin + path. Never a query string or fragment. Under strict, each
   *  path segment masked. Not http(s): `data:` plus the media type, or the scheme plus the origin (see scrubUrl). */
  url: string;
  /** HTTP status; 0 when the request never got a response. */
  status: number;
  durationMs: number;
  traceId?: string;
}

/** Every character of a path masked except the `/` separators. The shape of the route survives (how deep, how long
 *  each segment is), the names and ids in it do not. */
export function maskPath(path: string): string {
  return path.replace(/[^/]/g, "*");
}

/** Strip a URL to what is safe to keep: no query, no fragment, no credentials, and no origin when same-origin.
 *  `maskSegments` (strict masking): the path's segments masked too. A URL that is not http(s) keeps only what kind of
 *  thing it is, at every level (nonHttpUrl). */
export function scrubUrl(url: string, origin: string, maskSegments = false): string {
  try {
    const u = new URL(url, origin);
    if (u.protocol !== "http:" && u.protocol !== "https:") return nonHttpUrl(u);
    const path = maskSegments ? maskPath(u.pathname) : u.pathname;
    return u.origin === origin ? path : `${u.origin}${path}`;
  } catch {
    return "(invalid url)";
  }
}

// A data: URL's media type: type/subtype, before its parameters or its payload.
const DATA_MEDIA_TYPE = /^([\w.+-]+\/[\w.+-]+)\s*[;,]/;

/** A URL that is not http(s), reduced to what it is, never what it holds (TOBS-109): a data: URL to its scheme and
 *  media type (`data:image/png`), since everything after that is the payload itself; any other to its scheme plus its
 *  origin where it has one (`blob:https://app.example`, `wss://push.example`) or its scheme alone (`about:`, `file:`). */
function nonHttpUrl(u: URL): string {
  if (u.protocol === "data:") {
    const type = DATA_MEDIA_TYPE.exec(u.pathname)?.[1];
    return type ? `data:${type.toLowerCase()}` : "data:";
  }
  if (u.origin === "null") return u.protocol;
  return u.protocol === "blob:" ? `blob:${u.origin}` : u.origin;
}

// The telemetry relays themselves: recording them would record the recorder.
const UNRECORDED = ["/ingest/replay", "/ingest/client"];

/** Whether a request is recorded as a network row. Never the same-origin telemetry relays, and never a URL under
 *  one of `unrecorded` (origin and path prefix, resolved against `origin`): a recorder that ships to another
 *  origin lists its own endpoints there, or each flush would record itself and keep the next flush busy. */
export function shouldRecord(url: string, origin: string, unrecorded: readonly string[] = []): boolean {
  try {
    const u = new URL(url, origin);
    if (u.origin === origin && UNRECORDED.some((p) => u.pathname.startsWith(p))) return false;
    return !unrecorded.some((x) => {
      try {
        const v = new URL(x, origin);
        return u.origin === v.origin && u.pathname.startsWith(v.pathname);
      } catch {
        return false;
      }
    });
  } catch {
    return true;
  }
}

/** Only our own API gets a minted traceparent: adding headers cross-origin can break CORS preflights. */
export function shouldPropagate(url: string, origin: string): boolean {
  try {
    const u = new URL(url, origin);
    return u.origin === origin && u.pathname.startsWith("/api/");
  } catch {
    return false;
  }
}

function hex(bytes: Uint8Array): string {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** A fresh W3C traceparent (sampled). The browser mints the trace id, so the network row knows which server
 *  trace it started. `random` is injectable for tests. */
export function mintTraceparent(random: (n: number) => Uint8Array = (n) => crypto.getRandomValues(new Uint8Array(n))): {
  header: string;
  traceId: string;
} {
  let traceId = hex(random(16));
  let spanId = hex(random(8));
  // All-zero ids are invalid per the spec.
  if (/^0+$/.test(traceId)) traceId = "0".repeat(31) + "1";
  if (/^0+$/.test(spanId)) spanId = "0".repeat(15) + "1";
  return { header: `00-${traceId}-${spanId}-01`, traceId };
}

const TRACEPARENT = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;

export interface FetchHolder {
  fetch: typeof fetch;
}

export interface FetchHookOptions {
  origin: string;
  /** What relative URLs resolve against (the page URL); defaults to the origin. */
  base?: string;
  now?: () => number;
  mint?: () => { header: string; traceId: string };
  /** URLs never recorded (see shouldRecord), e.g. the recorder's own cross-origin ingest endpoints. */
  unrecorded?: readonly string[];
  /** Mask each path segment of the recorded URL (strict masking). */
  maskPaths?: boolean;
}

/** Wrap holder.fetch so each request is recorded once it settles. Returns the unhook function. */
export function hookFetch(holder: FetchHolder, emit: (r: NetworkRecord) => void, opts: FetchHookOptions): () => void {
  const original = holder.fetch;
  const now = opts.now ?? (() => performance.now());
  const mint = opts.mint ?? (() => mintTraceparent());

  const wrapped = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const target = input instanceof Request ? input : new URL(String(input), opts.base ?? opts.origin);
    const req = new Request(target, init);
    if (!shouldRecord(req.url, opts.origin, opts.unrecorded)) return original(req);

    let traceId = req.headers.get("traceparent")?.match(TRACEPARENT)?.[1]?.toLowerCase();
    if (!traceId && shouldPropagate(req.url, opts.origin)) {
      const tp = mint();
      req.headers.set("traceparent", tp.header);
      traceId = tp.traceId;
    }
    const base = { method: req.method.toUpperCase(), url: scrubUrl(req.url, opts.origin, opts.maskPaths), traceId };
    const started = now();
    try {
      const res = await original(req);
      safeEmit(emit, { ...base, status: res.status, durationMs: Math.max(0, now() - started) });
      return res;
    } catch (e) {
      safeEmit(emit, { ...base, status: 0, durationMs: Math.max(0, now() - started) });
      throw e;
    }
  };
  holder.fetch = wrapped as typeof fetch;
  return () => {
    if (holder.fetch === wrapped) holder.fetch = original;
  };
}

function safeEmit<T>(emit: (r: T) => void, r: T): void {
  try {
    emit(r);
  } catch {
    // Recording must never break the request it observed.
  }
}

// ----- console -----

export const CONSOLE_LEVELS = ["log", "info", "warn", "error", "debug"] as const;
export type ConsoleLevel = (typeof CONSOLE_LEVELS)[number];

/** Longest single argument and whole message kept. */
export const MAX_ARG = 200;
export const MAX_MESSAGE = 500;

// A key whose value is a secret: password, secret, token, api key, authorization, or a session cookie. Any prefix
// is allowed (accessToken, refresh_token, clientSecret, x-api-key, JSESSIONID, PHPSESSID, connect.sid), but the
// key must END in one of these, so tokenCount, max_tokens or secretary are left alone.
const SECRET_KEY = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`;
// An auth scheme kept in front of a masked credential, so "Basic" vs "Bearer" survives.
const AUTH_SCHEME = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i;

// key = value, key: value, "key":"value" (JSON.stringify output) and 'key': 'value'. The key may be quoted, the
// value may be double quoted (escapes allowed), single quoted, or bare (an auth scheme plus one credential).
const SECRET_ASSIGNMENT = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${SECRET_KEY})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi",
);

function maskAssignment(
  _m: string,
  q: string,
  key: string,
  sep: string,
  dq: string | undefined,
  sq: string | undefined,
  scheme: string | undefined,
): string {
  const head = `${q}${key}${q}${sep}`;
  if (dq !== undefined) return `${head}"${dq.match(AUTH_SCHEME)?.[0] ?? ""}[masked]"`;
  if (sq !== undefined) return `${head}'${sq.match(AUTH_SCHEME)?.[0] ?? ""}[masked]'`;
  return `${head}${scheme ?? ""}[masked]`;
}

// Secret-shaped values masked out of console text, in the same spirit as masked inputs: the shape of the message
// survives, the value does not. These run after the key/value secrets, so they cannot split a value first.
const SCRUBS: [RegExp, string][] = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"],
];

export function scrubText(s: string): string {
  let out = s.replace(SECRET_ASSIGNMENT, maskAssignment);
  for (const [re, rep] of SCRUBS) out = out.replace(re, rep);
  return out;
}

function clip(s: string, max: number): string {
  return s.length > max ? s.slice(0, max - 1) + "…" : s;
}

function argText(a: unknown): string {
  if (typeof a === "string") return a;
  if (a instanceof Error) return a.message || a.name;
  if (a === undefined) return "undefined";
  if (typeof a === "function") return "[function]";
  try {
    return JSON.stringify(a) ?? String(a);
  } catch {
    return String(a);
  }
}

/** Render console arguments to one scrubbed, truncated line. */
export function consoleMessage(args: unknown[]): string {
  return clip(args.map((a) => clip(scrubText(argText(a)), MAX_ARG)).join(" "), MAX_MESSAGE);
}

export type ConsoleTarget = Record<ConsoleLevel, (...args: unknown[]) => void>;

/** Wrap the console's level methods so each call is recorded, then passed through unchanged. Returns the unhook. */
export function hookConsole(target: ConsoleTarget, emit: (level: ConsoleLevel, message: string) => void): () => void {
  const originals = new Map<ConsoleLevel, (...args: unknown[]) => void>();
  let inside = false;
  for (const level of CONSOLE_LEVELS) {
    const original = target[level];
    if (typeof original !== "function") continue;
    originals.set(level, original);
    target[level] = (...args: unknown[]) => {
      // Guard re-entry: if recording itself logs, do not record that.
      if (!inside) {
        inside = true;
        try {
          emit(level, consoleMessage(args));
        } catch {
          // Recording must never break logging.
        } finally {
          inside = false;
        }
      }
      original.apply(target, args);
    };
  }
  return () => {
    for (const [level, original] of originals) target[level] = original;
  };
}
