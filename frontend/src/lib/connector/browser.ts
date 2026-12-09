// The browser half of an embedded connector (TOBS-22): one call starts session replay (the observer's own rrweb
// recorder, ADR 0010), browser error capture, and the session-id correlation (ADR 0010 section 4), all posting to
// a tamp-observer session front door. Framework neutral: the Blazor entry (blazor.ts) is a thin initializer over it.
import { startRecording, type Recording } from "../replay/recorder";
import { DEFAULT_MASKING_LEVEL, parseMaskingLevel, type MaskingLevel } from "../replay/masking";
import { installErrorCapture, type ErrorCapture, type ListenerTarget, type ReportedError } from "./errors";
import { resolveSessionId, writeSessionCookie, type SessionStore } from "./session";

/** What the host passes in. The Blazor connector renders this from its options. */
export interface BrowserConfig {
  /** The project key the front door authenticates (tamp.project.key). Required. */
  projectKey: string;
  /** Base URL of the tamp-observer API serving /ingest/replay and /ingest/client: absolute, or a same-origin path
   *  such as "/observer" behind a reverse proxy. Required (an empty string means this origin's root). */
  endpoint: string;
  /** The service the browser's errors are filed under (service.name), if the project already has it, and that its
   *  replay sessions state. Optional: the relay has a default. */
  serviceName?: string | null;
  environment?: string | null;
  version?: string | null;
  /** Record a session replay. Default true. */
  replay?: boolean;
  /** The replay masking level asked for: "strict", "default" or "inputs" (masking.ts). Default "default". The
   *  project's floor raises it before recording starts; an unknown value is treated as strict. */
  maskingLevel?: MaskingLevel;
  /** Capture browser errors. Default true. */
  errors?: boolean;
}

interface State {
  sessionId: string | null;
  recording: Recording | null;
  /** The masking level in force: the one the recorder resolved (the project's floor applied), or the configured one
   *  when replay is off. Null until the recorder has resolved it. Error capture masks by it (TOBS-109). */
  maskingLevel: MaskingLevel | null;
  errors: ErrorCapture | null;
  unlisten: (() => void) | null;
}

// Kept on globalThis under a registry symbol, not in module scope: the same bundle can be evaluated twice in one
// page (the Blazor JS initializer, then an explicit import under another URL), and both copies must share one
// session rather than start two.
const STATE = Symbol.for("tamp.observer.browser");

function state(): State {
  const g = globalThis as unknown as Record<symbol, State | undefined>;
  return (g[STATE] ??= { sessionId: null, recording: null, maskingLevel: null, errors: null, unlisten: null });
}

/** The config, checked: null when it is not usable (no project key, or no endpoint string). */
export function normalizeConfig(config: unknown): BrowserConfig | null {
  if (!config || typeof config !== "object") return null;
  const c = config as Record<string, unknown>;
  const projectKey = typeof c.projectKey === "string" ? c.projectKey.trim() : "";
  if (!projectKey || typeof c.endpoint !== "string") return null;
  const text = (v: unknown) => (typeof v === "string" && v.trim() ? v.trim() : null);
  return {
    projectKey,
    endpoint: c.endpoint.trim().replace(/\/+$/, ""),
    serviceName: text(c.serviceName),
    environment: text(c.environment),
    version: text(c.version),
    replay: c.replay !== false,
    errors: c.errors !== false,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: c.maskingLevel === undefined || c.maskingLevel === null ? DEFAULT_MASKING_LEVEL : (parseMaskingLevel(c.maskingLevel) ?? "strict"),
  };
}

function sessionStore(): SessionStore | null {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}

/**
 * Start capture for this page. Idempotent: a second call (another initializer, a component's interop call) returns
 * the running session's id and changes nothing. Returns null, doing nothing, when the config is not usable.
 */
export function start(config: unknown): string | null {
  const s = state();
  if (s.sessionId) return s.sessionId;
  const cfg = normalizeConfig(config);
  if (!cfg) return null;

  const sessionId = resolveSessionId(sessionStore());
  const secure = location.protocol === "https:";
  // The cookie is per site, not per tab: re-assert it whenever this tab becomes the active one, so a request from
  // the tab the user is looking at carries that tab's session.
  writeSessionCookie(document, sessionId, secure);
  const reassert = () => {
    if (document.visibilityState !== "hidden") writeSessionCookie(document, sessionId, secure);
  };
  document.addEventListener("visibilitychange", reassert);
  window.addEventListener("focus", reassert);

  const replayUrl = `${cfg.endpoint}/ingest/replay`;
  const clientUrl = `${cfg.endpoint}/ingest/client`;
  s.sessionId = sessionId;
  // With replay on, the level is what the recorder resolves (no second policy request); until then error capture
  // treats it as strict. With replay off nothing asks the floor, so the configured level stands.
  s.maskingLevel = cfg.replay ? null : (cfg.maskingLevel ?? DEFAULT_MASKING_LEVEL);
  s.unlisten = () => {
    document.removeEventListener("visibilitychange", reassert);
    window.removeEventListener("focus", reassert);
  };
  if (cfg.errors) {
    s.errors = installErrorCapture({
      target: window as unknown as ListenerTarget,
      doc: document as unknown as ListenerTarget & { visibilityState: string },
      ingestUrl: clientUrl,
      projectKey: cfg.projectKey,
      sessionId: () => state().sessionId,
      origin: location.origin,
      userAgent: navigator.userAgent,
      serviceName: cfg.serviceName,
      serviceVersion: cfg.version,
      environment: cfg.environment,
      maskingLevel: () => state().maskingLevel,
    });
  }
  if (cfg.replay) {
    s.recording = startRecording(
      cfg.projectKey,
      { serviceName: cfg.serviceName, environment: cfg.environment, version: cfg.version },
      { sessionId, ingestUrl: replayUrl, unrecorded: [clientUrl], maskingLevel: cfg.maskingLevel },
    );
    const recording = s.recording;
    recording.ready.then(
      (level) => {
        if (level && state().recording === recording) state().maskingLevel = level;
      },
      () => {}, // Recording failed to start: the level stays unknown, so error paths stay masked.
    );
  }
  return sessionId;
}

/** Stop capture: unhook everything and flush what is queued. The tab keeps its session id for the next start. */
export function stop(): void {
  const s = state();
  s.recording?.stop();
  s.errors?.stop();
  s.unlisten?.();
  s.recording = null;
  s.maskingLevel = null;
  s.errors = null;
  s.unlisten = null;
  s.sessionId = null;
}

/** The running session's id, or null when capture is not running. */
export function sessionId(): string | null {
  return state().sessionId;
}

/** Report an error the host caught itself (e.g. a .NET exception in WebAssembly). Ignored when not running or
 *  when error capture is off. */
export function reportError(error: ReportedError): void {
  if (!error || typeof error.message !== "string") return;
  state().errors?.report(error);
}
