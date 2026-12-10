import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushSync, mount, unmount } from "svelte";
import ReplayPlayer from "./ReplayPlayer.svelte";
import { END_NUDGE_MS } from "./timeline";

// The seek slider's Home and End keys (TOBS-241, WAI-ARIA slider pattern), driven through the real component with rrweb's
// Replayer replaced by a fake that records what it was told: Home seeks to 0, End seeks to the total length and hands the
// Replayer one millisecond past it so the recording's last event is applied (TOBS-240).

const TOTAL = 8000;

interface FakeReplayer {
  play: ReturnType<typeof vi.fn>;
  pause: ReturnType<typeof vi.fn>;
}

const { replayers } = vi.hoisted(() => ({ replayers: [] as FakeReplayer[] }));

vi.mock("rrweb", () => ({
  Replayer: class {
    play = vi.fn();
    pause = vi.fn();
    on = vi.fn();
    setConfig = vi.fn();
    destroy = vi.fn();
    getCurrentTime = vi.fn(() => 0);
    getMetaData = () => ({ startTime: 1_000_000, endTime: 1_000_000 + 8000, totalTime: 8000 });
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

/** Press a key on the slider; returns whether the player claimed it (prevented the default). */
function press(key: string, target: HTMLElement = slider()): boolean {
  const e = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true });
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
});

describe("ReplayPlayer seek slider keys (TOBS-241)", () => {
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

  it("claims only Home and End, and only on the slider, so the page keeps its own Home/End scrolling", () => {
    render();
    const r = replayer();
    r.pause.mockClear();

    expect(press("PageDown")).toBe(false);
    expect(press("a")).toBe(false);
    expect(press("End", document.body)).toBe(false);
    expect(press("Home", document.body)).toBe(false);
    expect(r.pause).not.toHaveBeenCalled();
    expect(r.play).not.toHaveBeenCalled();
    expect(slider().getAttribute("aria-valuenow")).toBe("0");
  });
});
