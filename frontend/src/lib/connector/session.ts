// The session id an embedded connector records under (ADR 0010 section 4): a client-minted opaque UUID, kept for
// the life of the browser tab, and carried to the server two ways so backend spans and logs can name the replay:
//
//   - a cookie (SESSION_COOKIE), which the browser attaches to every same-origin request, including a full page
//     load, a Blazor Server circuit's connection and a WebAssembly HttpClient call, with no code in the app;
//   - a header (SESSION_HEADER), set explicitly on calls that do not carry the cookie (cross-origin APIs).
//
// The server reads the header first, then the cookie (the ASP.NET Core connector's request enrichment).

/** The correlation header, the same one the observer SPA sends on its own API calls. */
export const SESSION_HEADER = "X-Tamp-Session-Id";
/** The cookie the server side reads when there is no header. */
export const SESSION_COOKIE = "tamp_session_id";
/** Where the tab's session id lives, so a full page load in the same tab continues the same session. */
export const SESSION_STORAGE_KEY = "tamp.observer.session";

// What the server accepts as a session id; anything else is replaced with a fresh one.
const VALID = /^[A-Za-z0-9._-]{8,128}$/;

export function isValidSessionId(value: unknown): value is string {
  return typeof value === "string" && VALID.test(value);
}

/** The minimal Storage surface used here (sessionStorage), so tests need no browser. */
export interface SessionStore {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

/**
 * The tab's session id: the stored one when it is valid, otherwise a freshly minted one, stored for the next page
 * load. Storage that is missing or throws (a sandboxed iframe, a locked-down profile) only costs continuity: the id
 * is minted per page load instead.
 */
export function resolveSessionId(store: SessionStore | null | undefined, mint: () => string = () => crypto.randomUUID()): string {
  try {
    const existing = store?.getItem(SESSION_STORAGE_KEY);
    if (isValidSessionId(existing)) return existing;
  } catch {
    // Storage unavailable: fall through to a fresh id.
  }
  const id = mint();
  try {
    store?.setItem(SESSION_STORAGE_KEY, id);
  } catch {
    // Not persisted; this page load still has its id.
  }
  return id;
}

/** The cookie string that carries `id`: a session cookie (no expiry) for the whole site, Lax, Secure over https. */
export function sessionCookie(id: string, secure: boolean): string {
  return `${SESSION_COOKIE}=${encodeURIComponent(id)}; Path=/; SameSite=Lax${secure ? "; Secure" : ""}`;
}

/** Writes the session cookie. Never throws: a document that refuses cookies only loses cookie correlation. */
export function writeSessionCookie(doc: { cookie: string }, id: string, secure: boolean): void {
  try {
    doc.cookie = sessionCookie(id, secure);
  } catch {
    // Cookies disabled.
  }
}
