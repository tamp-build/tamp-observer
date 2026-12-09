import { describe, expect, it } from "vitest";
import { areasFrom, nextSort, queryTerm, ratePct, releaseQuery, releaseTrend, setTerm, tabFor, termValues, tokenize } from "./issueQuery";

describe("tokenize", () => {
  it("splits on whitespace and keeps quoted runs together", () => {
    expect(tokenize('  is:open  service:"orders api" "statement timeout" x ')).toEqual([
      "is:open",
      'service:"orders api"',
      '"statement timeout"',
      "x",
    ]);
  });
  it("is empty for an empty query", () => {
    expect(tokenize("")).toEqual([]);
  });
});

describe("termValues", () => {
  it("collects a key's values across terms and comma lists, case-insensitively", () => {
    expect(termValues("SERVICE:api,web service:\"orders api\" area:x", "service")).toEqual(["api", "web", "orders api"]);
  });
  it("ignores quoted keys and unknown keys", () => {
    expect(termValues('"service:api" foo:bar', "service")).toEqual([]);
  });
  it("knows the id: key for issue short ids (TOBS-65)", () => {
    expect(termValues("id:1042,7 ISS-9 timeout", "id")).toEqual(["1042", "7"]);
    expect(setTerm("id:1 timeout", "id", "1042")).toBe("timeout id:1042");
  });
});

describe("setTerm", () => {
  it("replaces every term for the key and appends the new one last", () => {
    expect(setTerm("service:a timeout service:b is:open", "service", "api")).toBe("timeout is:open service:api");
  });
  it("quotes values with spaces", () => {
    expect(setTerm("", "area", "core billing")).toBe('area:"core billing"');
  });
  it("drops the key when the value is null or blank", () => {
    expect(setTerm("area:x timeout", "area", null)).toBe("timeout");
    expect(setTerm("area:x", "area", "  ")).toBe("");
  });
  it("leaves free text that merely contains a colon alone", () => {
    expect(setTerm("57014: area:x", "area", "y")).toBe("57014: area:y");
  });
});

describe("tabFor", () => {
  it("maps a single is: value to its tab", () => {
    expect(tabFor("is:regressed timeout")).toBe("Regressed");
    expect(tabFor("is:ignored")).toBe("Muted");
    expect(tabFor("IS:Resolved")).toBe("Resolved");
  });
  it("is null for is:open, several statuses, unknown values or no is: term", () => {
    expect(tabFor("is:open")).toBeNull();
    expect(tabFor("is:resolved,muted")).toBeNull();
    expect(tabFor("is:nope")).toBeNull();
    expect(tabFor("timeout")).toBeNull();
  });
});

describe("nextSort", () => {
  it("cycles last, events, first", () => {
    expect(nextSort("last")).toBe("events");
    expect(nextSort("events")).toBe("first");
    expect(nextSort("first")).toBe("last");
  });
});

describe("areasFrom", () => {
  it("dedupes, trims, drops empties and sorts", () => {
    expect(areasFrom(["billing", null, " core ", "", undefined, "billing"])).toEqual(["billing", "core"]);
  });
  it("treats names differing only in case as one, keeping the first spelling", () => {
    expect(areasFrom(["billing", "payments", "Billing", "Edge"])).toEqual(["billing", "Edge", "payments"]);
  });
});

describe("releaseTrend", () => {
  it("is unknown when either side has no traffic", () => {
    expect(releaseTrend(null, 0.2)).toBe("unknown");
    expect(releaseTrend(0.1, undefined)).toBe("unknown");
  });
  it("needs a full percentage point to call a direction", () => {
    expect(releaseTrend(0.11, 0.3)).toBe("worse");
    expect(releaseTrend(0.3, 0.11)).toBe("better");
    expect(releaseTrend(0.1, 0.105)).toBe("same");
  });
});

describe("ratePct", () => {
  it("formats rates and names missing traffic", () => {
    expect(ratePct(null)).toBe("no traffic");
    expect(ratePct(0)).toBe("0%");
    expect(ratePct(0.054)).toBe("5.4%");
    expect(ratePct(0.3)).toBe("30%");
  });
});

describe("queryTerm / releaseQuery", () => {
  it("leaves plain values bare", () => {
    expect(queryTerm("version", "1.2.3")).toBe("version:1.2.3");
  });
  it("quotes values with whitespace or a comma", () => {
    expect(queryTerm("service", "order api")).toBe('service:"order api"');
    expect(queryTerm("version", "1.0,beta")).toBe('version:"1.0,beta"');
  });
  it("drops embedded quotes the grammar cannot escape", () => {
    expect(queryTerm("service", 'a "b" c')).toBe('service:"a b c"');
  });
  it("builds a release query that tokenizes into exactly two terms and reads back", () => {
    const q = releaseQuery("1.0 rc 1", "order api");
    expect(q).toBe('version:"1.0 rc 1" service:"order api"');
    expect(tokenize(q)).toHaveLength(2);
    expect(termValues(q, "version")).toEqual(["1.0 rc 1"]);
    expect(termValues(q, "service")).toEqual(["order api"]);
  });
  it("setTerm quotes through the same rule", () => {
    expect(setTerm("", "service", "a,b")).toBe('service:"a,b"');
  });
});
