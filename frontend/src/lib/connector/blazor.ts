// The Blazor connector's browser module (TOBS-22). Built by `npm run build:connector` into the
// Tamp.Observer.Connector.Blazor package as wwwroot/Tamp.Observer.Connector.Blazor.lib.module.js: that file name
// makes it a Blazor JS initializer, which Blazor loads and calls before it starts, in every render mode.
//
//   - Blazor Web App (Interactive Server, Interactive WebAssembly, Auto, static SSR): beforeWebStart.
//   - Standalone WebAssembly, and the legacy blazor.server.js / blazor.webassembly.js scripts: beforeStart.
//
// Both read the config the <TampObserverCapture /> component rendered into the page (a JSON script element) and
// start capture before Blazor opens its circuit or boots the runtime, so the session cookie is already set on the
// requests that follow. Where there is no prerendered config (standalone WebAssembly), the component starts capture
// through JS interop after its first render instead; start() is idempotent either way.
//
// The module also publishes `globalThis.TampObserver` for .NET interop: the WebAssembly logger forwards .NET
// exceptions through TampObserver.reportError, and the HttpClient handler reads TampObserver.sessionId. A host that asks
// its users for replay consent (ADR 0011) registers its handler with TampObserver.onRecordingRequested.
import { onRecordingRequested, replayState, reportError, sessionId, start, stop } from "./browser";

export { onRecordingRequested, replayState, reportError, sessionId, start, stop } from "./browser";
export type { RecordingRequest, RecordingRequestHandler } from "./browser";

/** The id of the JSON script element the component renders. */
export const CONFIG_ELEMENT_ID = "tamp-observer-config";

/** The rendered config, or null when the page has none (the connector is unconfigured) or it does not parse. */
export function readConfig(doc: Pick<Document, "getElementById">): unknown {
  const el = doc.getElementById(CONFIG_ELEMENT_ID);
  const text = el?.textContent?.trim();
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

/** Start capture from the rendered config, if there is one. Returns the session id, or null. */
export function autoStart(doc: Pick<Document, "getElementById"> = document): string | null {
  try {
    return start(readConfig(doc));
  } catch {
    return null; // Never break the host's startup.
  }
}

/** Blazor Web App initializer (blazor.web.js). */
export function beforeWebStart(): void {
  autoStart();
}

/** Standalone WebAssembly and legacy script initializer (blazor.webassembly.js, blazor.server.js). */
export function beforeStart(): void {
  autoStart();
}

/** The interop surface .NET calls by name. */
export interface TampObserverGlobal {
  start: typeof start;
  stop: typeof stop;
  sessionId: typeof sessionId;
  reportError: typeof reportError;
  onRecordingRequested: typeof onRecordingRequested;
  replayState: typeof replayState;
}

(globalThis as unknown as { TampObserver?: TampObserverGlobal }).TampObserver = {
  start,
  stop,
  sessionId,
  reportError,
  onRecordingRequested,
  replayState,
};
