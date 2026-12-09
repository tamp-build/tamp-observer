// Pure shaping of the alert history (TOBS-99): the label of an alert kind, of a channel outcome, and the one-line
// summary of where an alert went. Every input is what GET /alerts and /issues/{id}/last-alert return; nothing here
// invents an outcome, so an alert with no deliveries reads as "no channel enabled", never as "sent".

export interface DeliveryLike {
  channel: string;
  outcome: string;
  reason?: string | null;
}

export type DeliveryTone = "ok" | "warn" | "err" | "muted";

/** The display label of an alert kind (the AlertKind name the API returns). */
export function alertKindLabel(kind: string): string {
  switch (kind) {
    case "NewIssue":
      return "New issue";
    case "RegressedIssue":
      return "Regressed";
    case "Health":
      return "Health";
    default:
      return kind;
  }
}

const OUTCOME_LABELS: Record<string, string> = {
  sent: "Sent",
  failed: "Failed",
  skipped: "Skipped",
  "not-routed": "Not routed",
};

/** The display label of a channel outcome: sent, failed, skipped (policy) or not-routed. */
export function outcomeLabel(outcome: string): string {
  return OUTCOME_LABELS[outcome] ?? outcome;
}

/** The tone of one channel's outcome: sent is ok, failed is an error, skipped a warning, not-routed muted. */
export function outcomeTone(outcome: string): DeliveryTone {
  switch (outcome) {
    case "sent":
      return "ok";
    case "failed":
      return "err";
    case "skipped":
      return "warn";
    default:
      return "muted";
  }
}

/** The tooltip of one channel's outcome: the label, and the reason when there is one. */
export function deliveryTitle(d: DeliveryLike): string {
  return d.reason ? `${outcomeLabel(d.outcome)}: ${d.reason}` : outcomeLabel(d.outcome);
}

/**
 * Where an alert went, in one line, and its tone: "Sent smtp · Failed slack". Outcomes are listed sent, failed,
 * skipped, each with its channels; channels the routing matrix left out are named only when nothing else happened.
 * Any failure makes the line an error; a line with no channel reached is a warning.
 */
export function deliverySummary(deliveries: readonly DeliveryLike[] | null | undefined): { text: string; tone: DeliveryTone } {
  const list = deliveries ?? [];
  if (list.length === 0) return { text: "No channel enabled", tone: "muted" };

  const by = (outcome: string) => list.filter((d) => d.outcome === outcome).map((d) => d.channel);
  const parts: string[] = [];
  for (const outcome of ["sent", "failed", "skipped"]) {
    const channels = by(outcome);
    if (channels.length > 0) parts.push(`${outcomeLabel(outcome)} ${channels.join(", ")}`);
  }
  if (parts.length === 0) return { text: "Not routed to any channel", tone: "muted" };

  const tone: DeliveryTone = by("failed").length > 0 ? "err" : by("sent").length > 0 ? "ok" : "warn";
  return { text: parts.join(" · "), tone };
}

/** A health alert as GET /api/health/events returns it beside its event (TOBS-101). A manual one is an admin's "send
 *  to a channel" from the event log (TOBS-102), with who sent it. */
export interface HealthAlertLike {
  resolved: boolean;
  severity?: string | null;
  manual?: boolean;
  sentBy?: string | null;
}

/** Which of a health event's alerts this is: an admin's manual send, or the watcher's own, sent when the warning
 *  opened (naming its severity) or when it resolved. */
export function healthAlertLabel(a: HealthAlertLike): string {
  if (a.manual) return "Manual send";
  if (a.resolved) return "Resolved alert";
  if (a.severity === "crit") return "Critical alert";
  if (a.severity === "warn") return "Warning alert";
  return "Alert";
}

/** The tooltip on a health alert's line: when it fired, in local time, and for a manual send who sent it. */
export function healthAlertTitle(a: HealthAlertLike & { atUtc: string }): string {
  const at = new Date(a.atUtc).toLocaleString();
  return a.manual && a.sentBy ? `${at}, sent by ${a.sentBy}` : at;
}
