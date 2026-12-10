import { record } from "rrweb";
import { captureAttributes, type CaptureContext } from "./session-attributes";
import { CONSOLE_TAG, NETWORK_TAG, scrubUrl, hookConsole, hookFetch, type ConsoleTarget, type FetchHolder } from "./capture";
import {
  consoleText,
  createEventMasker,
  DEFAULT_MASKING_LEVEL,
  maskingOptions,
  resolveMaskingLevel,
  type MaskingLevel,
} from "./masking";
import { byteLength, ingestDeadline, REPLAY_KEEPALIVE_BUDGET_BYTES } from "../ingestBudget";

// Client-side session recording (ADR 0010): rrweb captures the DOM as a structured event log, batched into
// bursty chunks shipped to the session front door over the session's life (ADR 0010 section 2). Masking is
// client-side at record time (section 5, TOBS-107): before recording starts, the recorder asks the front door for
// the project's masking floor and records at the stricter of that and the level it was asked for (masking.ts), and
// it states the level it actually applied on every chunk. Consent and smart-capture (ADR 0011) are a separate
// concern and intentionally not here yet.

const ingestUrl = (import.meta.env.VITE_API_BASE ?? "") + "/ingest/replay";
const FLUSH_MS = 5000;

// Delivery (TOBS-125). Each timer tick seals what was captured since the last one into a chunk; chunks are sent one
// at a time, oldest first, so they arrive in capture order. A chunk the front door could not take right now (a
// network failure, 408, 429, 5xx) stays at the head of the backlog and is retried after a capped exponential backoff
// with jitter, or after Retry-After when that is longer. A chunk it refused for good (any other 4xx) is dropped and
// counted, except 403, which stops recording (below). While delivery fails the backlog is capped: when it is full
// the oldest chunk is dropped and counted, so a long outage costs the start of the outage, not the tab's memory.
/** The most chunks kept waiting for delivery: two minutes of capture at one chunk per tick. */
export const MAX_PENDING_CHUNKS = 24;
/** The first retry waits up to this long; each further failure doubles it, up to RETRY_MAX_MS. */
export const RETRY_BASE_MS = 1000;
export const RETRY_MAX_MS = 60000;

// Deadlines (TOBS-222). Every send carries a deadline scaled to its body (ingestBudget.ts), not the app fetch patch's
// flat 15 s, under which a large chunk on a slow link timed out on every attempt and was sent again from scratch. A send
// past its deadline is a retry like any other, with the same backoff, but a chunk that runs out of time
// MAX_CHUNK_TIMEOUTS times is dropped and counted: the deadline already allows for the slowest link worth serving, so
// a chunk that keeps missing it is too big for this link, and sending it again only spends the link the next chunks need.
/** Times one chunk may run past its deadline before it is given up on. */
export const MAX_CHUNK_TIMEOUTS = 3;

// Surviving navigation (TOBS-220). A plain fetch still in flight when the page navigates away is aborted by the browser,
// so the chunk is lost and its retry never runs. A keepalive fetch outlives the page, but browsers cap the bodies of all
// keepalive requests a page has in flight at 64 KiB combined (the error relay's last batch shares that allowance), and
// a request over the cap is refused outright. So every send goes keepalive whenever its body fits what is left of the
// recorder's share, and plain otherwise. sendBeacon has the same cap and cannot set the project key header, so it is
// not used. Some engines refuse a keepalive request that needs a CORS preflight (an embedder posting to another
// origin): a keepalive send that fails at the network level is retried plain, and once a plain retry gets through the
// regular sends stay plain for the session, so such a browser delivers exactly as before (only the hide flush keeps
// trying keepalive, which is its only chance).
/** The recorder's share of the page's keepalive allowance, in bytes of request body; the rest is left to the error relay. */
export const KEEPALIVE_BUDGET_BYTES = REPLAY_KEEPALIVE_BUDGET_BYTES;

/** One event as it appears in the chunk's events array (an unserializable value becomes null, as in an array). */
function serialize(event: unknown): string {
  return JSON.stringify(event) ?? "null";
}

type Delivery =
  | { kind: "sent" }
  | { kind: "dropped" }
  | { kind: "refused" }
  | { kind: "retry"; afterMs: number; timedOut?: boolean };

/** What to do with a chunk, given the front door's answer to it. */
function delivery(res: Response | undefined): Delivery {
  // No response object at all (a stubbed fetch) counts as delivered: there is nothing to retry on.
  const status = res?.status ?? 202;
  if (status >= 200 && status < 300) return { kind: "sent" };
  if (status === 403) return { kind: "refused" };
  if (status === 408 || status === 429 || status >= 500) return { kind: "retry", afterMs: retryAfterMs(res) };
  return { kind: "dropped" };
}

