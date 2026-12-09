import { describe, expect, it } from "vitest";
import { requestFailed, topIssueCell } from "./overview";

describe("topIssueCell", () => {
  it("reads not grouped / none on a successful load", () => {
    expect(topIssueCell(3, false)).toBe("not grouped");
    expect(topIssueCell(0, false)).toBe("none");
  });
  it("reads unavailable on a failed load, whatever the error count", () => {
    expect(topIssueCell(3, true)).toBe("unavailable");
    expect(topIssueCell(0, true)).toBe("unavailable");
  });
});

describe("requestFailed", () => {
  it("is false for a successful response with data, including an empty list", () => {
    expect(requestFailed({ data: [], response: { ok: true } })).toBe(false);
  });
  it("is true for an error body, a non-ok status or no data", () => {
    expect(requestFailed({ error: { title: "x" }, response: { ok: false } })).toBe(true);
    expect(requestFailed({ data: [], response: { ok: false } })).toBe(true);
    expect(requestFailed({})).toBe(true);
  });
});
