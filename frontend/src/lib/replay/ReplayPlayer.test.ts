import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";
import ReplayPlayer from "./ReplayPlayer.svelte";
import { END_NUDGE_MS } from "./timeline";

// The seek slider's keys (WAI-ARIA slider pattern, TOBS-241, TOBS-242), driven through the real component with rrweb's
// Replayer replaced by a fake that records what it was told: Home seeks to 0, End seeks to the total length and hands the
// Replayer one millisecond past it so the recording's last event is applied (TOBS-240), the arrows step 5 s and Page
// Up/Down 30 s. All of them only while the slider has focus: the same keys anywhere else on the page are left alone.

interface FakeReplayer {
  play: ReturnType<typeof vi.fn>;
  pause: ReturnType<typeof vi.fn>;
}

// Two minutes, so a 30 s Page step lands inside the track.
const { replayers, TOTAL } = vi.hoisted(() => ({ replayers: [] as FakeReplayer[], TOTAL: 120_000 }));

vi.mock("rrweb", () => ({
  Replayer: class {
    play = vi.fn();
    pause = vi.fn();
    on = vi.fn();
    setConfig = vi.fn();
    destroy = vi.fn();
    getCurrentTime = vi.fn(() => 0);
    getMetaData = () => ({ startTime: 1_000_000, endTime: 1_000_000 + TOTAL, totalTime: TOTAL });
    constructor() {
      replayers.push(this);
    }
  },
}));

const T0 = 1_000_000;
const EVENTS = [
  { type: 4, timestamp: T0, data: { href: "https://app.example/", width: 800, height: 600 } },
  {
    type: 2,
    timestamp: T0,
    data: { node: { type: 0, id: 1, childNodes: [{ type: 2, id: 2, tagName: "html", attributes: {}, childNodes: [] }] } },
  },
  // A mouse move at the total length: the recording's last event.
  { type: 3, timestamp: T0 + TOTAL, data: { source: 1, positions: [{ x: 1, y: 1, id: 2, timeOffset: 0 }] } },
];

let host: HTMLElement;
let component: ReturnType<typeof mount> | null = null;

function render(): HTMLElement {
  host = document.createElement("div");
  document.body.appendChild(host);
  component = mount(ReplayPlayer, { target: host, props: { projectId: "p1", events: EVENTS } });
  flushSync();
  return host;
}

function slider(): HTMLElement {
  const el = host.querySelector<HTMLElement>('[role="slider"]');
  if (!el) throw new Error("no seek slider");
  return el;
}

/** Press a key on the slider (or another target); returns whether the player claimed it (prevented the default). */
function press(key: string, target: EventTarget = slider(), init: KeyboardEventInit = {}): boolean {
  const e = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...init });
  target.dispatchEvent(e);
  flushSync();
  return e.defaultPrevented;
}

function replayer(): FakeReplayer {
  expect(replayers).toHaveLength(1);
  return replayers[0];
}

function playButton(): HTMLButtonElement {
  const el = host.querySelector<HTMLButtonElement>('button[aria-label="Play"], button[aria-label="Pause"]');
  if (!el) throw new Error("no play button");
  return el;
}

beforeEach(() => {
  replayers.length = 0;
});

afterEach(() => {
  if (component) unmount(component);
  component = null;
  host?.remove();
  vi.restoreAllMocks();
});

