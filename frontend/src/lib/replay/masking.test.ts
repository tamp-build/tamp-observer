import { describe, expect, it, vi } from "vitest";
import { record } from "rrweb";
import {
  BLOCK_CLASS,
  consoleText,
  createEventMasker,
  hrefOrigin,
  IGNORE_CLASS,
  MASK_CLASS,
  maskAll,
  maskEventAttributes,
  maskingOptions,
  parseMaskingLevel,
  resolveMaskingLevel,
  STRICT_ATTRIBUTE_RULES,
  STRICT_BLOCK_SELECTOR,
  strictAttributes,
  stricterLevel,
  type MaskingLevel,
} from "./masking";
import { EMPTY_CSS_URL } from "./css-urls";
import { INGEST_TIMEOUT_FLOOR_MS } from "../ingestBudget";

function el(html: string, selector: string): HTMLElement {
  const host = document.createElement("div");
  host.innerHTML = html;
  return host.querySelector(selector) as HTMLElement;
}

describe("masking levels", () => {
  it("parses level names and orders them by strictness", () => {
    expect(parseMaskingLevel(" Strict ")).toBe("strict");
    expect(parseMaskingLevel("default")).toBe("default");
    expect(parseMaskingLevel("inputs")).toBe("inputs");
    expect(parseMaskingLevel("none")).toBeNull();
    expect(parseMaskingLevel(2)).toBeNull();
    expect(stricterLevel("inputs", "strict")).toBe("strict");
    expect(stricterLevel("strict", "inputs")).toBe("strict");
    expect(stricterLevel("default", "inputs")).toBe("default");
    expect(stricterLevel("inputs", "default")).toBe("default");
  });

  it("masks every visible character and keeps whitespace", () => {
    expect(maskAll("Jane Doe\n42 Main St")).toBe("**** ***\n** **** **");
    expect(consoleText("user jane", "strict")).toBe("**** ****");
    expect(consoleText("user [email]", "default")).toBe("user [email]");
    expect(consoleText("user [email]", "inputs")).toBe("user [email]");
  });
});

describe("rrweb options per level", () => {
  it("every level masks all inputs, honours the class hooks and keeps canvas and image inlining off", () => {
    for (const level of ["strict", "default", "inputs"] as const) {
      const o = maskingOptions(level);
      expect(o).toMatchObject({ maskAllInputs: true, recordCanvas: false, inlineImages: false, collectFonts: false });
      expect(o.ignoreClass).toBe(IGNORE_CLASS);
      expect(o.ignoreSelector).toBe(".rr-ignore");
      expect(o.blockClass.test(BLOCK_CLASS)).toBe(true);
      expect(o.blockClass.test("rr-block")).toBe(true);
      expect(o.blockClass.test("tamp-blocked")).toBe(false);
      expect(o.maskTextClass.test(MASK_CLASS)).toBe(true);
      expect(o.maskTextClass.test("rr-mask")).toBe(true);
    }
  });

  it("strict masks all text and blocks every non-text element", () => {
    const o = maskingOptions("strict");
    expect(o.maskTextSelector).toBe("*");
    expect(o.blockSelector).toBe(STRICT_BLOCK_SELECTOR);
    for (const tag of ["img", "picture", "video", "audio", "canvas", "svg", "iframe"]) expect(STRICT_BLOCK_SELECTOR).toContain(tag);
    expect(o.maskTextFn!("Order 1234 for jane@example.com", null)).toBe("***** **** *** ****************");
  });

  it("default scrubs PII patterns from all text and masks tamp-mask regions outright", () => {
    const o = maskingOptions("default");
    expect(o.maskTextSelector).toBe("*");
    expect(o.blockSelector).toBeUndefined();
    const plain = el(`<p>x</p>`, "p");
    const masked = el(`<section class="${MASK_CLASS}"><p>x</p></section>`, "p");
    const legacy = el(`<section class="rr-mask"><p>x</p></section>`, "p");
    expect(o.maskTextFn!("Contact jane@example.com", plain)).toBe("Contact [email]");
    expect(o.maskTextFn!("Contact jane@example.com", null)).toBe("Contact [email]");
    expect(o.maskTextFn!("Jane Doe", masked)).toBe("**** ***");
    expect(o.maskTextFn!("Jane Doe", legacy)).toBe("**** ***");
    // An element whose closest() throws (a detached oddity) falls back to scrubbing, never to raw text being lost.
    const odd = { closest: () => { throw new Error("bad selector"); } } as unknown as HTMLElement;
    expect(o.maskTextFn!("jane@example.com", odd)).toBe("[email]");
  });

  it("inputs masks input values only (today's behaviour)", () => {
    const o = maskingOptions("inputs");
    expect(o.maskTextSelector).toBeUndefined();
    expect(o.maskTextFn).toBeUndefined();
    expect(o.blockSelector).toBeUndefined();
  });
});

