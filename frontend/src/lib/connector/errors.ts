// Browser error capture for an embedded connector (TOBS-22): uncaught script errors, failed resource loads and
// unhandled promise rejections, plus errors the host reports itself (the Blazor connector forwards .NET exceptions
// from WebAssembly here). Batched to the session front door's client relay (POST /ingest/client) in the wire shape
// the observer SPA's own sink uses, stamped with the session id so each error links to its replay, and with the
// host app's service, version and environment so the errors land under the app rather than the observer (TOBS-104).
// Only a .NET exception the host forwards carries a type (its full type name, sent as exception.type so it groups like
// the same exception on the server). Script errors and rejections send none: JavaScript error names are too coarse to
// group by, so those group by their normalized message, exactly as before.
//
// Messages and stacks go through the replay capture's scrubbing (secret-shaped values, emails, long numbers,
// query strings) and are bounded, because this runs inside someone else's application. An error's URL loses its query
// string and fragment at every level, and under strict masking its path segments too, exactly as the replay masks
// paths (TOBS-109): the level is the one the replay recorder resolved, read when a batch is sent.
//
// The batch sent as the page is hidden goes keepalive, and the browser refuses a keepalive request outright once the
// page's keepalive bodies in flight pass 64 KiB, of which the replay recorder takes 48 KiB (TOBS-222). So that batch
// is cut to the encoded bytes that fit the relay's share, oldest first; the rest stays queued, sent with the next
// regular flush if the page lives on and lost if it unloads (the queue lives in memory only). Every post carries a
// deadline scaled to its body: the host page's fetch has no default timeout to bound it.
import type { ClientEventPayload } from "../sink";
import { scrubText, scrubUrl } from "../replay/capture";
import type { MaskingLevel } from "../replay/masking";
import { byteLength, fitBatch, ingestDeadline, RELAY_KEEPALIVE_BUDGET_BYTES } from "../ingestBudget";

export const ERROR_FLUSH_MS = 5000;
export const MAX_BATCH = 25;
export const MAX_QUEUE = 100;
export const MAX_MESSAGE = 1000;
export const MAX_STACK = 8000;
/** Longest error type sent. Generous: a generic .NET type's full name carries its assembly-qualified arguments, which
 *  the relay strips to the open generic name before applying its own, shorter cap. */
export const MAX_TYPE = 2048;

/** One error as the host or a browser hook reports it, before scrubbing. */
export interface ReportedError {
  /** "script", "unhandled", "dotnet", ...; becomes the client.kind attribute. Default "script". */
  kind?: string;
  /** "warn" or "error" (the default). */
  level?: string;
  message: string;
  stack?: string | null;
  url?: string | null;
  /** A .NET exception's full type name (the Blazor connector's WebAssembly forwarding). Becomes exception.type, which
   *  Issues group by. Never set for a JavaScript error, whose name is too coarse to group by. */
  type?: string | null;
}

function clip(s: string, max: number): string {
  return s.length > max ? s.slice(0, max - 1) + "…" : s;
}

function describe(value: unknown): string {
  if (value instanceof Error) return value.message || value.name;
  if (typeof value === "string") return value;
  if (value === undefined) return "undefined";
  try {
    return JSON.stringify(value) ?? String(value);
  } catch {
    return String(value);
  }
}

/** The wire event for one error: scrubbed, bounded, timestamped. */
export function toClientEvent(e: ReportedError, origin: string, now: number): ClientEventPayload {
  const event: ClientEventPayload = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: clip(scrubText(e.message || "Unknown error"), MAX_MESSAGE),
    atUnixMs: now,
  };
  if (e.stack) event.stack = clip(scrubText(e.stack), MAX_STACK);
  if (e.url) event.url = scrubUrl(e.url, origin);
  const type = typeof e.type === "string" ? e.type.trim() : "";
  if (type && type.length <= MAX_TYPE) event.exceptionType = type;
  return event;
}

