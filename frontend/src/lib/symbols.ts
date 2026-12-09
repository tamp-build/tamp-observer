// Pure logic for the project Symbols settings page (TOBS-70): which release is selected (the ?version= deep link
// from an unsymbolicated issue lands in context), the query string that keeps it, the generated-file name a map
// upload defaults to, a client-side Source Map v3 check before the PUT, and the CI upload example.
import type { components } from "./api/schema";
import { int64 } from "./format";

export type SymbolsOverview = components["schemas"]["SymbolsOverview"];
export type SymbolVersion = components["schemas"]["SymbolVersionView"];
export type SymbolMap = components["schemas"]["SymbolArtifactView"];
export type MissingScripts = components["schemas"]["MissingScriptsView"];

/**
 * The release to show: the requested one when it is in the list, else the newest release (the list arrives
 * newest first). Null when the project has no releases.
 */
export function pickVersion(versions: SymbolVersion[], requested: string | null | undefined): SymbolVersion | null {
  if (versions.length === 0) return null;
  if (requested) {
    const want = requested.toLowerCase();
    const hit = versions.find((v) => v.versionId.toLowerCase() === want);
    if (hit) return hit;
  }
  return versions[0];
}

/** The ?version= value of a query string, or null. */
export function versionParam(search: string): string | null {
  const v = new URLSearchParams(search).get("version");
  return v && v.trim().length > 0 ? v.trim() : null;
}

/** The query string with ?version= set to <versionId> (other parameters, e.g. global filters, kept). */
export function withVersionParam(search: string, versionId: string): string {
  const params = new URLSearchParams(search);
  params.set("version", versionId);
  return `?${params.toString()}`;
}

/** "web 1.4.2" or just "1.4.2" when the service is unknown. */
export function versionLabel(v: Pick<SymbolVersion, "serviceName" | "version">): string {
  return v.serviceName ? `${v.serviceName} ${v.version}` : v.version;
}

/** The generated file a map belongs to, from its file name: "app.min.js.map" -> "app.min.js". */
export function generatedFileFor(mapFileName: string): string {
  const base = mapFileName.split(/[\\/]/).pop() ?? "";
  return base.toLowerCase().endsWith(".map") ? base.slice(0, -4) : base;
}

/** Null when <text> looks like a Source Map v3 (what the API accepts), else why not. The API re-validates. */
export function sourceMapProblem(text: string): string | null {
  let doc: unknown;
  try {
    doc = JSON.parse(text);
  } catch {
    return "The file is not JSON.";
  }
  if (typeof doc !== "object" || doc === null || Array.isArray(doc)) return "The file is not a source map object.";
  const map = doc as Record<string, unknown>;
  if (map.version !== 3) return "Only Source Map v3 is supported (\"version\": 3).";
  if (typeof map.mappings !== "string") return "The source map has no \"mappings\".";
  if (!Array.isArray(map.sources)) return "The source map has no \"sources\".";
  return null;
}

/**
 * The notice for a failed map upload. The API answers with problem details whose detail says what was
 * wrong (for a 413, the size limit this server accepts), so show that; fall back to the status line when the
 * body has no detail, e.g. a proxy or ingress in front of the API refused the request with its own page.
 */
export function requestFailure(action: string, status: number, statusText: string, body: unknown): string {
  const detail =
    typeof body === "object" && body !== null && typeof (body as { detail?: unknown }).detail === "string"
      ? (body as { detail: string }).detail.trim()
      : "";
  if (detail) return `${action} failed: ${detail.replace(/\.$/, "")}.`;
  const line = `${status} ${statusText}`.trim();
  return `${action} failed (${line}).`;
}

/** Whether a generated file already has a map for the release (an upload would replace it). */
export function hasMap(version: SymbolVersion | null, file: string): boolean {
  return !!version && version.maps.some((m) => m.generatedFile === file);
}

/** One-line summary of the missing-script scan for the selected release. */
export function missingSummary(missing: MissingScripts | null): string {
  if (!missing) return "";
  if (!missing.known) return "This storage tier does not keep captured exception stack traces, so missing scripts cannot be listed.";
  const scanned = int64(missing.stacksScanned);
  if (scanned === 0) return "No stack traces captured for this release yet.";
  const n = missing.scripts.length;
  const stacks = `${scanned} recent stack trace${scanned === 1 ? "" : "s"}`;
  // A server-only release has no browser scripts at all: say so, not that every one of them is mapped (TOBS-147).
  if (n === 0 && int64(missing.browserScripts ?? 0) === 0)
    return `No browser scripts in ${stacks}: there is nothing here for a source map to apply to.`;
  return n === 0
    ? `Every browser script in ${stacks} has a source map.`
    : `${n} script${n === 1 ? "" : "s"} in ${stacks} ${n === 1 ? "has" : "have"} no source map.`;
}

/** The PUT a CI job runs to upload a map; the token is the job's machine identity from the IdP. */
export function ciUploadCommand(origin: string, projectId: string, versionId: string, file = "app.min.js"): string {
  const url = `${origin}/api/projects/${projectId}/versions/${versionId}/symbols?file=${encodeURIComponent(file)}`;
  return [
    `curl -fsS -X PUT "${url}" \\`,
    `  -H "Authorization: Bearer $OBSERVER_TOKEN" \\`,
    `  -H "Content-Type: application/json" \\`,
    `  --data-binary @dist/${file}.map`,
  ].join("\n");
}