describe("maskEventAttributes", () => {
  const snapshot = () => ({
    type: 2,
    timestamp: 1,
    data: {
      node: {
        type: 0,
        childNodes: [
          {
            type: 2,
            tagName: "img",
            attributes: { src: "/a.png", alt: "Jane at the office", title: "jane@example.com", width: 3 },
            childNodes: [],
          },
          { type: 2, tagName: "button", attributes: { value: "Pay 42", "Aria-Label": "Pay jane@example.com" }, childNodes: [{ type: 3, textContent: "x" }] },
        ],
      },
    },
  });

  it("strict masks text-bearing attributes in the full snapshot without touching rrweb's objects", () => {
    const original = snapshot();
    const out = maskEventAttributes(original, "strict") as ReturnType<typeof snapshot>;
    const [img, button] = out.data.node.childNodes;
    // src is a URL: removed, not masked.
    expect(img.attributes).toEqual({ alt: "**** ** *** ******", title: "****************", width: 3 });
    expect(button.attributes).toEqual({ value: "*** **", "Aria-Label": "*** ****************" });
    expect(original.data.node.childNodes[0].attributes.alt).toBe("Jane at the office");
  });

  it("default scrubs PII patterns from them and leaves value alone", () => {
    const out = maskEventAttributes(snapshot(), "default") as ReturnType<typeof snapshot>;
    const [img, button] = out.data.node.childNodes;
    expect(img.attributes.alt).toBe("Jane at the office");
    expect(img.attributes.title).toBe("[email]");
    expect(button.attributes).toEqual({ value: "Pay 42", "Aria-Label": "Pay [email]" });
  });

  it("covers added nodes and attribute changes in mutations", () => {
    const mutation = {
      type: 3,
      data: {
        source: 0,
        texts: [],
        removes: [],
        adds: [{ parentId: 1, nextId: null, node: { type: 2, tagName: "span", attributes: { title: "Jane" }, childNodes: [] } }],
        attributes: [{ id: 4, attributes: { placeholder: "Jane", class: "x", style: { color: "red" } } }, { id: 5 }],
      },
    };
    const out = maskEventAttributes(mutation, "strict") as typeof mutation;
    expect(out.data.adds[0].node.attributes).toEqual({ title: "****" });
    expect(out.data.attributes[0].attributes).toEqual({ placeholder: "****", class: "x", style: { color: "red" } });
    expect(out.data.attributes[1]).toEqual({ id: 5 });
    expect(mutation.data.adds[0].node.attributes.title).toBe("Jane");
  });

  it("leaves other events, odd shapes and the inputs level untouched", () => {
    const input = { type: 3, data: { source: 5, text: "***" } };
    const meta = { type: 4, data: { href: "/x" } };
    const snap = snapshot();
    expect(maskEventAttributes(input, "strict")).toBe(input);
    expect(maskEventAttributes(meta, "strict")).toBe(meta);
    expect(maskEventAttributes(snap, "inputs")).toBe(snap);
    expect(maskEventAttributes(null, "strict")).toBeNull();
    expect(maskEventAttributes({ type: 2 }, "strict")).toEqual({ type: 2 });
    const bare = { type: 3, data: { source: 0 } };
    expect(maskEventAttributes(bare, "strict")).toEqual(bare);
    const textOnly = { type: 2, data: { node: { type: 3, textContent: "x" } } };
    expect(maskEventAttributes(textOnly, "strict")).toEqual(textOnly);
  });
});

describe("resolveMaskingLevel", () => {
  const reply = (body: unknown, status = 200) =>
    vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }));

  it("asks the project's policy with the project key and records at the stricter level", async () => {
    const advisory = reply({ minimumMaskingLevel: "inputs", enforced: false });
    expect(await resolveMaskingLevel("default", "/ingest/replay/policy", "k", advisory)).toBe("default");
    expect(advisory).toHaveBeenCalledWith("/ingest/replay/policy", { headers: { "X-Tamp-Project-Key": "k" }, signal: expect.any(AbortSignal) });
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply({ minimumMaskingLevel: "inputs" }))).toBe("inputs");
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply({ minimumMaskingLevel: "default" }))).toBe("default");
    expect(await resolveMaskingLevel("default", "/p", "k", reply({ minimumMaskingLevel: "strict", enforced: true }))).toBe("strict");
  });

  it("does not ask when strict was requested: nothing is stricter", async () => {
    const f = reply({});
    expect(await resolveMaskingLevel("strict", "/p", "k", f)).toBe("strict");
    expect(f).not.toHaveBeenCalled();
  });

  it("fails closed to strict without a clear answer", async () => {
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply({}, 401))).toBe("strict");
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply({}, 404))).toBe("strict");
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply({ minimumMaskingLevel: "paranoid" }))).toBe("strict");
    expect(await resolveMaskingLevel("inputs", "/p", "k", reply(null))).toBe("strict");
    const broken = vi.fn(async () => new Response("not json", { status: 200 }));
    expect(await resolveMaskingLevel("default", "/p", "k", broken)).toBe("strict");
    const offline = vi.fn(async () => {
      throw new TypeError("network");
    });
    expect(await resolveMaskingLevel("default", "/p", "k", offline)).toBe("strict");
  });

  it("gives up on a policy read that never answers at the floor deadline, and fails closed (TOBS-222)", async () => {
    vi.useFakeTimers();
    try {
      const hung = vi.fn(
        (_url: string, init?: RequestInit) =>
          new Promise<Response>((_resolve, reject) => init?.signal?.addEventListener("abort", () => reject(init.signal!.reason))),
      );
      const level = resolveMaskingLevel("default", "/p", "k", hung as unknown as typeof fetch);
      await vi.advanceTimersByTimeAsync(INGEST_TIMEOUT_FLOOR_MS);
      expect(await level).toBe("strict");
    } finally {
      vi.useRealTimers();
    }
  });

  it("uses the global fetch by default", async () => {
    const f = reply({ minimumMaskingLevel: "inputs" });
    vi.stubGlobal("fetch", f);
    expect(await resolveMaskingLevel("default", "/p", "k")).toBe("default");
    expect(f).toHaveBeenCalledOnce();
  });
});

