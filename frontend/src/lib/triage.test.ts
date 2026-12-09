import { beforeEach, describe, expect, it, vi } from "vitest";

// Issue triage from the list's bulk bar and the mobile sheet (TOBS-72). The typed client is replaced with a fake per
// verb, so each test states exactly what the backend answered for each issue: the bulk loop's success, partial
// failure and role gating, and the sheet's Assign.

const { GET, PUT, POST, DELETE } = vi.hoisted(() => ({ GET: vi.fn(), PUT: vi.fn(), POST: vi.fn(), DELETE: vi.fn() }));
vi.mock("./api/client", () => ({ api: { GET, PUT, POST, DELETE } }));

import {
  AREA_NAME_FIELD,
  ASSIGNEE_FIELD,
  EDITOR_REASON,
  areaCreateFailure,
  assignFailure,
  assignIssue,
  assigneeLabel,
  bulkAssign,
  bulkStatus,
  bulkSummary,
  bulkTag,
  failureReason,
  fieldError,
  loadAssignees,
  runBulk,
  selectionAfter,
  setIssueStatus,
  tagIssue,
  triageGate,
} from "./triage";

const P = "p1";
const ID = (n: number) => `${String(n).repeat(8)}-0000-0000-0000-000000000000`;

function answer(status: number, data?: unknown, error?: unknown) {
  return { data, error, response: { status, ok: status >= 200 && status < 300 } };
}

const triage = (issueId: string, assigneeEmail: string | null = null, areas: { id: string; name: string }[] = []) => ({
  issueId,
  assigneeEmail,
  areas,
  updatedAtUtc: null,
  updatedBy: null,
});

/** The issue id a fake call was made for. */
const issueOf = (init: { params: { path: { issueId: string } } }) => init.params.path.issueId;

beforeEach(() => {
  GET.mockReset();
  PUT.mockReset();
  POST.mockReset();
  DELETE.mockReset();
});

describe("triageGate (role gating)", () => {
  it("disables every triage control for a Viewer and says why", () => {
    expect(triageGate(false, { selected: 5 })).toEqual({ disabled: true, reason: EDITOR_REASON });
    expect(triageGate(false)).toEqual({ disabled: true, reason: EDITOR_REASON });
    expect(EDITOR_REASON).toMatch(/Editor role/);
  });

  it("asks an Editor to select issues before a bulk action", () => {
    expect(triageGate(true, { selected: 0 })).toEqual({ disabled: true, reason: "Select issues first." });
  });

  it("disables while a call runs, without a reason", () => {
    expect(triageGate(true, { selected: 3, busy: true })).toEqual({ disabled: true, reason: null });
  });

  it("enables an Editor with a selection, and the sheet's single-issue actions", () => {
    expect(triageGate(true, { selected: 2 })).toEqual({ disabled: false, reason: null });
    expect(triageGate(true)).toEqual({ disabled: false, reason: null });
  });
});

describe("failureReason", () => {
  it("prefers the server's problem title", () => {
    expect(failureReason(400, { title: "assignee must be an admitted user" })).toBe("assignee must be an admitted user");
  });

  it("prefers a validation problem's field messages over its generic title (TOBS-160)", () => {
    const refused = {
      title: "One or more validation errors occurred.",
      errors: { email: ["the assignee must be an admitted user"] },
    };
    expect(failureReason(400, refused)).toBe("the assignee must be an admitted user");
  });

  it("falls back to the status in words", () => {
    expect(failureReason(0)).toBe("network error");
    expect(failureReason(400, "plain")).toBe("rejected");
    expect(failureReason(403)).toBe("not allowed");
    expect(failureReason(404, { title: "  " })).toBe("not found");
    expect(failureReason(502)).toBe("HTTP 502");
  });
});

