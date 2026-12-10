// What the app's own telemetry uploads may spend (TOBS-222): time per request, and bytes of the page's keepalive
// allowance. Shared by the replay recorder, the SPA's error sink and the embedded connector's error capture, so the
// three cannot disagree about a budget they share. No runtime dependencies: the connector bundle imports it too.

// ----- deadlines -----
//
// A telemetry upload carries its own deadline, scaled to its body, instead of the fetch patch's flat 15 s default
// (observability.ts leaves the app's own ingest requests alone, so a sender's deadline is never replaced). A flat
// default fits an API call, not a replay chunk: a full DOM snapshot can be a megabyte, and on a slow uplink it timed
// out every time and was sent again from scratch. The deadline is the floor plus the time the body takes at the slowest
// uplink still worth serving, capped so a request that cannot finish does not hold the sender's queue for minutes.

/** Every upload gets at least this long: the fetch patch's default, enough for a small body on any link that works. */
export const INGEST_TIMEOUT_FLOOR_MS = 15_000;
/** No upload waits longer than this, whatever its size. */
export const INGEST_TIMEOUT_CEILING_MS = 120_000;
/** The slowest uplink a deadline allows for (128 kbit/s): each such second of body adds a second to the deadline. */
export const INGEST_MIN_BYTES_PER_SECOND = 16 * 1024;

/** The deadline for an upload of `bytes` of body: the floor, plus a second per INGEST_MIN_BYTES_PER_SECOND, capped. */
export function ingestTimeoutMs(bytes: number): number {
  const scaled = INGEST_TIMEOUT_FLOOR_MS + Math.ceil((Math.max(0, bytes) * 1000) / INGEST_MIN_BYTES_PER_SECOND);
  return Math.min(INGEST_TIMEOUT_CEILING_MS, scaled);
}

/** One upload's deadline: pass `signal` to fetch, call `clear` when it settles, and ask `expired` whether a failure was
 *  the deadline rather than the network. A controller and a timer, not AbortSignal.timeout, so the sender can tell its
 *  own deadline from any other abort and the timer is released as soon as the request settles. */
export interface IngestDeadline {
  signal: AbortSignal;
  expired: () => boolean;
  clear: () => void;
}

export function ingestDeadline(bytes: number): IngestDeadline {
  const controller = new AbortController();
  let expired = false;
  const handle = globalThis.setTimeout(() => {
    expired = true;
    controller.abort(new DOMException("The upload deadline passed", "TimeoutError"));
  }, ingestTimeoutMs(bytes));
  return {
    signal: controller.signal,
    expired: () => expired,
    clear: () => globalThis.clearTimeout(handle),
  };
}

// ----- the keepalive allowance -----
//
// Browsers cap the bodies of all keepalive requests a page has in flight at 64 KiB combined, and refuse a request
// over the cap outright (the whole request, not the part that does not fit). The replay recorder takes 48 KiB of it
// (TOBS-220); the error relay's batches on the way out get the rest.

/** The page's whole keepalive allowance, in bytes of request body. */
export const KEEPALIVE_ALLOWANCE_BYTES = 64 * 1024;
/** The replay recorder's share. */
export const REPLAY_KEEPALIVE_BUDGET_BYTES = 48 * 1024;
/** The error relay's share: what the recorder leaves. */
export const RELAY_KEEPALIVE_BUDGET_BYTES = KEEPALIVE_ALLOWANCE_BYTES - REPLAY_KEEPALIVE_BUDGET_BYTES;

const utf8 = new TextEncoder();

/** A string's size on the wire, in UTF-8 bytes (what the keepalive cap counts), not UTF-16 code units. */
export function byteLength(s: string): number {
  return utf8.encode(s).length;
}

/** A relay batch: how many of the queued events it takes, its body, and that body's size in bytes. */
export interface FittedBatch {
  take: number;
  body: string;
  bytes: number;
}

/**
 * The request body for the longest prefix of `events` (at most `maxEvents`) whose encoded size is at most `maxBytes`:
 * `envelope` as a JSON object with an `events` array added last. Oldest first, never skipping one: an event too big for
 * what is left ends the batch there. `take` is 0 when not even the first event fits.
 */
export function fitBatch(envelope: Record<string, unknown>, events: readonly unknown[], maxEvents: number, maxBytes: number): FittedBatch {
  const head = JSON.stringify(envelope).slice(0, -1);
  const open = `${head}${head.length > 1 ? "," : ""}"events":[`;
  const parts: string[] = [];
  let bytes = byteLength(open) + byteLength("]}");
  for (const event of events) {
    if (parts.length >= maxEvents) break;
    const part = JSON.stringify(event) ?? "null";
    const next = bytes + byteLength(part) + (parts.length > 0 ? 1 : 0);
    if (next > maxBytes) break;
    parts.push(part);
    bytes = next;
  }
  return { take: parts.length, body: `${open}${parts.join(",")}]}`, bytes };
}

/** Clip `s` to at most `max` characters, the last one an ellipsis, so a clipped value says that it was clipped. */
export function clip(s: string, max: number): string {
  return s.length > max ? s.slice(0, max - 1) + "…" : s;
}
