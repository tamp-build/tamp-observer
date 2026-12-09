// The filter bar's environment and version (TOBS-141): what it offers, what it shows, and how the surfaces say
// which of their panels the scope cannot reach. Pure, so the rules are tested without rendering.

export interface EnvOption {
  id: string;
  name: string;
}

export interface VersionOption {
  id: string;
  serviceId: string;
  versionString: string;
}

/** One version picker entry: the service and its version, since a version string can repeat across services. */
export function versionLabel(v: VersionOption, serviceName: string): string {
  return serviceName && serviceName !== "-" ? `${serviceName} ${v.versionString}` : v.versionString;
}

/** True when a selection is not one the project lists, so it is stale (an old link, another project's id) and must be
 *  dropped rather than sent: the API refuses it with a 400. Never stale before the list has loaded (null). */
export function isStale(selected: string | null, options: { id: string }[] | null): boolean {
  return !!selected && options !== null && !options.some((o) => o.id === selected);
}

/** The label a panel shows when it cannot be narrowed to the selected environment or version: its reads come from
 *  the rollup, which has no environment or version dimension (the API refuses to scope them). */
export const UNSCOPED_LABEL = "all environments";

export const UNSCOPED_TITLE =
  "Served from the rollup, which has no environment or version dimension yet: this panel covers every environment and version.";
