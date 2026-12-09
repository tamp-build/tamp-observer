// Small pure helpers behind the Overview surface (TOBS-81), kept out of the component so they can be unit tested.

/** What the operations table's "top issue" cell shows when the operation has no top issue to link: a failed
 *  operations/issues request is "unavailable", never the "not grouped" / "none" a successful empty answer gives. */
export type TopIssueCell = "not grouped" | "none" | "unavailable";

export function topIssueCell(errorCount: number, issuesFailed: boolean): TopIssueCell {
  if (issuesFailed) return "unavailable";
  return errorCount > 0 ? "not grouped" : "none";
}

/** True when an openapi-fetch response did not deliver data (a thrown-away error body or a non-2xx status). */
export function requestFailed(res: { data?: unknown; error?: unknown; response?: { ok: boolean } }): boolean {
  return res.error !== undefined || res.response?.ok === false || res.data === undefined;
}