/** Retry-After as milliseconds (delta-seconds or an HTTP date), or 0 when absent or unreadable. */
function retryAfterMs(res: Response | undefined): number {
  const raw = res?.headers?.get("Retry-After")?.trim();
  if (!raw) return 0;
  if (/^\d+$/.test(raw)) return Number(raw) * 1000;
  const at = Date.parse(raw);
  return Number.isNaN(at) ? 0 : Math.max(0, at - Date.now());
}

/** The wait before the next retry after `failures` consecutive failures: exponential, capped, with jitter over its upper half so
 *  recorders that failed together do not retry together. Retry-After wins when longer, up to the same cap. */
function backoffMs(failures: number, retryAfter = 0): number {
  const ceiling = Math.min(RETRY_MAX_MS, RETRY_BASE_MS * 2 ** Math.min(failures - 1, 30));
  const jittered = ceiling / 2 + Math.random() * (ceiling / 2);
  return Math.max(jittered, Math.min(retryAfter, RETRY_MAX_MS));
}

const META_EVENT = 4;

// rrweb Meta events carry the page href including its query string; scrub it like network rows (TOBS-82), and
// under strict mask its path segments (TOBS-108).
function scrubMeta(event: unknown, maskSegments: boolean): unknown {
  const e = event as { type?: number; data?: { href?: unknown } };
  if (e?.type === META_EVENT && typeof e.data?.href === "string") {
    return { ...e, data: { ...e.data, href: scrubUrl(e.data.href, location.origin, maskSegments) } };
  }
  return event;
}

export interface Recording {
  sessionId: string;
  stop: () => void;
  /** Settles once the project's masking floor is known: the level recording started at, or null when the recording
   *  was stopped before it could start. Nothing is recorded before this settles. */
  ready: Promise<MaskingLevel | null>;
  /** Chunks given up on (TOBS-125): refused by the front door with a 4xx other than 403, pushed out of a full
   *  backlog while delivery was failing, or past their deadline MAX_CHUNK_TIMEOUTS times (TOBS-222). Zero when every captured chunk was delivered or is still waiting. */
  readonly droppedChunks: number;
}

/** What an embedder (the Blazor connector, TOBS-22) overrides; the SPA uses the defaults. */
export interface RecorderOptions {
  /** The session id to record under. Default: a fresh UUID. The Blazor connector keeps one per tab. */
  sessionId?: string;
  /** Where chunks are posted. Default: the SPA's own API, `${VITE_API_BASE}/ingest/replay`. */
  ingestUrl?: string;
  /** Where the project's masking floor is read. Default: `${ingestUrl}/policy`. */
  policyUrl?: string;
  /** Extra URLs never recorded as network rows (the embedder's other telemetry endpoints). */
  unrecorded?: readonly string[];
  /** The masking level asked for (default "default"). A minimum, never a ceiling: the project's floor raises it. */
  maskingLevel?: MaskingLevel;
}

// The active session id, shared so the client error sink can stamp tamp.session.id on captured errors and tie
// them to this replay (ADR 0010 section 4).
let activeSessionId: string | null = null;
export function currentSessionId(): string | null {
  return activeSessionId;
}

