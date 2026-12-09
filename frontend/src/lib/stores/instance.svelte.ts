import { api } from "../api/client";
import type { components } from "../api/schema";

// Instance-level data loaded once after sign-in: the projects the viewer can access (top-bar switcher, README
// section 4) and the enforcement posture (mode badge on every screen, README section 6). Kept in one store so
// the shell has them without each surface refetching.

export type ProjectSummary = components["schemas"]["ProjectSummary"];
export type EnforcementView = components["schemas"]["EnforcementView"];

class InstanceState {
  projects = $state<ProjectSummary[]>([]);
  enforcement = $state<EnforcementView | null>(null);
  loaded = $state(false);
  /** Whether the project list itself loaded; a failed read must not make every project look unknown. */
  projectsKnown = $state(false);
  /** Ids a fresh project list did not contain either (TOBS-146): the routes under them show "project not found". */
  unknownProjects = $state<string[]>([]);

  async load(): Promise<void> {
    const [projects, enforcement] = await Promise.all([
      api.GET("/api/projects"),
      api.GET("/api/enforcement"),
    ]);
    if (projects.data) {
      this.projects = projects.data;
      this.projectsKnown = true;
    }
    if (enforcement.data) this.enforcement = enforcement.data;
    this.loaded = true;
  }

  project(id: string): ProjectSummary | undefined {
    return this.projects.find((p) => p.id === id);
  }

  /**
   * Settle whether a routed project id names a project the viewer can access (TOBS-146). A miss against the list
   * loaded at sign-in reads the list again first, so a project created since then is found rather than refused;
   * only an id the fresh list lacks too is recorded as unknown. Does nothing while the list has not loaded.
   */
  async checkProject(id: string): Promise<void> {
    if (!this.projectsKnown || this.project(id) || this.unknownProjects.includes(id)) return;
    const { data } = await api.GET("/api/projects");
    if (!data) return;
    this.projects = data;
    if (!this.project(id)) this.unknownProjects = [...this.unknownProjects, id];
  }

  /** Whether `id` was settled as no project the viewer can access. */
  isUnknownProject(id: string): boolean {
    return this.unknownProjects.includes(id) && !this.project(id);
  }
}

export const instance = new InstanceState();
