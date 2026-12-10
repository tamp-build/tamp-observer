import { describe, expect, it } from "vitest";
import { keepsCssStrings, maskCssStrings, maskCssValueStrings } from "./css-strings";
import { EMPTY_CSS_URL, neutralizeCssUrls, readCssString } from "./css-urls";

describe("maskCssStrings", () => {
  it("masks the text a stylesheet draws: content, quotes, list markers, counter styles, custom properties", () => {
    const css = [
      '.who::before { content: "Jane Doe" }',
      "q { quotes: '<<' '>>' }",
      'li { list-style-type: "-> "; list-style: "x" inside }',
      '@counter-style vip { system: cyclic; symbols: "A" "B"; prefix: "No. "; suffix: ": " }',
      '.card { --label: "jane@example.com"; text-overflow: "..." }',
      '.x::after { content: attr(data-x, "fallback") counter(n, decimal) " of " counters(n, ". ") }',
    ].join("\n");
    expect(maskCssStrings(css)).toBe(
      [
        '.who::before { content: "**** ***" }',
        "q { quotes: '**' '**' }",
        'li { list-style-type: "** "; list-style: "*" inside }',
        '@counter-style vip { system: cyclic; symbols: "*" "*"; prefix: "*** "; suffix: "* " }',
        '.card { --label: "****************"; text-overflow: "***" }',
        '.x::after { content: attr(data-x, "********") counter(n, decimal) " ** " counters(n, "* ") }',
      ].join("\n"),
    );
  });

  it("keeps selectors, at-rule preludes and the strings that are names, not text", () => {
    const css = [
      '@charset "utf-8";',
      '@namespace svg "http://www.w3.org/2000/svg";',
      'input[type="checkbox"]:checked + label[title=\'x\'] { color: red }',
      '@font-face { font-family: "Brand Sans"; src: local("Brand Sans"), url(/b.woff2) format("woff2") }',
      'body { font: 12px/1.4 "Brand Sans", sans-serif; -webkit-font-feature-settings: "liga" 1; font-variation-settings: "wght" 400 }',
      '.grid { grid-template-areas: "head head" "side main"; grid: "a" 1fr / auto; animation: "spin" 1s }',
      '@property --size { syntax: "<length>"; inherits: false; initial-value: 0px }',
      '@media (min-width: 600px) { .y { font-family: "Other" } }',
    ].join("\n");
    expect(maskCssStrings(css)).toBe(css);
  });

  it("tells a nested rule's selector from a declaration by where it ends", () => {
    expect(maskCssStrings('.a { content: "x"; &:hover { content: "yy" } a:not([title="t"]) { color: red } }')).toBe(
      '.a { content: "*"; &:hover { content: "**" } a:not([title="t"]) { color: red } }',
    );
    expect(maskCssStrings('a:hover{content:"Jane"}b{content:\'Doe\'}')).toBe('a:hover{content:"****"}b{content:\'***\'}');
  });

  it("masks an inline style's declaration list", () => {
    expect(maskCssStrings("color: red; content: 'Jane Doe'; --x: \"a\"")).toBe("color: red; content: '**** ***'; --x: \"*\"");
    expect(maskCssStrings('font-family: "Jane"; content: "Doe" !important')).toBe('font-family: "Jane"; content: "***" !important');
  });

  it("resolves escapes and keeps the token well formed", () => {
    // An escaped quote, a hex escape with its space, an escaped backslash: each is one character.
    expect(maskCssStrings('a { content: "Ja\\"ne \\4A oe\\\\" }')).toBe('a { content: "***** ****" }');
    // An escaped newline continues the string and adds nothing; a \A line break stays a line break.
    expect(maskCssStrings('a { content: "Ja\\\nne\\A Doe" }')).toBe('a { content: "****\\a ***" }');
    // An escaped property name is still the property.
    expect(maskCssStrings('a { \\63 ontent: "Jane" }')).toBe('a { \\63 ontent: "****" }');
    // Whitespace other than line breaks is kept as it is.
    expect(maskCssStrings('a { content: "J\tD E" }')).toBe('a { content: "*\t* *" }');
  });

  it("keeps a bad string bad and closes one the text ends in", () => {
    // An unescaped newline ends a string unterminated, which voids the declaration: still void after masking.
    expect(maskCssStrings('a { content: "Jane\n; color: red }')).toBe('a { content: "****\n; color: red }');
    expect(maskCssStrings('a { content: "Jane')).toBe('a { content: "****"');
  });

  it("skips comments and the URLs neutralizeCssUrls already replaced", () => {
    expect(maskCssStrings('/* content: "Jane" */ a { /* "x" */ content: "Doe" /* "y" */ }')).toBe('/* content: "Jane" */ a { /* "x" */ content: "***" /* "y" */ }');
    const css = neutralizeCssUrls('a { content: url("/jane.png") "Jane"; background: image-set("/a.png" 1x, "b.png" 2x) }');
    expect(maskCssStrings(css)).toBe(`a { content: ${EMPTY_CSS_URL} "****"; background: image-set("data:," 1x, "data:," 2x) }`);
  });

  it("leaves text without a string untouched", () => {
    const css = "a { color: red; background: url(x) }";
    expect(maskCssStrings(css)).toBe(css);
    expect(maskCssStrings("")).toBe("");
  });

  it("masks to the end of the text when a value never closes, rather than keep what follows", () => {
    expect(maskCssStrings('a { content: attr(x "Jane"; } b::before { content: "Doe" }')).toBe('a { content: attr(x "****"; } b::before { content: "***" }');
  });

  it("does not hang on stray brackets, braces or escapes", () => {
    expect(maskCssStrings('}}) ] a { content: "x" } \\')).toBe('}}) ] a { content: "*" } \\');
    expect(maskCssStrings('--x: { a: "b" } ; content: "c"')).toBe('--x: { a: "*" } ; content: "*"');
  });
});

