// Unix-nanosecond timestamps, kept exact (TOBS-139). A present-day value is about 1.8e18, far above the 2^53 a JS
// number holds exactly, so `Number(timeUnixNano)` lands up to a few hundred nanoseconds off. As a display value that
// is harmless; as a keyset cursor, a sort key or a comparison it is not: the logs tail re-sent rows and "load older"
// skipped or repeated them. The API sends these fields as decimal strings; everything here works on BigInt and hands
// back strings for the wire, and converts to a Number only for a duration or a millisecond clock, where 2^53 is ample.

/** An int64 as the API or the app may hold it: the API's decimal string, a legacy number, or a BigInt. */
export type Nanos = number | string | bigint;

const DIGITS = /^-?\d+$/;
const NANOS_PER_MS = 1_000_000n;

/** The exact value as a BigInt. Absent or unparsable is 0n, so a missing timestamp sorts first and never throws. */
export function nanos(v: Nanos | null | undefined): bigint {
  if (v == null) return 0n;
  if (typeof v === "bigint") return v;
  if (typeof v === "number") return Number.isFinite(v) ? BigInt(Math.trunc(v)) : 0n;
  const t = v.trim();
  return DIGITS.test(t) ? BigInt(t) : 0n;
}

/** The exact decimal string, for a query-string cursor or window bound. */
export function nanosParam(v: Nanos | null | undefined): string {
  return nanos(v).toString();
}

/** Sort comparator: negative when `a` is earlier, positive when later, 0 when the same nanosecond. */
export function compareNanos(a: Nanos | null | undefined, b: Nanos | null | undefined): number {
  const x = nanos(a);
  const y = nanos(b);
  return x < y ? -1 : x > y ? 1 : 0;
}

/** `to - from` in nanoseconds as a Number: the subtraction is exact, and a gap under 2^53 ns (104 days) stays so. */
export function nanosBetween(from: Nanos | null | undefined, to: Nanos | null | undefined): number {
  return Number(nanos(to) - nanos(from));
}

/** Unix nanoseconds to Unix milliseconds, to the microsecond: a millisecond clock fits a Number exactly. A number
 *  input was rounded before it got here, so it is divided as it is. */
export function nanosToMs(v: Nanos | null | undefined): number {
  if (typeof v === "number") return Number.isFinite(v) ? v / 1_000_000 : 0;
  return Number(nanos(v) / 1000n) / 1000;
}

/** Unix milliseconds (whole) to an exact Unix-nanosecond string. */
export function msToNanos(ms: number): string {
  return (BigInt(Math.trunc(ms)) * NANOS_PER_MS).toString();
}

/** `v` moved by `ms` milliseconds (negative is earlier), as an exact Unix-nanosecond string. */
export function addMs(v: Nanos | null | undefined, ms: number): string {
  return (nanos(v) + BigInt(Math.trunc(ms)) * NANOS_PER_MS).toString();
}

/** The earliest and latest of `values`, exactly, or null for an empty list. */
export function nanosRange(values: Iterable<Nanos | null | undefined>): { min: bigint; max: bigint } | null {
  let min: bigint | null = null;
  let max: bigint | null = null;
  for (const v of values) {
    const n = nanos(v);
    if (min === null || n < min) min = n;
    if (max === null || n > max) max = n;
  }
  return min === null || max === null ? null : { min, max };
}
