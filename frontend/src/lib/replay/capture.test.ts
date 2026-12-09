import { describe, expect, it, vi } from "vitest";
import {
  CONSOLE_LEVELS,
  MAX_ARG,
  MAX_MESSAGE,
  consoleMessage,
  hookConsole,
  hookFetch,
  maskPath,
  mintTraceparent,
  scrubText,
  scrubUrl,
  shouldPropagate,
  shouldRecord,
  type ConsoleTarget,
  type FetchHolder,
  type NetworkRecord,
} from "./capture";

const ORIGIN = "https://observer.example";
const TRACE = "4bf92f3577b34da6a3ce929d0e0e4736";

describe("url scrubbing", () => {
  it("keeps only the path for same-origin and origin + path cross-origin", () => {
    expect(scrubUrl("/api/issues?token=abc#frag", ORIGIN)).toBe("/api/issues");
    expect(scrubUrl(`${ORIGIN}/api/x?q=1`, ORIGIN)).toBe("/api/x");
    expect(scrubUrl("https://user:pw@idp.example/token?code=secret", ORIGIN)).toBe("https://idp.example/token");
    expect(scrubUrl("http://[bad", ORIGIN)).toBe("(invalid url)");
  });
  it("masks every path segment under strict, keeping the separators and the cross-origin origin (TOBS-108)", () => {
    expect(maskPath("/p/42/issues/")).toBe("/*/**/******/");
    expect(maskPath("/")).toBe("/");
    expect(scrubUrl("/customers/jane-doe/orders?id=7#x", ORIGIN, true)).toBe("/*********/********/******");
    expect(scrubUrl("https://user:pw@idp.example/users/jane?code=1", ORIGIN, true)).toBe("https://idp.example/*****/****");
    expect(scrubUrl("/customers/jane-doe", ORIGIN, false)).toBe("/customers/jane-doe");
    expect(scrubUrl("http://[bad", ORIGIN, true)).toBe("(invalid url)");
  });
  it("reduces a data: URL to its media type at every level, never its payload (TOBS-109)", () => {
    for (const mask of [false, true]) {
      expect(scrubUrl("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB", ORIGIN, mask)).toBe("data:image/png");
      expect(scrubUrl("data:Text/HTML;charset=utf-8,<p>jane@example.com</p>", ORIGIN, mask)).toBe("data:text/html");
      expect(scrubUrl("data:application/vnd.api+json,{\"ssn\":\"123\"}", ORIGIN, mask)).toBe("data:application/vnd.api+json");
      expect(scrubUrl("data:image/svg+xml,%3Csvg%3E", ORIGIN, mask)).toBe("data:image/svg+xml");
      // No media type, or not one in the expected shape: the scheme alone.
      expect(scrubUrl("data:,jane@example.com", ORIGIN, mask)).toBe("data:");
      expect(scrubUrl("data:;base64,amFuZQ==", ORIGIN, mask)).toBe("data:");
      expect(scrubUrl("data:jane doe", ORIGIN, mask)).toBe("data:");
    }
  });

  it("reduces any other URL that is not http(s) to its scheme plus its origin where it has one (TOBS-109)", () => {
    for (const mask of [false, true]) {
      expect(scrubUrl("blob:https://app.example/4f1c2b3a-9d8e-4c7b-a6f5-0e1d2c3b4a59", ORIGIN, mask)).toBe("blob:https://app.example");
      expect(scrubUrl(`blob:${ORIGIN}/4f1c2b3a-9d8e-4c7b-a6f5-0e1d2c3b4a59`, ORIGIN, mask)).toBe(`blob:${ORIGIN}`);
      expect(scrubUrl("blob:null/4f1c2b3a", ORIGIN, mask)).toBe("blob:");
      expect(scrubUrl("wss://push.example/users/jane?token=abc", ORIGIN, mask)).toBe("wss://push.example");
      expect(scrubUrl("file:///home/jane/report.pdf", ORIGIN, mask)).toBe("file:");
      expect(scrubUrl("about:blank", ORIGIN, mask)).toBe("about:");
      expect(scrubUrl("mailto:jane@example.com", ORIGIN, mask)).toBe("mailto:");
      expect(scrubUrl("chrome-extension://abcdefghijklmnop/page.html", ORIGIN, mask)).toBe("chrome-extension:");
    }
  });

  it("skips the telemetry relays", () => {
    expect(shouldRecord("/ingest/replay", ORIGIN)).toBe(false);
    expect(shouldRecord(`${ORIGIN}/ingest/client`, ORIGIN)).toBe(false);
    expect(shouldRecord("https://other.example/ingest/replay", ORIGIN)).toBe(true);
    expect(shouldRecord("/api/me", ORIGIN)).toBe(true);
    expect(shouldRecord("http://[bad", ORIGIN)).toBe(true);
  });
  it("skips the embedder's own endpoints on any origin", () => {
    const own = ["https://other.example/observer/ingest/replay", "/relay/client", "http://[bad"];
    expect(shouldRecord("https://other.example/observer/ingest/replay", ORIGIN, own)).toBe(false);
    expect(shouldRecord(`${ORIGIN}/relay/client?x=1`, ORIGIN, own)).toBe(false);
    expect(shouldRecord("https://other.example/observer/api", ORIGIN, own)).toBe(true);
    expect(shouldRecord("https://third.example/observer/ingest/replay", ORIGIN, own)).toBe(true);
  });
  it("propagates trace context to our own API only", () => {
    expect(shouldPropagate("/api/me", ORIGIN)).toBe(true);
    expect(shouldPropagate("/config.json", ORIGIN)).toBe(false);
    expect(shouldPropagate("https://idp.example/api/x", ORIGIN)).toBe(false);
    expect(shouldPropagate("http://[bad", ORIGIN)).toBe(false);
  });
});

