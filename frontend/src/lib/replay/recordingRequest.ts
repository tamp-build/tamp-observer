import { api } from "../api/client";
import type { components } from "../api/schema";
import { failureReason } from "../triage";

// The operator's manual capture trigger (TOBS-230). A browser buffers its replay in memory and sends nothing until the
// server flags its session and the host app consents (ADR 0011); an Editor flags a session here with "Record this
// session". A request is open for a while (OBSERVER_REPLAY_TRIGGER_TTL_MINUTES on the server), the browser picks it up
// the next time it asks, then asks the host. These helpers fetch and make requests and say where one stands.

export type RecordingRequest = components["schemas"]["RecordingRequestView"];

/** Where a session's recording request stands: none (nobody asked, or retention removed an old expired one), or the
 *  server's state. */
export type RecordingState = "none" | "requested" | "recording" | "expired";

/** Why a Viewer sees "Record this session" disabled. */
export const RECORD_EDITOR_REASON = "Requesting a recording needs the Editor role.";

/** The state of a request, or "none" without one. An unknown server state reads as requested, the state that claims
 *  least. */
export function requestState(request: RecordingRequest | null | undefined): RecordingState {
  if (!request) return "none";
  switch (request.state) {
    case "recording":
      return "recording";
    case "expired":
      return "expired";
    default:
      return "requested";
  }
}

/** Whether "Record this session" may be pressed in this state: only when nothing is asked for or the ask expired.
 *  An open or recording request stands as it is (asking again would change nothing). */
export function canRequest(state: RecordingState): boolean {
  return state === "none" || state === "expired";
}

/** A local clock time for a request's timestamps. */
function at(iso: string | null | undefined): string {
  if (!iso) return "?";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "?" : d.toLocaleString();
}

export interface StateBadge {
  /** The pill's text. */
  label: string;
  /** The pill's class: res (recording), unres (requested), muted-pill (expired, none). */
  tone: "res" | "unres" | "muted-pill";
  /** The longer explanation, for a title and the panel's detail line. */
  detail: string;
}

/** What to show for a request. Consent denial is not a state of its own: a host that declines sends nothing at all,
 *  so the server cannot tell it from a browser that never asked, and the request simply stays requested, then
 *  expires. The copy says so rather than guess. */
export function stateBadge(request: RecordingRequest | null | undefined): StateBadge {
  const state = requestState(request);
  const who = request?.requestedBy ? ` by ${request.requestedBy}` : "";
  switch (state) {
    case "recording":
      return {
        label: "Recording",
        tone: "res",
        detail: `Recording since ${at(request!.recordingStartedAtUtc)}: the host consented and the first chunk arrived. Requested${who} at ${at(request!.requestedAtUtc)}.`,
      };
    case "requested":
      return {
        label: "Recording requested",
        tone: "unres",
        detail:
          `Requested${who} at ${at(request!.requestedAtUtc)}; open until ${at(request!.expiresAtUtc)}. ` +
          "The browser picks it up the next time it asks and then asks the host for consent. " +
          "Nothing has arrived yet: the browser has not asked, the host has not answered, or the host declined (a declined session sends nothing, so it cannot be told apart).",
      };
    case "expired":
      return {
        label: "Request expired",
        tone: "muted-pill",
        detail:
          `Requested${who} at ${at(request!.requestedAtUtc)}; nothing arrived before it expired at ${at(request!.expiresAtUtc)}. ` +
          "The browser was gone or the host declined consent. Request again to retry.",
      };
    default:
      return {
        label: "Not recorded",
        tone: "muted-pill",
        detail: "Sessions are buffered in the browser and sent only once recording is requested and the host consents.",
      };
  }
}

/** A session id as the browser mints it (a UUID, lowercase), or null when `raw` is not one. */
export function normalizeSessionId(raw: string | null | undefined): string | null {
  const v = (raw ?? "").trim().replace(/^\{|\}$/g, "").toLowerCase();
  return /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(v) ? v : null;
}

export type RequestLoad = { request: RecordingRequest | null; error: string | null };

/** One session's request; a 404 is "none asked", not an error. */
export async function loadRecordingRequest(projectId: string, sessionId: string): Promise<RequestLoad> {
  try {
    const { data, error, response } = await api.GET("/api/projects/{projectId}/sessions/{sessionId}/recording", {
      params: { path: { projectId, sessionId } },
    });
    if (data) return { request: data, error: null };
    if (response.status === 404) return { request: null, error: null };
    return { request: null, error: failureReason(response.status, error) };
  } catch {
    return { request: null, error: failureReason(0) };
  }
}

/** The project's requests, newest first. */
export async function loadRecordingRequests(
  projectId: string,
): Promise<{ requests: RecordingRequest[]; error: string | null }> {
  try {
    const { data, error, response } = await api.GET("/api/projects/{projectId}/recording-requests", {
      params: { path: { projectId } },
    });
    if (data) return { requests: data, error: null };
    return { requests: [], error: failureReason(response.status, error) };
  } catch {
    return { requests: [], error: failureReason(0) };
  }
}

export type RequestCall = { ok: true; request: RecordingRequest } | { ok: false; reason: string };

/** Ask for a session to be recorded. Idempotent on the server: an open or recording request comes back unchanged. */
export async function requestRecording(projectId: string, sessionId: string): Promise<RequestCall> {
  try {
    const { data, error, response } = await api.POST("/api/projects/{projectId}/sessions/{sessionId}/recording", {
      params: { path: { projectId, sessionId } },
    });
    if (data) return { ok: true, request: data };
    return { ok: false, reason: failureReason(response.status, error) };
  } catch {
    return { ok: false, reason: failureReason(0) };
  }
}
