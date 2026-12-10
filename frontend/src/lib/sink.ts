import { errors, type AppError, type ErrorKind } from "./stores/errors.svelte";
import { loadConfig } from "./config";
import { currentSessionId } from "./replay/recorder";
import { scrubUrl } from "./replay/capture";
import { isOwnIngest } from "./observability";
import { byteLength, clip, fitBatch, ingestDeadline, RELAY_KEEPALIVE_BUDGET_BYTES } from "./ingestBudget";

// The backend sink: forwards captured errors to tamp-observer itself via the /ingest/client relay, so the
// platform observes its own frontend and the errors correlate to session replay (tamp.session.id) and the
// server side. Transport lives here, not in the error store. Batches to keep it cheap; flushes on a timer and
// on page hide. Failures are swallowed (never re-captured) so the sink can't feed itself.

const INGEST_URL = (import.meta.env.VITE_API_BASE ?? "") + "/ingest/client";
const FLUSH_MS = 5000;
const MAX_BATCH = 25;
const MAX_QUEUE = 100;

// Size (TOBS-222). The batch sent as the page is hidden goes keepalive, so it can outlive the page, and the browser
// refuses a keepalive request outright once the page's keepalive bodies in flight pass 64 KiB. The replay recorder
// takes 48 KiB of that, so a hide-time batch is cut to the encoded bytes that fit the relay's 16 KiB share
// (RELAY_KEEPALIVE_BUDGET_BYTES, less any hide-time batch of ours still in flight), oldest first. What does not fit
// stays in the queue: sent with the next regular flush if the page lives on (a tab switch), lost if it unloads, since
// the queue lives in memory only. To make a lost tail rare, every event leaves with its message and stack clipped,
// so a long stack cannot take a batch's whole share on its own. The in-app error list keeps them in full.
/** Longest message sent, in characters (the last one an ellipsis when clipped). */
export const MAX_MESSAGE = 1000;
/** Longest stack sent, in characters: about forty frames of a minified bundle. */
export const MAX_STACK = 4000;

export interface ClientEventPayload {
  kind: string;
  level: string;
  message: string;
  url?: string;
  status?: number;
  stack?: string;
  /** A .NET exception's full type name, sent as exception.type so it groups like a server exception (TOBS-104).
   *  Only the Blazor connector's WebAssembly forwarding sets it. A JavaScript error never carries one: JS error
   *  names are too coarse to group by (nearly everything is a TypeError or an Error), so JS errors group by their
   *  normalized message instead. */
  exceptionType?: string;
  atUnixMs: number;
}

let projectKey = "";
let queue: ClientEventPayload[] = [];
let timer: number | null = null;
// Bumped by every install and every stop (TOBS-224): an install that finds it changed after loading config was
// stopped or superseded while it waited, and must not wire anything.
let generation = 0;

// Severity per captured kind. The server maps level "warn" to severityNumber 13 / WARN and anything
// else to 17 / ERROR, so this is the only thing that decides how a client event shows up in the
// observability data.
//
// `console` is the odd one out and the reason this map exists: only console.error is patched
// (observability.ts patchConsole), so a "console" event is app code choosing to log, not a failure
// the app suffered. Reporting it at the same severity as an unhandled exception or a 5xx makes
// developer log noise indistinguishable from a real fault (exactly what this product exists to
// avoid) and left the server's WARN path unreachable.
//
// Typed as an exhaustive Record<ErrorKind, …> deliberately: adding a kind to ErrorKind without
// choosing a level here is a compile error, so this cannot quietly collapse back into a conditional
// that returns the same value either way (tamp-observer#14).
const LEVEL_BY_KIND: Record<ErrorKind, "warn" | "error"> = {
  console: "warn",
  network: "error",
  timeout: "error",
  server: "error",
  client: "error",
  render: "error",
  script: "error",
  unhandled: "error",
};

/**
 * The wire shape for one captured error. Exported so the kind-to-level mapping can be tested
 * directly: tamp-observer#14 was a bug in exactly this function that no test could have caught,
 * because the frontend had no test runner at all.
 */
