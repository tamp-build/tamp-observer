import { describe, expect, it } from "vitest";
import { mobileTabs, regressionRelease, withoutSearchFlag } from "./mobile";

describe("mobileTabs", () => {
  it("lists the design's four tabs in order with project hrefs", () => {
    const tabs = mobileTabs("/p/x", "overview", "");
    expect(tabs.map((t) => t.label)).toEqual(["Issues", "Alerts", "Overview", "Search"]);
    expect(tabs.map((t) => t.href)).toEqual(["/p/x/issues", "/p/x/alerts", "/p/x", "/p/x/issues?search=1"]);
    expect(tabs.filter((t) => t.on).map((t) => t.name)).toEqual(["overview"]);
  });
  it("marks Search, not Issues, while the search flag is set on the issues route", () => {
    expect(mobileTabs("/p/x", "issues", "?env=prod&search=1").filter((t) => t.on).map((t) => t.name)).toEqual(["search"]);
    expect(mobileTabs("/p/x", "issues", "?env=prod").filter((t) => t.on).map((t) => t.name)).toEqual(["issues"]);
  });
  it("ignores the search flag on other routes", () => {
    expect(mobileTabs("/p/x", "alerts", "?search=1").filter((t) => t.on).map((t) => t.name)).toEqual(["alerts"]);
  });
});

describe("regressionRelease", () => {
  const r = (version: string, regressedIssues: number | string) => ({ version, serviceName: "api", deployedAtUtc: "", regressedIssues });
  it("picks the newest release that brought issues back", () => {
    expect(regressionRelease([r("1.9", 0), r("1.8.2", "3"), r("1.8.1", 1)])?.version).toBe("1.8.2");
  });
  it("is null when no release accounts for a regression, or there are no releases", () => {
    expect(regressionRelease([r("1.9", 0)])).toBeNull();
    expect(regressionRelease(null)).toBeNull();
  });
});

describe("withoutSearchFlag", () => {
  it("drops only the search flag", () => {
    expect(withoutSearchFlag("?env=prod&search=1&q=x")).toBe("?env=prod&q=x");
    expect(withoutSearchFlag("?search=1")).toBe("");
  });
});
