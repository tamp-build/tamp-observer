// The correlation walk's step layout (README 7.2, TOBS-147). Pure, so it is unit tested without rendering the walk.

export type WalkAnchor = "issue" | "trace" | "replay";

/** The step numbers the walk shows; error is null when the walk has no error step. */
export interface WalkSteps {
  error: number | null;
  trace: number;
  logs: number;
  replay: number;
}

/**
 * Which steps the correlation walk shows (TOBS-147). The error step shows only when there is an error: always on an
 * Issue, and on a trace or session only when the API says an error occurred there (`hasError`). A session or trace
 * with no error starts the walk at its trace, numbered from 1, instead of an "Error / No issue linked" card. An API
 * that predates `hasError` leaves it out, which keeps the error step as before.
 */
export function walkSteps(view: { hasError?: boolean | null }, current: WalkAnchor): WalkSteps {
  const error = current === "issue" || view.hasError !== false;
  const first = error ? 2 : 1;
  return { error: error ? 1 : null, trace: first, logs: first + 1, replay: first + 2 };
}