describe("mintTraceparent", () => {
  it("builds a sampled W3C traceparent", () => {
    const tp = mintTraceparent((n) => new Uint8Array(n).fill(0xab));
    expect(tp.traceId).toBe("ab".repeat(16));
    expect(tp.header).toBe(`00-${"ab".repeat(16)}-${"ab".repeat(8)}-01`);
  });
  it("never emits the invalid all-zero ids", () => {
    const tp = mintTraceparent((n) => new Uint8Array(n));
    expect(tp.header).toBe(`00-${"0".repeat(31)}1-${"0".repeat(15)}1-01`);
  });
  it("uses the platform random source by default", () => {
    expect(mintTraceparent().header).toMatch(/^00-[\da-f]{32}-[\da-f]{16}-01$/);
  });
});

function fetchHolder(respond: (req: Request) => Promise<Response>) {
  const seen: Request[] = [];
  const holder: FetchHolder = {
    fetch: (async (input: RequestInfo | URL) => {
      const req = input as Request;
      seen.push(req);
      return respond(req);
    }) as typeof fetch,
  };
  return { holder, seen };
}

function clock(...times: number[]) {
  let i = 0;
  return () => times[Math.min(i++, times.length - 1)];
}

describe("hookFetch", () => {
  it("records method, scrubbed path, status, duration and a minted trace id for our API", async () => {
    const { holder, seen } = fetchHolder(async () => new Response("{}", { status: 500 }));
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), {
      origin: ORIGIN,
      now: clock(100, 1310),
      mint: () => ({ header: `00-${TRACE}-00f067aa0ba902b7-01`, traceId: TRACE }),
    });

    const res = await holder.fetch(`${ORIGIN}/api/assessments?secret=1`, {
      method: "post",
      body: JSON.stringify({ password: "hunter2" }),
      headers: { Authorization: "Bearer xyz" },
    });

    expect(res.status).toBe(500);
    expect(out).toEqual([{ method: "POST", url: "/api/assessments", status: 500, durationMs: 1210, traceId: TRACE }]);
    // The request went out with the trace context, and nothing about its body or headers was recorded.
    expect(seen[0].headers.get("traceparent")).toBe(`00-${TRACE}-00f067aa0ba902b7-01`);
    expect(JSON.stringify(out)).not.toMatch(/hunter2|Bearer|secret/);
  });

  it("keeps a caller's own traceparent instead of minting", async () => {
    const { holder, seen } = fetchHolder(async () => new Response(null, { status: 204 }));
    const out: NetworkRecord[] = [];
    const mint = vi.fn();
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, now: clock(0, 5), mint });

    await holder.fetch(new Request(`${ORIGIN}/api/me`, { headers: { traceparent: `00-${TRACE.toUpperCase()}-00f067aa0ba902b7-01` } }));

    expect(mint).not.toHaveBeenCalled();
    expect(out[0]).toMatchObject({ method: "GET", status: 204, traceId: TRACE });
    expect(seen[0].headers.get("traceparent")).toContain(TRACE.toUpperCase());
  });

  it("does not add headers cross-origin and records the origin without the query", async () => {
    const { holder, seen } = fetchHolder(async () => new Response(null, { status: 200 }));
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, now: clock(0, 0) });

    await holder.fetch("https://idp.example/oauth/token?code=abc");

    expect(seen[0].headers.has("traceparent")).toBe(false);
    expect(out[0]).toEqual({ method: "GET", url: "https://idp.example/oauth/token", status: 200, durationMs: 0, traceId: undefined });
  });

  it("masks each path segment when asked (strict)", async () => {
    const { holder } = fetchHolder(async () => new Response(null, { status: 200 }));
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, now: clock(0, 0), maskPaths: true, mint: () => ({ header: `00-${TRACE}-00f067aa0ba902b7-01`, traceId: TRACE }) });

    await holder.fetch(`${ORIGIN}/api/customers/jane-doe?x=1`);
    await holder.fetch("https://cdn.example/avatars/jane.png");

    expect(out.map((r) => r.url)).toEqual(["/***/*********/********", "https://cdn.example/*******/********"]);
  });

  it("records a data: request as its media type alone, at every level (TOBS-109)", async () => {
    for (const maskPaths of [false, true]) {
      const { holder } = fetchHolder(async () => new Response(null, { status: 200 }));
      const out: NetworkRecord[] = [];
      hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, now: clock(0, 0), maskPaths });

      await holder.fetch("data:application/json;base64,eyJlbWFpbCI6ImphbmVAZXhhbXBsZS5jb20ifQ==");

      expect(out).toEqual([{ method: "GET", url: "data:application/json", status: 200, durationMs: 0, traceId: undefined }]);
    }
  });

  it("resolves relative urls against the page", async () => {
    const { holder, seen } = fetchHolder(async () => new Response(null, { status: 200 }));
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, base: `${ORIGIN}/p/1/`, now: clock(0, 1), mint: () => ({ header: `00-${TRACE}-00f067aa0ba902b7-01`, traceId: TRACE }) });

    await holder.fetch(new URL("issues?x=1", `${ORIGIN}/api/projects/`));
    await holder.fetch("settings");

    expect(seen.map((r) => r.url)).toEqual([`${ORIGIN}/api/projects/issues?x=1`, `${ORIGIN}/p/1/settings`]);
    expect(out.map((r) => r.url)).toEqual(["/api/projects/issues", "/p/1/settings"]);
  });

  it("passes the telemetry relays straight through unrecorded", async () => {
    const { holder, seen } = fetchHolder(async () => new Response(null, { status: 202 }));
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN });

    await holder.fetch("/ingest/replay", { method: "POST", body: "[]" });

    expect(out).toEqual([]);
    expect(seen[0].headers.has("traceparent")).toBe(false);
  });

  it("records a failed request as status 0 and rethrows", async () => {
    const { holder } = fetchHolder(async () => {
      throw new TypeError("network down");
    });
    const out: NetworkRecord[] = [];
    hookFetch(holder, (r) => out.push(r), { origin: ORIGIN, now: clock(10, 50), mint: () => ({ header: `00-${TRACE}-00f067aa0ba902b7-01`, traceId: TRACE }) });

    await expect(holder.fetch(`${ORIGIN}/api/x`)).rejects.toThrow("network down");
    expect(out[0]).toMatchObject({ status: 0, durationMs: 40, traceId: TRACE });
  });

  it("never lets a recording failure break the request", async () => {
    const { holder } = fetchHolder(async () => new Response(null, { status: 200 }));
    hookFetch(
      holder,
      () => {
        throw new Error("recorder gone");
      },
      { origin: ORIGIN },
    );

    expect((await holder.fetch(`${ORIGIN}/api/x`)).status).toBe(200);
  });

  it("unhooks back to the original, unless something wrapped it since", () => {
    const { holder } = fetchHolder(async () => new Response(null));
    const original = holder.fetch;
    const unhook = hookFetch(holder, () => {}, { origin: ORIGIN });
    expect(holder.fetch).not.toBe(original);
    unhook();
    expect(holder.fetch).toBe(original);

    const unhook2 = hookFetch(holder, () => {}, { origin: ORIGIN });
    const later = (async () => new Response(null)) as typeof fetch;
    holder.fetch = later;
    unhook2();
    expect(holder.fetch).toBe(later);
  });
});

