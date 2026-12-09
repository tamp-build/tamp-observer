import { describe, expect, it } from "vitest";
import { canonicalExceptionType, MAX_TYPE_NAME_LENGTH, openGeneric } from "./exceptionType";

// The same cases as tests/Tamp.Observer.Domain.Tests/ExceptionTypeNameTests.cs, so the UI names an exception the
// way its Issue was grouped (TOBS-120).
const CORE_LIB = "System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e";

describe("openGeneric", () => {
  it.each([
    [`System.Collections.Generic.List\`1[[System.Int32, ${CORE_LIB}]]`, "System.Collections.Generic.List`1"],
    [`App.Failure\`2[[System.String, ${CORE_LIB}],[System.Collections.Generic.List\`1[[System.Int32, ${CORE_LIB}]], ${CORE_LIB}]]`, "App.Failure`2"],
    ["App.Failure`1[System.String]", "App.Failure`1"],
    ["App.Failure`1", "App.Failure`1"],
    ["App.Failure[[System.String]]", "App.Failure[[System.String]]"],
    ["App.Failure`1[[System.String]", "App.Failure`1[[System.String]"],
    ["TypeError", "TypeError"],
    ["", ""],
  ])("strips only a closed generic's arguments: %s", (type, expected) => {
    expect(openGeneric(type)).toBe(expected);
  });
});

describe("canonicalExceptionType", () => {
  it("gives a short name the full name its stack trace states (the OTel log exporter)", () => {
    expect(canonicalExceptionType("BoomException", "App.Errors.BoomException: it broke\n   at App.Orders.Place()"))
      .toBe("App.Errors.BoomException");
    expect(canonicalExceptionType("InvalidOperationException", "System.InvalidOperationException: x\r\n   at A.B()"))
      .toBe("System.InvalidOperationException");
  });

  it("gives a short generic or nested name the full open generic name", () => {
    expect(canonicalExceptionType("Failure`1", `App.Failure\`1[[System.String, ${CORE_LIB}]]: boom\n   at A.B()`))
      .toBe("App.Failure`1");
    expect(canonicalExceptionType("Inner", "App.Outer+Inner: boom")).toBe("App.Outer+Inner");
  });

  it("reduces a closed generic to its open form with or without a stack", () => {
    expect(canonicalExceptionType("App.Failure`1[System.String]")).toBe("App.Failure`1");
    expect(canonicalExceptionType(`App.Failure\`1[[System.String, ${CORE_LIB}]]`, null)).toBe("App.Failure`1");
  });

  it.each([
    ["TypeError", "TypeError: x is undefined\n    at render (app.js:10:5)"],
    ["ValueError", 'Traceback (most recent call last):\n  File "app.py", line 3'],
    ["TimeoutException", "System.InvalidOperationException: not the same type"],
    ["InvalidOperationException", null],
    ["InvalidOperationException", ""],
    ["InvalidOperationException", "InvalidOperationException: no namespace"],
    ["", "System.InvalidOperationException: empty type"],
  ])("keeps a short name the stack trace does not name: %s", (type, stack) => {
    expect(canonicalExceptionType(type, stack)).toBe(type);
  });

  it("never replaces a full name, and has nothing for a missing type", () => {
    expect(canonicalExceptionType("App.TimeoutException", "System.TimeoutException: elsewhere")).toBe("App.TimeoutException");
    expect(canonicalExceptionType(null, "System.TimeoutException: no type")).toBeUndefined();
    expect(canonicalExceptionType(undefined)).toBeUndefined();
  });

  it("does not take an overlong or pathological stack head as a type name", () => {
    const longName = "App." + "A".repeat(MAX_TYPE_NAME_LENGTH);
    expect(canonicalExceptionType("A".repeat(MAX_TYPE_NAME_LENGTH), `${longName}: too long`))
      .toBe("A".repeat(MAX_TYPE_NAME_LENGTH));
    expect(canonicalExceptionType("X", `${"a.".repeat(200)}!: not a type`)).toBe("X");
  });
});
