import { api } from "../api/client";
import type { components } from "../api/schema";

// Resolves a project's EnvironmentId -> name and VersionId -> version string (TOBS-28). Spans/logs carry the
// entity-id GUIDs; the trace header shows the human labels. Cached per project, loaded on demand, mirroring
// the services store. Failures are captured by the observability adapter; a miss leaves the tag hidden.
// The same reads give the filter bar the project's discovered environments and versions to offer (TOBS-141).

type Environment = components["schemas"]["EnvironmentSummary"];
type Version = components["schemas"]["VersionSummary"];

class EntityState {
  private envByProject = $state<Record<string, Environment[]>>({});
  private verByProject = $state<Record<string, Version[]>>({});

  /** Load (and cache) the environment + version lists for a project. */
  async loadFor(projectId: string, force = false): Promise<void> {
    if (!force && this.envByProject[projectId] && this.verByProject[projectId]) return;
    const [envs, vers] = await Promise.all([
      api.GET("/api/projects/{projectId}/environments", { params: { path: { projectId } } }),
      api.GET("/api/projects/{projectId}/versions", { params: { path: { projectId } } }),
    ]);
    if (envs.data) this.envByProject = { ...this.envByProject, [projectId]: envs.data };
    if (vers.data) this.verByProject = { ...this.verByProject, [projectId]: vers.data };
  }

  /** True once both lists for the project have loaded. */
  loaded(projectId: string): boolean {
    return this.envByProject[projectId] !== undefined && this.verByProject[projectId] !== undefined;
  }

  /** The project's discovered environments, by name (the API's order). Empty until loadFor resolves. */
  environments(projectId: string): Environment[] {
    return this.envByProject[projectId] ?? [];
  }

  /** The project's discovered versions, newest sequence first (the API's order). Empty until loadFor resolves. */
  versions(projectId: string): Version[] {
    return this.verByProject[projectId] ?? [];
  }

  /** The environment name for an EnvironmentId within a project, or null when unknown. */
  envName(projectId: string, environmentId: string | undefined | null): string | null {
    if (!environmentId) return null;
    return this.environments(projectId).find((e) => e.id === environmentId)?.name ?? null;
  }

  /** The version string for a VersionId within a project, or null when unknown. */
  versionName(projectId: string, versionId: string | undefined | null): string | null {
    if (!versionId) return null;
    return this.versions(projectId).find((v) => v.id === versionId)?.versionString ?? null;
  }
}

export const entities = new EntityState();
