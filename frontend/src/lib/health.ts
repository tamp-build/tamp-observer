// Pure shaping for the Storage & health page (TOBS-33): the history charts and the retention section. The API
// sends int64/double fields as `number | string` and uses null for "no samples in this bucket", which must
// render as a gap, never as a zero. Everything here is a plain function so it is pinned by vitest.

type Num = number | string | null | undefined;

/** A numeric API value, or null when absent or not a finite number. */
export function num(v: Num): number | null {
  if (v == null || v === "") return null;
  const n = typeof v === "string" ? Number(v) : v;
  return Number.isFinite(n) ? n : null;
}

/** The chart's y-range top: the largest value, raised to include a threshold so its dashed line stays visible.
 *  Never below a small positive floor, so an all-zero series still has a scale. */
export function chartMax(values: Num[], threshold?: number | null): number {
  let max = 0;
  for (const v of values) {
    const n = num(v);
    if (n != null && n > max) max = n;
  }
  if (threshold != null && threshold > max) max = threshold;
  return max > 0 ? max * 1.1 : 1;
}

/** Polyline segments for a series, split at nulls so an unknown bucket draws as a gap. Each segment is an SVG
 *  points string in a width x height box with the given padding. A segment of one point is kept (drawn as a dot). */
export function segments(values: Num[], width: number, height: number, max: number, pad = 2): string[] {
  const out: string[] = [];
  if (values.length === 0) return out;
  const stepX = values.length > 1 ? (width - pad * 2) / (values.length - 1) : 0;
  let current: string[] = [];
  values.forEach((v, i) => {
    const n = num(v);
    if (n == null) {
      if (current.length) out.push(current.join(" "));
      current = [];
      return;
    }
    const x = pad + i * stepX;
    const y = pad + (1 - Math.min(n, max) / max) * (height - pad * 2);
    current.push(`${x.toFixed(1)},${y.toFixed(1)}`);
  });
  if (current.length) out.push(current.join(" "));
  return out;
}

/** The y coordinate of a threshold line in the same box as {@link segments}. */
export function thresholdY(threshold: number, height: number, max: number, pad = 2): number {
  return pad + (1 - Math.min(threshold, max) / max) * (height - pad * 2);
}

/** The bucket index under a pointer at x (0..width), clamped to the series. */
export function bucketAt(x: number, width: number, count: number, pad = 2): number {
  if (count <= 1) return 0;
  const stepX = (width - pad * 2) / (count - 1);
  return Math.max(0, Math.min(count - 1, Math.round((x - pad) / stepX)));
}

/** Start time (ms) of bucket i. */
export function bucketStartMs(startUnixNano: Num, bucketSeconds: Num, i: number): number {
  return (num(startUnixNano) ?? 0) / 1_000_000 + i * (num(bucketSeconds) ?? 0) * 1000;
}

/** A rate or count with a sensible precision: 1234 -> "1,234", 12.34 -> "12.3", 0.123 -> "0.12". */
export function rate(v: Num): string {
  const n = num(v);
  if (n == null) return "n/a";
  if (n >= 100) return Math.round(n).toLocaleString("en-US");
  if (n >= 10) return n.toFixed(1);
  return n.toFixed(2).replace(/\.?0+$/, "") || "0";
}

/** Seconds as a compact duration: 0.42 -> "420ms", 3.2 -> "3.2s", 125 -> "2m 5s". */
export function seconds(v: Num): string {
  const n = num(v);
  if (n == null) return "n/a";
  if (n < 1) return `${Math.round(n * 1000)}ms`;
  if (n < 60) return `${Number(n.toFixed(1))}s`;
  const m = Math.floor(n / 60);
  const s = Math.round(n % 60);
  return s ? `${m}m ${s}s` : `${m}m`;
}

/** The latest non-null value of a series, or null. */
export function latest(values: Num[]): number | null {
  for (let i = values.length - 1; i >= 0; i--) {
    const n = num(values[i]);
    if (n != null) return n;
  }
  return null;
}

/** True when any bucket of a series has a value (a series of all nulls has nothing to draw). */
export function hasValues(values: Num[] | null | undefined): boolean {
  return (values ?? []).some((v) => num(v) != null);
}