/** The parts of an `error` event read here (an ErrorEvent, or a plain Event whose target is a failed element). */
export interface ErrorEventLike {
  message?: string;
  filename?: string;
  error?: unknown;
  target?: unknown;
}

/** An `error` event as a reported error, or null for one not worth sending (no message and no error). */
export function fromErrorEvent(e: ErrorEventLike, globalTarget: unknown): ReportedError | null {
  // A resource that failed to load raises a non-bubbling error event whose target is the element.
  const el = e.target as { src?: unknown; href?: unknown; tagName?: unknown } | null | undefined;
  if (el && el !== globalTarget) {
    const src = typeof el.src === "string" && el.src ? el.src : typeof el.href === "string" && el.href ? el.href : null;
    if (src) {
      const tag = typeof el.tagName === "string" ? el.tagName.toLowerCase() : "resource";
      return { kind: "script", message: `Failed to load ${tag}`, url: src };
    }
  }
  if (e.error === undefined && !e.message) return null;
  const err = e.error;
  return {
    kind: "script",
    message: err instanceof Error ? describe(err) : e.message || describe(err),
    stack: err instanceof Error ? (err.stack ?? null) : null,
    url: e.filename || null,
  };
}

/** An unhandled rejection's reason as a reported error. */
export function fromRejection(reason: unknown): ReportedError {
  return { kind: "unhandled", message: describe(reason), stack: reason instanceof Error ? (reason.stack ?? null) : null };
}

/** Where listeners are added: the window for errors, the document for visibility. */
export interface ListenerTarget {
  addEventListener(type: string, listener: (e: never) => void, capture?: boolean): void;
  removeEventListener(type: string, listener: (e: never) => void, capture?: boolean): void;
}

export interface ErrorCaptureOptions {
  /** The window: `error`, `unhandledrejection` and `pagehide` are hooked here. */
  target: ListenerTarget;
  /** The document, for a flush when the page is hidden. Optional. */
  doc?: ListenerTarget & { visibilityState?: string };
  ingestUrl: string;
  projectKey: string;
  sessionId: () => string | null;
  origin: string;
  userAgent: string;
  /** The host app's identity, stated on every batch (service.name, service.version, deployment.environment). Each is
   *  optional: the relay files a batch without one under its own defaults. */
  serviceName?: string | null;
  serviceVersion?: string | null;
  environment?: string | null;
  /** The masking level the replay records at (the stricter of the one asked for and the project's floor), read when
   *  each batch is sent. Under strict an error URL's path segments are masked, as the replay masks paths. Null while
   *  the level is not yet known: masked as strict, failing closed like the recorder. Absent: paths are kept. */
  maskingLevel?: () => MaskingLevel | null;
  /** Default: the global fetch at send time (so the replay recorder's hook and its exclusions apply). */
  send?: (url: string, init: RequestInit) => Promise<unknown>;
  now?: () => number;
  setInterval?: (fn: () => void, ms: number) => unknown;
  clearInterval?: (handle: unknown) => void;
}

export interface ErrorCapture {
  /** Queue one error (scrubbed now, sent on the next flush). */
  report(e: ReportedError): void;
  /** Send up to one batch now. A failed send requeues it (bounded) and is never itself reported. */
  flush(keepalive?: boolean): Promise<void>;
  /** Number of queued events. */
  pending(): number;
  /** Unhook everything; queued events are flushed once, best effort. */
  stop(): void;
}

/** A queued error: its wire event, plus its URL with the path masked, for a batch sent under strict. */
interface Queued {
  event: ClientEventPayload;
  maskedUrl?: string;
}

