// Admitting an account (TOBS-153). POST /api/users/allow answers a refused field with a 400 ValidationProblem keyed by
// the field: `email` when none was given, `role` when it names no role. The Users page shows each message next to its
// input; anything the form has no field for (a malformed request) goes in the message under the form.

import { validationErrors, type FieldErrors } from "./net";

/** The form's fields, as the API keys them. */
export const USER_FIELDS = ["email", "role"] as const;

/** What an add reports: field errors for the form's inputs, and a message for everything else (null when none). */
export function addOutcome(failure: string | null, body: unknown): { errors: FieldErrors; message: string | null } {
  if (!failure) return { errors: {}, message: null };
  const all = validationErrors(body);
  if (!all) return { errors: {}, message: `Could not add (${failure}).` };
  const errors: FieldErrors = {};
  const other: string[] = [];
  for (const [key, message] of Object.entries(all)) {
    if ((USER_FIELDS as readonly string[]).includes(key)) errors[key] = message;
    else other.push(message);
  }
  return { errors, message: other.length > 0 ? `Could not add: ${other.join("; ")}.` : null };
}