export function toPayload(e: AppError): ClientEventPayload {
  return {
    kind: e.kind,
    level: LEVEL_BY_KIND[e.kind],
    message: clip(e.message, MAX_MESSAGE),
    // Scrubbed before it leaves (TOBS-110): no query string or fragment, which can carry search terms or OIDC
    // parameters; a same-origin URL becomes its path, a cross-origin one keeps its origin. The in-app error list
    // keeps the full URL. Paths stay readable: they are the observer's own routes, needed to debug it.
    url: e.url ? scrubUrl(e.url, location.origin) : undefined,
    status: e.status,
    stack: e.stack === undefined ? undefined : clip(e.stack, MAX_STACK),
    atUnixMs: Date.parse(e.at) || Date.now(),
  };
}

// Bytes of hide-time batches in flight, against RELAY_KEEPALIVE_BUDGET_BYTES (hidden, then pagehide, can send two).
let keepaliveBytes = 0;

/** Send up to one batch. A keepalive batch (the page is being hidden) is cut to what fits the relay's share of the
 *  keepalive allowance; when not even the oldest event fits, nothing is sent and the queue waits for a regular flush. */
async function flush(useKeepalive = false): Promise<void> {
  if (queue.length === 0 || !projectKey) return;
  const envelope = { sessionId: currentSessionId(), userAgent: navigator.userAgent };
  const fitted = useKeepalive
    ? fitBatch(envelope, queue, MAX_BATCH, RELAY_KEEPALIVE_BUDGET_BYTES - keepaliveBytes)
    : undefined;
  if (fitted?.take === 0) return;
  const batch = queue.slice(0, fitted?.take ?? MAX_BATCH);
  queue = queue.slice(batch.length);
  const body = fitted?.body ?? JSON.stringify({ ...envelope, events: batch });
  const bytes = fitted?.bytes ?? byteLength(body);
  // The fetch patch leaves the app's own telemetry to set its deadline (TOBS-222): one scaled to the body.
  const deadline = ingestDeadline(bytes);
  if (useKeepalive) keepaliveBytes += bytes;
  try {
    await fetch(INGEST_URL, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": projectKey },
      body,
      keepalive: useKeepalive,
      signal: deadline.signal,
    });
  } catch {
    // Network blip: requeue (bounded) for the next flush. Never report this failure (would feed the sink).
    queue = batch.concat(queue).slice(0, MAX_QUEUE);
  } finally {
    deadline.clear();
    if (useKeepalive) keepaliveBytes -= bytes;
  }
}

function enqueue(e: AppError): void {
  // Never forward our own relay/replay traffic failures: that would be a feedback loop.
  if (e.url && isOwnIngest(e.url)) return;
  queue.push(toPayload(e));
  if (queue.length > MAX_QUEUE) queue = queue.slice(-MAX_QUEUE);
  if (queue.length >= MAX_BATCH) void flush();
}

/** Wire the sink once config is known. No-op (sink stays unregistered) when no client project key is set. */
export async function installClientSink(): Promise<void> {
  const mine = ++generation;
  const cfg = await loadConfig();
  if (mine !== generation) return; // stopped, or installed again, while config was loading
  if (!cfg.clientProjectKey) return; // relay disabled for this deployment
  projectKey = cfg.clientProjectKey;

  errors.setSink(enqueue);
  // Drain the backlog: errors captured between installClientObservability() and now (this sink installs
  // asynchronously after fetching /config.json) would otherwise be toasted but never ingested. That window
  // routinely catches the earliest failures (e.g. a resource/script error during initial page load). Forward
  // them oldest-first so the backend sees them too.
  for (const e of [...errors.recent].reverse()) enqueue(e);
  void flush();
  if (timer !== null) window.clearInterval(timer); // a repeat install replaces the timer rather than adding one
  timer = window.setInterval(() => void flush(), FLUSH_MS);
  // Flush on the way out so the last errors are not lost.
  window.addEventListener("pagehide", onPageHide);
  document.addEventListener("visibilitychange", onVisibilityChange);
}

// Named so stopClientSink can remove them (TOBS-223): a stopped sink must not flush on hide, and installing again
// must not add a second pair. addEventListener ignores a listener already registered, so a repeat install without a
// stop still leaves one pair.
function onPageHide(): void {
  void flush(true);
}

function onVisibilityChange(): void {
  if (document.visibilityState === "hidden") void flush(true);
}

/** Stop the sink (used only in teardown/tests): no timer, no hide-time flush, nothing forwarded. */
export function stopClientSink(): void {
  generation++;
  if (timer !== null) window.clearInterval(timer);
  timer = null;
  window.removeEventListener("pagehide", onPageHide);
  document.removeEventListener("visibilitychange", onVisibilityChange);
  errors.setSink(null);
}
