import { afterEach, describe, expect, it } from "vitest";
import { flushSync, mount, unmount } from "svelte";
import IssueKey from "./components/issue/IssueKey.svelte";
import { issueKey, issueLabel, issuePath, parseIssueKey } from "./issueKey";

// Issue short ids (TOBS-65): the display form, the link each surface builds, and the component that renders the key
// in the list, the detail header and the replay pills.

describe("issueKey", () => {
  it("formats the number with the ISS- prefix, from either int64 shape", () => {
    expect(issueKey(1042)).toBe("ISS-1042");
    expect(issueKey("1042")).toBe("ISS-1042");
  });

  it("is null for an Issue with no number yet", () => {
    expect(issueKey(null)).toBeNull();
    expect(issueKey(undefined)).toBeNull();
    expect(issueKey("")).toBeNull();
    expect(issueKey(0)).toBeNull();
    expect(issueKey("abc")).toBeNull();
  });
});

describe("parseIssueKey", () => {
  it("reads the key back, case-insensitively and with leading zeros", () => {
    expect(parseIssueKey("ISS-1042")).toBe(1042);
    expect(parseIssueKey("iss-7")).toBe(7);
    expect(parseIssueKey(" ISS-0997 ")).toBe(997);
  });

  it("rejects anything else, including a bare number and a guid", () => {
    for (const t of ["", "ISS-", "ISS-0", "ISS-12a", "1042", "BUG-1", "3f2c1a9e-0000-0000-0000-000000000001", null, undefined]) {
      expect(parseIssueKey(t)).toBeNull();
    }
  });
});

describe("issuePath and issueLabel", () => {
  const id = "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d";

  it("address a numbered Issue by its key", () => {
    expect(issuePath({ id, shortId: 1042 })).toBe("/issues/ISS-1042");
    expect(issueLabel({ id, shortId: "1042" })).toBe("ISS-1042");
  });

  it("fall back to the id for an Issue with no number", () => {
    expect(issuePath({ id, shortId: null })).toBe(`/issues/${id}`);
    expect(issueLabel({ id })).toBe("#3f2c1a9e");
    expect(issueLabel({})).toBe("Issue");
  });
});

describe("IssueKey component", () => {
  let host: HTMLElement;
  let component: ReturnType<typeof mount> | null = null;

  function render(props: { id?: string | null; shortId?: number | string | null; class?: string }) {
    host = document.createElement("div");
    document.body.appendChild(host);
    component = mount(IssueKey, { target: host, props });
    flushSync();
    return host.querySelector("span")!;
  }

  afterEach(() => {
    if (component) unmount(component);
    component = null;
    host?.remove();
  });

  it("renders the short id with the full id as its title", () => {
    const span = render({ id: "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d", shortId: "1042", class: "muted" });
    expect(span.textContent).toBe("ISS-1042");
    expect(span.dataset.issueKey).toBe("ISS-1042");
    expect(span.title).toBe("Issue id 3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d");
    expect(span.classList.contains("muted")).toBe(true);
    expect(span.classList.contains("unnumbered")).toBe(false);
  });

  it("renders the start of the id, marked, for an Issue with no number yet", () => {
    const span = render({ id: "3f2c1a9e-8d4b-4c11-9a77-0e1f2a3b4c5d", shortId: null });
    expect(span.textContent).toBe("#3f2c1a9e");
    expect(span.dataset.issueKey).toBe("");
    expect(span.classList.contains("unnumbered")).toBe(true);
  });
});