const SLIDER_KEYS = ["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "PageUp", "PageDown", "Home", "End", " "];

/** The playhead's position on the slider, in whole seconds. */
function valueNow(): string | null {
  return slider().getAttribute("aria-valuenow");
}

describe("ReplayPlayer seek slider keys (TOBS-241, TOBS-242)", () => {
  it("End seeks to the total length and applies the last event; Home seeks back to 0", () => {
    render();
    const r = replayer();
    r.pause.mockClear();

    expect(press("End")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(TOTAL + END_NUDGE_MS);
    expect(r.play).not.toHaveBeenCalled();
    expect(slider().getAttribute("aria-valuenow")).toBe(String(TOTAL / 1000));
    expect(slider().getAttribute("aria-valuetext")).toBe(host.querySelector(".time strong")?.textContent);

    expect(press("Home")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(0);
    expect(slider().getAttribute("aria-valuenow")).toBe("0");
  });

  it("Home keeps playing from the start; End stops on the finished recording", () => {
    render();
    const r = replayer();
    playButton().click();
    flushSync();
    expect(r.play).toHaveBeenCalledTimes(1);
    expect(playButton().getAttribute("aria-label")).toBe("Pause");

    expect(press("Home")).toBe(true);
    expect(r.play).toHaveBeenLastCalledWith(0);
    expect(playButton().getAttribute("aria-label")).toBe("Pause");

    r.pause.mockClear();
    expect(press("End")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(TOTAL + END_NUDGE_MS);
    expect(playButton().getAttribute("aria-label")).toBe("Play");
    expect(slider().getAttribute("aria-valuenow")).toBe(String(TOTAL / 1000));
  });

  it("Right and Up step 5 s forward, Left and Down 5 s back, PageUp and PageDown 30 s, staying paused", () => {
    render();
    const r = replayer();
    r.pause.mockClear();

    expect(press("ArrowRight")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(5000);
    expect(valueNow()).toBe("5");
    expect(press("ArrowUp")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(10_000);
    expect(press("ArrowLeft")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(5000);
    expect(press("ArrowDown")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(0);
    expect(press("ArrowDown")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(0);

    expect(press("PageUp")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(30_000);
    expect(valueNow()).toBe("30");
    expect(press("PageUp")).toBe(true);
    expect(press("PageUp")).toBe(true);
    expect(press("PageUp")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(TOTAL + END_NUDGE_MS);
    expect(press("PageDown")).toBe(true);
    expect(r.pause).toHaveBeenLastCalledWith(TOTAL - 30_000);
    expect(valueNow()).toBe("90");
    expect(r.play).not.toHaveBeenCalled();
  });

  it("arrow steps keep playing; a step onto the end stops on the finished recording", () => {
    render();
    const r = replayer();
    playButton().click();
    flushSync();

    expect(press("ArrowRight")).toBe(true);
    expect(r.play).toHaveBeenLastCalledWith(5000);
    expect(playButton().getAttribute("aria-label")).toBe("Pause");

    expect(press("End")).toBe(true);
    r.pause.mockClear();
    playButton().click();
    flushSync();
    expect(r.play).toHaveBeenLastCalledWith(0);
    expect(press("ArrowLeft")).toBe(true);
    expect(r.play).toHaveBeenLastCalledWith(0);
    expect(press("PageDown")).toBe(true);
    expect(playButton().getAttribute("aria-label")).toBe("Pause");
  });

  it("Space on the slider plays and pauses", () => {
    render();
    const r = replayer();
    expect(press(" ")).toBe(true);
    expect(r.play).toHaveBeenCalledTimes(1);
    expect(playButton().getAttribute("aria-label")).toBe("Pause");
    r.pause.mockClear();
    expect(press(" ")).toBe(true);
    expect(r.pause).toHaveBeenCalledTimes(1);
    expect(playButton().getAttribute("aria-label")).toBe("Play");
  });

  it("leaves other keys, and keys held with Alt, Ctrl or Meta, to the browser", () => {
    render();
    const r = replayer();
    r.pause.mockClear();

    for (const key of ["a", "Enter", "Tab"]) expect(press(key)).toBe(false);
    expect(press("ArrowLeft", slider(), { altKey: true })).toBe(false);
    expect(press("ArrowRight", slider(), { ctrlKey: true })).toBe(false);
    expect(press("End", slider(), { metaKey: true })).toBe(false);
    expect(r.pause).not.toHaveBeenCalled();
    expect(r.play).not.toHaveBeenCalled();
    expect(valueNow()).toBe("0");
  });

  it("does nothing for the same keys in a text field, a checkbox, a button or the page", () => {
    render();
    const r = replayer();
    r.pause.mockClear();

    // A text field elsewhere on the page, and the player's own controls.
    const field = document.createElement("input");
    document.body.appendChild(field);
    const checkbox = host.querySelector<HTMLInputElement>('input[type="checkbox"]');
    const back = host.querySelector<HTMLButtonElement>('button[aria-label="Back 5 seconds"]');
    expect(checkbox).not.toBeNull();
    expect(back).not.toBeNull();
    try {
      for (const target of [field, checkbox!, back!, playButton(), document.body, document, window])
        for (const key of SLIDER_KEYS) expect(press(key, target), `${JSON.stringify(key)} on ${String(target)}`).toBe(false);
    } finally {
      field.remove();
    }
    expect(r.pause).not.toHaveBeenCalled();
    expect(r.play).not.toHaveBeenCalled();
    expect(valueNow()).toBe("0");
    expect(playButton().getAttribute("aria-label")).toBe("Play");
  });

  it("puts no key listener on the window, so nothing is left behind once the player is gone", () => {
    const add = vi.spyOn(window, "addEventListener");
    render();
    const r = replayer();
    expect(add.mock.calls.filter(([type]) => type.startsWith("key"))).toEqual([]);

    unmount(component!);
    component = null;
    r.play.mockClear();
    r.pause.mockClear();
    for (const key of SLIDER_KEYS) expect(press(key, document.body)).toBe(false);
    expect(r.play).not.toHaveBeenCalled();
    expect(r.pause).not.toHaveBeenCalled();
  });
});
