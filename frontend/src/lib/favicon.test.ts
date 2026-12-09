import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

// TOBS-147: every page load asked for /favicon.ico and got a 404. The SPA ships one (Vite copies public/ into the
// build the API serves) and the page names it, plus an SVG for browsers that prefer one.
// Vitest runs from the frontend directory.
const read = (path: string) => readFileSync(`${process.cwd()}/${path}`);

describe("favicon", () => {
  it("is linked from the page", () => {
    const html = read("index.html").toString("utf-8");
    expect(html).toContain('<link rel="icon" href="/favicon.ico"');
    expect(html).toContain('<link rel="icon" href="/favicon.svg" type="image/svg+xml"');
  });

  it("ships a valid ICO holding a 32x32 PNG", () => {
    const ico = read("public/favicon.ico");
    // ICONDIR: reserved 0, type 1 (icon), one image.
    expect([ico.readUInt16LE(0), ico.readUInt16LE(2), ico.readUInt16LE(4)]).toEqual([0, 1, 1]);
    expect([ico[6], ico[7]]).toEqual([32, 32]);
    const size = ico.readUInt32LE(14);
    const offset = ico.readUInt32LE(18);
    expect(offset + size).toBe(ico.length);
    expect(ico.subarray(offset, offset + 8)).toEqual(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]));
  });

  it("ships a generic SVG mark with no text", () => {
    const svg = read("public/favicon.svg").toString("utf-8");
    expect(svg).toMatch(/^<svg [^>]*viewBox="0 0 32 32"/);
    expect(svg).not.toMatch(/<text/);
  });
});
