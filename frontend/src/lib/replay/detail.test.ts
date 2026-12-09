import { describe, expect, it } from "vitest";
import { loadSessionDetail } from "./detail";

const res = (status: number, statusText = "") => ({ ok: status >= 200 && status < 300, status, statusText });

describe("loadSessionDetail", () => {
  it("returns the detail on success", async () => {
    expect(await loadSessionDetail(async () => ({ data: { a: 1 }, response: res(200) }))).toEqual({ detail: { a: 1 }, error: null });
  });

  it("treats a 404 as silently absent", async () => {
    expect(await loadSessionDetail(async () => ({ response: res(404, "Not Found") }))).toEqual({ detail: null, error: null });
  });

  it("surfaces 403 and 500 as visible errors", async () => {
    expect((await loadSessionDetail(async () => ({ response: res(403, "Forbidden") }))).error).toBe("403 Forbidden");
    expect((await loadSessionDetail(async () => ({ response: res(500, "Internal Server Error") }))).error).toBe("500 Internal Server Error");
  });

  it("surfaces a thrown fetch as an error", async () => {
    const out = await loadSessionDetail(async () => {
      throw new Error("boom");
    });
    expect(out).toEqual({ detail: null, error: "network error" });
  });
});
