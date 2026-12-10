// Replay masking levels (ADR 0010 section 5, TOBS-107, TOBS-108): what rrweb is told to mask, applied in the browser
// at record time so nothing unmasked ever leaves the page. Kept free of rrweb itself so each level's options are unit
// tested without a DOM recorder.
//
//   strict   all page text and comments masked character by character, images/video/audio/canvas/SVG/iframes
//            replaced by placeholders, all inputs masked, console breadcrumb text masked. Attributes are an
//            allowlist: only those replay needs for layout are kept (and only in their expected shape), every other
//            value is masked or, for URL-valued attributes, removed; a link's href keeps its origin only. Every URL in
//            recorded CSS becomes an empty data URI, so the replay viewer fetches nothing the page named, and every
//            string in a CSS declaration that the page can draw as text (`content: "..."`, quotes, counter styles,
//            custom properties) is masked like page text (css-strings.ts). Page and network paths are recorded with
//            each segment masked. The only hard guarantee.
//   default  all inputs masked; page text and text-bearing attributes scrubbed of pattern-matched PII with the same
//            rules as console breadcrumbs (scrubText in capture.ts); HTML comments masked outright, as under strict
//            (TOBS-239: a comment is never drawn, so masking it costs the replay nothing). Best effort: patterns miss
//            names and anything that is not text.
//
// Both levels that mask text also cover text placed directly in a shadow root (TOBS-109), which rrweb itself leaves
// unmasked once the first snapshot is taken (createShadowTextMasker below).
//   inputs   all inputs masked; page text and images recorded as they are.
//
// Class hooks, at every level: `tamp-mask` masks the element's text, `tamp-block` replaces the element by a
// placeholder of the same size, `tamp-ignore` stops recording input events on it. rrweb's own `rr-mask`,
// `rr-block` and `rr-ignore` keep working too. Canvas recording and image inlining stay off at every level.

import type { components } from "../api/schema";
import { scrubText } from "./capture";
import { neutralizeCssUrls } from "./css-urls";
import { maskCssStrings, maskCssValueStrings } from "./css-strings";
import { ingestDeadline } from "../ingestBudget";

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
// rrweb masks text nodes and input values, but records every other attribute verbatim. Default scrubs the ones that
// carry page text (a blocklist: best effort, like the rest of default). Strict keeps an allowlist instead, below.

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

const FULL_SNAPSHOT = 2;
const INCREMENTAL_SNAPSHOT = 3;
const MUTATION = 0;
const STYLE_SHEET_RULE = 8;
const FONT = 10;
const STYLE_DECLARATION = 13;
const ADOPTED_STYLE_SHEET = 15;
const ELEMENT_NODE = 2;
const TEXT_NODE = 3;
const COMMENT_NODE = 5;

type Attributes = Record<string, unknown>;
interface SerializedNode {
  type?: number;
  id?: number;
  tagName?: string;
  textContent?: unknown;
  attributes?: Attributes;
  childNodes?: SerializedNode[];
  /** rrweb sets it on a node whose parent is a (native) shadow root. */
  isShadow?: boolean;
}
type EventShape = { type?: number; data?: Record<string, unknown> };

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

/** Default: text-bearing attributes scrubbed of PII patterns in the full snapshot and in mutations. */
function scrubEventAttributes(e: EventShape & { data: Record<string, unknown> }): unknown {
  const names = TEXT_ATTRIBUTES;
  const fn = scrubText;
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
  return e;
}

// ----- strict: the attribute allowlist (TOBS-108) -----
//
// Under strict an attribute survives only when replay needs it to lay the page out, and only in the shape that need
// implies: a width is a number, a dir is ltr/rtl/auto. A value of any other shape is masked, because a page can put
// anything in any attribute. Every attribute not listed is masked with the same function as page text, except those
// whose value is a URL, which are removed: a masked URL is still a URL the replay viewer would resolve and fetch.

type Rule = (value: unknown) => unknown;

