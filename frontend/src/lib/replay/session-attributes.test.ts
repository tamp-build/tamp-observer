import { describe, expect, it } from "vitest";
import { captureAttributes, IDENTITY_MODE } from "./session-attributes";

describe("captureAttributes", () => {
  it("states the masking level the recorder actually applied and the identity mode", () => {
    // recorder.ts passes the level rrweb was configured with (masking.ts) and never attaches a user id.
    expect(IDENTITY_MODE).toBe("off");
    for (const level of ["strict", "default", "inputs"] as const) {
      expect(captureAttributes({ maskingLevel: level })).toEqual({ "tamp.masking.level": level, "tamp.identity.mode": "off" });
    }
  });

  it("adds environment, version and viewport only when known", () => {
    expect(
      captureAttributes({ maskingLevel: "inputs", environment: " prod ", version: "0.1.0-alpha", viewportWidth: 1919.6, viewportHeight: 1080 }),
    ).toEqual({
      "tamp.masking.level": "inputs",
      "tamp.identity.mode": "off",
      "deployment.environment": "prod",
      "service.version": "0.1.0-alpha",
      "browser.viewport": "1920x1080",
    });
  });

  it("states the service when the host configured one, so a version names that service's version (TOBS-161)", () => {
    expect(captureAttributes({ maskingLevel: "default", serviceName: " shop-web ", version: "1.2.0" })).toEqual({
      "tamp.masking.level": "default",
      "tamp.identity.mode": "off",
      "service.name": "shop-web",
      "service.version": "1.2.0",
    });
  });

  it("never defaults what it does not know", () => {
    const a = captureAttributes({ maskingLevel: "default", serviceName: " ", environment: null, version: "  ", viewportWidth: 0, viewportHeight: 800 });
    expect(a).not.toHaveProperty("service.name");
    expect(a).not.toHaveProperty("deployment.environment");
    expect(a).not.toHaveProperty("service.version");
    expect(a).not.toHaveProperty("browser.viewport");
  });
});
