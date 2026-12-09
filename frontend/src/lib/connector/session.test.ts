import { describe, expect, it } from "vitest";
import {
  SESSION_COOKIE,
  SESSION_STORAGE_KEY,
  isValidSessionId,
  resolveSessionId,
  sessionCookie,
  writeSessionCookie,
  type SessionStore,
} from "./session";

function memoryStore(initial: Record<string, string> = {}): SessionStore & { data: Record<string, string> } {
  const data = { ...initial };
  return {
    data,
    getItem: (k) => data[k] ?? null,
    setItem: (k, v) => {
      data[k] = v;
    },
  };
}

describe("isValidSessionId", () => {
  it.each([
    ["6f1c2a0e-1111-4c4c-9a9a-0123456789ab", true],
    ["abcdefgh", true],
    ["a.b_c-d.e", true],
    ["abcdefg", false],
    ["has spaces in it", false],
    ["x".repeat(129), false],
    [null, false],
    [42, false],
  ])("%s -> %s", (value, valid) => {
    expect(isValidSessionId(value)).toBe(valid);
  });
});

describe("resolveSessionId", () => {
  it("keeps the tab's stored session", () => {
    const store = memoryStore({ [SESSION_STORAGE_KEY]: "stored-session-1" });
    expect(resolveSessionId(store, () => "minted-session-1")).toBe("stored-session-1");
  });

  it("mints and stores a session when there is none or it is malformed", () => {
    const empty = memoryStore();
    expect(resolveSessionId(empty, () => "minted-session-1")).toBe("minted-session-1");
    expect(empty.data[SESSION_STORAGE_KEY]).toBe("minted-session-1");

    const bad = memoryStore({ [SESSION_STORAGE_KEY]: "bad" });
    expect(resolveSessionId(bad, () => "minted-session-2")).toBe("minted-session-2");
  });

  it("still mints when storage is missing or throws", () => {
    expect(resolveSessionId(null, () => "minted-session-3")).toBe("minted-session-3");
    const throwing: SessionStore = {
      getItem: () => {
        throw new Error("denied");
      },
      setItem: () => {
        throw new Error("denied");
      },
    };
    expect(resolveSessionId(throwing, () => "minted-session-4")).toBe("minted-session-4");
  });

  it("mints a UUID by default", () => {
    expect(resolveSessionId(memoryStore())).toMatch(/^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/);
  });
});

describe("the session cookie", () => {
  it("is a site-wide Lax session cookie, Secure over https", () => {
    expect(sessionCookie("abc-12345", false)).toBe(`${SESSION_COOKIE}=abc-12345; Path=/; SameSite=Lax`);
    expect(sessionCookie("abc-12345", true)).toBe(`${SESSION_COOKIE}=abc-12345; Path=/; SameSite=Lax; Secure`);
  });

  it("is written to the document, and a refusing document is tolerated", () => {
    const doc = { cookie: "" };
    writeSessionCookie(doc, "abc-12345", false);
    expect(doc.cookie).toContain(`${SESSION_COOKIE}=abc-12345`);

    const refusing = {
      get cookie() {
        return "";
      },
      set cookie(_v: string) {
        throw new Error("cookies disabled");
      },
    };
    expect(() => writeSessionCookie(refusing, "abc-12345", true)).not.toThrow();
  });
});