/** Numbers and booleans carry no page text; anything else that is not a string is dropped. */
const scalar = (v: unknown): unknown => (typeof v === "number" || typeof v === "boolean" ? v : undefined);
/** Kept as recorded: the page's own selectors must match them. */
const verbatim: Rule = (v) => (typeof v === "string" ? v : scalar(v));
/** A value of a known shape: kept when it has the shape, masked when it does not. */
const shaped = (shape: RegExp): Rule => (v) => (typeof v === "string" ? (shape.test(v) ? v : maskAll(v)) : scalar(v));
/** Presence only: a boolean attribute's value means nothing to replay. */
const flag: Rule = (v) => (typeof v === "string" ? "" : scalar(v));
/** Stylesheet text or a declaration list under strict: every URL neutralized, every string the page could draw as
 *  text masked. */
export function strictCss(text: string): string {
  return maskCssStrings(neutralizeCssUrls(text));
}

/** One declaration's value under strict, as strictCss. */
function strictCssValue(property: string, value: string): string {
  return maskCssValueStrings(property, neutralizeCssUrls(value));
}

/** CSS, strict. A style mutation may carry a diff instead of a string: { property: value | [value, priority] | false }. */
const css: Rule = (v) => {
  if (typeof v === "string") return strictCss(v);
  if (!v || typeof v !== "object" || Array.isArray(v)) return scalar(v);
  return Object.fromEntries(
    Object.entries(v).map(([property, x]) => [
      property,
      typeof x === "string" ? strictCssValue(property, x) : Array.isArray(x) ? [strictCssValue(property, String(x[0] ?? "")), x[1]] : x,
    ]),
  );
};

const NUMBER = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i;
const KEYWORDS = /^[a-z][\w+./ -]{0,127}$/i;
const ARIA_STATE = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i;

const ALLOWLIST: [string, Rule][] = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", verbatim],
  ["id", verbatim],
  // Inline style and recorded stylesheet text, URLs neutralized and drawable strings masked.
  ["style", css],
  ["_cssText", css],
  // Keywords that change how an element renders: input and list types, link relations, ARIA roles (selectors).
  ["rel", shaped(KEYWORDS)],
  ["type", shaped(KEYWORDS)],
  ["role", shaped(KEYWORDS)],
  // Sizes and table structure.
  ...["width", "height", "colspan", "rowspan", "span", "cols", "rows", "size", "tabindex"].map((name): [string, Rule] => [name, shaped(NUMBER)]),
  // Text direction and language change layout (bidi, hyphenation, :lang() selectors).
  ["dir", shaped(/^(?:ltr|rtl|auto)$/i)],
  ["lang", shaped(/^[a-z]{1,8}(?:-[a-z\d]{1,8})*$/i)],
  // Boolean state: what is shown, open, checked or disabled.
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((name): [string, Rule] => [name, flag]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (state): [string, Rule] => [`aria-${state}`, shaped(ARIA_STATE)],
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((name): [string, Rule] => [name, shaped(NUMBER)]),
  ["rr_open_mode", shaped(/^(?:modal|non-modal)$/)],
];

/** The strict allowlist, by lowercase attribute name. Why each is there is in the Blazor connector README. */
export const STRICT_ATTRIBUTE_RULES: ReadonlyMap<string, Rule> = new Map(ALLOWLIST.map(([name, rule]) => [name.toLowerCase(), rule]));

/** Attributes whose value is a URL: removed under strict. rrweb's own rr_src (an iframe's) and rr_dataURL (an
 *  inlined image or canvas) and every other rr_ name not allowlisted go too, and so do event handler attributes. */
const URL_ATTRIBUTES = new Set([
  "src",
  "srcset",
  "imagesrcset",
  "action",
  "formaction",
  "poster",
  "background",
  "data",
  "cite",
  "ping",
  "longdesc",
  "manifest",
  "codebase",
  "archive",
  "classid",
  "profile",
  "usemap",
  "lowsrc",
  "dynsrc",
  "xlink:href",
  "srcdoc",
  "itemid",
]);

/** A link target reduced to where it points, not what: the origin for a URL with one, the scheme otherwise
 *  (mailto:, tel:). A fragment, path, query and credentials never survive. Unparseable: removed. */
export function hrefOrigin(value: unknown): string | undefined {
  if (typeof value !== "string") return undefined;
  const v = value.trim();
  if (v === "") return "";
  try {
    const u = new URL(v);
    return u.origin === "null" ? u.protocol : `${u.origin}/`;
  } catch {
    return undefined;
  }
}