describe("console scrubbing", () => {
  it("masks secret-shaped values", () => {
    expect(scrubText("GET https://x.example/a?token=abc failed")).toBe("GET https://x.example/a?[query] failed");
    expect(scrubText("auth Bearer abc.def")).toBe("auth Bearer [token]");
    expect(scrubText("jwt eyJhbGci.eyJzdWIi.c2lnbmF0dXJl here")).toBe("jwt [token] here");
    expect(scrubText("user someone@example.com logged")).toBe("user [email] logged");
    expect(scrubText("card 4111 1111 1111 1111 ok")).toBe("card [number] ok");
    expect(scrubText("key " + "A1b2".repeat(10))).toBe("key [token]");
    expect(scrubText("password=hunter2, api_key: k-1")).toBe("password=[masked], api_key: [masked]");
    expect(scrubText("units cache stale, refetching 3 items")).toBe("units cache stale, refetching 3 items");
  });

  it("masks JSON-shaped and camelCase secrets", () => {
    expect(scrubText('{"password":"hunter2","token":"abc123","apiKey":"k-1"}')).toBe(
      '{"password":"[masked]","token":"[masked]","apiKey":"[masked]"}',
    );
    // The same object as the console renders it (JSON.stringify), not just as a string.
    expect(consoleMessage(["login", { password: "hunter2", token: "abc123", apiKey: "k-1" }])).toBe(
      'login {"password":"[masked]","token":"[masked]","apiKey":"[masked]"}',
    );
    expect(scrubText('{"accessToken":"a-1","refreshToken":"r-1","clientSecret":"s-1","id_token":"i-1"}')).toBe(
      '{"accessToken":"[masked]","refreshToken":"[masked]","clientSecret":"[masked]","id_token":"[masked]"}',
    );
    expect(scrubText('{"secret": "with \\"quote\\" inside", "x-api-key":"k-2"}')).toBe('{"secret": "[masked]", "x-api-key":"[masked]"}');
    expect(scrubText("{password: 'hunter2', access_token = t-1}")).toBe("{password: '[masked]', access_token = [masked]}");
  });

  it("masks Basic credentials and session cookies", () => {
    expect(scrubText("Authorization: Basic dXNlcjpwYXNz")).toBe("Authorization: Basic [masked]");
    expect(scrubText('{"headers":{"Authorization":"Basic dXNlcjpwYXNz"}}')).toBe('{"headers":{"Authorization":"Basic [masked]"}}');
    expect(scrubText("Authorization: Bearer abc.def")).toBe("Authorization: Bearer [token]");
    expect(scrubText("Cookie: sessionid=abc123; theme=dark")).toBe("Cookie: sessionid=[masked]; theme=dark");
    expect(scrubText("JSESSIONID=1A2B3C; PHPSESSID=xyz; connect.sid=s%3Aabc; session_id=q")).toBe(
      "JSESSIONID=[masked]; PHPSESSID=[masked]; connect.sid=[masked]; session_id=[masked]",
    );
  });

  it("leaves look-alikes that are not secrets alone", () => {
    for (const s of [
      '{"tokenCount":3,"max_tokens":256,"secretary":"Bob","sessionCount":4,"passwordPolicy":"strong"}',
      "tokens: 3, sessions=2",
      "Basic plan selected",
      "Authorization header missing",
      "password reset email sent",
      "secret santa list ready",
    ]) {
      expect(scrubText(s)).toBe(s);
    }
  });

  it("renders arguments and truncates each and the whole", () => {
    expect(consoleMessage(["save failed", 500, { a: 1 }, new Error("boom"), undefined, null, () => 1])).toBe(
      'save failed 500 {"a":1} boom undefined null [function]',
    );
    expect(consoleMessage([new Error("")])).toBe("Error");
    const cyclic: Record<string, unknown> = {};
    cyclic.self = cyclic;
    expect(consoleMessage([cyclic])).toBe("[object Object]");
    expect(consoleMessage(["ab ".repeat(MAX_ARG)]).length).toBe(MAX_ARG);
    expect(consoleMessage(Array.from({ length: 10 }, () => "yz ".repeat(40))).length).toBe(MAX_MESSAGE);
    expect(consoleMessage(["x".repeat(500)])).toBe("[token]"); // a long unbroken run is masked before truncation
    expect(consoleMessage([Symbol.for("s")])).toBe("Symbol(s)");
  });
});

