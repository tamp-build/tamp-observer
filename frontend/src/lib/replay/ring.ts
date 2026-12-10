import { byteLength } from "../ingestBudget";

// The capture ring (ADR 0011 section 1): the recorder's memory-only buffer while nothing may be transmitted. It holds
// the last stretch of the session, continuously overwritten, so that when the server triggers the session and the host
// consents, the upload starts with the lead-up rather than the aftermath.
//
// A replay is only playable from a full snapshot, so the ring cannot drop single old events: it keeps segments, each
// opening with a full snapshot (an rrweb checkout), and drops whole segments from the front. The recorder takes a
// fresh checkout every window while it buffers, so the ring holds at least the last window of capture and at most
// about two, plus whatever arrived since the last checkout. Two bounds apply at all times:
//
//   - age: an old segment goes once the next one began at or before the cutoff (the next one alone then covers the
//     window). Before the trigger the cutoff is now minus the window; once the session is triggered it is anchored at
//     the trigger, so the lead-up stays while the host decides and capture continues after it.
//   - size: past maxBytes the oldest segments go, whatever their age. When the newest segment alone is over the cap,
//     it goes too and the ring is "headless" until the next checkout: events with no snapshot before them cannot be
//     replayed, so they are not kept. A page whose bare snapshot is over the cap is not buffered at all.
//
// Nothing here transmits, persists or touches the page: it only holds serialized events in memory.

interface Segment {
  startedAt: number;
  events: string[];
  bytes: number;
}

export interface RingOptions {
  /** The lead-up the ring keeps, at least: the last windowMs of capture. */
  windowMs: number;
  /** The most bytes of serialized events the ring holds. */
  maxBytes: number;
  /** The clock, for tests. Default Date.now. */
  now?: () => number;
}

export class CaptureRing {
  private segments: Segment[] = [];
  private total = 0;
  private anchor: number | null = null;
  private headless = false;
  private oversize = false;
  private readonly now: () => number;

  constructor(private readonly options: RingOptions) {
    this.now = options.now ?? (() => Date.now());
  }

  /** Bytes of serialized events held. Never more than maxBytes after a push returns. */
  get bytes(): number {
    return this.total;
  }

  /** Events held, across every segment. */
  get size(): number {
    return this.segments.reduce((n, s) => n + s.events.length, 0);
  }

  /** Segments held, each opening with a full snapshot. */
  get segmentCount(): number {
    return this.segments.length;
  }

  /** True when the page's bare snapshot is over the cap on its own: the ring holds nothing and asks for no checkout. */
  get overflowed(): boolean {
    return this.oversize;
  }

  /** Whether the recorder should take a full snapshot now: the ring lost its head, or (before the trigger) the newest
   *  segment is a window old. */
  checkoutDue(): boolean {
    if (this.oversize) return false;
    if (this.headless) return true;
    const last = this.segments[this.segments.length - 1];
    return this.anchor === null && last !== undefined && this.now() - last.startedAt >= this.options.windowMs;
  }

  /** Add one serialized event. `checkout` marks the first event of a fresh full snapshot. */
  push(serialized: string, checkout = false): void {
    if (checkout || (this.segments.length === 0 && !this.headless)) {
      this.segments.push({ startedAt: this.now(), events: [], bytes: 0 });
      this.headless = false;
    } else if (this.headless) {
      return;
    }
    const segment = this.segments[this.segments.length - 1];
    const bytes = byteLength(serialized);
    segment.events.push(serialized);
    segment.bytes += bytes;
    this.total += bytes;
    this.trim();
  }

  /** The session was triggered at `at`: from now on the window is anchored there, so the lead-up is kept. */
  anchorAt(at: number): void {
    this.anchor ??= at;
    this.trim();
  }

  /** Apply both bounds now (the recorder calls this on its timer as well as on every push). */
  trim(): void {
    const cutoff = (this.anchor ?? this.now()) - this.options.windowMs;
    while (this.segments.length > 1 && this.segments[1].startedAt <= cutoff) this.dropOldest();
    while (this.total > this.options.maxBytes && this.segments.length > 1) this.dropOldest();
    if (this.total > this.options.maxBytes) {
      // The newest segment alone is over the cap. If it is no more than its snapshot (rrweb's Meta and FullSnapshot),
      // another checkout would only overflow again: stop asking for one.
      if (this.segments[0].events.length <= 2) this.oversize = true;
      this.dropOldest();
      this.headless = true;
    }
  }

  /** Everything held, one array of serialized events per segment, oldest first; the ring is left empty. */
  drain(): string[][] {
    const out = this.segments.map((s) => s.events);
    this.clear();
    return out;
  }

  /** Discard everything held. */
  clear(): void {
    this.segments = [];
    this.total = 0;
  }

  private dropOldest(): void {
    const dropped = this.segments.shift();
    if (dropped) this.total -= dropped.bytes;
  }
}
