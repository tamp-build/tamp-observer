import { describe, expect, it } from "vitest";
import {
  contextRows,
  frameLocation,
  splitFrames,
  symbolicationStatus,
  symbolsHref,
  type FrameView,
  type StackView,
} from "./stacktrace";

// The stack-trace panel's display logic (TOBS-27). The API decides what is symbolicated; these pin how that
// truth reaches the header (pill, descriptor, warning + Symbols link) and how source context is numbered.

function frame(over: Partial<FrameView> = {}): FrameView {
  return {
    function: "fn",
    file: "app.min.js",
    line: 1,
    inApp: true,
    column: 555,
    symbolicated: false,
    generated: null,
    context: null,
    ...over,
  };
}

function stack(over: Partial<StackView> = {}): StackView {
  return {
    errorType: "TypeError",
    message: "boom",
    symbolicated: false,
    source: "raw",
    frames: [frame()],
    raw: "at fn (https://h/app.min.js:1:555)",
    versionId: "v-1",
    version: "1.4.2",
    missingArtifacts: [],
    ...over,
  };
}

describe("symbolicationStatus", () => {
  it("reports a fully symbolicated stack with its source and release", () => {
    const s = symbolicationStatus(stack({ symbolicated: true, source: "source map app.min.js" }));
    expect(s).toEqual({ kind: "symbolicated", label: "Symbolicated", detail: "source map app.min.js · 1.4.2", warn: false });
  });

  it("warns when the release has no artifact for a bundle", () => {
    const s = symbolicationStatus(stack({ missingArtifacts: ["app.min.js", "vendor.min.js"] }));
    expect(s.kind).toBe("missing");
    expect(s.warn).toBe(true);
    expect(s.detail).toBe("no source map for app.min.js, vendor.min.js · 1.4.2");
  });

  it("warns on a partly symbolicated stack", () => {
    const s = symbolicationStatus(stack({ symbolicated: true, source: "source map app.min.js", missingArtifacts: ["vendor.min.js"] }));
    expect(s.kind).toBe("partial");
    expect(s.warn).toBe(true);
    expect(s.detail).toBe("source map app.min.js; no source map for vendor.min.js · 1.4.2");
  });

  it("does not warn when there is nothing a source map could apply to", () => {
    const s = symbolicationStatus(stack({ version: null }));
    expect(s).toEqual({ kind: "raw", label: "Not symbolicated", detail: "frames as captured", warn: false });
    expect(symbolicationStatus(stack()).detail).toBe("frames as captured · 1.4.2");
  });

  it("tolerates a symbolicated stack without a source descriptor or version", () => {
    const s = symbolicationStatus(stack({ symbolicated: true, source: null, version: null }));
    expect(s.detail).toBe("source map");
  });
});

describe("symbolsHref", () => {
  it("links to the release's symbols", () => {
    expect(symbolsHref("p 1", "v/2")).toBe("/p/p%201/settings/symbols?version=v%2F2");
  });
  it("links to the page itself without a release", () => {
    expect(symbolsHref("p1", null)).toBe("/p/p1/settings/symbols");
  });
});

describe("frameLocation", () => {
  it("joins file, line and column", () => {
    expect(frameLocation(frame({ file: "src/cart.ts", line: "11", column: 15 }))).toBe("src/cart.ts:11:15");
  });
  it("drops what the frame lacks", () => {
    expect(frameLocation(frame({ column: null }))).toBe("app.min.js:1");
    expect(frameLocation(frame({ line: null }))).toBe("app.min.js");
    expect(frameLocation(frame({ file: null }))).toBeNull();
  });
});

describe("contextRows", () => {
  it("numbers the context and marks the failing line", () => {
    const rows = contextRows(frame({ line: 5, context: { startLine: 3, lines: ["a", "b", "c", "d", "e"] } }));
    expect(rows.map((r) => r.n)).toEqual([3, 4, 5, 6, 7]);
    expect(rows.filter((r) => r.failing)).toEqual([{ n: 5, text: "c", failing: true }]);
  });
  it("is empty without context", () => {
    expect(contextRows(frame())).toEqual([]);
    expect(contextRows(frame({ context: { startLine: 1, lines: [] } }))).toEqual([]);
  });
  it("marks nothing when the frame has no line", () => {
    expect(contextRows(frame({ line: null, context: { startLine: 1, lines: ["x"] } }))[0].failing).toBe(false);
  });
});

describe("splitFrames", () => {
  it("separates in-app from framework frames, keeping order", () => {
    const a = frame({ function: "a" });
    const b = frame({ function: "b", inApp: false });
    const c = frame({ function: "c" });
    expect(splitFrames([a, b, c])).toEqual({ inApp: [a, c], framework: [b] });
  });
});