describe("maskCssValueStrings", () => {
  it("masks one declaration's value unless the property's strings are names", () => {
    expect(maskCssValueStrings("content", '"Jane Doe"')).toBe('"**** ***"');
    expect(maskCssValueStrings("--label", "'Jane'")).toBe("'****'");
    expect(maskCssValueStrings("font-family", '"Jane Sans"')).toBe('"Jane Sans"');
    expect(maskCssValueStrings("Grid-Template-Areas", '"a b"')).toBe('"a b"');
    expect(maskCssValueStrings("content", `${EMPTY_CSS_URL} "x"`)).toBe(`${EMPTY_CSS_URL} "*"`);
  });

  it("lists custom properties as never kept, vendor prefixes as the property", () => {
    expect(keepsCssStrings("--font-family")).toBe(false);
    expect(keepsCssStrings("-moz-font-feature-settings")).toBe(true);
    expect(keepsCssStrings("quotes")).toBe(false);
  });
});

describe("readCssString", () => {
  it("reads a string token as the CSS tokenizer does", () => {
    expect(readCssString('"a\\"b" x', 0)).toEqual({ end: 6, value: 'a"b', closed: true });
    expect(readCssString("'\\41 b'", 0)).toEqual({ end: 7, value: "Ab", closed: true });
    expect(readCssString('"\\110000\\D800"', 0)).toEqual({ end: 14, value: "��", closed: true });
    expect(readCssString('"a\\\r\nb"', 0)).toEqual({ end: 7, value: "ab", closed: true });
    expect(readCssString('"a\\41\r\nb"', 0)).toEqual({ end: 9, value: "aAb", closed: true });
    expect(readCssString('"a\rb"', 0)).toEqual({ end: 2, value: "a", closed: false });
    expect(readCssString('"a\\', 0)).toEqual({ end: 3, value: "a", closed: true });
  });
});
