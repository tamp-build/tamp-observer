// Notification channel config save (TOBS-148). PUT /api/channels/config validates every supplied value and answers a
// bad write with a 400 ValidationProblem keyed by field: `smtp.host`, `slack.webhookUrl`, `telegram.chatId`, and
// `<type>.enabled` for a channel switched on without enough configuration. Nothing is saved on a 400, so the form
// keeps what the admin typed and shows each message next to its field.

import { validationErrors, type FieldErrors } from "./net";

export { validationErrors, type FieldErrors };

/** The notice shown beside the save button when the server refused the values. */
export const INVALID_NOTICE = "Not saved: fix the highlighted fields. The stored configuration is unchanged.";

/** The field-error key for a channel field, matching the API's keys. */
export function errorKey(type: string, field: string): string {
  return `${type}.${field}`;
}

/** What a config save reports: field errors (empty unless the server refused the values) and the notice text. */
export function saveOutcome(failure: string | null, body: unknown): { errors: FieldErrors; notice: string } {
  if (!failure) return { errors: {}, notice: "Configuration saved." };
  const errors = validationErrors(body);
  if (errors) return { errors, notice: INVALID_NOTICE };
  return { errors: {}, notice: `Could not save (${failure}).` };
}

// Enforcement on the Telegram chat id (TOBS-223). Under a mode that refuses reachback, the server (ChannelMapper.Validate
// with the mode, TOBS-215) refuses a chat id that would change the stored one, and passes a blank one (clearing it is a
// tightening) or the stored value. The form decides the same way, so it can let the admin clear the chat id while still
// stopping a new or changed one before it is sent.

/** The message for a field the mode refuses, as the server words it. */
export function refusedUnder(mode: string): string {
  return `Refused under ${mode} mode: reachback channel.`;
}

/** Whether the mode refuses this chat id: reachback is refused and the value, trimmed, is neither blank nor the stored
 *  one (trimmed, compared exactly). */
export function chatIdRefused(reachbackAllowed: boolean, submitted: string, stored: string | null | undefined): boolean {
  if (reachbackAllowed) return false;
  const typed = submitted.trim();
  return typed !== "" && typed !== (stored ?? "").trim();
}

// Routing save (TOBS-153). PUT /api/channels/routing refuses an alert kind or channel type the server does not know with
// a 400 ValidationProblem naming it (keys `rows[i].kind`, `rows[i].channels`) and saves nothing; before, the unknown
// name was dropped and the save reported success.

/** What a routing save reports beside its button, and whether it is a failure. */
export function routingOutcome(failure: string | null, body: unknown): { notice: string; bad: boolean } {
  if (!failure) return { notice: "Routing saved.", bad: false };
  const errors = validationErrors(body);
  if (errors) {
    return { notice: `Routing not saved: ${Object.values(errors).join("; ")}. The stored routing is unchanged.`, bad: true };
  }
  return { notice: `Could not save routing (${failure}).`, bad: true };
}
