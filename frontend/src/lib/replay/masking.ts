// Replay masking levels (ADR 0010 section 5, TOBS-107): what rrweb is told to mask, applied in the browser at record
// time so nothing unmasked ever leaves the page. Kept free of rrweb itself so each level's options are unit tested
// without a DOM recorder.
//
//   strict   all page text masked character by character, images/video/audio/canvas/SVG/iframes replaced by
//            placeholders, text-bearing attributes (title, alt, placeholder, aria labels, value) masked, all inputs
//            masked, console breadcrumb text masked. The only hard guarantee.
//   default  all inputs masked; page text and text-bearing attributes scrubbed of pattern-matched PII with the same
//            rules as console breadcrumbs (scrubText in capture.ts). Best effort: patterns miss names and anything
//            that is not text.
//   inputs   all inputs masked; page text and images recorded as they are.
//
// Class hooks, at every level: `tamp-mask` masks the element's text, `tamp-block` replaces the element by a
// placeholder of the same size, `tamp-ignore` stops recording input events on it. rrweb's own `rr-mask`,
// `rr-block` and `rr-ignore` keep working too. Canvas recording and image inlining stay off at every level.

import type { components } from "../api/schema";
import { scrubText } from "./capture";

export type MaskingLevel = "strict" | "default" | "inputs";

/** The levels from weakest to strictest. */
export const MASKING_LEVELS: readonly MaskingLevel[] = ["inputs", "default", "strict"];

/** What an embedder gets when it does not choose: inputs masked plus regex PII scrubbing. */
export const DEFAULT_MASKING_LEVEL: MaskingLevel = "default";

/** The class hooks a page can put on its own elements (documented in the Blazor connector README). */
export const MASK_CLASS = "tamp-mask";
export const BLOCK_CLASS = "tamp-block";
export const IGNORE_CLASS = "tamp-ignore";

const MASK_CLASSES = /^(?:tamp|rr)-mask$/;
const BLOCK_CLASSES = /^(?:tamp|rr)-block$/;
const MASK_SELECTOR = `.${MASK_CLASS}, .rr-mask`;

/** Under strict, every element that draws something other than text is replaced by a placeholder. */
export const STRICT_BLOCK_SELECTOR = "img, picture, video, audio, canvas, svg, iframe, object, embed";

/** A level name, or null when it is not one (case and surrounding space ignored). */
export function parseMaskingLevel(value: unknown): MaskingLevel | null {
  if (typeof value !== "string") return null;
  const v = value.trim().toLowerCase();
  return (MASKING_LEVELS as readonly string[]).includes(v) ? (v as MaskingLevel) : null;
}

/** The stricter of two levels. */
export function stricterLevel(a: MaskingLevel, b: MaskingLevel): MaskingLevel {
  return MASKING_LEVELS.indexOf(a) >= MASKING_LEVELS.indexOf(b) ? a : b;
}

/** Mask every visible character. Whitespace survives so the reconstructed layout still wraps like the page did;
 *  the content does not, and cannot be recovered. */
export function maskAll(text: string): string {
  return text.replace(/\S/g, "*");
}

type MaskTextFn = (text: string, element: HTMLElement | null) => string;

/** The rrweb record options a level sets. Spread into rrweb's record() alongside emit. */
export interface MaskingOptions {
  maskAllInputs: true;
  maskTextClass: RegExp;
  maskTextSelector?: string;
  maskTextFn?: MaskTextFn;
  blockClass: RegExp;
  blockSelector?: string;
  ignoreClass: string;
  ignoreSelector: string;
  recordCanvas: false;
  inlineImages: false;
  collectFonts: false;
}

function insideMask(element: HTMLElement | null): boolean {
  try {
    return !!element?.closest?.(MASK_SELECTOR);
  } catch {
    return false;
  }
}

/** Default level: a masked region is masked outright, everything else is scrubbed of PII patterns. */
const scrubPageText: MaskTextFn = (text, element) => (insideMask(element) ? maskAll(text) : scrubText(text));

export function maskingOptions(level: MaskingLevel): MaskingOptions {
  const base: MaskingOptions = {
    maskAllInputs: true,
    maskTextClass: MASK_CLASSES,
    blockClass: BLOCK_CLASSES,
    ignoreClass: IGNORE_CLASS,
    ignoreSelector: ".rr-ignore",
    recordCanvas: false,
    inlineImages: false,
    collectFonts: false,
  };
  switch (level) {
    case "strict":
      // "*" matches every element, so every text node goes through maskTextFn.
      return { ...base, maskTextSelector: "*", maskTextFn: (text) => maskAll(text), blockSelector: STRICT_BLOCK_SELECTOR };
    case "default":
      return { ...base, maskTextSelector: "*", maskTextFn: scrubPageText };
    case "inputs":
      return base;
  }
}