describe("hookConsole", () => {
  function target() {
    const calls: [string, unknown[]][] = [];
    const t = {} as ConsoleTarget;
    for (const level of CONSOLE_LEVELS) t[level] = (...args: unknown[]) => calls.push([level, args]);
    return { t, calls };
  }

  it("records each level, scrubbed, and still logs the original arguments", () => {
    const { t, calls } = target();
    const out: [string, string][] = [];
    hookConsole(t, (level, message) => out.push([level, message]));

    t.warn("units cache stale for", "someone@example.com");
    t.error(new Error("Save failed (500)"));
    t.info("ok");

    expect(out).toEqual([
      ["warn", "units cache stale for [email]"],
      ["error", "Save failed (500)"],
      ["info", "ok"],
    ]);
    expect(calls[0]).toEqual(["warn", ["units cache stale for", "someone@example.com"]]);
  });

  it("does not record logging done by the recorder itself, and survives a failing recorder", () => {
    const { t, calls } = target();
    const out: string[] = [];
    hookConsole(t, (level, message) => {
      out.push(message);
      t.log("recorder noise");
      throw new Error("recorder gone");
    });

    t.log("hello");

    expect(out).toEqual(["hello"]);
    expect(calls.map((c) => c[1][0])).toEqual(["recorder noise", "hello"]);
  });

  it("restores the original methods and skips missing ones", () => {
    const { t } = target();
    const originalWarn = t.warn;
    delete (t as Partial<ConsoleTarget>).debug;
    const unhook = hookConsole(t, () => {});
    expect(t.warn).not.toBe(originalWarn);
    expect(t.debug).toBeUndefined();
    unhook();
    expect(t.warn).toBe(originalWarn);
  });
});