/** One element's attributes under strict. `isLink`: a <link>, whose href the replay viewer would fetch, so it is
 *  removed rather than reduced. A null value is an attribute being removed (in a mutation) and stays. */
export function strictAttributes(attrs: Attributes, isLink = false): Attributes {
  const out: Attributes = {};
  for (const [name, value] of Object.entries(attrs)) {
    const key = name.toLowerCase();
    let kept: unknown;
    if (value === null) kept = null;
    else if (STRICT_ATTRIBUTE_RULES.has(key)) kept = STRICT_ATTRIBUTE_RULES.get(key)!(value);
    else if (key === "href") kept = isLink ? undefined : hrefOrigin(value);
    else if (URL_ATTRIBUTES.has(key) || key.startsWith("rr_") || key.startsWith("on")) kept = undefined;
    else kept = typeof value === "string" ? maskAll(value) : scalar(value);
    if (kept !== undefined) out[name] = kept;
  }
  return out;
}

/** What strict remembers across one recording: the ids of <link> elements, so a later mutation of a link's href is
 *  removed like the snapshot's was. */
interface StrictState {
  links: Set<number>;
}

function strictNode(node: SerializedNode, state: StrictState): SerializedNode {
  if (!node || typeof node !== "object") return node;
  const out: SerializedNode = { ...node };
  if (node.type === ELEMENT_NODE && node.attributes) {
    const isLink = String(node.tagName ?? "").toLowerCase() === "link";
    if (isLink && typeof node.id === "number") state.links.add(node.id);
    out.attributes = strictAttributes(node.attributes, isLink);
  } else if (node.type === TEXT_NODE && typeof node.textContent === "string") {
    // Page text is masked by rrweb already; a style element's text is CSS, recorded unmasked. Comments are masked by
    // createCommentMasker, at default as well.
    out.textContent = strictCss(node.textContent);
  }
  if (Array.isArray(node.childNodes)) out.childNodes = node.childNodes.map((c) => strictNode(c, state));
  return out;
}

const cssOf = (value: unknown): unknown => (typeof value === "string" ? strictCss(value) : value);
type CssRule = { rule?: unknown };
const ruleCss = (r: CssRule): CssRule => (r && typeof r === "object" ? { ...r, rule: cssOf(r.rule) } : r);

/** Map `data[key]` in place when it is an array (data is already a copy). */
function mapIn<T>(data: Record<string, unknown>, key: string, fn: (item: T) => T): void {
  if (Array.isArray(data[key])) data[key] = (data[key] as T[]).map(fn);
}

function strictEvent(e: EventShape & { data: Record<string, unknown> }, state: StrictState): unknown {
  if (e.type === FULL_SNAPSHOT && e.data.node) {
    return { ...e, data: { ...e.data, node: strictNode(e.data.node as SerializedNode, state) } };
  }
  if (e.type !== INCREMENTAL_SNAPSHOT) return e;
  const data = { ...e.data };
  switch (data.source) {
    case MUTATION:
      mapIn<{ node: SerializedNode }>(data, "adds", (a) => ({ ...a, node: strictNode(a.node, state) }));
      mapIn<{ id?: number; attributes?: Attributes }>(data, "attributes", (a) =>
        a.attributes ? { ...a, attributes: strictAttributes(a.attributes, state.links.has(a.id as number)) } : a,
      );
      mapIn<{ value?: unknown }>(data, "texts", (t) => ({ ...t, value: cssOf(t.value) }));
      break;
    case STYLE_SHEET_RULE:
      mapIn(data, "adds", ruleCss);
      if ("replace" in data) data.replace = cssOf(data.replace);
      if ("replaceSync" in data) data.replaceSync = cssOf(data.replaceSync);
      break;
    case STYLE_DECLARATION:
      if (data.set && typeof data.set === "object") {
        const set = data.set as { property?: unknown; value?: unknown };
        const value = typeof set.value === "string" ? strictCssValue(String(set.property ?? ""), set.value) : set.value;
        data.set = { ...set, value };
      }
      break;
    case ADOPTED_STYLE_SHEET:
      mapIn<Record<string, unknown>>(data, "styles", (sheet) => {
        const copy = { ...sheet };
        mapIn(copy, "rules", ruleCss);
        return copy;
      });
      break;
    case FONT:
      // Off at every level (collectFonts: false); neutralized anyway should that ever change. A font source's strings
      // are local() names and format() keywords, not page text.
      if (typeof data.fontSource === "string") data.fontSource = neutralizeCssUrls(data.fontSource);
      break;
    default:
      return e;
  }
  return { ...e, data };
}

