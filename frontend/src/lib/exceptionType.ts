// The display name of an exception type, spelled the way the evaluator groups it into an Issue (TOBS-114, TOBS-120).
// A port of ExceptionTypeName.Canonical (src/Tamp.Observer.Domain/ExceptionTypeName.cs) for telemetry the UI shows
// straight from stored attributes, such as an issue's breadcrumbs and a trace's selected span. The OTel .NET log
// exporter stores exception.type as the short Type.Name ("BoomException") and states the full name only at the head
// of exception.stacktrace; a closed generic's name carries its type arguments. Both reduce to the name the Issue
// shows. Keep the two in step: the C# tests pin the same cases as exceptionType.test.ts.

// A namespaced type name: at least one namespace segment, then optional enclosing types joined by '+', then the type
// itself, which starts with an upper-case letter. Generic arity (`1) is allowed on types, not namespaces.
const NAMESPACED_TYPE =
  /^(?:[A-Za-z_$][A-Za-z0-9_$]*\.)+(?:[A-Za-z_$][A-Za-z0-9_$]*(?:`[0-9]+)?\+)*[A-Z][A-Za-z0-9_$]*(?:`[0-9]+)?$/;

/** The longest value treated as a type name; anything longer is not one. */
export const MAX_TYPE_NAME_LENGTH = 512;

function count(s: string, ch: string): number {
  let n = 0;
  for (const c of s) if (c === ch) n++;
  return n;
}

/** `type` with a closed generic's type arguments removed (`App.Failure`1[System.String]` -> `App.Failure`1`). */
export function openGeneric(type: string): string {
  const bracket = type.indexOf("[");
  if (bracket > 0 && type.endsWith("]") && type.slice(0, bracket).includes("`")) {
    const args = type.slice(bracket);
    if (count(args, "[") === count(args, "]")) return type.slice(0, bracket);
  }
  return type;
}

function namespacedType(value: string): string | null {
  const type = openGeneric(value);
  if (type.length > MAX_TYPE_NAME_LENGTH) return null;
  return NAMESPACED_TYPE.test(type) ? type : null;
}

// The type named at the head of a .NET exception's ToString(): the first line, up to the ": message" separator.
function fullNameFromStackTrace(stacktrace: string | null | undefined): string | null {
  if (!stacktrace) return null;
  let head = stacktrace;
  const eol = head.search(/[\r\n]/);
  if (eol >= 0) head = head.slice(0, eol);
  const colon = head.indexOf(":");
  if (colon >= 0) head = head.slice(0, colon);
  return head.length === 0 ? null : namespacedType(head);
}

// The type's own name, without namespace or enclosing types: what Type.Name gives ("Inner", "Failure`1").
function simpleName(fullName: string): string {
  return fullName.slice(Math.max(fullName.lastIndexOf("."), fullName.lastIndexOf("+")) + 1);
}

/**
 * The display name for an exception.type value: its open generic form, and for a short name (no namespace) the full
 * name read from the head of `stacktrace` when that names the same type. Anything else is returned as it was, and
 * null or undefined in gives undefined out.
 */
export function canonicalExceptionType(
  exceptionType: string | null | undefined,
  stacktrace?: string | null,
): string | undefined {
  if (exceptionType === null || exceptionType === undefined) return undefined;
  const type = openGeneric(exceptionType);
  if (type.length === 0 || type.includes(".") || type.includes("+")) return type;
  const full = fullNameFromStackTrace(stacktrace);
  return full !== null && simpleName(full) === type ? full : type;
}
