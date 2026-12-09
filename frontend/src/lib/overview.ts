// Small pure helpers behind the Overview surface (TOBS-81), kept out of the component so they can be unit tested.

/** What the operations table's "top issue" cell shows when the operation has no top issue to link: a failed
 *  operations/issues request is "unavailable", never the "not grouped" / "none" a successful empty answer gives. */
export type TopIssueCell = "not grouped" | "none" | "unavailable";

export function topIssueCell(errorCount: number, issuesFailed: boolean): TopIssueCell {
  if (issuesFailed) return "unavailable";
  return errorCount > 0 ? "not grouped" : "none";
}

/** True when an openapi-fetch response did not deliver data (a thrown-away error body or a non-2xx status). */
export function requestFailed(res: { data?: unknown; error?: unknown; response?: { ok: boolean } }): boolean {
  return res.error !== undefined || res.response?.ok === false || res.data === undefined;
}

type Int64 = number | string;

/** The requests and error-rate tiles' numbers (TOBS-140). Both come from one read over ALL traffic in the window:
 *  summing the operations table (the top 10 operations only) undercounted the failures beside a request count that
 *  covered everything ("168 failed of 541" next to "564 requests"). The read is the span series the charts draw
 *  (overviewTotals), or the latency read when the Overview is scoped. */
export function requestTotals(latency: { count?: Int64; errorCount?: Int64 } | null | undefined): {
  requests: number;
  errors: number;
  ratePct: number;
} {
  const requests = Number(latency?.count ?? 0) || 0;
  const errors = Number(latency?.errorCount ?? 0) || 0;
  return { requests, errors, ratePct: requests > 0 ? (errors / requests) * 100 : 0 };
}

/** The span series summed over its buckets: every span and failure the chart drew. */
export function seriesTotals(buckets: readonly { count?: Int64; errorCount?: Int64 }[]): { count: number; errorCount: number } {
  let count = 0;
  let errorCount = 0;
  for (const b of buckets) {
    count += Number(b.count ?? 0) || 0;
    errorCount += Number(b.errorCount ?? 0) || 0;
  }
  return { count, errorCount };
}

/** Which read the requests and error-rate tiles show (TOBS-166). Unscoped, the span series the sparklines and the
 *  error-rate chart draw, summed: the rollup, on the same grid and at the same chart time as the charts, so the tiles
 *  equal the chart totals even for an agent whose clock is off (an event the rollup charts at its receipt is not where
 *  a raw read over the window looks for it). The rollup has no environment or version, so a scoped Overview, and one
 *  whose series read failed, takes the raw latency read, which honours the scope. */
export function overviewTotals(
  scoped: boolean,
  latency: { count?: Int64; errorCount?: Int64 } | null | undefined,
  series: readonly { count?: Int64; errorCount?: Int64 }[] | null,
): ReturnType<typeof requestTotals> {
  return requestTotals(scoped || series === null ? latency : seriesTotals(series));
}

/** The open-issues tile's footnote (TOBS-140): distinct sessions that hit any Issue, which the API counts once per
 *  session. Null when the storage tier cannot answer (or the read failed), so the tile says nothing rather than 0. */
export function sessionsHitLabel(sessions: Int64 | null | undefined): string | null {
  if (sessions == null) return null;
  const n = Number(sessions);
  if (!Number.isFinite(n)) return null;
  return `${n.toLocaleString()} session${n === 1 ? "" : "s"} hit an error`;
}

/** One latest-gauge reading in the Metrics panel (TOBS-149). The API sends a finite value as a JSON number and a
 *  non-finite one as the string "NaN", "Infinity" or "-Infinity" (an SDK reports NaN for a gauge with no defined
 *  value), so the panel names those instead of printing a number it does not have. */
export function metricReading(value: number | string | null | undefined): { text: string; finite: boolean; title?: string } {
  const n = value == null ? Number.NaN : Number(value);
  if (Number.isFinite(n)) return { text: String(n), finite: true };
  if (Number.isNaN(n)) return { text: "NaN", finite: false, title: "the latest point reported no defined value (NaN)" };
  return { text: n > 0 ? "+Inf" : "-Inf", finite: false, title: "the latest point reported an infinite value" };
}

/** A metric series as the sparkline draws it. A bucket with no data is null on the wire (TOBS-155) and stays null, so
 *  the sparkline leaves a gap instead of drawing a 0 that reads like a real one. The API keeps non-finite points out of
 *  a series (TOBS-149); anything that still is not a finite number is a gap too, never NaN on the line. */
export function finiteSeries(buckets: readonly { value?: number | string | null }[] | null | undefined): (number | null)[] {
  return (buckets ?? []).map((b) => {
    if (b.value == null) return null;
    const n = Number(b.value);
    return Number.isFinite(n) ? n : null;
  });
}

/** How a latest reading was combined (TOBS-155), when it combined more than one point: the latest points of several
 *  series of the metric (instances and attribute sets) live at the reading's instant (TOBS-158), which the API adds for
 *  a sum and averages for a gauge. Null for one point, where the reading is simply that point's value. */
export function metricCombination(kind: string | null | undefined, points: number | string | null | undefined): string | null {
  const n = Number(points ?? 1);
  if (!Number.isFinite(n) || n <= 1) return null;
  return `${kind === "sum" ? "sum" : "mean"} of ${n} series`;
}