function withData(event: unknown): (EventShape & { data: Record<string, unknown> }) | null {
  const e = event as EventShape;
  return e && typeof e === "object" && e.data ? (e as EventShape & { data: Record<string, unknown> }) : null;
}

/**
 * The event masked for `level` beyond what rrweb's options already did. Strict: the attribute allowlist, CSS URLs
 * neutralized and drawable CSS strings masked, across the full snapshot and every incremental event that carries DOM
 * or CSS. Default: text-bearing attributes scrubbed of PII patterns. Both: HTML comments masked, and text placed
 * directly in a shadow root masked with the level's text function when it is added or changed. Inputs: untouched.
 * Returns a copy where something changed, never mutating rrweb's own objects. One-off: for a recording use
 * createEventMasker, which remembers across events which nodes are links, comments and shadow-root text.
 */
export function maskEventAttributes(event: unknown, level: MaskingLevel): unknown {
  return createEventMasker(level)(event);
}

// ----- text placed directly in a shadow root (TOBS-109) -----
//
// rrweb decides whether to mask a text node from its parent element, and a text node whose parent is a shadow root
// has none, so rrweb's check answers "no". In a full snapshot that does not matter: the decision is inherited down
// the tree from <html>, so the text arrives masked. A text node added to a shadow root later, and every later change
// to one, is decided afresh and arrives as the page wrote it. This pass remembers which nodes are shadow-root text
// (rrweb marks them isShadow) from snapshots and added nodes, and masks added ones and every later change to them with
// the level's text function.

/** One recording's shadow-root text: masks it in added nodes and text changes. `maskSnapshot`: mask it in a full
 *  snapshot as well, where rrweb has masked it already; only for a text function that is safe to apply twice
 *  (strict's maskAll is, default's PII scrubbing is not). */
function createShadowTextMasker(textFn: (text: string) => string, maskSnapshot: boolean): (e: EventShape & { data: Record<string, unknown> }) => unknown {
  const ids = new Set<number>();

  // Remembers (or forgets, for a node moved out of a shadow root) each text node in a serialized subtree, and masks
  // the shadow-root ones when `mask` is set. Returns the subtree, copied where something changed.
  const visit = (node: SerializedNode, mask: boolean): SerializedNode => {
    if (!node || typeof node !== "object") return node;
    if (node.type === TEXT_NODE && typeof node.id === "number") {
      if (node.isShadow !== true) {
        ids.delete(node.id);
        return node;
      }
      ids.add(node.id);
      return mask && typeof node.textContent === "string" && node.textContent ? { ...node, textContent: textFn(node.textContent) } : node;
    }
    if (!Array.isArray(node.childNodes)) return node;
    const childNodes = node.childNodes.map((c) => visit(c, mask));
    return childNodes.some((c, i) => c !== node.childNodes![i]) ? { ...node, childNodes } : node;
  };

  return (e) => {
    if (e.type === FULL_SNAPSHOT && e.data.node) {
      const node = visit(e.data.node as SerializedNode, maskSnapshot);
      return node === e.data.node ? e : { ...e, data: { ...e.data, node } };
    }
    if (e.type !== INCREMENTAL_SNAPSHOT || e.data.source !== MUTATION) return e;
    // Removes first: rrweb records a move as a remove plus an add of the same id.
    if (Array.isArray(e.data.removes)) {
      for (const r of e.data.removes as { id?: unknown }[]) if (typeof r?.id === "number") ids.delete(r.id);
    }
    const adds = mapChanged<{ node: SerializedNode }>(e.data.adds, (a) => {
      const node = visit(a?.node, true);
      return node === a?.node ? a : { ...a, node };
    });
    const texts = mapChanged<{ id?: unknown; value?: unknown }>(e.data.texts, (t) =>
      typeof t?.id === "number" && ids.has(t.id) && typeof t.value === "string" && t.value ? { ...t, value: textFn(t.value) } : t,
    );
    return adds === e.data.adds && texts === e.data.texts ? e : { ...e, data: { ...e.data, adds, texts } };
  };
}

