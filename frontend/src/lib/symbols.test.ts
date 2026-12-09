import { describe, expect, it } from "vitest";
import {
  ciUploadCommand,
  generatedFileFor,
  hasMap,
  missingSummary,
  pickVersion,
  requestFailure,
  sourceMapProblem,
  versionLabel,
  versionParam,
  withVersionParam,
  type MissingScripts,
  type SymbolVersion,
} from "./symbols";

const v = (id: string, maps: string[] = [], serviceName: string | null = "web"): SymbolVersion => ({
  versionId: id,
  serviceId: "s1",
  serviceName,
  version: `1.${id}`,
  sequence: 1,
  maps: maps.map((f, i) => ({
    id: `m${i}`,
    versionId: id,
    generatedFile: f,
    bytes: 10,
    uploadedAtUtc: "2026-12-01T00:00:00Z",
    uploadedBy: null,
  })),
});

describe("pickVersion", () => {
  const list = [v("b"), v("a")];

  it("selects the requested release, case-insensitively", () => {
    expect(pickVersion(list, "a")?.versionId).toBe("a");
    expect(pickVersion([v("ABC")], "abc")?.versionId).toBe("ABC");
  });

  it("falls back to the newest release when the request is absent or unknown", () => {
    expect(pickVersion(list, null)?.versionId).toBe("b");
    expect(pickVersion(list, "zzz")?.versionId).toBe("b");
  });

  it("is null with no releases", () => {
    expect(pickVersion([], "a")).toBeNull();
  });
});

describe("version query parameter", () => {
  it("reads ?version=", () => {
    expect(versionParam("?version=abc&range=24h")).toBe("abc");
    expect(versionParam("?version=%20")).toBeNull();
    expect(versionParam("")).toBeNull();
  });

  it("sets ?version= and keeps the other parameters", () => {
    expect(withVersionParam("?range=24h&version=old", "new")).toBe("?range=24h&version=new");
    expect(withVersionParam("", "x")).toBe("?version=x");
  });
});

describe("labels and file names", () => {
  it("labels a release with its service when known", () => {
    expect(versionLabel({ serviceName: "web", version: "1.4.2" })).toBe("web 1.4.2");
    expect(versionLabel({ serviceName: null, version: "1.4.2" })).toBe("1.4.2");
  });

  it("derives the generated file from the map file name", () => {
    expect(generatedFileFor("app.min.js.map")).toBe("app.min.js");
    expect(generatedFileFor("dist/assets/Chunk.JS.MAP")).toBe("Chunk.JS");
    expect(generatedFileFor("C:\\build\\vendor.js.map")).toBe("vendor.js");
    expect(generatedFileFor("app.min.js")).toBe("app.min.js");
  });

  it("knows whether a file already has a map", () => {
    expect(hasMap(v("a", ["app.min.js"]), "app.min.js")).toBe(true);
    expect(hasMap(v("a", ["app.min.js"]), "vendor.js")).toBe(false);
    expect(hasMap(null, "app.min.js")).toBe(false);
  });
});

describe("sourceMapProblem", () => {
  it("accepts a Source Map v3", () => {
    expect(sourceMapProblem('{"version":3,"sources":["a.ts"],"names":[],"mappings":"AAAA"}')).toBeNull();
  });

  it("explains what is wrong otherwise", () => {
    expect(sourceMapProblem("not json")).toMatch(/not JSON/);
    expect(sourceMapProblem("[1]")).toMatch(/not a source map object/);
    expect(sourceMapProblem("null")).toMatch(/not a source map object/);
    expect(sourceMapProblem('{"version":2,"sources":[],"mappings":""}')).toMatch(/v3/);
    expect(sourceMapProblem('{"version":3,"sources":[]}')).toMatch(/mappings/);
    expect(sourceMapProblem('{"version":3,"mappings":""}')).toMatch(/sources/);
  });
});

describe("missingSummary", () => {
  const m = (known: boolean, scanned: number, files: string[], browserScripts = Math.max(1, files.length)): MissingScripts => ({
    versionId: "a",
    known,
    stacksScanned: scanned,
    scripts: files.map((file) => ({ file, stacks: 1 })),
    browserScripts,
  });

  it("is honest when the tier cannot answer", () => {
    expect(missingSummary(m(false, 0, []))).toMatch(/cannot be listed/);
  });

  it("covers no stacks, all mapped, and missing scripts", () => {
    expect(missingSummary(null)).toBe("");
    expect(missingSummary(m(true, 0, []))).toMatch(/No stack traces/);
    expect(missingSummary(m(true, 1, [], 2))).toBe("Every browser script in 1 recent stack trace has a source map.");
    expect(missingSummary(m(true, 3, ["vendor.js"]))).toBe("1 script in 3 recent stack traces has no source map.");
    expect(missingSummary({ ...m(true, 2, ["a.js", "b.js"]), stacksScanned: "2" })).toBe(
      "2 scripts in 2 recent stack traces have no source map.",
    );
  });
});

// TOBS-147: a server-only release read "Every browser script in 1 recent stack trace has a source map".
describe("missingSummary for a release with no browser scripts", () => {
  it("says there are none rather than that all are mapped", () => {
    const serverOnly: MissingScripts = { versionId: "a", known: true, stacksScanned: 1, scripts: [], browserScripts: 0 };
    expect(missingSummary(serverOnly)).toBe("No browser scripts in 1 recent stack trace: there is nothing here for a source map to apply to.");
    expect(missingSummary({ ...serverOnly, stacksScanned: "3", browserScripts: "0" })).toMatch(/^No browser scripts in 3 recent stack traces/);
  });
});

describe("ciUploadCommand", () => {
  it("builds the PUT a CI job runs with its machine token", () => {
    const cmd = ciUploadCommand("https://observer.example.test", "p1", "v1", "app.min.js");
    expect(cmd).toContain('-X PUT "https://observer.example.test/api/projects/p1/versions/v1/symbols?file=app.min.js"');
    expect(cmd).toContain("Bearer $OBSERVER_TOKEN");
    expect(cmd).toContain("--data-binary @dist/app.min.js.map");
  });

  it("defaults the file", () => {
    expect(ciUploadCommand("", "p", "v")).toContain("file=app.min.js");
  });
});

describe("requestFailure", () => {
  it("shows the server's problem detail for a 413, which states the size limit", () => {
    const problem = {
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.14",
      title: "Source map too large",
      status: 413,
      detail: "this server accepts source maps up to 20 MB (20971520 bytes)",
    };
    expect(requestFailure("Upload", 413, "Payload Too Large", problem)).toBe(
      "Upload failed: this server accepts source maps up to 20 MB (20971520 bytes).",
    );
  });

  it("does not double a full stop the detail already ends with", () => {
    expect(requestFailure("Upload", 415, "Unsupported Media Type", { detail: "send application/json." })).toBe(
      "Upload failed: send application/json.",
    );
  });

  it("falls back to the status line when the body has no detail (a proxy's own error page)", () => {
    expect(requestFailure("Upload", 413, "Payload Too Large", "<html>413 Request Entity Too Large</html>")).toBe(
      "Upload failed (413 Payload Too Large).",
    );
    expect(requestFailure("Upload", 413, "Payload Too Large", { title: "Source map too large" })).toBe(
      "Upload failed (413 Payload Too Large).",
    );
    expect(requestFailure("Upload", 413, "Payload Too Large", { detail: "   " })).toBe(
      "Upload failed (413 Payload Too Large).",
    );
    expect(requestFailure("Upload", 500, "", undefined)).toBe("Upload failed (500).");
  });
});