/// Start recording the current page as one session. The project key comes from runtime config so one build
/// reports to the right project. `context` is what the caller knows about where this runs (service, environment,
/// version); the recorder adds what it did itself (masking, identity mode, viewport). Returns the session id
/// (the correlation key) at once and a stop handle; rrweb itself starts once the masking floor is known (`ready`).
export function startRecording(
  projectKey: string,
  context: Pick<CaptureContext, "serviceName" | "environment" | "version"> = {},
  options: RecorderOptions = {},
): Recording {
  const sessionId = options.sessionId ?? crypto.randomUUID();
  const url = options.ingestUrl ?? ingestUrl;
  const policyUrl = options.policyUrl ?? `${url}/policy`;
  activeSessionId = sessionId;
  // Events captured since the last tick, then sealed chunks waiting for delivery (oldest first, excluding the one
  // in flight).
  let buffer: unknown[] = [];
  let pending: unknown[][] = [];
  let sending = false;
  let failures = 0;
  let retryTimer: number | null = null;
  let droppedChunks = 0;
  // How often each chunk has run past its deadline (TOBS-222). Keyed by the chunk itself: a retried chunk goes back
  // into the backlog as the same array.
  const timeouts = new WeakMap<unknown[], number>();
  // Bytes of keepalive request bodies this recorder has in flight, against KEEPALIVE_BUDGET_BYTES.
  let keepaliveBytes = 0;
  // The last keepalive send failed at the network level; and, once a plain send then got through, keepalive is taken as
  // refused here and the regular sends stay plain.
  let keepaliveFailed = false;
  let keepaliveRefused = false;
  let attributes: Record<string, string> = {};
  let maskPaths = false;
  let stopped = false;
  let teardown: (() => void) | null = null;

  /** The chunk body for `events` given already serialized, one JSON string per event: the envelope, then the array. */
  function chunkBody(serialized: readonly string[]): string {
    const envelope = JSON.stringify({
      sessionId,
      startUrl: scrubUrl(location.href, location.origin, maskPaths),
      userAgent: navigator.userAgent,
      attributes,
    });
    return `${envelope.slice(0, -1)},"events":[${serialized.join(",")}]}`;
  }

  function fitsKeepalive(bytes: number): boolean {
    return keepaliveBytes + bytes <= KEEPALIVE_BUDGET_BYTES;
  }

  /** Post one chunk body: keepalive when asked and it fits the recorder's share of the allowance, so it survives the
   *  page navigating away mid-upload; plain otherwise. Bounded by a deadline scaled to the body. Never throws: a
   *  network failure, an abort or a missed deadline is a retry. */
  async function send(body: string, bytes = byteLength(body), preferKeepalive = true): Promise<Delivery> {
    const keepalive = preferKeepalive && fitsKeepalive(bytes);
    if (keepalive) keepaliveBytes += bytes;
    const deadline = ingestDeadline(bytes);
    try {
      const res = await fetch(url, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": projectKey },
        body,
        keepalive,
        signal: deadline.signal,
      });
      if (keepalive) keepaliveFailed = false;
      else if (keepaliveFailed) keepaliveRefused = true;
      return delivery(res);
    } catch {
      // A missed deadline says the link is slow, not that this engine refuses keepalive.
      if (deadline.expired()) return { kind: "retry", afterMs: 0, timedOut: true };
      if (keepalive) keepaliveFailed = true;
      return { kind: "retry", afterMs: 0 }; // network failure, or the browser aborted it
    } finally {
      deadline.clear();
      if (keepalive) keepaliveBytes -= bytes;
    }
  }

  function encode(events: unknown[]): string {
    return chunkBody(events.map(serialize));
  }

  /** Seal the captured events into a chunk and trim the backlog to its cap, dropping the oldest. */
  function seal(): void {
    if (buffer.length > 0) {
      pending.push(buffer);
      buffer = [];
    }
    while (pending.length > MAX_PENDING_CHUNKS) {
      pending.shift();
      droppedChunks += 1;
    }
  }

  function cancelRetry(): void {
    if (retryTimer !== null) window.clearTimeout(retryTimer);
    retryTimer = null;
  }

  /** Act on the front door's answer to one chunk. False when delivery has to pause: a retry is waiting, or recording
   *  stopped. */
  function settle(events: unknown[], outcome: Delivery): boolean {
    if (outcome.kind === "sent") {
      failures = 0;
      return true;
    }
    if (outcome.kind === "dropped") {
      droppedChunks += 1;
      return true;
    }
    if (outcome.kind === "refused") {
      // 403: the project's posture refuses this masking level (it was raised after recording began). Every later
      // chunk would be refused too, so stop recording rather than keep capturing what cannot be stored.
      halt();
      return false;
    }
    if (teardown === null) return false; // stopped meanwhile: nothing is left to retry it
    const missed = outcome.timedOut ? (timeouts.get(events) ?? 0) + 1 : 0;
    if (missed >= MAX_CHUNK_TIMEOUTS) {
      // Out of time too often: give it up, but still back off before the next chunk, since the link is struggling.
      timeouts.delete(events);
      droppedChunks += 1;
    } else {
      if (missed > 0) timeouts.set(events, missed);
      pending.unshift(events);
    }
    seal();
    failures += 1;
    if (retryTimer === null) {
      retryTimer = window.setTimeout(() => {
        retryTimer = null;
        void pump();
      }, backoffMs(failures, outcome.afterMs));
    }
    return false;
  }

  /** Deliver the backlog in order, one chunk at a time, until it is empty or a send has to wait for a retry. */
  async function pump(): Promise<void> {
    seal();
    if (sending || retryTimer !== null) return;
    sending = true;
    try {
      while (pending.length > 0 && teardown !== null && retryTimer === null) {
        const events = pending.shift()!;
        const body = encode(events);
        if (!settle(events, await send(body, byteLength(body), !keepaliveFailed && !keepaliveRefused))) return;
      }
    } finally {
      sending = false;
    }
  }

  /**
   * The page was hidden, and may be about to go away (TOBS-220): send the backlog now, keepalive, rather than at the
   * next tick, which may never come. Oldest first, for as much as fits the recorder's keepalive share; a chunk too big
   * for what is left is split at an event boundary. What still does not fit stays in the backlog: the pump delivers it
   * if the page lives on (a tab switch), and it is lost if the page unloads, which only an unusually large burst in
   * the last seconds (a big DOM change) can cause. It is never skipped over, so a replay ends early rather than with a
   * hole in it. Answers are handled as usual: a page that lives on retries what failed.
   */
  function flushOnHide(): void {
    if (teardown === null) return;
    seal();
    while (pending.length > 0) {
      const events = pending[0];
      const serialized = events.map(serialize);
      // The largest prefix whose body fits: the envelope plus each event and its separating comma.
      let bytes = byteLength(chunkBody([]));
      let take = 0;
      while (take < serialized.length) {
        const next = bytes + byteLength(serialized[take]) + (take > 0 ? 1 : 0);
        if (!fitsKeepalive(next)) break;
        bytes = next;
        take += 1;
      }
      if (take === 0) return;
      const part = take === events.length ? events : events.slice(0, take);
      if (take === events.length) pending.shift();
      else pending[0] = events.slice(take);
      void send(chunkBody(serialized.slice(0, take)), bytes)
        .then((outcome) => settle(part, outcome))
        .catch(() => {});
      if (take < events.length) return;
    }
  }

  /** The last send, on stop: everything captured and not yet delivered (except a chunk already in flight), in one
   *  request, keepalive when it fits. Best effort: nothing is left to retry it. */
  function flushFinal(): void {
    seal();
    const events = pending.flat();
    pending = [];
    if (events.length === 0) return;
    const body = encode(events);
    void send(body, byteLength(body), !keepaliveRefused).catch(() => {});
  }

  function halt(): void {
    teardown?.();
    teardown = null;
    buffer = [];
    pending = [];
  }

  function begin(level: MaskingLevel): void {
    // Stated once, sent with every chunk: the front door keeps the first claim, so a lost first chunk loses nothing.
    attributes = captureAttributes({
      ...context,
      maskingLevel: level,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight,
    });

    // Strict masks page and network paths segment by segment; the other levels keep the path.
    maskPaths = level === "strict";
    const mask = createEventMasker(level);
    const stopRecord = record({
      emit(event) {
        buffer.push(mask(scrubMeta(event, maskPaths)));
      },
      ...maskingOptions(level),
    });

    // Console and network breadcrumbs as rrweb custom events (TOBS-64): masked and bounded by capture.ts, and
    // unhooked on stop so nothing is recorded outside a session.
    const unhooks = [
      hookFetch(globalThis as unknown as FetchHolder, (r) => record.addCustomEvent(NETWORK_TAG, r), {
        origin: location.origin,
        base: location.href,
        unrecorded: [url, ...(options.unrecorded ?? [])],
        maskPaths,
      }),
      hookConsole(console as unknown as ConsoleTarget, (lvl, message) =>
        record.addCustomEvent(CONSOLE_TAG, { level: lvl, message: consoleText(message, level) }),
      ),
    ];

    const timer = window.setInterval(() => void pump(), FLUSH_MS);
    // pagehide fires on every way out (navigation, close, bfcache); visibilitychange to hidden comes first on most,
    // and is the only signal a mobile browser reliably gives before discarding a backgrounded tab.
    const doc = globalThis.document as Document | undefined;
    const onPageHide = () => flushOnHide();
    const onVisibility = () => {
      if (doc?.visibilityState === "hidden") flushOnHide();
    };
    window.addEventListener("pagehide", onPageHide);
    doc?.addEventListener("visibilitychange", onVisibility);

    teardown = () => {
      window.clearInterval(timer);
      cancelRetry();
      window.removeEventListener("pagehide", onPageHide);
      doc?.removeEventListener("visibilitychange", onVisibility);
      for (const unhook of unhooks) unhook();
      stopRecord?.();
    };
  }

  const ready = resolveMaskingLevel(options.maskingLevel ?? DEFAULT_MASKING_LEVEL, policyUrl, projectKey).then((level) => {
    if (stopped) return null;
    begin(level);
    return level;
  });

  return {
    sessionId,
    ready,
    get droppedChunks() {
      return droppedChunks;
    },
    stop() {
      stopped = true;
      teardown?.();
      teardown = null;
      flushFinal();
      if (activeSessionId === sessionId) activeSessionId = null;
    },
  };
}