export function installErrorCapture(opts: ErrorCaptureOptions): ErrorCapture {
  const now = opts.now ?? (() => Date.now());
  const send = opts.send ?? ((url: string, init: RequestInit) => globalThis.fetch(url, init));
  let queue: Queued[] = [];
  let stopped = false;
  // Bytes of keepalive batches in flight, against RELAY_KEEPALIVE_BUDGET_BYTES (hidden, then pagehide, can send two).
  let keepaliveBytes = 0;
  // Only the stated values: an absent one is left out of the body rather than sent as null.
  const identity: Record<string, string> = {};
  if (opts.serviceName) identity.serviceName = opts.serviceName;
  if (opts.serviceVersion) identity.serviceVersion = opts.serviceVersion;
  if (opts.environment) identity.deploymentEnvironment = opts.environment;

  function report(e: ReportedError): void {
    if (stopped) return;
    try {
      const event = toClientEvent(e, opts.origin, now());
      // Both forms are taken now, while the URL is at hand; which one is sent is decided per batch.
      queue.push(event.url && e.url ? { event, maskedUrl: scrubUrl(e.url, opts.origin, true) } : { event });
    } catch {
      return; // Capturing must never throw into the page.
    }
    if (queue.length > MAX_QUEUE) queue = queue.slice(-MAX_QUEUE);
    if (queue.length >= MAX_BATCH) void flush();
  }

  async function flush(keepalive = false): Promise<void> {
    if (queue.length === 0) return;
    const maskPaths = opts.maskingLevel ? (opts.maskingLevel() ?? "strict") === "strict" : false;
    const wire = (q: Queued) => (maskPaths && q.maskedUrl !== undefined ? { ...q.event, url: q.maskedUrl } : q.event);
    const envelope = { sessionId: opts.sessionId(), userAgent: opts.userAgent, ...identity };
    const candidates = queue.slice(0, MAX_BATCH).map(wire);
    const fitted = keepalive
      ? fitBatch(envelope, candidates, MAX_BATCH, RELAY_KEEPALIVE_BUDGET_BYTES - keepaliveBytes)
      : undefined;
    if (fitted?.take === 0) return; // not even the oldest fits what is left: it waits for a regular flush
    const batch = queue.slice(0, fitted?.take ?? MAX_BATCH);
    queue = queue.slice(batch.length);
    const body = fitted?.body ?? JSON.stringify({ ...envelope, events: candidates });
    const bytes = fitted?.bytes ?? byteLength(body);
    const deadline = ingestDeadline(bytes);
    if (keepalive) keepaliveBytes += bytes;
    try {
      await send(opts.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": opts.projectKey },
        body,
        keepalive,
        signal: deadline.signal,
      });
    } catch {
      // Network blip: requeue for the next flush. Never report this failure (it would feed itself).
      queue = batch.concat(queue).slice(0, MAX_QUEUE);
    } finally {
      deadline.clear();
      if (keepalive) keepaliveBytes -= bytes;
    }
  }

  const onError = (e: ErrorEventLike) => {
    const r = fromErrorEvent(e, opts.target);
    if (r) report(r);
  };
  const onRejection = (e: { reason?: unknown }) => report(fromRejection(e.reason));
  const onHide = () => void flush(true);
  const onVisibility = () => {
    if (opts.doc?.visibilityState === "hidden") void flush(true);
  };

  opts.target.addEventListener("error", onError, true); // capture phase: resource errors do not bubble
  opts.target.addEventListener("unhandledrejection", onRejection);
  opts.target.addEventListener("pagehide", onHide);
  opts.doc?.addEventListener("visibilitychange", onVisibility);
  const setTimer = opts.setInterval ?? ((fn: () => void, ms: number) => globalThis.setInterval(fn, ms));
  const clearTimer = opts.clearInterval ?? ((h: unknown) => globalThis.clearInterval(h as ReturnType<typeof setInterval>));
  const timer = setTimer(() => void flush(), ERROR_FLUSH_MS);

  return {
    report,
    flush,
    pending: () => queue.length,
    stop() {
      if (stopped) return;
      stopped = true;
      clearTimer(timer);
      opts.target.removeEventListener("error", onError, true);
      opts.target.removeEventListener("unhandledrejection", onRejection);
      opts.target.removeEventListener("pagehide", onHide);
      opts.doc?.removeEventListener("visibilitychange", onVisibility);
      void flush(true);
    },
  };
}
