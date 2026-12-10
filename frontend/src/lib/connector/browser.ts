// The browser half of an embedded connector (TOBS-22): one call starts session replay (the observer's own rrweb
// recorder, ADR 0010), browser error capture, and the session-id correlation (ADR 0010 section 4), all posting to
// a tamp-observer session front door. Framework neutral: the Blazor entry (blazor.ts) is a thin initializer over it.
import { startRecording, type Recording, type RecordingState } from "../replay/recorder";
import { DEFAULT_MASKING_LEVEL, parseMaskingLevel, type MaskingLevel } from "../replay/masking";
import { installErrorCapture, type ErrorCapture, type ListenerTarget, type ReportedError } from "./errors";
import { resolveSessionId, writeSessionCookie, type SessionStore } from "./session";

/**
 * A request for the host's consent to transmit this session's replay (ADR 0011 section 4). The server has triggered the
 * session; nothing of it has been sent. The host asks however it likes (its own modal, its own copy) or answers by its
 * own policy, then calls exactly one of approve() or deny(); the first call wins. The connector never renders anything.
 */
export interface RecordingRequest {
  /** The session the server wants recorded. */
  readonly sessionId: string;
  /** Transmit: the buffered lead-up is sent first, then the session streams. */
  approve(): void;
  /** Do not transmit: recording stops and the buffer is discarded. */
  deny(): void;
}

/** The host's consent hook. */
export type RecordingRequestHandler = (request: RecordingRequest) => void;

/** How the host consents to replay transmission (ADR 0011 section 4). "callback" (the default) asks the host's
 *  handler, and with no handler registered nothing is ever sent; "preapproved" is the host's policy saying yes to every
 *  triggered session (internal apps where consent is given by employment or policy). */
export type ReplayConsent = "callback" | "preapproved";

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
  /** How the host consents to transmitting a triggered session's replay (ADR 0011). Default "callback". An unknown
   *  value is treated as "callback": consent is never assumed. */
  replayConsent?: ReplayConsent;
  /** The host's consent hook, when it is passed with the config (JavaScript hosts). It can also be registered, or
   *  replaced, at any time with onRecordingRequested(). Ignored under "preapproved". */
  onRecordingRequested?: RecordingRequestHandler | null;
}

interface State {
  sessionId: string | null;
  recording: Recording | null;
  /** The masking level in force: the one the recorder resolved (the project's floor applied), or the configured one
   *  when replay is off. Null until the recorder has resolved it. Error capture masks by it (TOBS-109). */
  maskingLevel: MaskingLevel | null;
  errors: ErrorCapture | null;
  unlisten: (() => void) | null;
  /** The host's consent hook, kept across stop and start: it belongs to the host, not to one session. */
  consentHandler: RecordingRequestHandler | null;
  /** A request the host has not answered yet, handed to a handler registered after it was made. */
  pendingRequest: RecordingRequest | null;
}

// Kept on globalThis under a registry symbol, not in module scope: the same bundle can be evaluated twice in one
// page (the Blazor JS initializer, then an explicit import under another URL), and both copies must share one
// session rather than start two.
const STATE = Symbol.for("tamp.observer.browser");

function state(): State {
  const g = globalThis as unknown as Record<symbol, State | undefined>;
  return (g[STATE] ??= {
    sessionId: null,
    recording: null,
    maskingLevel: null,
    errors: null,
    unlisten: null,
    consentHandler: null,
    pendingRequest: null,
  });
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
    // Only an explicit pre-approval skips the hook; anything else asks it.
    replayConsent: c.replayConsent === "preapproved" ? "preapproved" : "callback",
    onRecordingRequested: typeof c.onRecordingRequested === "function" ? (c.onRecordingRequested as RecordingRequestHandler) : null,
  };
}

/** Hand a request to the host's handler. A handler that throws has not approved: the request is denied. */
function deliver(handler: RecordingRequestHandler, request: RecordingRequest): void {
  try {
    handler(request);
  } catch {
    request.deny();
  }
}

/** The recorder's consent hook for this page: pre-approved by the host's policy, or a request to the host's handler
 *  that stays open until it answers (a handler registered later still receives it). */
function consentHook(cfg: BrowserConfig): (sessionId: string) => Promise<boolean> {
  return (sessionId) => {
    if (cfg.replayConsent === "preapproved") return Promise.resolve(true);
    return new Promise<boolean>((resolve) => {
      let answered = false;
      const answer = (granted: boolean) => {
        if (answered) return;
        answered = true;
        if (state().pendingRequest === request) state().pendingRequest = null;
        resolve(granted);
      };
      const request: RecordingRequest = Object.freeze({
        sessionId,
        approve: () => answer(true),
        deny: () => answer(false),
      });
      state().pendingRequest = request;
      const handler = state().consentHandler;
      if (handler) deliver(handler, request);
    });
  };
}

/**
 * Register the host's consent hook (ADR 0011 section 4), or clear it with null. Called whenever is convenient: before
 * start, after it (a Blazor host registers once its own UI is up), or to replace an earlier one. A request already
 * waiting for an answer is handed to the new handler at once. With no handler, a triggered session waits and nothing
 * is sent.
 */
export function onRecordingRequested(handler: RecordingRequestHandler | null): void {
  const s = state();
  s.consentHandler = typeof handler === "function" ? handler : null;
  if (s.consentHandler && s.pendingRequest) deliver(s.consentHandler, s.pendingRequest);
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
  if (cfg.onRecordingRequested) s.consentHandler = cfg.onRecordingRequested;
  if (cfg.replay) {
    // Buffered in memory and sent only once the server triggers the session and the host consents (ADR 0011).
    s.recording = startRecording(
      cfg.projectKey,
      { serviceName: cfg.serviceName, environment: cfg.environment, version: cfg.version },
      {
        sessionId,
        ingestUrl: replayUrl,
        unrecorded: [clientUrl],
        maskingLevel: cfg.maskingLevel,
        consent: consentHook(cfg),
      },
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
  // A request left unanswered belongs to the stopped recording; its answer no longer matters.
  s.pendingRequest = null;
}

/** Where the replay is (ADR 0011): "buffering" in memory, "requested" (waiting for the host's consent), "streaming",
 *  or "stopped"; null when replay is not running. */
export function replayState(): RecordingState | null {
  return state().recording?.state ?? null;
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
