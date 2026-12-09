// Notification channel config save (TOBS-148). PUT /api/channels/config validates every supplied value and answers a
// bad write with a 400 ValidationProblem keyed by field: `smtp.host`, `slack.webhookUrl`, `telegram.chatId`, and
// `<type>.enabled` for a channel switched on without enough configuration. Nothing is saved on a 400, so the form
// keeps what the admin typed and shows each message next to its field.

/** Field errors by key (`smtp.host`), one message each. */
export type FieldErrors = Record<string, string>;

/** The notice shown beside the save button when the server refused the values. */
export const INVALID_NOTICE = "Not saved: fix the highlighted fields. The stored configuration is unchanged.";

/** The field-error key for a channel field, matching the API's keys. */
export function errorKey(type: string, field: string): string {
  return `${type}.${field}`;
}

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

/** What a config save reports: field errors (empty unless the server refused the values) and the notice text. */
export function saveOutcome(failure: string | null, body: unknown): { errors: FieldErrors; notice: string } {
  if (!failure) return { errors: {}, notice: "Configuration saved." };
  const errors = validationErrors(body);
  if (errors) return { errors, notice: INVALID_NOTICE };
  return { errors: {}, notice: `Could not save (${failure}).` };
}
