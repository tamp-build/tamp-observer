import { describe, expect, it } from "vitest";
import { guard, timeout } from "./net";

describe("guard", () => {
  it("answers null for a successful load", async () => {
    expect(await guard("ctx", async () => ({ ok: true, status: 200, statusText: "OK" }))).toBeNull();
  });

  it("turns a failed load into the status line an ErrorState shows", async () => {
    expect(await guard("ctx", async () => ({ ok: false, status: 503, statusText: "Service Unavailable" }))).toBe(
      "503 Service Unavailable",
    );
  });

  it("does not leave a trailing space when the status text is empty (HTTP/2 sends none)", async () => {
    expect(await guard("ctx", async () => ({ ok: false, status: 500, statusText: "" }))).toBe("500");
  });
});

describe("timeout", () => {
  it("adds nothing to the request: the observability adapter owns the default timeout", () => {
    expect(timeout()).toEqual({});
  });
});