// A recording that touches everything strict post-processes (CSS URLs in every place rrweb records CSS, links,
// URL-valued and data attributes, comments, the Meta href, network rows). TOBS-108 changed strict only: under inputs
// the events pass through untouched, and under default only the PII-scrubbed text attributes change, and (TOBS-239)
// the comment, which default masks too.
function richRecording(): { type: number; timestamp: number; data: Record<string, unknown> }[] {
  return [
    { type: 4, timestamp: 1, data: { href: "/p/x/issues", width: 800, height: 600 } },
    {
      type: 2,
      timestamp: 2,
      data: {
        node: {
          type: 0,
          id: 1,
          childNodes: [
            { type: 1, id: 2, name: "html", publicId: "", systemId: "" },
            {
              type: 2,
              id: 3,
              tagName: "html",
              attributes: { lang: "en" },
              childNodes: [
                {
                  type: 2,
                  id: 4,
                  tagName: "style",
                  attributes: { _cssText: 'body { background: url(https://cdn.example/bg.png) }/* rr_split */@import url("/x.css");' },
                  childNodes: [{ type: 3, id: 5, textContent: "" }],
                },
                { type: 2, id: 6, tagName: "link", attributes: { rel: "icon", href: "https://app.example/favicon.ico" }, childNodes: [] },
                { type: 5, id: 7, textContent: " build for jane@example.com " },
                {
                  type: 2,
                  id: 8,
                  tagName: "a",
                  attributes: {
                    href: "https://app.example/customers/jane-doe?x=1",
                    "data-customer": "Jane Doe",
                    title: "Open jane@example.com",
                    style: "background-image: url('/avatars/jane.png')",
                  },
                  // Page text arrives masked: rrweb's maskTextFn does that (maskingOptions above), not this pass.
                  childNodes: [{ type: 3, id: 9, textContent: "****" }],
                },
                {
                  type: 2,
                  id: 10,
                  tagName: "input",
                  attributes: { type: "image", src: "/go.png", alt: "Go 4111 1111 1111 1111", value: "secret" },
                  childNodes: [],
                },
              ],
            },
          ],
        },
        initialOffset: { top: 0, left: 0 },
      },
    },
    {
      type: 3,
      timestamp: 3,
      data: {
        source: 0,
        texts: [{ id: 5, value: "p { list-style-image: url(/dot.png) }" }],
        removes: [],
        adds: [
          {
            parentId: 3,
            nextId: null,
            node: { type: 2, id: 11, tagName: "span", attributes: { "aria-label": "Call 555 0100 jane@example.com", "data-id": "42" }, childNodes: [] },
          },
        ],
        attributes: [
          {
            id: 8,
            attributes: {
              href: "https://app.example/customers/john",
              style: { "background-image": 'url("/avatars/john.png")', color: ["red", "important"], cursor: false },
            },
          },
          { id: 6, attributes: { href: null } },
        ],
      },
    },
    { type: 3, timestamp: 4, data: { source: 8, id: 4, adds: [{ rule: "@font-face { src: url(/f.woff2) }", index: 1 }], replace: "a { cursor: url(c.cur), auto }" } },
    { type: 3, timestamp: 5, data: { source: 13, id: 4, index: [0], set: { property: "background", value: "url(/z.png)", priority: "" } } },
    { type: 3, timestamp: 6, data: { source: 15, id: 1, styleIds: [1], styles: [{ styleId: 1, rules: [{ rule: "div { mask: url(#m) }", index: 0 }] }] } },
    { type: 5, timestamp: 7, data: { tag: "tamp.network", payload: { method: "GET", url: "/api/customers/42", status: 200, durationMs: 1 } } },
  ];
}

describe("levels other than strict are unchanged (TOBS-108)", () => {
  // Both entry points: the one-off function and the per-recording masker the recorder uses.
  const maskers = {
    maskEventAttributes: (level: "default" | "inputs") => (e: unknown) => maskEventAttributes(e, level),
    createEventMasker: (level: "default" | "inputs") => createEventMasker(level),
  };

  it.each(Object.entries(maskers))("inputs passes every event through untouched (%s)", (_name, masker) => {
    const input = richRecording();
    const out = input.map(masker("inputs"));
    out.forEach((e, i) => expect(e).toBe(input[i]));
    expect(JSON.stringify(out)).toBe(JSON.stringify(richRecording()));
  });

  it.each(Object.entries(maskers))("default changes only the PII-scrubbed text attributes and the comment (%s)", (_name, masker) => {
    const out = richRecording().map(masker("default"));
    const expected = richRecording() as {
      data: { node?: { childNodes: { childNodes: { attributes: Record<string, string>; textContent?: string }[] }[] }; adds?: { node: { attributes: Record<string, string> } }[] };
    }[];
    const page = expected[1].data.node!.childNodes[1].childNodes;
    // TOBS-239: comments are masked outright at default too.
    page[2].textContent = " ***** *** **************** ";
    page[3].attributes.title = "Open [email]";
    page[4].attributes.alt = "Go [number]";
    expected[2].data.adds![0].node.attributes["aria-label"] = "Call 555 0100 [email]";
    expect(JSON.stringify(out)).toBe(JSON.stringify(expected));
  });
});