describe("refused assignee and area name (TOBS-160)", () => {
  const problem = (errors: Record<string, string[]>) => ({ title: "One or more validation errors occurred.", status: 400, errors });

  it("reads the field the API keys each refusal by", () => {
    expect(ASSIGNEE_FIELD).toBe("email");
    expect(AREA_NAME_FIELD).toBe("name");
    expect(fieldError(problem({ name: ["bad name"] }), "name")).toBe("bad name");
    expect(fieldError(problem({ name: ["bad name"] }), "email")).toBeNull();
    expect(fieldError({ title: "Not Found" }, "name")).toBeNull();
    expect(fieldError(undefined, "name")).toBeNull();
  });

  it("says why an assignee was refused, else the status", () => {
    expect(assignFailure(400, problem({ email: ["the assignee must be an admitted user"] }))).toBe(
      "Could not assign: the assignee must be an admitted user.",
    );
    expect(assignFailure(404, { title: "issue not found" })).toBe("Could not assign (issue not found).");
    expect(assignFailure(500)).toBe("Could not assign (HTTP 500).");
  });

  it("says why an area name was refused, else the naming rule for a 400, else the status", () => {
    expect(areaCreateFailure(400, problem({ name: ["an area name must be 1-64 characters"] }))).toBe(
      "an area name must be 1-64 characters",
    );
    expect(areaCreateFailure(400, problem({ body: ["body is required"] }))).toBe("Use letters, digits, . _ - or / (no spaces).");
    expect(areaCreateFailure(403)).toBe("Could not add the area (not allowed).");
  });

  it("names the refused assignee's reason in the sheet's assign result", async () => {
    PUT.mockResolvedValue(answer(400, undefined, problem({ email: ["the assignee must be an admitted user"] })));

    expect(await assignIssue(P, ID(1), "stranger@example.com")).toEqual({
      ok: false,
      reason: "the assignee must be an admitted user",
    });
  });
});

describe("bulk Assign", () => {
  it("assigns every selected issue through the per-issue endpoint and clears the selection", async () => {
    PUT.mockImplementation(async (_path: string, init: { params: { path: { issueId: string } } }) =>
      answer(200, triage(issueOf(init), "dev@example.com")),
    );
    const ids = [ID(1), ID(2), ID(3)];

    const outcome = await bulkAssign(P, new Set(ids), "dev@example.com");

    expect(PUT).toHaveBeenCalledTimes(3);
    for (const id of ids) {
      expect(PUT).toHaveBeenCalledWith("/api/projects/{projectId}/issues/{issueId}/assignee", {
        params: { path: { projectId: P, issueId: id } },
        body: { email: "dev@example.com" },
      });
    }
    expect(outcome).toEqual({ total: 3, succeeded: ids, failed: [] });
    expect(bulkSummary("Assigned", outcome, " to dev@example.com")).toBe("Assigned 3 issues to dev@example.com.");
    expect(selectionAfter(new Set(ids), outcome).size).toBe(0);
  });

  it("unassigns with a null email", async () => {
    PUT.mockResolvedValue(answer(200, triage(ID(1))));

    const outcome = await bulkAssign(P, [ID(1)], null);

    expect(PUT.mock.calls[0][1].body).toEqual({ email: null });
    expect(bulkSummary("Unassigned", outcome)).toBe("Unassigned 1 issue.");
  });

  it("attempts every issue, reports which failed and why, and keeps the selection", async () => {
    PUT.mockImplementation(async (_path: string, init: { params: { path: { issueId: string } } }) => {
      switch (issueOf(init)) {
        case ID(2): return answer(404, undefined, { title: "issue not found" });
        case ID(4): return answer(500);
        case ID(6): throw new TypeError("Failed to fetch");
        default: return answer(200, triage(issueOf(init), "dev@example.com"));
      }
    });
    const ids = [1, 2, 3, 4, 5, 6, 7, 8, 9].map(ID);
    const selected = new Set(ids);

    const outcome = await bulkAssign(P, selected, "dev@example.com");

    expect(PUT).toHaveBeenCalledTimes(9);
    expect(outcome.succeeded).toHaveLength(6);
    expect(outcome.failed).toEqual([
      { id: ID(2), reason: "issue not found" },
      { id: ID(4), reason: "HTTP 500" },
      { id: ID(6), reason: "network error" },
    ]);
    expect(bulkSummary("Assigned", outcome, " to dev@example.com")).toBe(
      "Assigned 6 of 9 to dev@example.com; 3 failed: #22222222 (issue not found), #44444444 (HTTP 500), #66666666 (network error).",
    );
    const kept = selectionAfter(selected, outcome);
    expect([...kept]).toEqual(ids);
    expect(kept).not.toBe(selected);
  });

  it("names the first few failures and counts the rest", () => {
    const failed = [1, 2, 3, 4, 5].map((n) => ({ id: ID(n), reason: "not found" }));

    expect(bulkSummary("Assigned", { total: 7, succeeded: [ID(6), ID(7)], failed })).toBe(
      "Assigned 2 of 7; 5 failed: #11111111 (not found), #22222222 (not found), #33333333 (not found) and 2 more.",
    );
  });

  it("reports a server refusal for a caller who lost the Editor role mid-session", async () => {
    PUT.mockResolvedValue(answer(403));

    const outcome = await bulkAssign(P, [ID(1), ID(2)], "dev@example.com");

    expect(outcome.succeeded).toEqual([]);
    expect(bulkSummary("Assigned", outcome)).toBe("Assigned 0 of 2; 2 failed: #11111111 (not allowed), #22222222 (not allowed).");
  });
});

