import { describe, expect, it } from "vitest";
import { guard, problemMessage, timeout } from "./net";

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

describe("problemMessage", () => {
  const problem = { title: "One or more validation errors occurred.", status: 400, errors: { q: ["unknown is: value 'bogus'"], limit: ["limit must be at least 1"] } };

  it("joins every message of a validation problem", () => {
    expect(problemMessage(problem)).toBe("unknown is: value 'bogus'; limit must be at least 1");
  });

  it("reads only the named parameters when asked", () => {
    expect(problemMessage(problem, ["q"])).toBe("unknown is: value 'bogus'");
    expect(problemMessage(problem, ["sort"])).toBeNull();
  });

  it("uses a plain string body or a problem detail as is", () => {
    expect(problemMessage("  bad term  ")).toBe("bad term");
    expect(problemMessage({ detail: "too large" })).toBe("too large");
  });

  it("is null when the body says nothing usable", () => {
    expect(problemMessage(undefined)).toBeNull();
    expect(problemMessage("")).toBeNull();
    expect(problemMessage({ errors: { q: [""] } })).toBeNull();
    expect(problemMessage({ title: "Bad Request" })).toBeNull();
  });
});
