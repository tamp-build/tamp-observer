import { describe, expect, it, vi } from "vitest";
import {
  BLOCK_CLASS,
  consoleText,
  IGNORE_CLASS,
  MASK_CLASS,
  maskAll,
  maskEventAttributes,
  maskingOptions,
  parseMaskingLevel,
  resolveMaskingLevel,
  STRICT_BLOCK_SELECTOR,
  stricterLevel,
} from "./masking";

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
    expect(img.attributes).toEqual({ src: "/a.png", alt: "**** ** *** ******", title: "****************", width: 3 });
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
    expect(advisory).toHaveBeenCalledWith("/ingest/replay/policy", { headers: { "X-Tamp-Project-Key": "k" } });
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

  it("uses the global fetch by default", async () => {
    const f = reply({ minimumMaskingLevel: "inputs" });
    vi.stubGlobal("fetch", f);
    expect(await resolveMaskingLevel("default", "/p", "k")).toBe("default");
    expect(f).toHaveBeenCalledOnce();
  });
});
