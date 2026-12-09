// Mobile triage helpers (README 7.7, TOBS-31): the bottom tab set and the regression callout's release line.
// Pure so the rules are unit-testable; the components only render what these return.

import type { IconName } from "./components/ui/Icon.svelte";

/** The phone breakpoint the triage layout switches at (matches the CSS media queries). */
export const PHONE_QUERY = "(max-width: 640px)";

export interface MobileTab {
  name: string;
  label: string;
  icon: IconName;
  href: string;
  on: boolean;
}

/** The design's four tabs in its order: Issues, Alerts, Overview, Search. Search is the Issues list with the
 *  query field focused (`?search=1`), so it is "on" instead of Issues while that flag is in the URL. */
export function mobileTabs(base: string, routeName: string, search: string): MobileTab[] {
  const searching = routeName === "issues" && new URLSearchParams(search).get("search") === "1";
  return [
    { name: "issues", label: "Issues", icon: "alert", href: `${base}/issues`, on: routeName === "issues" && !searching },
    { name: "alerts", label: "Alerts", icon: "bell", href: `${base}/alerts`, on: routeName === "alerts" },
    { name: "overview", label: "Overview", icon: "activity", href: base, on: routeName === "overview" },
    { name: "search", label: "Search", icon: "search", href: `${base}/issues?search=1`, on: searching },
  ];
}

export interface ReleaseLike {
  version: string;
  serviceName: string;
  deployedAtUtc: string;
  regressedIssues: number | string;
}

/** The release to name in the regression callout: the newest one that brought issues back. Releases arrive
 *  newest first from the API. Null when no release accounts for a regression (the callout then says only the
 *  count rather than guessing a version). */
export function regressionRelease<T extends ReleaseLike>(releases: readonly T[] | null | undefined): T | null {
  return releases?.find((r) => Number(r.regressedIssues) > 0) ?? null;
}

/** Strip the Search tab's one-shot `search` flag from a query string, keeping everything else. */
export function withoutSearchFlag(search: string): string {
  const params = new URLSearchParams(search);
  params.delete("search");
  const s = params.toString();
  return s ? `?${s}` : "";
}