describe("strict: the attribute allowlist (TOBS-108)", () => {
  it("keeps layout attributes in their expected shape and masks any other shape", () => {
    const out = strictAttributes({
      class: "card is-open",
      id: "main",
      rel: "stylesheet",
      type: "checkbox",
      role: "tab",
      width: "100%",
      height: "Jane",
      colspan: 2,
      tabindex: "-1",
      dir: "rtl",
      lang: "en-GB",
      hidden: "until-found",
      disabled: "disabled",
      checked: true,
      selected: false,
      "aria-expanded": "true",
      "aria-current": "Jane Doe",
      rr_width: "120.5px",
      rr_height: "Jane",
      rr_scrollTop: 42,
      rr_open_mode: "modal",
      "Aria-Hidden": "FALSE",
    });
    expect(out).toEqual({
      class: "card is-open",
      id: "main",
      rel: "stylesheet",
      type: "checkbox",
      role: "tab",
      width: "100%",
      height: "****",
      colspan: 2,
      tabindex: "-1",
      dir: "rtl",
      lang: "en-GB",
      hidden: "",
      disabled: "",
      checked: true,
      selected: false,
      "aria-expanded": "true",
      "aria-current": "**** ***",
      rr_width: "120.5px",
      rr_height: "****",
      rr_scrollTop: 42,
      rr_open_mode: "modal",
      "Aria-Hidden": "FALSE",
    });
    expect(strictAttributes({ dir: "sideways", lang: "Jane Doe", role: "Jane's widget", type: "1 secret!" })).toEqual({
      dir: "********",
      lang: "**** ***",
      role: "****** ******",
      type: "* *******",
    });
  });

  it("masks every attribute not on the allowlist, data attributes and ARIA text included", () => {
    expect(
      strictAttributes({
        "data-customer": "Jane Doe",
        "data-id": "42",
        "aria-label": "Call Jane",
        "aria-describedby": "jane-note",
        name: "email",
        value: "Pay 42",
        content: "Jane Doe",
        "http-equiv": "refresh",
        for: "jane",
        "data-flag": true,
        "data-count": 3,
        "data-object": { a: 1 },
      }),
    ).toEqual({
      "data-customer": "**** ***",
      "data-id": "**",
      "aria-label": "**** ****",
      "aria-describedby": "*********",
      name: "*****",
      value: "*** **",
      content: "**** ***",
      "http-equiv": "*******",
      for: "****",
      "data-flag": true,
      "data-count": 3,
    });
  });

  it("removes URL-valued attributes, rrweb's URL internals and event handlers", () => {
    expect(
      strictAttributes({
        src: "/a.png",
        srcset: "/a.png 1x",
        poster: "/p.png",
        action: "/customers/jane",
        formaction: "/x",
        background: "/bg.png",
        data: "/movie.swf",
        "xlink:href": "#icon-jane",
        srcdoc: "<p>Jane</p>",
        rr_src: "https://app.example/frame",
        rr_dataURL: "data:image/png;base64,AAAA",
        rr_mediaState: "played",
        onclick: "track('jane')",
        class: "x",
      }),
    ).toEqual({ class: "x" });
  });

  it("reduces a link's target to its origin, and removes a <link>'s outright", () => {
    expect(strictAttributes({ href: "https://user:pw@app.example/customers/jane-doe?x=1#notes" })).toEqual({ href: "https://app.example/" });
    expect(strictAttributes({ href: "https://app.example/favicon.ico", rel: "icon" }, true)).toEqual({ rel: "icon" });
    expect(hrefOrigin("mailto:jane@example.com")).toBe("mailto:");
    expect(hrefOrigin("tel:+15550100")).toBe("tel:");
    expect(hrefOrigin("javascript:alert(1)")).toBe("javascript:");
    expect(hrefOrigin("blob:https://app.example/1234")).toBe("https://app.example/");
    expect(hrefOrigin("  ")).toBe("");
    expect(hrefOrigin("/relative/jane")).toBeUndefined();
    expect(hrefOrigin("http://[bad")).toBeUndefined();
    expect(hrefOrigin(3)).toBeUndefined();
    expect(strictAttributes({ href: "/relative/jane" })).toEqual({});
  });

  it("keeps CSS attributes with their URLs neutralized, a style diff included", () => {
    expect(strictAttributes({ style: "color: red; background: url(/avatars/jane.png)" })).toEqual({
      style: `color: red; background: ${EMPTY_CSS_URL}`,
    });
    expect(
      strictAttributes({ style: { "background-image": 'url("/a.png")', cursor: ["url(c.cur), auto", "important"], color: false, mask: [] } }),
    ).toEqual({ style: { "background-image": EMPTY_CSS_URL, cursor: [`${EMPTY_CSS_URL}, auto`, "important"], color: false, mask: ["", undefined] } });
    expect(strictAttributes({ _cssText: "a { b: url(x) }", style: ["not", "a", "diff"] })).toEqual({ _cssText: `a { b: ${EMPTY_CSS_URL} }` });
  });

  it("keeps an attribute removal (null) and lists only lowercase names", () => {
    expect(strictAttributes({ title: null, src: null })).toEqual({ title: null, src: null });
    expect(strictAttributes({ class: 3, id: ["x"] })).toEqual({ class: 3 });
    for (const name of STRICT_ATTRIBUTE_RULES.keys()) expect(name).toBe(name.toLowerCase());
    expect(STRICT_ATTRIBUTE_RULES.has("rr_scrollleft")).toBe(true);
  });
});

