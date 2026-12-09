import { api } from "./api/client";
import type { components } from "./api/schema";

// Issue triage from the list and the mobile sheet (TOBS-72): assign and Area-tag calls over the per-issue endpoints
// (TOBS-26), the bulk loop over a selection, the summary line it reports, and the role gate every triage control
// runs through. The endpoints are per-issue and idempotent, so a bulk action is a plain loop of the same call and a
// retry over the whole selection is always safe.

export type Triage = components["schemas"]["IssueTriageView"];

/** What a triage control shows: whether it is usable, and when it is not, why (null when the reason is obvious,
 *  e.g. a call already running). */
export interface Gate {
  disabled: boolean;
  reason: string | null;
}

/** Why a Viewer sees the triage controls disabled. */
export const EDITOR_REASON = "Assigning, tagging and changing status need the Editor role.";

/** The gate for a triage control. A Viewer always gets the Editor reason; for a bulk control (`selected` given)
 *  an empty selection is the reason. */
export function triageGate(canEdit: boolean, opts: { selected?: number; busy?: boolean } = {}): Gate {
  if (!canEdit) return { disabled: true, reason: EDITOR_REASON };
  if (opts.busy) return { disabled: true, reason: null };
  if (opts.selected !== undefined && opts.selected <= 0) return { disabled: true, reason: "Select issues first." };
  return { disabled: false, reason: null };
}

/** A short, human reason for a failed per-issue call: the server's problem title when it sent one, else the
 *  status in words. */
export function failureReason(status: number, error?: unknown): string {
  const title = typeof error === "object" && error !== null ? (error as { title?: unknown }).title : undefined;
  if (typeof title === "string" && title.trim()) return title.trim();
  switch (status) {
    case 0: return "network error";
    case 400: return "rejected";
    case 403: return "not allowed";
    case 404: return "not found";
    default: return `HTTP ${status}`;
  }
}

/** The outcome of one per-issue call. */
export type CallResult = { ok: true } | { ok: false; reason: string };

/** The outcome of one per-issue triage call, carrying the issue's triage state when it landed. */
export type TriageCall = { ok: true; triage: Triage } | { ok: false; reason: string };

async function settle(call: Promise<{ data?: Triage; error?: unknown; response: Response }>): Promise<TriageCall> {
  try {
    const { data, error, response } = await call;
    if (data) return { ok: true, triage: data };
    return { ok: false, reason: failureReason(response.status, error) };
  } catch {
    return { ok: false, reason: failureReason(0) };
  }
}

/** Assign one issue to an admitted identity, or unassign it with null. */
export function assignIssue(projectId: string, issueId: string, email: string | null): Promise<TriageCall> {
  return settle(
    api.PUT("/api/projects/{projectId}/issues/{issueId}/assignee", {
      params: { path: { projectId, issueId } },
      body: { email },
    }),
  );
}

/** Tag one issue with an Area of the vocabulary (`on`), or remove the tag. */
export function tagIssue(projectId: string, issueId: string, areaId: string, on: boolean): Promise<TriageCall> {
  const params = { params: { path: { projectId, issueId, areaId } } };
  return settle(
    on
      ? api.PUT("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", params)
      : api.DELETE("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", params),
  );
}

/** Set one issue's status (Resolved, Unresolved, Ignored). */
export async function setIssueStatus(projectId: string, issueId: string, status: string): Promise<CallResult> {
  try {
    const { error, response } = await api.POST("/api/projects/{projectId}/issues/{issueId}/status", {
      params: { path: { projectId, issueId } },
      body: { status, resolvedInVersionSequence: null },
    });
    return response.ok ? { ok: true } : { ok: false, reason: failureReason(response.status, error) };
  } catch {
    return { ok: false, reason: failureReason(0) };
  }
}

/** The people an issue can be assigned to (the admitted identities), or null when the list could not be read. */
export async function loadAssignees(projectId: string): Promise<string[] | null> {
  try {
    const { data } = await api.GET("/api/projects/{projectId}/assignees", { params: { path: { projectId } } });
    return data ? data.map((p) => p.email) : null;
  } catch {
    return null;
  }
}

/** The display of an assignee: the email, or "Unassigned". */
export function assigneeLabel(email: string | null | undefined): string {
  return email ? email : "Unassigned";
}

// ---- Bulk ----

export interface BulkFailure {
  id: string;
  reason: string;
}

export interface BulkOutcome {
  total: number;
  succeeded: string[];
  failed: BulkFailure[];
}

/** Run one per-issue call over every id, one at a time so a large selection does not burst the API. Every id is
 *  attempted: a failure is recorded and the loop goes on. */
export async function runBulk(
  ids: Iterable<string>,
  call: (id: string) => Promise<CallResult>,
): Promise<BulkOutcome> {
  const all = [...ids];
  const succeeded: string[] = [];
  const failed: BulkFailure[] = [];
  for (const id of all) {
    let r: CallResult;
    try {
      r = await call(id);
    } catch {
      r = { ok: false, reason: failureReason(0) };
    }
    if (r.ok) succeeded.push(id);
    else failed.push({ id, reason: r.reason });
  }
  return { total: all.length, succeeded, failed };
}

/** Assign (or unassign, with null) every selected issue. */
export function bulkAssign(projectId: string, ids: Iterable<string>, email: string | null): Promise<BulkOutcome> {
  return runBulk(ids, (id) => assignIssue(projectId, id, email));
}

/** Add (or remove) one Area tag on every selected issue. */
export function bulkTag(projectId: string, ids: Iterable<string>, areaId: string, on: boolean): Promise<BulkOutcome> {
  return runBulk(ids, (id) => tagIssue(projectId, id, areaId, on));
}

/** Set the status of every selected issue. */
export function bulkStatus(projectId: string, ids: Iterable<string>, status: string): Promise<BulkOutcome> {
  return runBulk(ids, (id) => setIssueStatus(projectId, id, status));
}

/** How an issue is named in a summary: the short id the list shows. */
export function shortIssueId(id: string): string {
  return `#${id.slice(0, 8)}`;
}

const LISTED_FAILURES = 3;

/**
 * The one line a bulk action reports. `action` is the past-tense verb ("Assigned", "Tagged") and `target` what it
 * was done with, if anything (" to dev@example.com", " with billing"). All landed: "Assigned 9 issues to dev@...".
 * Any failed: "Assigned 7 of 9 to dev@...; 2 failed: #abcd1234 (not found), #ef567890 (HTTP 500)." naming the
 * first few failures and counting the rest.
 */
export function bulkSummary(
  action: string,
  outcome: BulkOutcome,
  target = "",
  label: (id: string) => string = shortIssueId,
): string {
  const { total, succeeded, failed } = outcome;
  if (failed.length === 0) return `${action} ${total} issue${total === 1 ? "" : "s"}${target}.`;
  const named = failed.slice(0, LISTED_FAILURES).map((f) => `${label(f.id)} (${f.reason})`).join(", ");
  const more = failed.length > LISTED_FAILURES ? ` and ${failed.length - LISTED_FAILURES} more` : "";
  return `${action} ${succeeded.length} of ${total}${target}; ${failed.length} failed: ${named}${more}.`;
}

/** The selection after a bulk action: cleared when everything landed, kept whole when anything failed, so the
 *  same action can simply be run again (every call is idempotent). */
export function selectionAfter(selected: ReadonlySet<string>, outcome: BulkOutcome): Set<string> {
  return outcome.failed.length === 0 ? new Set() : new Set(selected);
}
