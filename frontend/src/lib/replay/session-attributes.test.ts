import { describe, expect, it } from "vitest";
import { captureAttributes, IDENTITY_MODE, MASKING_LEVEL } from "./session-attributes";

describe("captureAttributes", () => {
  it("states the masking and identity the recorder actually applies", () => {
    // recorder.ts runs rrweb with maskAllInputs and never attaches a user id.
    expect(MASKING_LEVEL).toBe("inputs");
    expect(IDENTITY_MODE).toBe("off");
    expect(captureAttributes({})).toEqual({ "tamp.masking.level": "inputs", "tamp.identity.mode": "off" });
  });

  it("adds environment, version and viewport only when known", () => {
    expect(captureAttributes({ environment: " prod ", version: "0.1.0-alpha", viewportWidth: 1919.6, viewportHeight: 1080 })).toEqual({
      "tamp.masking.level": "inputs",
      "tamp.identity.mode": "off",
      "deployment.environment": "prod",
      "service.version": "0.1.0-alpha",
      "browser.viewport": "1920x1080",
    });
  });

  it("never defaults what it does not know", () => {
    const a = captureAttributes({ environment: null, version: "  ", viewportWidth: 0, viewportHeight: 800 });
    expect(a).not.toHaveProperty("deployment.environment");
    expect(a).not.toHaveProperty("service.version");
    expect(a).not.toHaveProperty("browser.viewport");
  });
});