describe("strict: every event that carries DOM or CSS (TOBS-108)", () => {
  // Whatever page data the fixture holds; none of it may survive strict.
  const LEAKS = [/jane/i, /avatars/, /cdn\.example/, /bg\.png/, /x\.css/, /favicon/, /dot\.png/, /f\.woff2/, /c\.cur/, /z\.png/, /url\(#m\)/, /go\.png/, /customers/, /john/, /secret/, /4111/];

  it("leaves no page text, path or fetchable URL in any DOM or CSS event", () => {
    const masker = createEventMasker("strict");
    // The Meta href and network rows are masked by the recorder before this (recorder.test.ts sweeps those).
    const out = richRecording()
      .filter((e) => e.type !== 4 && e.type !== 5)
      .map(masker);
    const json = JSON.stringify(out);
    for (const leak of LEAKS) expect(json).not.toMatch(leak);
    // Every url() left is the empty data URI.
    expect(json.match(/url\([^)]*\)/g)?.every((u) => u === 'url(\\"data:,\\")')).toBe(true);
  });

  it("covers the full snapshot: stylesheet text, comments, links and URL attributes", () => {
    const [, snap] = richRecording().map(createEventMasker("strict")) as ReturnType<typeof richRecording>;
    const page = (snap.data.node as { childNodes: { childNodes: { attributes?: Record<string, unknown>; textContent?: string; childNodes?: unknown[] }[] }[] }).childNodes[1].childNodes;
    expect(page[0].attributes).toEqual({ _cssText: `body { background: ${EMPTY_CSS_URL} }/* rr_split */@import ${EMPTY_CSS_URL};` });
    expect(page[1].attributes).toEqual({ rel: "icon" });
    expect(page[2].textContent).toBe(" ***** *** **************** ");
    expect(page[3].attributes).toEqual({
      href: "https://app.example/",
      "data-customer": "**** ***",
      title: "**** ****************",
      style: `background-image: ${EMPTY_CSS_URL}`,
    });
    expect(page[4].attributes).toEqual({ type: "image", alt: "** **** **** **** ****", value: "******" });
  });

  it("covers mutations: added nodes, attribute changes (a known <link> included) and text changes", () => {
    const masker = createEventMasker("strict");
    const [, , mutation] = richRecording().map(masker) as { data: Record<string, unknown> }[];
    expect(mutation.data.texts).toEqual([{ id: 5, value: `p { list-style-image: ${EMPTY_CSS_URL} }` }]);
    expect((mutation.data.adds as { node: unknown }[])[0].node).toEqual({
      type: 2,
      id: 11,
      tagName: "span",
      attributes: { "aria-label": "**** *** **** ****************", "data-id": "**" },
      childNodes: [],
    });
    expect(mutation.data.attributes).toEqual([
      { id: 8, attributes: { href: "https://app.example/", style: { "background-image": EMPTY_CSS_URL, color: ["red", "important"], cursor: false } } },
      { id: 6, attributes: { href: null } },
    ]);
    // A <link> learned from the snapshot: a later href change is removed, not reduced to the origin.
    const later = masker({ type: 3, data: { source: 0, adds: [], attributes: [{ id: 6, attributes: { href: "https://app.example/theme.css" } }, { id: 99 }] } }) as {
      data: { attributes: unknown[] };
    };
    expect(later.data.attributes).toEqual([{ id: 6, attributes: {} }, { id: 99 }]);
    // A <link> added by a mutation is remembered too.
    masker({ type: 3, data: { source: 0, adds: [{ parentId: 3, nextId: null, node: { type: 2, id: 12, tagName: "LINK", attributes: { href: "/a.css" }, childNodes: [] } }] } });
    const relink = masker({ type: 3, data: { source: 0, attributes: [{ id: 12, attributes: { href: "https://app.example/b.css" } }] } }) as { data: { attributes: unknown[] } };
    expect(relink.data.attributes).toEqual([{ id: 12, attributes: {} }]);
  });

  it("covers CSSOM rule inserts, declarations, adopted stylesheets and fonts", () => {
    const out = richRecording().map(createEventMasker("strict")) as { data: Record<string, unknown> }[];
    expect(out[3].data).toEqual({ source: 8, id: 4, adds: [{ rule: `@font-face { src: ${EMPTY_CSS_URL} }`, index: 1 }], replace: `a { cursor: ${EMPTY_CSS_URL}, auto }` });
    expect(out[4].data).toEqual({ source: 13, id: 4, index: [0], set: { property: "background", value: EMPTY_CSS_URL, priority: "" } });
    expect(out[5].data).toEqual({ source: 15, id: 1, styleIds: [1], styles: [{ styleId: 1, rules: [{ rule: `div { mask: ${EMPTY_CSS_URL} }`, index: 0 }] }] });

    const masker = createEventMasker("strict");
    expect((masker({ type: 3, data: { source: 8, replaceSync: "a { b: url(x) }" } }) as { data: unknown }).data).toEqual({ source: 8, replaceSync: `a { b: ${EMPTY_CSS_URL} }` });
    expect((masker({ type: 3, data: { source: 13, index: [0], remove: { property: "x" } } }) as { data: unknown }).data).toEqual({ source: 13, index: [0], remove: { property: "x" } });
    expect((masker({ type: 3, data: { source: 15, id: 1, styleIds: [] } }) as { data: unknown }).data).toEqual({ source: 15, id: 1, styleIds: [] });
    expect((masker({ type: 3, data: { source: 15, id: 1, styleIds: [1], styles: [{ styleId: 1 }] } }) as { data: unknown }).data).toEqual({
      source: 15,
      id: 1,
      styleIds: [1],
      styles: [{ styleId: 1 }],
    });
    expect((masker({ type: 3, data: { source: 10, family: "X", fontSource: "url(/f.woff2)", buffer: false } }) as { data: unknown }).data).toEqual({
      source: 10,
      family: "X",
      fontSource: EMPTY_CSS_URL,
      buffer: false,
    });
    expect((masker({ type: 3, data: { source: 10, family: "X", buffer: true } }) as { data: unknown }).data).toEqual({ source: 10, family: "X", buffer: true });
    expect((masker({ type: 3, data: { source: 8, adds: [null, { rule: 3 }] } }) as { data: unknown }).data).toEqual({ source: 8, adds: [null, { rule: 3 }] });
  });

  it("passes events with nothing to mask through as they are", () => {
    const masker = createEventMasker("strict");
    const custom = { type: 5, data: { tag: "tamp.network", payload: { url: "/***" } } };
    const scroll = { type: 3, data: { source: 3, id: 1, x: 0, y: 4 } };
    expect(masker(custom)).toBe(custom);
    expect(masker(scroll)).toBe(scroll);
    expect(masker(undefined)).toBeUndefined();
    const odd = { type: 2, data: { node: { type: 2, tagName: "div", childNodes: [null, { type: 3, textContent: 4 }] } } };
    expect(masker(odd)).toEqual(odd);
    const untagged = { type: 2, data: { node: { type: 2, attributes: { title: "Jane" } } } };
    expect(masker(untagged)).toEqual({ type: 2, data: { node: { type: 2, attributes: { title: "****" } } } });
    expect(maskEventAttributes(null, "default")).toBeNull();
  });
});

// ----- text placed directly in a shadow root (TOBS-109) -----

type Ev = { type: number; timestamp: number; data: Record<string, unknown> };
type Text = { id: number; value: string };
type Add = { parentId: number; nextId: null; node: { type: number; id: number; textContent?: string; isShadow?: boolean } };

const mutation = (timestamp: number, m: { texts?: Text[]; adds?: Add[]; removes?: { parentId: number; id: number }[] }): Ev => ({
  type: 3,
  timestamp,
  data: { source: 0, texts: m.texts ?? [], attributes: [], removes: m.removes ?? [], adds: m.adds ?? [] },
});

/** What rrweb emits at default or strict for a page with a shadow host (id 4): text directly in its shadow root
 *  (id 5) arrives in the snapshot already masked by rrweb (`snapshotText`), but a later change to it, a text node added
 *  to the shadow root (id 9) and a change to that arrive as the page wrote them. Text in an element (id 7, inside the
 *  shadow root, and id 8, in the page) is masked by rrweb itself and is left alone. */
function shadowRecording(snapshotText: string): Ev[] {
  return [
    {
      type: 2,
      timestamp: 1,
      data: {
        node: {
          type: 0,
          id: 1,
          childNodes: [
            {
              type: 2,
              id: 2,
              tagName: "html",
              attributes: {},
              childNodes: [
                {
                  type: 2,
                  id: 3,
                  tagName: "body",
                  attributes: {},
                  childNodes: [
                    {
                      type: 2,
                      id: 4,
                      tagName: "x-card",
                      attributes: {},
                      isShadowHost: true,
                      childNodes: [
                        { type: 3, id: 5, textContent: snapshotText, isShadow: true },
                        { type: 2, id: 6, tagName: "b", attributes: {}, isShadow: true, childNodes: [{ type: 3, id: 7, textContent: "rrweb masked" }] },
                      ],
                    },
                    { type: 3, id: 8, textContent: "rrweb masked" },
                  ],
                },
              ],
            },
          ],
        },
        initialOffset: { top: 0, left: 0 },
      },
    },
    mutation(2, { texts: [{ id: 5, value: "Jane Doe jane@example.com" }, { id: 7, value: "rrweb masked" }, { id: 8, value: "rrweb masked" }] }),
    mutation(3, { adds: [{ parentId: 4, nextId: null, node: { type: 3, id: 9, textContent: "Card 4111 1111 1111 1111", isShadow: true } }] }),
    mutation(4, { texts: [{ id: 9, value: "token=abc123" }] }),
  ];
}

const texts = (e: unknown) => (e as Ev).data.texts as Text[];
const addedNode = (e: unknown) => ((e as Ev).data.adds as Add[])[0].node;

describe("text placed directly in a shadow root (TOBS-109)", () => {
  it("strict masks it when it changes after the snapshot, when it is added and when an added one changes", () => {
    const out = shadowRecording("***** *******").map(createEventMasker("strict"));
    // The snapshot's copy was masked by rrweb; masking it again changes nothing.
    expect(JSON.stringify(out[0])).toBe(JSON.stringify(shadowRecording("***** *******")[0]));
    expect(texts(out[1])).toEqual([
      { id: 5, value: "**** *** ****************" },
      { id: 7, value: "rrweb masked" },
      { id: 8, value: "rrweb masked" },
    ]);
    expect(addedNode(out[2])).toEqual({ type: 3, id: 9, textContent: "**** **** **** **** ****", isShadow: true });
    expect(texts(out[3])).toEqual([{ id: 9, value: "************" }]);
  });

  it("strict masks it in a snapshot too, should rrweb ever leave it unmasked there", () => {
    const [snapshot] = shadowRecording("Jane Doe").map(createEventMasker("strict"));
    expect(JSON.stringify(snapshot)).not.toContain("Jane Doe");
    expect(JSON.stringify(snapshot)).toContain('"textContent":"**** ***","isShadow":true');
  });

  it("default scrubs it of PII patterns, leaving the snapshot's copy (rrweb scrubbed it already) as it was", () => {
    const input = shadowRecording("Hello [email]");
    const out = input.map(createEventMasker("default"));
    expect(JSON.stringify(out[0])).toBe(JSON.stringify(input[0]));
    expect(texts(out[1])).toEqual([
      { id: 5, value: "Jane Doe [email]" },
      { id: 7, value: "rrweb masked" },
      { id: 8, value: "rrweb masked" },
    ]);
    expect(addedNode(out[2])).toEqual({ type: 3, id: 9, textContent: "Card [number]", isShadow: true });
    expect(texts(out[3])).toEqual([{ id: 9, value: "token=[masked]" }]);
    // rrweb's own objects are never changed.
    expect(input).toEqual(shadowRecording("Hello [email]"));
  });

  it("inputs records it as it is, like all page text", () => {
    const input = shadowRecording("Hello jane@example.com");
    const out = input.map(createEventMasker("inputs"));
    out.forEach((e, i) => expect(e).toBe(input[i]));
  });

  it("forgets a node moved out of a shadow root or removed, and passes events with no shadow-root text through", () => {
    const masker = createEventMasker("default");
    shadowRecording("x").forEach(masker);
    // Moved into an element: rrweb records a remove and an add of the same id, now masked by rrweb itself.
    const moved = mutation(5, {
      removes: [{ parentId: 4, id: 9 }],
      adds: [{ parentId: 6, nextId: null, node: { type: 3, id: 9, textContent: "rrweb masked" } }],
    });
    expect(masker(moved)).toEqual(moved);
    // Removed outright.
    masker(mutation(6, { removes: [{ parentId: 4, id: 5 }] }));
    const later = mutation(7, { texts: [{ id: 9, value: "rrweb masked jane@example.com" }, { id: 5, value: "jane@example.com" }] });
    expect(texts(masker(later))).toEqual(texts(later));
    // Odd shapes: no id, no value, an empty value, non-arrays.
    const odd = { type: 3, data: { source: 0, texts: [{ id: 3 }, { id: 5, value: "" }, { id: "5", value: "x" }], adds: [{ parentId: 1, node: null }], removes: [null, { id: "9" }] } };
    const strict = createEventMasker("strict");
    shadowRecording("*").forEach(strict);
    expect(strict(odd)).toEqual(odd);
    const noArrays = { type: 3, data: { source: 0, texts: "x", adds: 1, removes: {} } };
    expect(createEventMasker("default")(noArrays)).toEqual(noArrays);
  });

  it("is remembered per recording, and maskEventAttributes masks an added one too", () => {
    createEventMasker("strict")(shadowRecording("*")[0]);
    // A fresh masker has not seen the snapshot, so a change alone is not known to be shadow-root text.
    const change = mutation(2, { texts: [{ id: 5, value: "Jane" }] });
    expect(texts(createEventMasker("strict")(change))).toEqual([{ id: 5, value: "Jane" }]);
    expect(addedNode(maskEventAttributes(shadowRecording("*")[2], "strict"))).toMatchObject({ textContent: "**** **** **** **** ****" });
  });
});

// Against the real rrweb recorder: the shape the masker relies on. happy-dom cannot give rrweb text content (rrweb
// reads it through accessors taken from a fresh iframe, which happy-dom leaves empty), so this pins the structure
// (rrweb marks shadow-root text isShadow in the snapshot and in added nodes, and a later change names the snapshot's
// id), and then sends the same masker the change rrweb would have emitted with its text.
async function recordShadowPage(level: MaskingLevel) {
  document.body.innerHTML = "";
  const host = document.createElement("div");
  document.body.appendChild(host);
  const shadow = host.attachShadow({ mode: "open" });
  const initial = document.createTextNode("Snapshot for jane@example.com");
  shadow.appendChild(initial);
  // rrweb's polyfill step reads NodeList and DOMTokenList off the window, which happy-dom lists without defining.
  const win = window as unknown as Record<string, unknown>;
  const missing = ["NodeList", "DOMTokenList"].filter((k) => k in win && !win[k]);
  for (const k of missing) win[k] = Array;

  const events: Ev[] = [];
  const mask = createEventMasker(level);
  const stop = record({
    emit(event) {
      events.push(event as unknown as Ev);
      mask(event);
    },
    ...maskingOptions(level),
  });
  try {
    initial.data = "Changed for jane@example.com";
    shadow.appendChild(document.createTextNode("Added 4111 1111 1111 1111"));
    await new Promise((resolve) => setTimeout(resolve, 50));
  } finally {
    stop?.();
    document.body.innerHTML = "";
    for (const k of missing) win[k] = undefined;
  }

  const snapshot = JSON.stringify(events.find((e) => e.type === 2));
  const snapshotTextId = Number(/"type":3,"textContent":"[^"]*",(?:"rootId":\d+,)?"id":(\d+),"isShadow":true/.exec(snapshot)?.[1]);
  const mutations = events.filter((e) => e.type === 3 && e.data.source === 0);
  const changed = mutations.flatMap((e) => e.data.texts as Text[]).find((t) => t.id === snapshotTextId);
  const added = mutations.flatMap((e) => e.data.adds as Add[]).find((a) => a.node.type === 3 && a.node.isShadow === true);
  // What rrweb would emit next with real text content: a change to each.
  const later = (id: number, value: string) => texts(mask(mutation(9, { texts: [{ id, value }] })))[0].value;
  return { snapshotTextId, changed, added, later };
}

describe("shadow-root text under the real rrweb recorder (TOBS-109)", () => {
  it.each([
    ["strict", "******* *** ****************", "******* **** **** **** ****"],
    ["default", "Changed for [email]", "Changed [number]"],
    ["inputs", "Changed for jane@example.com", "Changed 4111 1111 1111 1111"],
  ] as const)("%s: the masker knows the snapshot's and the added shadow-root text and masks their changes", async (level, first, second) => {
    const { snapshotTextId, changed, added, later } = await recordShadowPage(level);
    expect(snapshotTextId).toBeGreaterThan(0);
    expect(changed).toBeDefined();
    expect(added).toBeDefined();
    expect(later(snapshotTextId, "Changed for jane@example.com")).toBe(first);
    expect(later(added!.node.id, "Changed 4111 1111 1111 1111")).toBe(second);
  });
});

// ----- CSS strings and HTML comments (TOBS-239) -----

const CSS_PAGE_TEXT = /Jane|Doe|jane@/;

/** A recording that puts text on the page through CSS strings in every place rrweb records CSS, next to font and grid
 *  strings that must survive. */
function cssStringRecording(): Ev[] {
  return [
    {
      type: 2,
      timestamp: 1,
      data: {
        node: {
          type: 0,
          id: 1,
          childNodes: [
            {
              type: 2,
              id: 2,
              tagName: "html",
              attributes: {},
              childNodes: [
                {
                  type: 2,
                  id: 3,
                  tagName: "style",
                  attributes: { _cssText: '.who::before { content: "Jane Doe"; font-family: "Brand Sans" }' },
                  childNodes: [{ type: 3, id: 4, textContent: '.grid { grid-template-areas: "a b"; --who: "jane@example.com" }', isStyle: true }],
                },
                { type: 2, id: 5, tagName: "div", attributes: { style: "content: 'Jane'; background: url(/jane.png)" }, childNodes: [] },
              ],
            },
          ],
        },
        initialOffset: { top: 0, left: 0 },
      },
    },
    {
      type: 3,
      timestamp: 2,
      data: {
        source: 0,
        texts: [{ id: 4, value: 'q { quotes: "Jane" "Doe" }' }],
        removes: [],
        adds: [{ parentId: 2, nextId: null, node: { type: 2, id: 6, tagName: "p", attributes: { style: '--n: "Doe"' }, childNodes: [] } }],
        attributes: [{ id: 5, attributes: { style: { content: '"Jane"', "--who": ['"Doe"', "important"], "font-family": '"Brand Sans"', color: false } } }],
      },
    },
    { type: 3, timestamp: 3, data: { source: 8, id: 3, adds: [{ rule: '.x::after { content: "Jane" }', index: 1 }], replace: '@counter-style c { symbols: "Doe" }' } },
    { type: 3, timestamp: 4, data: { source: 8, id: 3, replaceSync: 'a::before { content: "Jane" }' } },
    { type: 3, timestamp: 5, data: { source: 13, id: 3, index: [1], set: { property: "content", value: '"Jane Doe"', priority: "" } } },
    { type: 3, timestamp: 6, data: { source: 13, id: 3, index: [0], set: { property: "font-family", value: '"Jane Sans"', priority: "" } } },
    { type: 3, timestamp: 7, data: { source: 15, id: 1, styleIds: [1], styles: [{ styleId: 1, rules: [{ rule: 'b::after { content: "Doe" }', index: 0 }] }] } },
  ];
}

describe("strict: strings in CSS (TOBS-239)", () => {
  it("masks every string the page can draw, wherever rrweb records CSS, and keeps the rest of the stylesheet", () => {
    const out = cssStringRecording().map(createEventMasker("strict")) as Ev[];
    // Event 5 sets a font family named after the page's data on purpose: checked below.
    expect(JSON.stringify(out.filter((_, i) => i !== 5))).not.toMatch(CSS_PAGE_TEXT);

    const html = (out[0].data.node as { childNodes: { childNodes: { attributes: Record<string, unknown>; childNodes: { textContent: string }[] }[] }[] }).childNodes[0];
    expect(html.childNodes[0].attributes._cssText).toBe('.who::before { content: "**** ***"; font-family: "Brand Sans" }');
    expect(html.childNodes[0].childNodes[0].textContent).toBe('.grid { grid-template-areas: "a b"; --who: "****************" }');
    expect(html.childNodes[1].attributes.style).toBe(`content: '****'; background: ${EMPTY_CSS_URL}`);

    expect(out[1].data.texts).toEqual([{ id: 4, value: 'q { quotes: "****" "***" }' }]);
    expect(addedNode(out[1])).toMatchObject({ attributes: { style: '--n: "***"' } });
    expect(out[1].data.attributes).toEqual([
      { id: 5, attributes: { style: { content: '"****"', "--who": ['"***"', "important"], "font-family": '"Brand Sans"', color: false } } },
    ]);
    expect(out[2].data).toMatchObject({ adds: [{ rule: '.x::after { content: "****" }', index: 1 }], replace: '@counter-style c { symbols: "***" }' });
    expect(out[3].data.replaceSync).toBe('a::before { content: "****" }');
    expect(out[4].data.set).toEqual({ property: "content", value: '"**** ***"', priority: "" });
    // A font family is a name the replay looks up, not text: kept.
    expect(out[5].data.set).toEqual({ property: "font-family", value: '"Jane Sans"', priority: "" });
    expect(out[6].data.styles).toEqual([{ styleId: 1, rules: [{ rule: 'b::after { content: "***" }', index: 0 }] }]);
  });

  it("is strict only: default and inputs record CSS strings as the page wrote them", () => {
    for (const level of ["default", "inputs"] as const) {
      const input = cssStringRecording();
      expect(JSON.stringify(input.map(createEventMasker(level)))).toBe(JSON.stringify(cssStringRecording()));
    }
  });
});

/** A page with a comment in the body (id 4) and one directly under the document (id 5, which has no parent element,
 *  so rrweb does not even mask a change to it), then a comment added by a mutation (id 6) and changes to all three. */
function commentRecording(): Ev[] {
  return [
    {
      type: 2,
      timestamp: 1,
      data: {
        node: {
          type: 0,
          id: 1,
          childNodes: [
            { type: 5, id: 5, textContent: " root note for Jane " },
            {
              type: 2,
              id: 2,
              tagName: "html",
              attributes: {},
              childNodes: [{ type: 2, id: 3, tagName: "body", attributes: {}, childNodes: [{ type: 5, id: 4, textContent: " owner Jane Doe " }] }],
            },
          ],
        },
        initialOffset: { top: 0, left: 0 },
      },
    },
    mutation(2, { adds: [{ parentId: 3, nextId: null, node: { type: 5, id: 6, textContent: "added for Jane" } }] }),
    mutation(3, { texts: [{ id: 4, value: "now Doe" }, { id: 5, value: "root Jane" }, { id: 6, value: "changed Jane" }, { id: 7, value: "page text" }] }),
  ];
}

describe("HTML comments (TOBS-239)", () => {
  it.each(["strict", "default"] as const)("%s masks them in the snapshot, when added and when they change, wherever they sit", (level) => {
    const out = commentRecording().map(createEventMasker(level)) as Ev[];
    const doc = out[0].data.node as { childNodes: { textContent?: string; childNodes?: { childNodes: { textContent: string }[] }[] }[] };
    expect(doc.childNodes[0].textContent).toBe(" **** **** *** **** ");
    expect(doc.childNodes[1].childNodes![0].childNodes[0].textContent).toBe(" ***** **** *** ");
    expect(addedNode(out[1])).toEqual({ type: 5, id: 6, textContent: "***** *** ****" });
    // Text node 7 is not a comment: what rrweb recorded stands.
    expect(texts(out[2])).toEqual([
      { id: 4, value: "*** ***" },
      { id: 5, value: "**** ****" },
      { id: 6, value: "******* ****" },
      { id: 7, value: "page text" },
    ]);
  });

  it("forgets a removed comment and learns it again when it is added back", () => {
    const mask = createEventMasker("default");
    commentRecording().forEach(mask);
    mask(mutation(4, { removes: [{ parentId: 3, id: 4 }] }));
    expect(texts(mask(mutation(5, { texts: [{ id: 4, value: "gone" }] })))).toEqual([{ id: 4, value: "gone" }]);
    mask(mutation(6, { adds: [{ parentId: 3, nextId: null, node: { type: 5, id: 4, textContent: "back" } }] }));
    expect(texts(mask(mutation(7, { texts: [{ id: 4, value: "back again" }] })))).toEqual([{ id: 4, value: "**** *****" }]);
  });

  it("inputs records them as the page wrote them, and default leaves a change to anything else alone", () => {
    const input = commentRecording();
    expect(JSON.stringify(input.map(createEventMasker("inputs")))).toBe(JSON.stringify(commentRecording()));
    const plain = mutation(8, { texts: [{ id: 7, value: "x" }] });
    expect(createEventMasker("default")(plain)).toEqual(plain);
  });
});
