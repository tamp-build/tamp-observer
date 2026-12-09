// The Issues list query field (TOBS-32). The server owns the grammar (is:/service:/version:/area:/env:/id: + ISS-1042 +
// free text, see IssueQueryParser in the API; env: names an environment, the same one the filter bar picks by id, and
// the two AND together, TOBS-141); this module only edits query strings for the menus and reads back
// what the field currently says, using the same tokenizing rules: whitespace separates terms, double quotes group
// spaces.

export type IssueTab = "Unresolved" | "Regressed" | "Resolved" | "Muted";
export type IssueSortKey = "last" | "events" | "first";

const KEYS = ["is", "service", "version", "area", "env", "id"] as const;
export type QueryKey = (typeof KEYS)[number];

const STATUS_TAB: Record<string, IssueTab> = {
  unresolved: "Unresolved",
  regressed: "Regressed",
  resolved: "Resolved",
  muted: "Muted",
  ignored: "Muted",
};

/** Split a query into raw terms, keeping quoted runs (and their quotes) together. */
export function tokenize(query: string): string[] {
  const out: string[] = [];
  let cur = "";
  let quoted = false;
  for (const c of query) {
    if (c === '"') quoted = !quoted;
    if (!quoted && /\s/.test(c)) {
      if (cur) out.push(cur);
      cur = "";
      continue;
    }
    cur += c;
  }
  if (cur) out.push(cur);
  return out;
}

function keyOf(token: string): QueryKey | null {
  if (token.startsWith('"')) return null;
  const i = token.indexOf(":");
  if (i <= 0) return null;
  const k = token.slice(0, i).toLowerCase();
  return (KEYS as readonly string[]).includes(k) ? (k as QueryKey) : null;
}

function unquote(v: string): string {
  return v.replace(/"/g, "");
}

/** The values a key currently has in the query (comma lists flattened, quotes removed), in order. */
export function termValues(query: string, key: QueryKey): string[] {
  const out: string[] = [];
  for (const t of tokenize(query)) {
    if (keyOf(t) !== key) continue;
    for (const v of unquote(t.slice(t.indexOf(":") + 1)).split(",")) {
      const s = v.trim();
      if (s) out.push(s);
    }
  }
  return out;
}

/** One `key:value` term, quoted when the value has whitespace or a comma so it stays a single token (the parser
 *  splits terms on whitespace). Quotes inside the value cannot be escaped by the grammar, so they are dropped. A
 *  comma still separates alternatives on the server even inside quotes; quoting only keeps the term in one piece. */
export function queryTerm(key: QueryKey, value: string): string {
  const v = value.replace(/"/g, "").trim();
  return `${key}:${/[\s,]/.test(v) ? `"${v}"` : v}`;
}

/** The query text for a release's issue list: its version and service, each quoted as needed. */
export function releaseQuery(version: string, serviceName: string): string {
  return `${queryTerm("version", version)} ${queryTerm("service", serviceName)}`;
}

/** Replace every `key:` term with a single `key:value` (quoted when it has spaces), or drop them when value is
 *  null. Other terms keep their order; the new term goes last. */
export function setTerm(query: string, key: QueryKey, value: string | null): string {
  const kept = tokenize(query).filter((t) => keyOf(t) !== key);
  if (value != null && value.trim() !== "") {
    kept.push(queryTerm(key, value));
  }
  return kept.join(" ");
}

/** The status tab a query's is: term selects, when it names exactly one tab. `is:open` spans two tabs: null. */
export function tabFor(query: string): IssueTab | null {
  const values = termValues(query, "is").map((v) => v.toLowerCase());
  if (values.length !== 1) return null;
  return STATUS_TAB[values[0]] ?? null;
}

/** The next order in the Sort button's cycle. */
export function nextSort(sort: IssueSortKey): IssueSortKey {
  return sort === "last" ? "events" : sort === "events" ? "first" : "last";
}

/** Distinct, sorted, non-empty areas for the Area menu: the Area vocabulary's names and the service namespaces,
 *  which area: matches either way (TOBS-72). The server compares names case-insensitively, so names differing only
 *  in case are one entry, spelled as first given (list the vocabulary first). */
export function areasFrom(names: (string | null | undefined)[]): string[] {
  const byKey = new Map<string, string>();
  for (const n of names) {
    const v = n?.trim();
    if (v && !byKey.has(v.toLowerCase())) byKey.set(v.toLowerCase(), v);
  }
  return [...byKey.values()].sort((a, b) => a.localeCompare(b));
}

/** How a release moved the error rate: a change of at least one percentage point counts, either way. Unknown
 *  whenever either side had no traffic (a null rate), so missing data is never read as "fine". */
export function releaseTrend(
  before: number | null | undefined,
  after: number | null | undefined,
): "worse" | "better" | "same" | "unknown" {
  if (before == null || after == null) return "unknown";
  const delta = after - before;
  if (delta >= 0.01) return "worse";
  if (delta <= -0.01) return "better";
  return "same";
}

/** A 0..1 rate as a percentage label, or "no traffic" when there is no rate. */
export function ratePct(rate: number | null | undefined): string {
  if (rate == null) return "no traffic";
  const p = rate * 100;
  return `${p < 10 && p > 0 ? p.toFixed(1) : Math.round(p)}%`;
}
