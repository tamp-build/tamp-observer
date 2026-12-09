import { describe, expect, it } from "vitest";
import { alertKindLabel, deliverySummary, deliveryTitle, healthAlertLabel, outcomeLabel, outcomeTone } from "./alerts";

describe("alertKindLabel", () => {
  it("names the kinds the history records and passes anything else through", () => {
    expect(alertKindLabel("NewIssue")).toBe("New issue");
    expect(alertKindLabel("RegressedIssue")).toBe("Regressed");
    expect(alertKindLabel("Health")).toBe("Health");
    expect(alertKindLabel("Spike")).toBe("Spike");
  });
});

describe("outcomes", () => {
  it("labels and tones each outcome", () => {
    expect(["sent", "failed", "skipped", "not-routed"].map(outcomeLabel)).toEqual(["Sent", "Failed", "Skipped", "Not routed"]);
    expect(["sent", "failed", "skipped", "not-routed"].map(outcomeTone)).toEqual(["ok", "err", "warn", "muted"]);
    expect(outcomeLabel("later")).toBe("later");
  });

  it("puts the reason in the tooltip when there is one", () => {
    expect(deliveryTitle({ channel: "slack", outcome: "failed", reason: "502" })).toBe("Failed: 502");
    expect(deliveryTitle({ channel: "smtp", outcome: "sent", reason: null })).toBe("Sent");
  });
});

describe("deliverySummary", () => {
  it("reads no channel enabled for an alert with no deliveries, never sent", () => {
    expect(deliverySummary([])).toEqual({ text: "No channel enabled", tone: "muted" });
    expect(deliverySummary(undefined)).toEqual({ text: "No channel enabled", tone: "muted" });
  });

  it("lists sent, failed and skipped channels, and a failure makes it an error", () => {
    const s = deliverySummary([
      { channel: "smtp", outcome: "sent" },
      { channel: "slack", outcome: "failed", reason: "timeout" },
      { channel: "telegram", outcome: "skipped", reason: "Reachback channel refused under Enforcing mode." },
      { channel: "webhook", outcome: "not-routed" },
    ]);
    expect(s).toEqual({ text: "Sent smtp · Failed slack · Skipped telegram", tone: "err" });
  });

  it("is ok when every reached channel sent, and a warning when policy skipped them all", () => {
    expect(deliverySummary([{ channel: "smtp", outcome: "sent" }, { channel: "slack", outcome: "sent" }])).toEqual({
      text: "Sent smtp, slack",
      tone: "ok",
    });
    expect(deliverySummary([{ channel: "slack", outcome: "skipped" }])).toEqual({ text: "Skipped slack", tone: "warn" });
  });

  it("says so when the routing matrix sent the alert nowhere", () => {
    expect(deliverySummary([{ channel: "smtp", outcome: "not-routed" }])).toEqual({ text: "Not routed to any channel", tone: "muted" });
  });
});

describe("healthAlertLabel", () => {
  it("names the opening alert by its severity and the closing one as resolved", () => {
    expect(healthAlertLabel({ resolved: false, severity: "crit" })).toBe("Critical alert");
    expect(healthAlertLabel({ resolved: false, severity: "warn" })).toBe("Warning alert");
    expect(healthAlertLabel({ resolved: true, severity: "crit" })).toBe("Resolved alert");
    expect(healthAlertLabel({ resolved: false, severity: null })).toBe("Alert");
    expect(healthAlertLabel({ resolved: false })).toBe("Alert");
  });
});