describe("bulk Tag area", () => {
  it("adds the tag with PUT on every selected issue", async () => {
    PUT.mockImplementation(async (_path: string, init: { params: { path: { issueId: string } } }) =>
      answer(200, triage(issueOf(init), null, [{ id: "a1", name: "billing" }])),
    );

    const outcome = await bulkTag(P, [ID(1), ID(2)], "a1", true);

    expect(PUT).toHaveBeenCalledWith("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", {
      params: { path: { projectId: P, issueId: ID(2), areaId: "a1" } },
    });
    expect(DELETE).not.toHaveBeenCalled();
    expect(bulkSummary("Tagged", outcome, " with billing")).toBe("Tagged 2 issues with billing.");
  });

  it("removes the tag with DELETE", async () => {
    DELETE.mockResolvedValue(answer(200, triage(ID(1))));

    const outcome = await bulkTag(P, [ID(1)], "a1", false);

    expect(DELETE).toHaveBeenCalledWith("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", {
      params: { path: { projectId: P, issueId: ID(1), areaId: "a1" } },
    });
    expect(PUT).not.toHaveBeenCalled();
    expect(outcome.failed).toEqual([]);
  });

  it("reports a partial failure such as an Area removed from the vocabulary", async () => {
    PUT.mockImplementation(async (_path: string, init: { params: { path: { issueId: string } } }) =>
      issueOf(init) === ID(3) ? answer(404, undefined, { title: "area not found" }) : answer(200, triage(issueOf(init))),
    );
    const selected = new Set([ID(1), ID(2), ID(3)]);

    const outcome = await bulkTag(P, selected, "a1", true);

    expect(bulkSummary("Tagged", outcome, " with billing")).toBe("Tagged 2 of 3 with billing; 1 failed: #33333333 (area not found).");
    expect(selectionAfter(selected, outcome)).toEqual(selected);
  });
});

describe("bulk status", () => {
  it("treats a 204 as landed and a refusal as a failure", async () => {
    POST.mockImplementation(async (_path: string, init: { params: { path: { issueId: string } } }) =>
      issueOf(init) === ID(2) ? answer(404) : answer(204),
    );

    const outcome = await bulkStatus(P, [ID(1), ID(2)], "Resolved");

    expect(POST).toHaveBeenCalledWith("/api/projects/{projectId}/issues/{issueId}/status", {
      params: { path: { projectId: P, issueId: ID(1) } },
      body: { status: "Resolved", resolvedInVersionSequence: null },
    });
    expect(bulkSummary("Resolved", outcome)).toBe("Resolved 1 of 2; 1 failed: #22222222 (not found).");
  });

  it("maps a thrown request to a network error", async () => {
    POST.mockRejectedValue(new TypeError("Failed to fetch"));

    expect(await setIssueStatus(P, ID(1), "Ignored")).toEqual({ ok: false, reason: "network error" });
  });
});

