import { nanosParam, type Nanos } from "./nanos";

// Keyset cursors for the logs explorer (TOBS-38). The list is newest-first. Both cursors are the exact decimal
// timeUnixNano the API sent (TOBS-139): the server bounds are strict, so a cursor even one nanosecond off either
// re-sends the row it came from or skips the rows between.

interface Timed {
  timeUnixNano?: Nanos;
}

/** The "load older" cursor: the oldest row held, or null when nothing is loaded. */
export function olderCursor(rows: readonly Timed[]): string | null {
  return rows.length > 0 ? nanosParam(rows[rows.length - 1].timeUnixNano) : null;
}

/** The live-tail cursor: the newest row held, else the window start. */
export function tailCursor(rows: readonly Timed[], windowStart: Nanos): string {
  return nanosParam(rows.length > 0 ? rows[0].timeUnixNano : windowStart);
}

/** Put a tail page (which the API returns oldest-first) on top of the newest-first list. */
export function prependTail<T>(rows: readonly T[], page: readonly T[]): T[] {
  return [...[...page].reverse(), ...rows];
}
