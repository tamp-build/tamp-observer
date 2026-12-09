import { describe, expect, it } from "vitest";
import { walkSteps } from "./correlation";

// TOBS-147: session detail drew an orange "Error / No issue linked" step for a session that had no error.
describe("walkSteps", () => {
  it("has no error step for a session or trace with no error, and numbers the rest from 1", () => {
    expect(walkSteps({ hasError: false }, "replay")).toEqual({ error: null, trace: 1, logs: 2, replay: 3 });
    expect(walkSteps({ hasError: false }, "trace")).toEqual({ error: null, trace: 1, logs: 2, replay: 3 });
  });

  it("keeps the error step when there is an error, and always on an issue", () => {
    expect(walkSteps({ hasError: true }, "replay")).toEqual({ error: 1, trace: 2, logs: 3, replay: 4 });
    expect(walkSteps({ hasError: false }, "issue").error).toBe(1);
    // An older API without the flag keeps today's walk.
    expect(walkSteps({}, "trace").error).toBe(1);
  });
});