describe("runBulk", () => {
  it("runs the calls one at a time, in selection order", async () => {
    const order: string[] = [];
    let inFlight = 0;
    const outcome = await runBulk(["a", "b", "c"], async (id) => {
      inFlight++;
      expect(inFlight).toBe(1);
      order.push(id);
      await Promise.resolve();
      inFlight--;
      return { ok: true };
    });

    expect(order).toEqual(["a", "b", "c"]);
    expect(outcome.total).toBe(3);
  });

  it("records a call that throws as a failure and goes on", async () => {
    const outcome = await runBulk(["a", "b"], async (id) => {
      if (id === "a") throw new Error("boom");
      return { ok: true };
    });

    expect(outcome).toEqual({ total: 2, succeeded: ["b"], failed: [{ id: "a", reason: "network error" }] });
  });

  it("an empty selection does nothing", async () => {
    const outcome = await bulkAssign(P, [], "dev@example.com");

    expect(PUT).not.toHaveBeenCalled();
    expect(bulkSummary("Assigned", outcome)).toBe("Assigned 0 issues.");
  });
});

describe("mobile sheet Assign", () => {
  it("lists the admitted identities to pick from", async () => {
    GET.mockResolvedValue(answer(200, [{ email: "dev@example.com" }, { email: "lead@example.com" }]));

    expect(await loadAssignees(P)).toEqual(["dev@example.com", "lead@example.com"]);
    expect(GET).toHaveBeenCalledWith("/api/projects/{projectId}/assignees", { params: { path: { projectId: P } } });
  });

  it("reads an unavailable picker as null, not as nobody to assign", async () => {
    GET.mockResolvedValueOnce(answer(403));
    expect(await loadAssignees(P)).toBeNull();

    GET.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    expect(await loadAssignees(P)).toBeNull();

    GET.mockResolvedValueOnce(answer(200, []));
    expect(await loadAssignees(P)).toEqual([]);
  });

  it("assigns the one issue and hands back its new triage state", async () => {
    PUT.mockResolvedValue(answer(200, triage(ID(1), "dev@example.com")));

    const r = await assignIssue(P, ID(1), "dev@example.com");

    expect(r).toEqual({ ok: true, triage: triage(ID(1), "dev@example.com") });
    expect(PUT).toHaveBeenCalledWith("/api/projects/{projectId}/issues/{issueId}/assignee", {
      params: { path: { projectId: P, issueId: ID(1) } },
      body: { email: "dev@example.com" },
    });
  });

  it("says why an assignment was refused", async () => {
    PUT.mockResolvedValueOnce(answer(400, undefined, { title: "assignee must be an admitted user" }));
    expect(await assignIssue(P, ID(1), "stranger@example.com")).toEqual({ ok: false, reason: "assignee must be an admitted user" });

    PUT.mockResolvedValueOnce(answer(403));
    expect(await assignIssue(P, ID(1), "dev@example.com")).toEqual({ ok: false, reason: "not allowed" });
  });

  it("shows the assignee, or Unassigned", () => {
    expect(assigneeLabel("dev@example.com")).toBe("dev@example.com");
    expect(assigneeLabel(null)).toBe("Unassigned");
    expect(assigneeLabel(undefined)).toBe("Unassigned");
  });

  it("tags one issue the same way", async () => {
    PUT.mockResolvedValue(answer(200, triage(ID(1), null, [{ id: "a1", name: "billing" }])));

    const r = await tagIssue(P, ID(1), "a1", true);

    expect(r.ok && r.triage.areas).toEqual([{ id: "a1", name: "billing" }]);
  });
});
