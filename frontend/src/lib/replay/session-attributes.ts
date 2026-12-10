// The session attributes the replay recorder states about itself (TOBS-63): what it actually did (masking level,
// identity mode) and where it ran (service, environment, version, viewport). It states only what it knows; anything
// unknown is left out so the server and the UI report it as unknown. Keys match the server's
// ReplaySessionAttributes, which validates them again at the front door.

import type { MaskingLevel } from "./masking";

/** The recorder never attaches a user identity to a session: only the opaque session id. */
export const IDENTITY_MODE = "off";

/** The host's consent verdict (ADR 0011 section 4), stated on every chunk sent after the host approved. The front door
 *  refuses a chunk without it. Only an approval is ever stated: a session the host declined sends nothing. */
export const CONSENT_ATTRIBUTE = "tamp.replay.consent";
export const CONSENT_GRANTED = "granted";

export interface CaptureContext {
  /** The masking level rrweb was actually configured with (masking.ts): the stated claim must match it. */
  maskingLevel: MaskingLevel;
  /** The service the page belongs to (service.name), when the host configured one. With it the session's version
   *  names one Service's version, so the filter bar's Version matches it by that version, not its string alone
   *  (TOBS-161). */
  serviceName?: string | null;
  /** The deployment environment, only when the server actually told us (null when unknown). */
  environment?: string | null;
  /** The SPA build version, when known. */
  version?: string | null;
  viewportWidth?: number;
  viewportHeight?: number;
}

/** The attributes the recorder sends with each chunk. Keys match the server's ReplaySessionAttributes. */
export function captureAttributes(ctx: CaptureContext): Record<string, string> {
  const attrs: Record<string, string> = {
    "tamp.masking.level": ctx.maskingLevel,
    "tamp.identity.mode": IDENTITY_MODE,
  };
  const service = ctx.serviceName?.trim();
  const env = ctx.environment?.trim();
  const ver = ctx.version?.trim();
  if (service) attrs["service.name"] = service;
  if (env) attrs["deployment.environment"] = env;
  if (ver) attrs["service.version"] = ver;
  const w = Math.round(ctx.viewportWidth ?? 0);
  const h = Math.round(ctx.viewportHeight ?? 0);
  if (w > 0 && h > 0) attrs["browser.viewport"] = `${w}x${h}`;
  return attrs;
}