/** "in 40m", "in 2h 5m", "due now" for a future ISO time relative to now (ms). */
export function until(iso: string | null | undefined, now: number): string {
  if (!iso) return "n/a";
  const t = new Date(iso).getTime();
  if (Number.isNaN(t)) return "n/a";
  const mins = Math.round((t - now) / 60_000);
  if (mins <= 0) return "due now";
  if (mins < 60) return `in ${mins}m`;
  const h = Math.floor(mins / 60);
  const m = mins % 60;
  return m ? `in ${h}h ${m}m` : `in ${h}h`;
}

/** How old a record is, as days (or hours under a day), from an ISO time relative to now (ms). */
export function age(iso: string | null | undefined, now: number): string {
  if (!iso) return "n/a";
  const t = new Date(iso).getTime();
  if (Number.isNaN(t)) return "n/a";
  const hours = Math.max(0, (now - t) / 3_600_000);
  if (hours < 24) return `${Math.floor(hours)}h old`;
  return `${Math.floor(hours / 24)}d old`;
}

/** A keep window label: "30 days", or "not reported" when the scheduler has not reported one. */
export function keep(days: Num): string {
  const n = num(days);
  if (n == null) return "not reported";
  return n === 1 ? "1 day" : `${n} days`;
}

/** The display name of the store a retention row is held in (TOBS-173). A row from an API that predates the field
 *  is Postgres's, the only store it described. */
export function storeName(store: string | null | undefined): string {
  if (store === "clickhouse") return "ClickHouse";
  if (store == null || store === "" || store === "postgres") return "Postgres";
  return store;
}

/** Whether the retention rows span more than one store, so each row has to say which store it is (TOBS-173): on the
 *  ClickHouse tier spans and logs are held there and the rollup in both. On a single store the tag is noise. */
export function mixedStores(rows: readonly { store?: string | null }[]): boolean {
  return new Set(rows.map((r) => storeName(r.store))).size > 1;
}

/** A component's status label: an optional component that is not configured (status "off", e.g. Valkey on the
 *  floor tier) reads as such, never as down. */
export function componentLabel(status: string): string {
  return status === "ok" ? "Healthy" : status === "warn" ? "Degraded" : status === "off" ? "Not configured" : "Down";
}

/** The labels for the reason codes a pipeline stage carries (TOBS-119). The API sends codes, the page owns the
 *  wording. */
const stageReasonLabels = new Map<string, string>([
  ["lagging", "Lagging"],
  ["delete-failing", "Delete failing"],
  ["admission-paused", "Admission paused"],
  ["read-failing", "Read failing"],
  ["orphans-undeletable", "Orphans not removable"],
  ["spool-unlistable", "Spool unlistable"],
  ["malformed-envelopes", "Malformed envelopes"],
  ["payload-path-rejected", "Payload path rejected"],
  ["unreachable", "Unreachable"],
]);

/** A pipeline stage's status pill label, from its status and the reason the API gives for it (TOBS-119). A warn stage
 *  is not always lagging (a raw-bucket fault warns the Evaluator stage), so the reason decides the wording. A
 *  stage with no reason, or one this page does not know yet, falls back to a generic label for its status: Degraded
 *  for warn, Down for crit. Off always reads Off. */
export function stageLabel(status: string, reason?: string | null): string {
  if (status === "ok") return "OK";
  if (status === "off") return "Off";
  const known = reason ? stageReasonLabels.get(reason) : undefined;
  if (known) return known;
  return status === "warn" ? "Degraded" : "Down";
}

/** A pipeline stage card's modifier class: w for warn, c for crit (TOBS-119, so a down stage stands out like a
 *  lagging one), x for off (dashed, not configured), none for ok or anything unknown. */
export function stageClass(status: string): string {
  return status === "warn" ? "w" : status === "crit" ? "c" : status === "off" ? "x" : "";
}

// ----- storage tiers (TOBS-147) -----

/** The tiers this instance runs, as the API reports them: the one source every panel of the page derives from, so the
 *  pipeline, the KPI tiles, the tier cards and the components can never disagree about what is configured. */
export interface StorageTiers {
  valkey: boolean;
  readStore: string;
  duckDb: boolean;
  clickHouse: boolean;
  /** What the evaluator itself reports it runs with (TOBS-206); absent until an evaluator that reports it has run a
   *  retention pass. */
  evaluator?: EvaluatorTiersLike | null;
}

/** The evaluator's own report of its tiers (TOBS-206), from its last retention pass. */
export interface EvaluatorTiersLike {
  sink: string;
  rawBucket: string;
  telemetryWritesOwed?: Num;
  reportedAt?: string | null;
  status: string;
  warnings: string[];
  note?: string | null;
}

