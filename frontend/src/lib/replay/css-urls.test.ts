import { describe, expect, it } from "vitest";
import { EMPTY_CSS_URL, neutralizeCssUrls } from "./css-urls";

const E = EMPTY_CSS_URL;

describe("neutralizeCssUrls", () => {
  it("replaces the URL in every property that fetches one, in every spelling", () => {
    const css = [
      "a { background-image: url(https://cdn.example/bg.png) }",
      'b { list-style-image: url("/dot.png") }',
      "c::before { content: url('/icons/jane.svg') }",
      "d { cursor: URL( /c.cur ), auto }",
      'e { mask: Url( "m.svg#x" ) no-repeat; border-image: url(frame.png) 30 round }',
      '@font-face { font-family: "X"; src: url(/f.woff2) format("woff2"), local("X") }',
    ].join("\n");
    expect(neutralizeCssUrls(css)).toBe(
      [
        `a { background-image: ${E} }`,
        `b { list-style-image: ${E} }`,
        `c::before { content: ${E} }`,
        `d { cursor: ${E}, auto }`,
        `e { mask: ${E} no-repeat; border-image: ${E} 30 round }`,
        `@font-face { font-family: "X"; src: ${E} format("woff2"), local("X") }`,
      ].join("\n"),
    );
  });

  it("neutralizes @import in both forms without removing the rule", () => {
    expect(neutralizeCssUrls('@import url("/theme.css") screen;')).toBe(`@import ${E} screen;`);
    expect(neutralizeCssUrls('@import "/theme.css";@IMPORT  /* x */ \'/b.css\' layer(base);')).toBe(
      `@import ${E};@IMPORT  /* x */ ${E} layer(base);`,
    );
    // An escaped at-keyword is still @import to the browser.
    expect(neutralizeCssUrls('@\\69mport "/a.css";')).toBe(`@\\69mport ${E};`);
    // Other at-rules and a bare @ are left alone.
    expect(neutralizeCssUrls('@media print { a { color: red } } @ "x"')).toBe('@media print { a { color: red } } @ "x"');
    expect(neutralizeCssUrls("@import")).toBe("@import");
  });

  it("replaces the bare string URLs of image-set and image(), and what var() or attr() could supply to them", () => {
    expect(neutralizeCssUrls('a { background: image-set("a.png" 1x, url(b.png) 2x) }')).toBe(
      `a { background: image-set("data:," 1x, ${E} 2x) }`,
    );
    expect(neutralizeCssUrls("a { background: -webkit-image-set('a.png' 1x, var(--hi) 2x type(\"image/avif\")) }")).toBe(
      'a { background: -webkit-image-set("data:," 1x, "data:," 2x type("data:,")) }',
    );
    expect(neutralizeCssUrls('a { background: image("a.png", red) }')).toBe('a { background: image("data:,", red) }');
    // var() outside an image function is not a URL.
    expect(neutralizeCssUrls("a { color: var(--fg) }")).toBe("a { color: var(--fg) }");
    expect(neutralizeCssUrls("a { b: src(var(--u)) }")).toBe(`a { b: ${E} }`);
  });

  it("recognizes a function name written with escapes, as the browser does", () => {
    expect(neutralizeCssUrls("a { background: \\75 rl(/x.png) }")).toBe(`a { background: ${E} }`);
    expect(neutralizeCssUrls("a { background: u\\RL(/x.png) }")).toBe(`a { background: ${E} }`);
    expect(neutralizeCssUrls("a { background: \\000075rl(/x.png) }")).toBe(`a { background: ${E} }`);
    // An escape that is no code point is not url.
    expect(neutralizeCssUrls("a { b: \\110000rl(x) \\0 rl(y) }")).toBe("a { b: \\110000rl(x) \\0 rl(y) }");
  });

  it("leaves strings, comments and other functions alone, including rrweb's split markers", () => {
    const css = 'a::after { content: "url(x)"; font: 12px "url(" } /* url(y) */ b { width: calc(1px + 2%); color: rgb(0 0 0) }/* rr_split */i { x: myurl(z) }';
    expect(neutralizeCssUrls(css)).toBe(css);
    expect(neutralizeCssUrls("a { color: red }")).toBe("a { color: red }");
    expect(neutralizeCssUrls("")).toBe("");
  });

  it("replaces through escapes, nested parentheses and quotes inside the url", () => {
    expect(neutralizeCssUrls("a { b: url(a\\)b.png) c }")).toBe(`a { b: ${E} c }`);
    expect(neutralizeCssUrls('a { b: url("a)b.png") c }')).toBe(`a { b: ${E} c }`);
    expect(neutralizeCssUrls("a { b: cross-fade(url(a.png), url(b.png), 50%) }")).toBe(`a { b: cross-fade(${E}, ${E}, 50%) }`);
  });

  it("fails closed on text that never closes: the rest is replaced, never kept", () => {
    expect(neutralizeCssUrls("a { background: url(/secret/path")).toBe(`a { background: ${E}`);
    expect(neutralizeCssUrls('a { b: image-set("x.png" 1x')).toBe('a { b: image-set("data:," 1x');
    expect(neutralizeCssUrls("a { b: 'unterminated\nurl(x) }")).toBe(`a { b: 'unterminated\n${E} }`);
    expect(neutralizeCssUrls('a { b: c() "x\\')).toBe('a { b: c() "x\\');
    expect(neutralizeCssUrls('a { b: c() "x')).toBe('a { b: c() "x');
    expect(neutralizeCssUrls("/* open comment url(x)")).toBe("/* open comment url(x)");
    expect(neutralizeCssUrls('@import /* open "x.css"')).toBe('@import /* open "x.css"');
  });

  it("returns the same string when there is nothing to replace", () => {
    const css = "a { color: red; background: rgb(1 2 3) }";
    expect(neutralizeCssUrls(css)).toBe(css);
    // Escapes outside a function and a trailing backslash are not identifiers that matter.
    expect(neutralizeCssUrls("a\\:b { c: d(e) } \\")).toBe("a\\:b { c: d(e) } \\");
    expect(neutralizeCssUrls("\u00e9t\u00e9(x) @x(")).toBe("\u00e9t\u00e9(x) @x(");
  });
});
