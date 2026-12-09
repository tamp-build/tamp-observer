import { describe, expect, it } from "vitest";
import { olderCursor, prependTail, tailCursor } from "./logs";

// TOBS-139: the cursors are the exact decimal strings the API sent, never routed through a Number. Every value here is
// above 2^53, where Number() would move it by up to a couple of hundred nanoseconds.
const newest = { id: "c", timeUnixNano: "1796822528155327300" };
const middle = { id: "b", timeUnixNano: "1796822528155327200" };
const oldest = { id: "a", timeUnixNano: "1796822528155327100" };

describe("olderCursor", () => {
  it("is the oldest row held, exactly", () => {
    expect(olderCursor([newest, middle, oldest])).toBe("1796822528155327100");
    // What the old `Number(timeUnixNano)` cursor put on the wire: a different instant.
    expect(String(Number(oldest.timeUnixNano))).not.toBe("1796822528155327100");
  });
  it("is null with nothing loaded", () => {
    expect(olderCursor([])).toBeNull();
  });
});

describe("tailCursor", () => {
  it("is the newest row held, exactly", () => {
    expect(tailCursor([newest, middle, oldest], "0")).toBe("1796822528155327300");
  });
  it("falls back to the window start", () => {
    expect(tailCursor([], "1796822528000000000")).toBe("1796822528000000000");
  });
});

describe("prependTail", () => {
  it("puts an oldest-first page on top of a newest-first list without mutating either", () => {
    const page = [{ id: "d", timeUnixNano: "1796822528155327400" }, { id: "e", timeUnixNano: "1796822528155327500" }];
    const rows = [newest, middle, oldest];
    expect(prependTail(rows, page).map((r) => r.id)).toEqual(["e", "d", "c", "b", "a"]);
    expect(page.map((r) => r.id)).toEqual(["d", "e"]);
    expect(rows).toHaveLength(3);
  });
});
