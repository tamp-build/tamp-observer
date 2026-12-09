// UX sugar for data loads. Capture/timeout are NOT here anymore: the observability adapter (observability.ts)
// patches fetch/XHR globally, so every failure is captured and every request is bounded without any call-site
// code. guard() just maps a response to an error string for an ErrorState, and timeout() is a no-op kept so
// existing call sites compile; a surface that drops both is still fully covered by the adapter.

/** No-op: a global default timeout is applied by the observability adapter. Kept for call-site compatibility. */
export function timeout(): Record<string, never> {
  return {};
}

/**
 * Map a load to an ErrorState message. Returns null on success, or a short message on failure. Does no
 * capturing (the adapter already did); this is purely for the component's own error UI.
 */
export async function guard(
  _context: string,
  run: () => Promise<{ ok: boolean; status: number; statusText: string }>,
): Promise<string | null> {
  const res = await run();
  return res.ok ? null : `${res.status} ${res.statusText}`.trim();
}

/**
 * The messages a 400 validation problem carries (TOBS-146): the API names each refused query parameter under
 * `errors`. Pass `params` to read only those parameters' messages. A plain string body (older endpoints) is used as
 * is. Null when the body says nothing usable, so the caller can fall back to its own wording.
 */
export function problemMessage(error: unknown, params?: readonly string[]): string | null {
  if (typeof error === "string") return error.trim() || null;
  if (typeof error !== "object" || error === null) return null;
  const errors = (error as { errors?: unknown }).errors;
  if (typeof errors === "object" && errors !== null) {
    const messages = Object.entries(errors as Record<string, unknown>)
      .filter(([key]) => !params || params.includes(key))
      .flatMap(([, value]) => (Array.isArray(value) ? value : [value]))
      .filter((m): m is string => typeof m === "string" && m.trim().length > 0)
      .map((m) => m.trim());
    if (messages.length > 0) return messages.join("; ");
  }
  const detail = (error as { detail?: unknown }).detail;
  return typeof detail === "string" && detail.trim() ? detail.trim() : null;
}

/** Field errors of a 400 validation problem by key (`smtp.host`, `email`), one message each. */
export type FieldErrors = Record<string, string>;

/** The field errors of a ValidationProblem body, or null when the body is not one (or names no field). Only the
 *  first message per field is kept: the API sends one. */
export function validationErrors(body: unknown): FieldErrors | null {
  if (typeof body !== "object" || body === null) return null;
  const errors = (body as { errors?: unknown }).errors;
  if (typeof errors !== "object" || errors === null) return null;
  const out: FieldErrors = {};
  for (const [key, value] of Object.entries(errors as Record<string, unknown>)) {
    const first = Array.isArray(value) ? value.find((m) => typeof m === "string" && m.trim()) : value;
    if (typeof first === "string" && first.trim()) out[key] = first.trim();
  }
  return Object.keys(out).length > 0 ? out : null;
}
