// Global filter state shared across every project surface: environment, time window, version (README section
// 4). These round-trip through the URL query string so a link reproduces exactly what the sender saw. The
// store reads the query on construction and writes it back (replaceState) whenever a filter changes.
//
// The environment and version are the project's discovered entities, by id (TOBS-141): the ids
// GET /projects/{id}/environments and /versions list, which the API takes as its `environment` and `version`
// parameters. Null means every environment / every version. Ids belong to one project, so the scope is cleared
// whenever the project changes.

import { msToNanos } from "../nanos";

export type TimeWindow = "1h" | "24h" | "7d" | "30d";

export interface Filters {
  env: string | null;
  window: TimeWindow;
  version: string | null;
}

/** The scope as the API's query parameters: only what is set, so an unscoped read sends nothing. */
export interface ScopeQuery {
  environment?: string;
  version?: string;
}

const WINDOWS: TimeWindow[] = ["1h", "24h", "7d", "30d"];

// The entity ids are GUIDs. Anything else in the address (an old ?env=prod link, a typo) is ignored rather than sent
// to the API to be refused.
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** An entity id from the address, or null when the value is absent or not an id. */
export function entityId(value: string | null): string | null {
  const v = value?.trim() ?? "";
  return GUID.test(v) ? v.toLowerCase() : null;
}

/** The query parameters for a scope: only the ones that are set. */
export function scopeQuery(env: string | null, version: string | null): ScopeQuery {
  const q: ScopeQuery = {};
  if (env) q.environment = env;
  if (version) q.version = version;
  return q;
}

/** Milliseconds for a window key, used to derive the [start,end) nanosecond range the API expects. */
export function windowMs(w: TimeWindow): number {
  switch (w) {
    case "1h":
      return 60 * 60 * 1000;
    case "24h":
      return 24 * 60 * 60 * 1000;
    case "7d":
      return 7 * 24 * 60 * 60 * 1000;
    case "30d":
      return 30 * 24 * 60 * 60 * 1000;
  }
}

function projectInPath(): string | null {
  const parts = window.location.pathname.split("/").filter((s) => s.length > 0);
  return parts[0] === "p" && parts[1] ? decodeURIComponent(parts[1]) : null;
}

function readQuery(): Filters {
  const q = new URLSearchParams(window.location.search);
  const w = q.get("window");
  return {
    env: entityId(q.get("env")),
    window: WINDOWS.includes(w as TimeWindow) ? (w as TimeWindow) : "24h",
    version: entityId(q.get("version")),
  };
}

class FilterState {
  env = $state<string | null>(null);
  window = $state<TimeWindow>("24h");
  version = $state<string | null>(null);
  // The project the scope belongs to: the one in the address when the store was built, then each one forProject saw.
  private project: string | null = projectInPath();

  constructor() {
    const f = readQuery();
    this.env = f.env;
    this.window = f.window;
    this.version = f.version;
    // Drop a value that is not an id from the address, so the link the page shows is the scope it applies.
    const raw = new URLSearchParams(window.location.search);
    if ((raw.has("env") && !this.env) || (raw.has("version") && !this.version)) this.sync();
  }

  /** The [start,end) range in Unix nanoseconds for the current window, ending now, as exact decimal strings: a
   *  millisecond clock times 1e6 is past 2^53, so a Number would not hold it exactly (TOBS-139). */
  get rangeNanos(): { start: string; end: string } {
    const endMs = Date.now();
    const startMs = endMs - windowMs(this.window);
    return { start: msToNanos(startMs), end: msToNanos(endMs) };
  }

  /** The environment and version as the API's query parameters (TOBS-141). Empty when nothing is selected. */
  get scope(): ScopeQuery {
    return scopeQuery(this.env, this.version);
  }

  /** True when an environment or version narrows the reads. */
  get scoped(): boolean {
    return this.env !== null || this.version !== null;
  }

  setEnv(env: string | null): void {
    this.env = env;
    this.sync();
  }

  setWindow(w: TimeWindow): void {
    this.window = w;
    this.sync();
  }

  setVersion(version: string | null): void {
    this.version = version;
    this.sync();
  }

  /** Clear the environment and version (the window is not project-specific and stays). */
  clearScope(): void {
    if (!this.scoped) return;
    this.env = null;
    this.version = null;
    this.sync();
  }

  /** Note the project being shown. Its environment and version ids mean nothing in another project, so switching
   *  projects clears them. Returns true when the scope was cleared. */
  forProject(projectId: string | null | undefined): boolean {
    if (!projectId || projectId === this.project) return false;
    const switched = this.project !== null;
    this.project = projectId;
    if (!switched || !this.scoped) return false;
    this.clearScope();
    return true;
  }

  /** Write the current filters back to the URL query string without a navigation. */
  private sync(): void {
    const q = new URLSearchParams(window.location.search);
    if (this.env) q.set("env", this.env);
    else q.delete("env");
    q.set("window", this.window);
    if (this.version) q.set("version", this.version);
    else q.delete("version");
    const search = q.toString();
    window.history.replaceState({}, "", window.location.pathname + (search ? "?" + search : ""));
  }
}

export const filters = new FilterState();
export { WINDOWS };
