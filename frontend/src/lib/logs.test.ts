import { describe, expect, it } from "vitest";
import { mergeTail } from "./logs";

// TOBS-150: the tail follows received order and may repeat rows near "now", so a page is merged by id.
const held = [
  { id: "c", body: "newest held" },
  { id: "b", body: "middle" },
  { id: "a", body: "oldest held" },
];

describe("mergeTail", () => {
  it("puts an oldest-first page on top of a newest-first list without mutating either", () => {
    const page = [{ id: "d" }, { id: "e" }];
    const rows = [...held];
    expect(mergeTail(rows, page).map((r) => r.id)).toEqual(["e", "d", "c", "b", "a"]);
    expect(page.map((r) => r.id)).toEqual(["d", "e"]);
    expect(rows).toHaveLength(3);
  });

  it("drops rows the list already holds, so a repeated poll adds nothing twice", () => {
    const page = [{ id: "b" }, { id: "c" }, { id: "d" }];
    expect(mergeTail(held, page).map((r) => r.id)).toEqual(["d", "c", "b", "a"]);
    // The same poll again: nothing new.
    const once = mergeTail(held, page);
    expect(mergeTail(once, page)).toEqual(once);
  });

  it("drops a repeat within one page", () => {
    expect(mergeTail([], [{ id: "x" }, { id: "x" }, { id: "y" }]).map((r) => r.id)).toEqual(["y", "x"]);
  });

  it("keeps a late arrival on top even though its event time is older than every row held", () => {
    const late = { id: "late", timeUnixNano: "1" };
    const rows = [{ id: "n", timeUnixNano: "1796822528155327300" }];
    expect(mergeTail(rows, [late]).map((r) => r.id)).toEqual(["late", "n"]);
  });
});
