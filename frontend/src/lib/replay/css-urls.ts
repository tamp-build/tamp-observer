// CSS URL neutralization for strict replay masking (TOBS-108). rrweb records CSS verbatim: stylesheet text
// (`_cssText`), style element text, inline `style` attributes, CSSOM rule inserts and adopted stylesheets. Every
// resource a stylesheet names (background and list images, cursors, masks, border images, `content` images, web
// fonts, `@import` targets) is a URL the replay viewer would fetch, and its path is page data. Under strict each one
// becomes an empty data URI: the CSS stays parseable everywhere a URL is allowed (an `@font-face` src list, a cursor
// list with its fallback keyword, an `@import` rule), the rule count does not change (rrweb addresses later rule
// edits by index), and a data URI is never fetched.
//
// A small scanner rather than a regex, so that quoted strings and comments are skipped as the CSS tokenizer skips
// them, function names written with escapes (`\75 rl(`) are recognized as the browser recognizes them, and nested
// arguments (`image-set(url(a) 1x)`) are balanced.

/** What every URL becomes. */
export const EMPTY_CSS_URL = 'url("data:,")';
const EMPTY_STRING_URL = '"data:,"';

// Functions whose whole argument is a URL. `src()` is the CSS Values 4 form of url() that takes a string.
const URL_FUNCTIONS = new Set(["url", "src"]);
// Functions whose bare string arguments are URLs as well (`image-set("a.png" 1x)`). A var() or attr() inside them
// can supply such a string from elsewhere, so under these those are replaced too.
const IMAGE_FUNCTIONS = new Set(["image-set", "-webkit-image-set", "image"]);
const SUBSTITUTIONS = new Set(["var", "attr"]);

/** The CSS with every URL it names replaced by an empty data URI (see the module comment). */
export function neutralizeCssUrls(css: string): string {
  // Every URL needs a function or an at-rule: nothing else to do without one.
  if (!css.includes("(") && !css.includes("@")) return css;
  return scan(css, false);
}

function scan(css: string, insideImage: boolean): string {
  const n = css.length;
  let out = "";
  let last = 0;
  let i = 0;
  const replace = (from: number, to: number, text: string) => {
    out += css.slice(last, from) + text;
    last = to;
  };
  while (i < n) {
    const c = css[i];
    if (c === '"' || c === "'") {
      const end = skipString(css, i);
      if (insideImage) replace(i, end, EMPTY_STRING_URL);
      i = end;
    } else if (c === "/" && css[i + 1] === "*") {
      const close = css.indexOf("*/", i + 2);
      i = close < 0 ? n : close + 2;
    } else if (c === "@") {
      const [name, end] = readIdent(css, i + 1);
      i = end;
      if (unescapeIdent(name).toLowerCase() === "import") {
        // `@import "x.css"`: the bare string form. The url() form is handled as any other url().
        const at = skipSpace(css, i);
        if (css[at] === '"' || css[at] === "'") {
          i = skipString(css, at);
          replace(at, i, EMPTY_CSS_URL);
        }
      }
    } else if (isIdentStart(css, i)) {
      const start = i;
      const [name, nameEnd] = readIdent(css, i);
      i = nameEnd;
      if (css[i] !== "(") continue;
      const fn = unescapeIdent(name).toLowerCase();
      const whole = URL_FUNCTIONS.has(fn) ? EMPTY_CSS_URL : insideImage && SUBSTITUTIONS.has(fn) ? EMPTY_STRING_URL : null;
      if (whole === null && !IMAGE_FUNCTIONS.has(fn)) continue;
      // An argument list that never closes runs to the end of the text: all of it is replaced, never kept.
      const close = skipArgs(css, i + 1);
      const end = close < 0 ? n : close;
      if (whole !== null) {
        replace(start, end, whole);
      } else {
        const args = css.slice(i + 1, close < 0 ? n : close - 1);
        replace(i + 1, end, scan(args, true) + (close < 0 ? "" : ")"));
      }
      i = end;
    } else {
      i++;
    }
  }
  return last === 0 ? css : out + css.slice(last);
}

/** Index just past the string starting at `i` (its quote). An unescaped newline ends a CSS string unterminated. */
function skipString(css: string, i: number): number {
  const quote = css[i];
  let j = i + 1;
  while (j < css.length) {
    const ch = css[j];
    if (ch === "\\") j += 2;
    else if (ch === quote) return j + 1;
    else if (ch === "\n") return j;
    else j++;
  }
  return css.length;
}

/** Index just past the `)` that closes arguments starting at `i`, or -1 when they never close. */
function skipArgs(css: string, i: number): number {
  let depth = 1;
  let j = i;
  while (j < css.length) {
    const ch = css[j];
    if (ch === '"' || ch === "'") {
      j = skipString(css, j);
      continue;
    }
    if (ch === "\\") j++;
    else if (ch === "(") depth++;
    else if (ch === ")" && --depth === 0) return j + 1;
    j++;
  }
  return -1;
}

function skipSpace(css: string, i: number): number {
  let j = i;
  for (;;) {
    while (j < css.length && isSpace(css.charCodeAt(j))) j++;
    if (css[j] !== "/" || css[j + 1] !== "*") return j;
    const close = css.indexOf("*/", j + 2);
    j = close < 0 ? css.length : close + 2;
  }
}

// Character classes by code, not regex: this runs once per character of every stylesheet on the page.
const isSpace = (c: number) => c === 0x20 || c === 0x09 || c === 0x0a || c === 0x0c || c === 0x0d;
const isLetter = (c: number) => (c >= 0x41 && c <= 0x5a) || (c >= 0x61 && c <= 0x7a) || c === 0x5f || c >= 0x80;
const isNameChar = (c: number) => isLetter(c) || c === 0x2d || (c >= 0x30 && c <= 0x39);
const isEscape = (css: string, i: number) => css[i] === "\\" && i + 1 < css.length && css[i + 1] !== "\n";

function isIdentStart(css: string, i: number): boolean {
  const c = css.charCodeAt(i);
  return isLetter(c) || c === 0x2d || isEscape(css, i);
}

/** The identifier starting at `i` as written (escapes included), and the index just past it. */
function readIdent(css: string, i: number): [string, number] {
  let j = i;
  while (j < css.length) {
    if (isNameChar(css.charCodeAt(j))) {
      j++;
    } else if (isEscape(css, j)) {
      const hex = /^[\da-fA-F]{1,6}\s?/.exec(css.slice(j + 1, j + 8));
      j += 1 + (hex ? hex[0].length : 1);
    } else {
      break;
    }
  }
  return [css.slice(i, j), j];
}

/** An identifier with its CSS escapes resolved, as the browser compares it. */
function unescapeIdent(ident: string): string {
  if (!ident.includes("\\")) return ident;
  return ident.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (_m, hex: string | undefined, ch: string | undefined) => {
    if (hex === undefined) return ch!;
    const cp = parseInt(hex, 16);
    return cp === 0 || cp > 0x10ffff || (cp >= 0xd800 && cp <= 0xdfff) ? "\ufffd" : String.fromCodePoint(cp);
  });
}
