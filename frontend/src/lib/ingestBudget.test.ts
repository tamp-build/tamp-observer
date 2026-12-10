import { afterEach, describe, expect, it, vi } from "vitest";
import {
  byteLength,
  clip,
  fitBatch,
  INGEST_MIN_BYTES_PER_SECOND,
  INGEST_TIMEOUT_CEILING_MS,
  INGEST_TIMEOUT_FLOOR_MS,
  ingestDeadline,
  ingestTimeoutMs,
  KEEPALIVE_ALLOWANCE_BYTES,
  RELAY_KEEPALIVE_BUDGET_BYTES,
  REPLAY_KEEPALIVE_BUDGET_BYTES,
} from "./ingestBudget";

describe("ingestTimeoutMs", () => {
  it("gives a small body the floor, adds a second per slowest-link second of body, and stops at the ceiling", () => {
    expect(ingestTimeoutMs(0)).toBe(INGEST_TIMEOUT_FLOOR_MS);
    expect(ingestTimeoutMs(-5)).toBe(INGEST_TIMEOUT_FLOOR_MS);
    expect(ingestTimeoutMs(INGEST_MIN_BYTES_PER_SECOND)).toBe(INGEST_TIMEOUT_FLOOR_MS + 1000);
    expect(ingestTimeoutMs(1024 * 1024)).toBe(INGEST_TIMEOUT_FLOOR_MS + 64_000);
    expect(ingestTimeoutMs(50 * 1024 * 1024)).toBe(INGEST_TIMEOUT_CEILING_MS);
  });

  it("never shrinks as the body grows", () => {
    let last = 0;
    for (let bytes = 0; bytes < 4 * 1024 * 1024; bytes += 37 * 1024) {
      const ms = ingestTimeoutMs(bytes);
      expect(ms).toBeGreaterThanOrEqual(last);
      last = ms;
    }
  });
});

describe("ingestDeadline", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("aborts its signal at the deadline and says it expired", async () => {
    vi.useFakeTimers();
    const d = ingestDeadline(0);
    await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_FLOOR_MS - 1);
    expect(d.signal.aborted).toBe(false);
    expect(d.expired()).toBe(false);
    await vi.advanceTimersByTimeAsync(1);
    expect(d.signal.aborted).toBe(true);
    expect(d.expired()).toBe(true);
    expect((d.signal.reason as DOMException).name).toBe("TimeoutError");
  });

  it("never fires once cleared", async () => {
    vi.useFakeTimers();
    const d = ingestDeadline(0);
    d.clear();
    await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_CEILING_MS);
    expect(d.signal.aborted).toBe(false);
    expect(d.expired()).toBe(false);
  });
});

describe("keepalive shares", () => {
  it("splits the page's 64 KiB between the recorder and the relay with nothing over", () => {
    expect(KEEPALIVE_ALLOWANCE_BYTES).toBe(64 * 1024);
    expect(REPLAY_KEEPALIVE_BUDGET_BYTES + RELAY_KEEPALIVE_BUDGET_BYTES).toBe(KEEPALIVE_ALLOWANCE_BYTES);
    expect(RELAY_KEEPALIVE_BUDGET_BYTES).toBe(16 * 1024);
  });

  it("counts UTF-8 bytes, not characters", () => {
    expect(byteLength("abc")).toBe(3);
    expect(byteLength("€")).toBe(3);
  });
});

describe("fitBatch", () => {
  const envelope = { sessionId: "s", userAgent: "ua" };
  const events = Array.from({ length: 10 }, (_, i) => ({ message: `m${i}`, stack: "x".repeat(1000) }));

  it("takes everything that fits, and its body is the envelope plus those events, byte for byte", () => {
    const fitted = fitBatch(envelope, events, 25, 1024 * 1024);
    expect(fitted.take).toBe(10);
    expect(fitted.body).toBe(JSON.stringify({ ...envelope, events }));
    expect(fitted.bytes).toBe(byteLength(fitted.body));
  });

  it("stops at the byte limit, oldest first, and the body it returns is within it", () => {
    const fitted = fitBatch(envelope, events, 25, 3500);
    expect(fitted.take).toBe(3);
    expect(fitted.bytes).toBeLessThanOrEqual(3500);
    expect(fitted.bytes).toBe(byteLength(fitted.body));
    expect(JSON.parse(fitted.body)).toEqual({ ...envelope, events: events.slice(0, 3) });
  });

  it("stops at the event limit", () => {
    expect(fitBatch(envelope, events, 4, 1024 * 1024).take).toBe(4);
  });

  it("takes nothing when the first event does not fit, rather than skipping it", () => {
    const fitted = fitBatch(envelope, [{ big: "x".repeat(5000) }, { small: 1 }], 25, 1000);
    expect(fitted.take).toBe(0);
    expect(JSON.parse(fitted.body)).toEqual({ ...envelope, events: [] });
  });

  it("handles an empty envelope and multi-byte content", () => {
    const fitted = fitBatch({}, ["€€"], 25, 100);
    expect(fitted.body).toBe('{"events":["€€"]}');
    expect(fitted.bytes).toBe(byteLength(fitted.body));
  });
});

describe("clip", () => {
  it("leaves a string at the limit alone and marks a cut one with an ellipsis", () => {
    expect(clip("abcde", 5)).toBe("abcde");
    expect(clip("abcdef", 5)).toBe("abcd…");
  });
});
