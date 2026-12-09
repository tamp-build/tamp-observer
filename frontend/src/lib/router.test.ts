import { beforeEach, describe, expect, it, vi } from "vitest";

// The router is a module singleton that matches window.location at construction, so each test points the
// URL somewhere and then imports a fresh copy.

async function load(url = "/") {
  window.history.replaceState({}, "", url);
  vi.resetModules();
  return import("./router.svelte");
}

beforeEach(() => window.history.replaceState({}, "", "/"));

describe("route matching", () => {
  it.each([
    ["/", "home", {}],
    ["/not-admitted", "not-admitted", {}],
    ["/admin/users", "admin-users", {}],
    ["/admin/channels", "admin-channels", {}],
    ["/admin/enforcement", "admin-enforcement", {}],
    ["/admin/storage", "admin-storage", {}],
    ["/p/proj", "overview", { projectId: "proj" }],
    ["/p/proj/issues", "issues", { projectId: "proj" }],
    ["/p/proj/issues/42", "issue-detail", { projectId: "proj", issueId: "42" }],
    // An Issue's short id addresses its page too (TOBS-65); the page resolves it through the API.
    ["/p/proj/issues/ISS-1042", "issue-detail", { projectId: "proj", issueId: "ISS-1042" }],
    ["/p/proj/traces/abc", "trace", { projectId: "proj", traceId: "abc" }],
    ["/p/proj/replay", "replay", { projectId: "proj" }],
    ["/p/proj/replay/s1", "replay-session", { projectId: "proj", sessionId: "s1" }],
    ["/p/proj/logs", "logs", { projectId: "proj" }],
    ["/p/proj/alerts", "alerts", { projectId: "proj" }],
  ])("matches %s to %s", async (path, name, params) => {
    const { router } = await load(path);
    expect(router.route).toEqual({ name, params, path });
  });

  it("ignores empty segments from doubled or trailing slashes", async () => {
    const { router } = await load("/p/proj/issues/");
    expect(router.route.name).toBe("issues");
  });

  it("decodes captured params", async () => {
    const { router } = await load("/p/my%20project/traces/a%2Fb");
    expect(router.route.params).toEqual({ projectId: "my project", traceId: "a/b" });
  });

  it("reports not-found for an unknown path rather than falling back to a page", async () => {
    const { router } = await load("/p/proj/nope");
    expect(router.route).toEqual({ name: "not-found", params: {}, path: "/p/proj/nope" });
  });

  it("does not let a literal segment match a different word of the same length", async () => {
    const { router } = await load("/admin/robots");
    expect(router.route.name).toBe("not-found");
  });
});

describe("navigate", () => {
  it("pushes history and re-matches", async () => {
    const { router } = await load("/");
    const push = vi.spyOn(window.history, "pushState");

    router.navigate("/p/x/logs");

    expect(push).toHaveBeenCalledWith({}, "", "/p/x/logs");
    expect(router.route.name).toBe("logs");
  });

  it("replaces history when asked", async () => {
    const { router } = await load("/");
    const push = vi.spyOn(window.history, "pushState");
    const replace = vi.spyOn(window.history, "replaceState");

    router.navigate("/admin/users", { replace: true });

    expect(push).not.toHaveBeenCalled();
    expect(replace).toHaveBeenCalledWith({}, "", "/admin/users");
    expect(router.route.name).toBe("admin-users");
  });

  it("carries the current query string forward when preserving filters", async () => {
    const { router } = await load("/p/x?env=staging&window=7d");
    router.navigate("/p/x/issues", { preserveQuery: true });
    expect(window.location.pathname + window.location.search).toBe("/p/x/issues?env=staging&window=7d");
  });

  it("appends preserved filters to a target that already has a query", async () => {
    const { router } = await load("/p/x?env=staging");
    router.navigate("/p/x/issues?sort=new", { preserveQuery: true });
    expect(window.location.search).toBe("?sort=new&env=staging");
  });

  it("drops the query string unless asked to preserve it", async () => {
    const { router } = await load("/p/x?env=staging");
    router.navigate("/p/x/issues");
    expect(window.location.search).toBe("");
  });

  it("follows the browser back and forward buttons", async () => {
    const { router } = await load("/p/x/logs");
    window.history.replaceState({}, "", "/p/x/alerts");
    window.dispatchEvent(new PopStateEvent("popstate"));
    expect(router.route.name).toBe("alerts");
  });
});

describe("projectHref", () => {
  it("encodes the project id and appends the suffix", async () => {
    const { router } = await load("/");
    expect(router.projectHref("a b")).toBe("/p/a%20b");
    expect(router.projectHref("p1", "/issues")).toBe("/p/p1/issues");
  });
});

describe("link action", () => {
  function anchor(href: string | null, keepFilters?: boolean): HTMLAnchorElement {
    const a = document.createElement("a");
    if (href !== null) a.setAttribute("href", href);
    if (keepFilters) a.dataset.keepFilters = "true";
    document.body.appendChild(a);
    return a;
  }

  function click(node: HTMLElement, init: MouseEventInit = {}): MouseEvent {
    const e = new MouseEvent("click", { bubbles: true, cancelable: true, button: 0, ...init });
    node.dispatchEvent(e);
    return e;
  }

  it("turns a plain left click on an internal link into a client-side navigation", async () => {
    const { router, link } = await load("/");
    const a = anchor("/p/x/issues");
    link(a);

    const e = click(a);

    expect(e.defaultPrevented).toBe(true);
    expect(router.route.name).toBe("issues");
  });

  it("keeps the filters when the link opts in", async () => {
    const { link } = await load("/?env=dev");
    const a = anchor("/p/x/logs", true);
    link(a);

    click(a);

    expect(window.location.search).toBe("?env=dev");
  });

  it.each([
    ["ctrl", { ctrlKey: true }],
    ["meta", { metaKey: true }],
    ["shift", { shiftKey: true }],
    ["alt", { altKey: true }],
    ["middle button", { button: 1 }],
  ])("leaves a %s click to the browser (open in new tab and friends)", async (_label, init) => {
    const { router, link } = await load("/");
    const a = anchor("/p/x/issues");
    link(a);

    const e = click(a, init);

    expect(e.defaultPrevented).toBe(false);
    expect(router.route.name).toBe("home");
  });

  it("leaves external and missing hrefs to the browser", async () => {
    const { router, link } = await load("/");
    for (const href of ["https://example.invalid/x", null]) {
      const a = anchor(href);
      link(a);
      expect(click(a).defaultPrevented).toBe(false);
    }
    expect(router.route.name).toBe("home");
  });

  it("does not navigate when another handler already prevented the default", async () => {
    const { router, link } = await load("/");
    const a = anchor("/p/x/issues");
    a.addEventListener("click", (e) => e.preventDefault());
    link(a);

    click(a);

    expect(router.route.name).toBe("home");
  });

  it("stops intercepting once destroyed", async () => {
    const { router, link } = await load("/");
    const a = anchor("/p/x/issues");
    link(a).destroy();

    expect(click(a).defaultPrevented).toBe(false);
    expect(router.route.name).toBe("home");
  });
});
