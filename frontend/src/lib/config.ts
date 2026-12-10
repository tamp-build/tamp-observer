// Runtime configuration from GET /config.json (one build serves every deployment). Cached after first load.
// Holds the OIDC settings and the client telemetry project key the SPA reports its own errors/replay under.

export interface AppConfig {
  oidcAuthority: string;
  oidcClientId: string;
  clientProjectKey: string;
  environment: string;
  /** The deployment's consent verdict for the SPA's own replay (ADR 0011 section 4, OBSERVER_SELF_REPLAY_CONSENT).
   *  Without it the SPA records no replay. */
  clientReplayPreapproved: boolean;
}

const DEFAULTS: AppConfig = {
  oidcAuthority: "",
  oidcClientId: "tamp-observer",
  clientProjectKey: "",
  environment: "dev",
  clientReplayPreapproved: false,
};

let cached: AppConfig | null = null;
let fromServer = false;

/** Load and cache /config.json. Safe to call repeatedly; never throws. */
export async function loadConfig(): Promise<AppConfig> {
  if (cached) return cached;
  try {
    const res = await fetch("/config.json", { cache: "no-store" });
    if (res.ok) {
      const raw = (await res.json()) as Partial<AppConfig>;
      // Consent is only ever an explicit true: anything else in the document withholds it.
      cached = { ...DEFAULTS, ...raw, clientReplayPreapproved: raw.clientReplayPreapproved === true };
      fromServer = typeof raw.environment === "string" && raw.environment.length > 0;
      return cached;
    }
  } catch {
    // fall through to defaults
  }
  cached = { ...DEFAULTS };
  return cached;
}

/** True when the environment came from the server, not the built-in default. Lets callers that make claims
 *  about where they run (the replay recorder) say "unknown" rather than repeat a default. */
export function environmentFromServer(): boolean {
  return fromServer;
}

/** The loaded config, or null before loadConfig() has resolved. */
export function config(): AppConfig | null {
  return cached;
}