// ----- attributes -----
//
// rrweb masks text nodes and input values, but records every other attribute verbatim. These carry page text, so
// strict masks them and default scrubs them.

const TEXT_ATTRIBUTES = new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext",
]);
// Under strict, value too: a button's label, an option's value. Input values are masked by rrweb already, and
// masking a masked value changes nothing.
const STRICT_ATTRIBUTES = new Set([...TEXT_ATTRIBUTES, "value"]);

const FULL_SNAPSHOT = 2;
const INCREMENTAL_SNAPSHOT = 3;
const MUTATION = 0;
const ELEMENT_NODE = 2;

type Attributes = Record<string, unknown>;
interface SerializedNode {
  type?: number;
  attributes?: Attributes;
  childNodes?: SerializedNode[];
}

function maskAttributes(attrs: Attributes, names: Set<string>, fn: (s: string) => string): Attributes {
  let out: Attributes | null = null;
  for (const [name, value] of Object.entries(attrs)) {
    if (typeof value === "string" && names.has(name.toLowerCase())) {
      out ??= { ...attrs };
      out[name] = fn(value);
    }
  }
  return out ?? attrs;
}

function maskNode(node: SerializedNode, names: Set<string>, fn: (s: string) => string): SerializedNode {
  if (!node || typeof node !== "object") return node;
  const attributes = node.type === ELEMENT_NODE && node.attributes ? maskAttributes(node.attributes, names, fn) : node.attributes;
  const childNodes = Array.isArray(node.childNodes) ? node.childNodes.map((c) => maskNode(c, names, fn)) : node.childNodes;
  if (attributes === node.attributes && childNodes === node.childNodes) return node;
  return { ...node, attributes, childNodes } as SerializedNode;
}

/**
 * The event with its text-bearing attributes masked for `level` (strict: every character; default: PII patterns;
 * inputs: untouched). Covers the full snapshot and the mutations that add nodes or change attributes. Returns a copy
 * where something changed, never mutating rrweb's own objects.
 */
export function maskEventAttributes(event: unknown, level: MaskingLevel): unknown {
  if (level === "inputs") return event;
  const names = level === "strict" ? STRICT_ATTRIBUTES : TEXT_ATTRIBUTES;
  const fn = level === "strict" ? maskAll : scrubText;
  const e = event as { type?: number; data?: Record<string, unknown> };
  if (!e || typeof e !== "object" || !e.data) return event;

  if (e.type === FULL_SNAPSHOT && e.data.node) {
    return { ...e, data: { ...e.data, node: maskNode(e.data.node as SerializedNode, names, fn) } };
  }
  if (e.type === INCREMENTAL_SNAPSHOT && e.data.source === MUTATION) {
    const data = { ...e.data };
    if (Array.isArray(data.adds)) {
      data.adds = (data.adds as { node: SerializedNode }[]).map((a) => ({ ...a, node: maskNode(a.node, names, fn) }));
    }
    if (Array.isArray(data.attributes)) {
      data.attributes = (data.attributes as { attributes?: Attributes }[]).map((a) =>
        a.attributes ? { ...a, attributes: maskAttributes(a.attributes, names, fn) } : a,
      );
    }
    return { ...e, data };
  }
  return event;
}

/** Console breadcrumb text at a level: strict masks it outright (it is page data like any other text); the other
 *  levels keep the scrubbed message capture.ts already produced. */
export function consoleText(message: string, level: MaskingLevel): string {
  return level === "strict" ? maskAll(message) : message;
}

// ----- the project's floor -----

/** What `GET /ingest/replay/policy` answers (ReplayPolicyResponse in the generated API schema). Read defensively:
 *  every field may be missing from an older or broken server. */
export type ReplayPolicy = Partial<components["schemas"]["ReplayPolicyResponse"]>;

/**
 * The level to record at: the stricter of what the embedder asked for and the project's floor. Strict needs no
 * question. Anything short of a clear answer (network failure, a refusal, an older observer without the endpoint, a
 * level this recorder does not know) is treated as strict: failing closed costs fidelity, failing open could
 * record what the project forbids.
 */
export async function resolveMaskingLevel(
  requested: MaskingLevel,
  policyUrl: string,
  projectKey: string,
  fetchImpl: typeof fetch = (...args) => fetch(...args),
): Promise<MaskingLevel> {
  if (requested === "strict") return "strict";
  try {
    const res = await fetchImpl(policyUrl, { headers: { "X-Tamp-Project-Key": projectKey } });
    if (!res.ok) return "strict";
    const policy = (await res.json()) as ReplayPolicy;
    const floor = parseMaskingLevel(policy?.minimumMaskingLevel);
    return floor ? stricterLevel(requested, floor) : "strict";
  } catch {
    return "strict";
  }
}
