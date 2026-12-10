// CSS string masking for strict replay masking (TOBS-239). rrweb records CSS verbatim, and a stylesheet can put text
// on the page that no text node holds: `content: "..."` on a pseudo-element, `quotes`, a `list-style-type` string,
// `@counter-style` symbols, prefixes and suffixes, `text-overflow`, a custom property a `content: var(...)` draws
// from. Under strict every string in a declaration value is masked character by character, exactly as page text is
// (whitespace kept, line breaks kept as `\a`), so the replay still lays the generated text out at the same length.
// Everything else in the stylesheet is untouched: selectors (an attribute selector's string included) and at-rule
// preludes are not text on the page, and replay needs them to match and lay out as the page did.
//
// A few properties take strings that are names the browser looks up, never text it draws, and masking those would
// change the replay's layout: font family names, font feature and variation tags, grid area names, keyframes named
// by a string, `@property` syntax, and an `@font-face` src's `local()` and `format()` (its URLs are neutralized
// separately). Those are kept.
//
// URLs are not this module's concern: run neutralizeCssUrls first. Its replacements are skipped here, so a url() or
// image-set() it emptied stays a URL that fetches nothing rather than becoming a relative path the viewer would
// request.

import { isIdentStart, readCssString, readIdent, skipArgs, skipSpace, unescapeIdent } from "./css-urls";

/** Properties (and descriptors) whose strings are names, not page text. Vendor prefixes are ignored. */
const NAME_STRING_PROPERTIES = new Set([
  "font",
  "font-family",
  "src",
  "font-feature-settings",
  "font-variation-settings",
  "font-language-override",
  "grid",
  "grid-template",
  "grid-template-areas",
  "animation",
  "animation-name",
  "syntax",
]);

/** Functions whose arguments are left alone: the URLs neutralizeCssUrls already replaced. */
const URL_FUNCTIONS = new Set(["url", "src", "image-set", "-webkit-image-set", "image"]);

/** Whether a property's strings are kept (see the module comment). Custom properties never are: any of them can feed
 *  a `content` through var(). */
export function keepsCssStrings(property: string): boolean {
  if (property.startsWith("--")) return false;
  return NAME_STRING_PROPERTIES.has(property.toLowerCase().replace(/^-(?:webkit|moz|ms|o)-/, ""));
}

/** A stylesheet, a rule or a declaration list (an inline style) with the strings in its declaration values masked
 *  (see the module comment). */
export function maskCssStrings(css: string): string {
  if (!css.includes('"') && !css.includes("'")) return css;
  const n = css.length;
  let out = "";
  let last = 0;
  let i = 0;
  // Statement by statement: a declaration (`name: value`) ends at `;` or `}`, a rule's selector or an at-rule's
  // prelude at `{` (and a statement-like at-rule at `;`). `a:hover {` starts like a declaration and is told apart by
  // where it ends.
  while (i < n) {
    i = skipSpace(css, i);
    if (i >= n) break;
    const c = css[i];
    if (c === "{" || c === "}" || c === ";") {
      i++;
      continue;
    }
    let property: string | null = null;
    let valueStart = i;
    if (isIdentStart(css, i)) {
      const [name, nameEnd] = readIdent(css, i);
      const colon = skipSpace(css, nameEnd);
      if (css[colon] === ":") {
        property = unescapeIdent(name);
        valueStart = colon + 1;
      }
    }
    const end = statementEnd(css, valueStart, property?.startsWith("--") ?? false);
    if (property !== null && css[end] !== "{" && !keepsCssStrings(property)) {
      const value = css.slice(valueStart, end);
      const masked = maskStrings(value);
      if (masked !== value) {
        out += css.slice(last, valueStart) + masked;
        last = end;
      }
    }
    i = end;
  }
  return last === 0 ? css : out + css.slice(last);
}

/** One declaration's value (a CSSOM setProperty, an inline style change) with its strings masked, unless the property
 *  is one whose strings are names. */
export function maskCssValueStrings(property: string, value: string): string {
  return keepsCssStrings(property) ? value : maskStrings(value);
}

/** Index of the `;`, `}` or `{` that ends the statement starting at `i`, outside strings, comments and brackets, or
 *  the end of the text. A custom property's value may hold braces of its own, so inside one only an unmatched `}`
 *  ends it. */
function statementEnd(css: string, i: number, custom: boolean): number {
  let depth = 0;
  let j = i;
  while (j < css.length) {
    const ch = css[j];
    if (ch === '"' || ch === "'") {
      j = readCssString(css, j).end;
      continue;
    }
    if (ch === "/" && css[j + 1] === "*") {
      const close = css.indexOf("*/", j + 2);
      j = close < 0 ? css.length : close + 2;
      continue;
    }
    if (ch === "\\") {
      j += 2;
      continue;
    }
    if (ch === "(" || ch === "[" || (custom && ch === "{")) depth++;
    else if (ch === ")" || ch === "]" || (custom && ch === "}" && depth > 0)) depth = Math.max(0, depth - 1);
    else if (depth === 0 && (ch === ";" || ch === "}" || ch === "{")) return j;
    j++;
  }
  return css.length;
}

/** Every string token in `css` masked, apart from those inside the URL functions. */
function maskStrings(css: string): string {
  const n = css.length;
  let out = "";
  let last = 0;
  let i = 0;
  while (i < n) {
    const c = css[i];
    if (c === '"' || c === "'") {
      const token = readCssString(css, i);
      out += css.slice(last, i) + maskedString(c, token.value, token.closed);
      last = token.end;
      i = token.end;
    } else if (c === "/" && css[i + 1] === "*") {
      const close = css.indexOf("*/", i + 2);
      i = close < 0 ? n : close + 2;
    } else if (isIdentStart(css, i)) {
      const [name, nameEnd] = readIdent(css, i);
      i = nameEnd;
      if (css[i] === "(" && URL_FUNCTIONS.has(unescapeIdent(name).toLowerCase())) {
        const close = skipArgs(css, i + 1);
        i = close < 0 ? n : close;
      }
    } else {
      i++;
    }
  }
  return last === 0 ? css : out + css.slice(last);
}

/** A string token holding `value` masked: every visible character a `*`, whitespace kept (a line break as the `\a`
 *  escape, the only way a CSS string can hold one). A bad string stays bad, so its declaration is still void. */
function maskedString(quote: string, value: string, closed: boolean): string {
  let body = "";
  for (const ch of value) body += ch === "\n" || ch === "\r" || ch === "\f" ? "\\a " : /\s/.test(ch) ? ch : "*";
  return quote + body + (closed ? quote : "");
}