/** The evaluator card: what it writes to and drains, and anything the API judged wrong with that. */
export interface EvaluatorCard {
  pill: "ok" | "warn" | "off";
  label: string;
  writes: string;
  rawBucket: string;
  reportedAt: string | null;
  warnings: string[];
  note: string | null;
}

/** The evaluator card (TOBS-206): the sink and raw bucket the evaluator reports, never what the API assumes. An evaluator
 *  that has not reported them reads as not reported, not as the floor. */
export function evaluatorCard(t: StorageTiers): EvaluatorCard {
  const e = t.evaluator;
  if (!e)
    return {
      pill: "off",
      label: "Not reported",
      writes: "not reported",
      rawBucket: "not reported",
      reportedAt: null,
      warnings: [],
      note: "The evaluator reports the tiers it runs with on each retention pass; none has reported them yet.",
    };
  const warn = e.status === "warn" && e.warnings.length > 0;
  return {
    pill: warn ? "warn" : "ok",
    label: warn ? "Attention" : "Reported",
    writes: e.sink === "clickhouse" ? "Postgres, spans and logs to ClickHouse" : "Postgres only",
    rawBucket: e.rawBucket === "valkey" ? "Valkey streams" : "file spool",
    reportedAt: e.reportedAt ?? null,
    warnings: e.warnings,
    note: e.note ?? null,
  };
}

/** Which store serves the queries, as a sentence. */
export function servingSentence(t: StorageTiers): string {
  if (t.readStore === "clickhouse") return "ClickHouse is serving every query.";
  if (t.duckDb) return "DuckDB is serving every query, reading Postgres in-process.";
  return "Postgres is serving every query.";
}

/** A tier card's state: its status pill, whether it is drawn dashed (not configured), and what it says. */
export interface TierCard {
  pill: "ok" | "off";
  label: string;
  dashed: boolean;
  note: string;
}

/** The DuckDB tier card: active only when DuckDB is the read store; otherwise not configured, never "healthy". */
export function duckDbCard(t: StorageTiers): TierCard {
  return t.duckDb
    ? { pill: "ok", label: "Healthy", dashed: false, note: "Active: the read store, reading Postgres in-process." }
    : {
        pill: "off",
        label: "Not configured",
        dashed: true,
        note: `Not configured. ${servingSentence(t)} DuckDB is switched on with the read store setting in deployment configuration.`,
      };
}

/** The ClickHouse tier card: configured or not, and who serves the queries either way. */
export function clickHouseCard(t: StorageTiers): TierCard {
  if (!t.clickHouse)
    return { pill: "off", label: "Not configured", dashed: true, note: `Not needed at this volume. ${servingSentence(t)}` };
  return {
    pill: "ok",
    label: "Configured",
    dashed: false,
    note: t.readStore === "clickhouse" ? servingSentence(t) : `Configured, but not the read store. ${servingSentence(t)}`,
  };
}

/** The KPI figures the API reports (int64/double fields may arrive as strings). */
export interface HealthKpisLike {
  ingestRatePerSec?: Num;
  freshnessP95Sec?: Num;
  bufferedPending: Num;
  dominantStream?: string | null;
  rejected24h: Num;
  deadLetters: Num;
  /** The spans, log records and metric points in the last 24 hours' quarantine records (TOBS-133). */
  rejectedRecords24h?: Num;
}

/** One KPI tile. */
export interface KpiTile {
  key: string;
  label: string;
  value: string;
  unit?: string;
  note: string;
}

/**
 * The KPI tiles (TOBS-147). A tile that describes a tier shows only when the tier is configured: no Valkey tile
 * without Valkey. The ingest-loss figures are defined, not implied: Rejected is what the evaluator quarantined in
 * the last 24 hours, Quarantined is everything it holds, and there is no "dropped" figure, because every event the
 * evaluator reads is stored or quarantined and nothing counts events lost before it. Quarantine records are kept for
 * their own window (TOBS-154), never under a day, so Rejected is never cut short and Quarantined counts what is held. A quarantine record is a whole
 * raw item or one rejected resource of an item whose other resources were admitted (TOBS-133), so the Rejected tile
 * also says how many spans, log records and metric points those records hold.
 */
