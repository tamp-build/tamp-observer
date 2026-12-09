// Live tail for the logs explorer (TOBS-38, TOBS-150). The list is newest-first. Both cursors are opaque strings the
// API hands out: "load older" sends back the page's `nextCursor`, the tail sends back the previous poll's `cursor`.
// The tail follows received order, and a poll may repeat rows near "now" that an earlier poll already served (the
// server holds its cursor a few seconds back so a row that becomes readable late is not missed), so a tail page is
// merged by id rather than prepended blindly.

interface Identified {
  id?: string;
}

/**
 * Put a tail page (which the API returns oldest received first) on top of the newest-first list, dropping every row
 * the list already holds and any repeat within the page. Neither input is mutated.
 */
export function mergeTail<T extends Identified>(rows: readonly T[], page: readonly T[]): T[] {
  const seen = new Set(rows.map((r) => r.id));
  const fresh: T[] = [];
  for (const row of page) {
    if (seen.has(row.id)) continue;
    seen.add(row.id);
    fresh.push(row);
  }
  return [...fresh.reverse(), ...rows];
}
