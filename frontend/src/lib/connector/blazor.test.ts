import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const browser = vi.hoisted(() => ({
  start: vi.fn((_config: unknown): string | null => "session-1234"),
  stop: vi.fn(),
  sessionId: vi.fn(() => "session-1234"),
  reportError: vi.fn(),
  onRecordingRequested: vi.fn(),
  replayState: vi.fn(() => null),
}));
vi.mock("./browser", () => browser);

import { CONFIG_ELEMENT_ID, autoStart, beforeStart, beforeWebStart, readConfig } from "./blazor";

function renderConfig(text: string): void {
  const el = document.createElement("script");
  el.type = "application/json";
  el.id = CONFIG_ELEMENT_ID;
  el.textContent = text;
  document.head.appendChild(el);
}

describe("the Blazor JS initializer", () => {
  beforeEach(() => {
    browser.start.mockClear();
  });

  afterEach(() => {
    document.getElementById(CONFIG_ELEMENT_ID)?.remove();
  });

  it("reads the config the component rendered", () => {
    expect(readConfig(document)).toBeNull();
    renderConfig('{"projectKey":"blazor","endpoint":"/observer"}');
    expect(readConfig(document)).toEqual({ projectKey: "blazor", endpoint: "/observer" });
  });

  it("treats an empty or unparsable config as none", () => {
    renderConfig("   ");
    expect(readConfig(document)).toBeNull();
    document.getElementById(CONFIG_ELEMENT_ID)!.textContent = "{not json";
    expect(readConfig(document)).toBeNull();
  });

  it("starts capture before Blazor starts, in a Blazor Web App and in standalone WebAssembly", () => {
    renderConfig('{"projectKey":"blazor","endpoint":"/observer"}');

    beforeWebStart();
    beforeStart();

    expect(browser.start).toHaveBeenCalledTimes(2);
    expect(browser.start).toHaveBeenCalledWith({ projectKey: "blazor", endpoint: "/observer" });
  });

  it("passes no config when the page has none, and never throws into Blazor's startup", () => {
    expect(autoStart(document)).toBe("session-1234");
    expect(browser.start).toHaveBeenCalledWith(null);

    browser.start.mockImplementationOnce(() => {
      throw new Error("broken");
    });
    expect(autoStart(document)).toBeNull();
  });

  it("publishes the interop surface .NET calls by name", () => {
    const g = (globalThis as unknown as { TampObserver: Record<string, unknown> }).TampObserver;
    expect(g.start).toBe(browser.start);
    expect(g.stop).toBe(browser.stop);
    expect(g.sessionId).toBe(browser.sessionId);
    expect(g.reportError).toBe(browser.reportError);
    // A host that asks its users for replay consent registers its handler here (ADR 0011).
    expect(g.onRecordingRequested).toBe(browser.onRecordingRequested);
    expect(g.replayState).toBe(browser.replayState);
  });
});