export function kpiTiles(k: HealthKpisLike, t: StorageTiers, freshnessTargetSec: Num): KpiTile[] {
  const count = (v: Num) => (num(v) ?? 0).toLocaleString("en-US");
  const tiles: KpiTile[] = [
    {
      key: "ingest",
      label: "Ingest rate",
      value: rate(k.ingestRatePerSec),
      unit: " events/s",
      note: num(k.ingestRatePerSec) != null ? "all signals · last 15 min" : "rollup not collected yet",
    },
    {
      key: "freshness",
      label: "Freshness p95",
      value: seconds(k.freshnessP95Sec),
      note: `received → queryable · target under ${seconds(freshnessTargetSec ?? 10)}`,
    },
  ];
  if (t.valkey)
    tiles.push({
      key: "buffered",
      label: "Buffered in Valkey",
      value: count(k.bufferedPending),
      unit: " pending",
      note: k.dominantStream ? `in ${k.dominantStream}` : "drained",
    });
  tiles.push(
    {
      key: "rejected",
      label: "Rejected · 24h",
      value: count(k.rejected24h),
      note: `quarantined by the evaluator: unknown or missing project key, missing service, unparseable payload, a write that kept failing · ${count(k.rejectedRecords24h)} records`,
    },
    {
      key: "quarantined",
      label: "Quarantined · held",
      value: count(k.deadLetters),
      note: "every rejected event still held for inspection, inside the quarantine keep window (see Retention); the evaluator stores or quarantines each event it reads, none is discarded on the way",
    },
  );
  return tiles;
}

/** Where the banner's link goes: the streams when Valkey is configured and a stream lags, else the health-event log
 *  (an open event, a freshness breach or a raw-bucket fault is described there). */
export function bannerLink(t: StorageTiers, laggingStreams: number): { href: string; label: string } {
  return t.valkey && laggingStreams > 0 ? { href: "#streams", label: "View stream" } : { href: "#health-events", label: "View health events" };
}

// ----- health-event log (TOBS-33) -----

/** How a health event reads in the log: its status pill (an open warning by severity, a closed one as resolved,
 *  an informational one as info) and its severity label. */
export function eventStatus(e: { severity: string; ongoing: boolean; endedAt?: string | null }): { label: string; pill: string } {
  if (e.severity === "info") return { label: "Info", pill: "off" };
  if (!e.ongoing) return { label: "Resolved", pill: "ok" };
  return e.severity === "crit" ? { label: "Critical", pill: "crit" } : { label: "Warning", pill: "warn" };
}

/** The severity column: Critical, Warning or Info (anything unknown reads as itself). */
export function severityName(severity: string): string {
  return severity === "crit" ? "Critical" : severity === "warn" ? "Warning" : severity === "info" ? "Info" : severity;
}

/** An event time: "14:02" when it is on the same UTC day as now, else "Dec 8 14:02". UTC, like the alerts. */
export function eventTime(iso: string | null | undefined, now: number): string {
  if (!iso) return "n/a";
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "n/a";
  const hm = `${String(d.getUTCHours()).padStart(2, "0")}:${String(d.getUTCMinutes()).padStart(2, "0")}`;
  const n = new Date(now);
  const sameDay = d.getUTCFullYear() === n.getUTCFullYear() && d.getUTCMonth() === n.getUTCMonth() && d.getUTCDate() === n.getUTCDate();
  if (sameDay) return hm;
  const month = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][d.getUTCMonth()];
  return `${month} ${d.getUTCDate()} ${hm}`;
}

/** An event duration in whole units: "45s", "4m 30s", "2h 5m", "3d 4h". Null (an instant) reads as an empty
 *  string; an ongoing event's duration is so far, which the caller marks. */
export function eventDuration(v: Num): string {
  const n = num(v);
  if (n == null) return "";
  const s = Math.max(0, Math.round(n));
  if (s < 60) return `${s}s`;
  if (s < 3600) return `${Math.floor(s / 60)}m ${s % 60}s`;
  if (s < 86400) return `${Math.floor(s / 3600)}h ${Math.floor((s % 3600) / 60)}m`;
  return `${Math.floor(s / 86400)}d ${Math.floor((s % 86400) / 3600)}h`;
}

/** The channels a health event can be sent to by hand: enabled, configured and allowed under the current mode. */
export function sendableChannels(
  channels: { type: string; label: string; enabled: boolean; configured: boolean; allowedUnderMode: boolean }[] | null | undefined,
): { type: string; label: string }[] {
  return (channels ?? []).filter((c) => c.enabled && c.configured && c.allowedUnderMode).map((c) => ({ type: c.type, label: c.label }));
}
