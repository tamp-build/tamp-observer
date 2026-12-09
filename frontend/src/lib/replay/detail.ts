// Session detail load outcome (TOBS-82). The detail is an enrichment of the replay, so a missing record (404)
// falls through silently, but any other failure must be visible rather than rendering as "masking not recorded".

export interface DetailResult<T> {
  data?: T | null;
  response?: { ok: boolean; status: number; statusText: string };
}

export interface DetailOutcome<T> {
  detail: T | null;
  /** A short failure description for the UI, or null when the detail loaded or was simply absent (404). */
  error: string | null;
}

/** Run a detail fetch and classify it: data, silent 404, or a visible error (non-404 status, or a thrown fetch). */
export async function loadSessionDetail<T>(run: () => Promise<DetailResult<T>>): Promise<DetailOutcome<T>> {
  try {
    const { data, response } = await run();
    if (response && !response.ok) {
      if (response.status === 404) return { detail: null, error: null };
      return { detail: null, error: `${response.status} ${response.statusText}`.trim() };
    }
    return { detail: data ?? null, error: null };
  } catch {
    return { detail: null, error: "network error" };
  }
}
