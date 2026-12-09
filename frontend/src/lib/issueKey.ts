// Issue short ids (TOBS-65). Every Issue gets a per-project number from the server, shown as ISS-1042 in the list,
// the detail header and the replay overlay. The same token works in an issue URL (/p/:project/issues/ISS-1042) and
// in the Issues query (ISS-1042 or id:1042). The server owns the parsing (IssueShortId in the domain); this module
// only formats the number and builds links, and an Issue written before numbering existed (no number yet) falls
// back to its id.

import { int64 } from "./format";

export const ISSUE_KEY_PREFIX = "ISS-";

const KEY = /^ISS-(\d+)$/i;

/** The display form of a short number, e.g. "ISS-1042", or null when the Issue has none. */
export function issueKey(shortId: number | string | null | undefined): string | null {
  const n = shortId == null || shortId === "" ? 0 : int64(shortId);
  return Number.isSafeInteger(n) && n > 0 ? `${ISSUE_KEY_PREFIX}${n}` : null;
}

/** The number in an "ISS-1042" token (case-insensitive), or null when the text is not one. */
export function parseIssueKey(text: string | null | undefined): number | null {
  const m = KEY.exec((text ?? "").trim());
  if (!m) return null;
  const n = Number(m[1]);
  return Number.isSafeInteger(n) && n > 0 ? n : null;
}

/** The fields of an Issue (or of something pointing at one) that address it. */
export interface IssueRef {
  id?: string | null;
  shortId?: number | string | null;
}

/** The project-relative path of an Issue's page: its short id when it has one (the readable, shareable form), else
 *  its id. */
export function issuePath(issue: IssueRef): string {
  const segment = issueKey(issue.shortId) ?? issue.id ?? "";
  return `/issues/${encodeURIComponent(segment)}`;
}

/** The short label for an Issue: its key, else the first 8 characters of its id with a "#". */
export function issueLabel(issue: IssueRef): string {
  return issueKey(issue.shortId) ?? (issue.id ? `#${issue.id.slice(0, 8)}` : "Issue");
}
