// The class of a thrown error, for exception.type (TOBS-104). Shared by the observer UI's own capture and the embedded
// connector's, so both name an error the same way. A plain module: the connector bundle must not pull in the store.

/** The class name of a thrown Error (its `name`, e.g. "TypeError"), or undefined for anything that is not an Error. */
export function errorType(value: unknown): string | undefined {
  if (!(value instanceof Error)) return undefined;
  const name = typeof value.name === "string" ? value.name.trim() : "";
  return name || undefined;
}
