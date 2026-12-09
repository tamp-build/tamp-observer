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

// Client-side session recording (ADR 0010): rrweb captures the DOM as a structured event log, batched into
// bursty chunks shipped to the session front door over the session's life (ADR 0010 section 2). Masking is
// client-side at record time (section 5, TOBS-107): before recording starts, the recorder asks the front door for
// the project's masking floor and records at the stricter of that and the level it was asked for (masking.ts), and
// it states the level it actually applied on every chunk. Consent and smart-capture (ADR 0011) are a separate
// concern and intentionally not here yet.

const ingestUrl = (import.meta.env.VITE_API_BASE ?? "") + "/ingest/replay";
const FLUSH_MS = 5000;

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
/// reports to the right project. `context` is what the caller knows about where this runs (environment,
/// version); the recorder adds what it did itself (masking, identity mode, viewport). Returns the session id
/// (the correlation key) at once and a stop handle; rrweb itself starts once the masking floor is known (`ready`).
export function startRecording(
  projectKey: string,
  context: Pick<CaptureContext, "environment" | "version"> = {},
  options: RecorderOptions = {},
): Recording {
  const sessionId = options.sessionId ?? crypto.randomUUID();
  const url = options.ingestUrl ?? ingestUrl;
  const policyUrl = options.policyUrl ?? `${url}/policy`;
  activeSessionId = sessionId;
  let buffer: unknown[] = [];
  let attributes: Record<string, string> = {};
  let maskPaths = false;
  let stopped = false;
  let teardown: (() => void) | null = null;

  async function flush(useBeacon = false): Promise<void> {
    if (buffer.length === 0) return;
    const events = buffer;
    buffer = [];
    const body = JSON.stringify({
      sessionId,
      startUrl: scrubUrl(location.href, location.origin, maskPaths),
      userAgent: navigator.userAgent,
      attributes,
      events,
    });
    try {
      const res = await fetch(url, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": projectKey },
        body,
        keepalive: useBeacon,
      });
      // 403: the project's posture refuses this masking level (it was raised after recording began). Every later
      // chunk would be refused too, so stop recording rather than keep capturing what cannot be stored.
      if (res?.status === 403) halt();
    } catch {
      // Network blip: requeue so the next flush retries rather than dropping the chunk.
      buffer = events.concat(buffer);
    }
  }

  function halt(): void {
    teardown?.();
    teardown = null;
    buffer = [];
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

    const timer = window.setInterval(() => void flush(), FLUSH_MS);
    const onUnload = () => void flush(true);
    window.addEventListener("beforeunload", onUnload);

    teardown = () => {
      window.clearInterval(timer);
      window.removeEventListener("beforeunload", onUnload);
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
    stop() {
      stopped = true;
      teardown?.();
      teardown = null;
      void flush(true);
      if (activeSessionId === sessionId) activeSessionId = null;
    },
  };
}
