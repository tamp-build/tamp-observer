// The geometry behind the inline-SVG sparkline (TOBS-25), kept out of the component so it can be unit tested.

/** One bucket as the sparkline takes it: a number, or null for a bucket with no data (TOBS-155). */
export type SparkValue = number | null | undefined;

export interface SparkLayout {
  /** True when there is something to draw; false draws the flat "no data" baseline instead. */
  hasData: boolean;
  /** One run of consecutive buckets with data: its SVG points string and its first and last x, for the fill. A
   *  missing bucket ends a run, so it is a gap. */
  lines: { points: string; x0: number; x1: number }[];
  /** Buckets with data on both sides missing: a run of one, which a polyline cannot draw, so it is drawn as a dot. */
  dots: { x: number; y: number }[];
}

/**
 * Lays the values out over a width x height box with `pad` inset. Scales to the data's own min/max, always taking in
 * 0 and 1 so a flat series sits on a sensible axis. A missing bucket (null, undefined or not finite) is a gap in the
 * line, never a 0 (TOBS-155): a metric bucket with no point is not the same as one that read 0. A dense series that is
 * all zeros (no traffic) still reads as no data, as it always has.
 */
export function sparkLayout(values: readonly SparkValue[] | null | undefined, width: number, height: number, pad: number): SparkLayout {
  const vs = (values ?? []).map((v) => (typeof v === "number" && Number.isFinite(v) ? v : null));
  const defined = vs.filter((v): v is number => v !== null);
  const hasData = vs.length >= 2 && defined.length > 0 && (defined.some((v) => v !== 0) || defined.length < vs.length);
  if (!hasData) return { hasData: false, lines: [], dots: [] };

  const max = Math.max(...defined, 1);
  const min = Math.min(...defined, 0);
  const span = max - min || 1;
  const stepX = (width - pad * 2) / (vs.length - 1);
  const at = (v: number, i: number) => ({ x: pad + i * stepX, y: pad + (1 - (v - min) / span) * (height - pad * 2) });

  const lines: SparkLayout["lines"] = [];
  const dots: { x: number; y: number }[] = [];
  let run: { x: number; y: number }[] = [];
  const flush = () => {
    if (run.length === 1) dots.push(run[0]);
    else if (run.length > 1)
      lines.push({
        points: run.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(" "),
        x0: run[0].x,
        x1: run[run.length - 1].x,
      });
    run = [];
  };
  vs.forEach((v, i) => {
    if (v === null) flush();
    else run.push(at(v, i));
  });
  flush();
  return { hasData, lines, dots };
}
