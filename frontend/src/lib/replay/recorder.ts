import { record } from "rrweb";
import { captureAttributes, type CaptureContext } from "./session-attributes";
import { CONSOLE_TAG, NETWORK_TAG, scrubUrl, hookConsole, hookFetch, type ConsoleTarget, type FetchHolder } from "./capture";

// Client-side session recording (ADR 0010): rrweb captures the DOM as a structured event log, batched into
// bursty chunks shipped to the session front door over the session's life (ADR 0010 section 2). Masking is
// client-side at record time (section 5); this masks all inputs (the "inputs" level the session attributes
// state, see session-attributes.ts). Consent and
// smart-capture (ADR 0011) are a separate concern and intentionally not here yet.

const ingestUrl = (import.meta.env.VITE_API_BASE ?? "") + "/ingest/replay";
const FLUSH_MS = 5000;

const META_EVENT = 4;

// rrweb Meta events carry the page href including its query string; scrub it like network rows (TOBS-82).
function scrubMeta(event: unknown): unknown {
  const e = event as { type?: number; data?: { href?: unknown } };
  if (e?.type === META_EVENT && typeof e.data?.href === "string") {
    return { ...e, data: { ...e.data, href: scrubUrl(e.data.href, location.origin) } };
  }
  return event;
}

export interface Recording {
  sessionId: string;
  stop: () => void;
}

/** What an embedder (the Blazor connector, TOBS-22) overrides; the SPA uses the defaults. */
export interface RecorderOptions {
  /** The session id to record under. Default: a fresh UUID. The Blazor connector keeps one per tab. */
  sessionId?: string;
  /** Where chunks are posted. Default: the SPA's own API, `${VITE_API_BASE}/ingest/replay`. */
  ingestUrl?: string;
  /** Extra URLs never recorded as network rows (the embedder's other telemetry endpoints). */
  unrecorded?: readonly string[];
}

// The active session id, shared so the client error sink can stamp tamp.session.id on captured errors and tie
// them to this replay (ADR 0010 section 4).
let activeSessionId: string | null = null;
export function currentSessionId(): string | null {
  return activeSessionId;
}

/// Start recording the current page as one session. The project key comes from runtime config so one build
/// reports to the right project. `context` is what the caller knows about where this runs (environment,
/// version); the recorder adds what it did itself (masking, identity mode, viewport). Returns the session id
/// (the correlation key) and a stop handle.
export function startRecording(
  projectKey: string,
  context: Pick<CaptureContext, "environment" | "version"> = {},
  options: RecorderOptions = {},
): Recording {
  const sessionId = options.sessionId ?? crypto.randomUUID();
  const url = options.ingestUrl ?? ingestUrl;
  activeSessionId = sessionId;
  let buffer: unknown[] = [];
  // Stated once, sent with every chunk: the front door keeps the first claim, so a lost first chunk loses nothing.
  const attributes = captureAttributes({
    ...context,
    viewportWidth: window.innerWidth,
    viewportHeight: window.innerHeight,
  });

  async function flush(useBeacon = false): Promise<void> {
    if (buffer.length === 0) return;
    const events = buffer;
    buffer = [];
    const body = JSON.stringify({
      sessionId,
      startUrl: scrubUrl(location.href, location.origin),
      userAgent: navigator.userAgent,
      attributes,
      events,
    });
    try {
      await fetch(url, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": projectKey },
        body,
        keepalive: useBeacon,
      });
    } catch {
      // Network blip: requeue so the next flush retries rather than dropping the chunk.
      buffer = events.concat(buffer);
    }
  }

  const stopRecord = record({
    emit(event) {
      buffer.push(scrubMeta(event));
    },
    maskAllInputs: true,
  });

  // Console and network breadcrumbs as rrweb custom events (TOBS-64): masked and bounded by capture.ts, and
  // unhooked on stop so nothing is recorded outside a session.
  const unhooks = [
    hookFetch(globalThis as unknown as FetchHolder, (r) => record.addCustomEvent(NETWORK_TAG, r), {
      origin: location.origin,
      base: location.href,
      unrecorded: [url, ...(options.unrecorded ?? [])],
    }),
    hookConsole(console as unknown as ConsoleTarget, (level, message) => record.addCustomEvent(CONSOLE_TAG, { level, message })),
  ];

  const timer = window.setInterval(() => void flush(), FLUSH_MS);
  const onUnload = () => void flush(true);
  window.addEventListener("beforeunload", onUnload);

  return {
    sessionId,
    stop() {
      window.clearInterval(timer);
      window.removeEventListener("beforeunload", onUnload);
      for (const unhook of unhooks) unhook();
      stopRecord?.();
      void flush(true);
      activeSessionId = null;
    },
  };
}