/** `items` mapped by `fn` when it is an array: the same array when no item changed, so an event with nothing to mask
 *  passes through as it was. */
function mapChanged<T>(items: unknown, fn: (item: T) => T): unknown {
  if (!Array.isArray(items)) return items;
  const out = (items as T[]).map(fn);
  return out.some((x, i) => x !== items[i]) ? out : items;
}

// ----- HTML comments (TOBS-239) -----
//
// rrweb records a comment's text as the page wrote it at every level: in the snapshot and in added nodes it never
// asks maskTextFn, and a later change to one is masked only when the comment has a parent element (one directly under
// the document or a shadow root has none). A comment is never drawn, so masking it outright costs the replay nothing;
// strict and default both do, with maskAll. This pass remembers which nodes are comments, from snapshots and added
// nodes, so it can mask every later change to them as well.

type Pass = (e: EventShape & { data: Record<string, unknown> }) => EventShape & { data: Record<string, unknown> };

function createCommentMasker(): Pass {
  const ids = new Set<number>();

  const visit = (node: SerializedNode): SerializedNode => {
    if (!node || typeof node !== "object") return node;
    if (node.type === COMMENT_NODE) {
      if (typeof node.id === "number") ids.add(node.id);
      return typeof node.textContent === "string" && node.textContent ? { ...node, textContent: maskAll(node.textContent) } : node;
    }
    if (!Array.isArray(node.childNodes)) return node;
    const childNodes = node.childNodes.map(visit);
    return childNodes.some((c, i) => c !== node.childNodes![i]) ? { ...node, childNodes } : node;
  };

  return (e) => {
    if (e.type === FULL_SNAPSHOT && e.data.node) {
      const node = visit(e.data.node as SerializedNode);
      return node === e.data.node ? e : { ...e, data: { ...e.data, node } };
    }
    if (e.type !== INCREMENTAL_SNAPSHOT || e.data.source !== MUTATION) return e;
    // Removes first: rrweb records a move as a remove plus an add of the same id.
    if (Array.isArray(e.data.removes)) {
      for (const r of e.data.removes as { id?: unknown }[]) if (typeof r?.id === "number") ids.delete(r.id);
    }
    const adds = mapChanged<{ node: SerializedNode }>(e.data.adds, (a) => {
      const node = visit(a?.node);
      return node === a?.node ? a : { ...a, node };
    });
    const texts = mapChanged<{ id?: unknown; value?: unknown }>(e.data.texts, (t) =>
      typeof t?.id === "number" && ids.has(t.id) && typeof t.value === "string" && t.value ? { ...t, value: maskAll(t.value) } : t,
    );
    return adds === e.data.adds && texts === e.data.texts ? e : { ...e, data: { ...e.data, adds, texts } };
  };
}

/** A masker for one recording at `level` (see maskEventAttributes). */
export function createEventMasker(level: MaskingLevel): (event: unknown) => unknown {
  if (level === "inputs") return (event) => event;
  const comments = createCommentMasker();
  if (level === "default") {
    // A shadow-root text node has no element of its own for the tamp-mask check to look from: it is scrubbed.
    const shadowText = createShadowTextMasker(scrubText, false);
    return (event) => {
      const e = withData(event);
      return e ? shadowText(comments(scrubEventAttributes(e) as EventShape & { data: Record<string, unknown> })) : event;
    };
  }
  const state: StrictState = { links: new Set() };
  const shadowText = createShadowTextMasker(maskAll, true);
  return (event) => {
    const e = withData(event);
    return e ? shadowText(comments(strictEvent(e, state) as EventShape & { data: Record<string, unknown> })) : event;
  };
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
  // The app's fetch patch adds no default timeout to the app's own telemetry (TOBS-222), so the read sets its own: a
  // policy that never answers would otherwise hold recording back for good.
  const deadline = ingestDeadline(0);
  try {
    const res = await fetchImpl(policyUrl, { headers: { "X-Tamp-Project-Key": projectKey }, signal: deadline.signal });
    if (!res.ok) return "strict";
    const policy = (await res.json()) as ReplayPolicy;
    const floor = parseMaskingLevel(policy?.minimumMaskingLevel);
    return floor ? stricterLevel(requested, floor) : "strict";
  } catch {
    return "strict";
  } finally {
    deadline.clear();
  }
}
