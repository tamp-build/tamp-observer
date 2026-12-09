import { describe, expect, it } from "vitest";
import { errorType } from "./errorType";

// exception.type is what Issues group by (TOBS-104), so the class name must come from a real Error and nothing else.
describe("errorType", () => {
  it("names a thrown Error by its class", () => {
    expect(errorType(new TypeError("x"))).toBe("TypeError");
    expect(errorType(new Error("x"))).toBe("Error");
    class OrderFailed extends Error {
      override name = "OrderFailed";
    }
    expect(errorType(new OrderFailed("x"))).toBe("OrderFailed");
  });

  it("trims the name and treats a blank one as none", () => {
    expect(errorType(Object.assign(new Error("x"), { name: "  RangeError " }))).toBe("RangeError");
    expect(errorType(Object.assign(new Error("x"), { name: "  " }))).toBeUndefined();
    expect(errorType(Object.assign(new Error("x"), { name: 7 }))).toBeUndefined();
  });

  it("has no type for anything that is not an Error", () => {
    expect(errorType("plain")).toBeUndefined();
    expect(errorType({ name: "TypeError" })).toBeUndefined();
    expect(errorType(null)).toBeUndefined();
    expect(errorType(undefined)).toBeUndefined();
  });
});
