<script lang="ts">
  // Project Symbols settings (TOBS-70, ADR 0017). Lists every release with the source maps uploaded for it, and
  // for the selected release the browser scripts its captured stack traces reference that have no map. Editors
  // upload, replace and delete maps through PUT/DELETE /api/projects/{projectId}/versions/{versionId}/symbols;
  // viewers see the same page with those controls disabled and the reason shown. ?version= preselects a release,
  // which is where the issue page's "Upload source maps" link lands.
  import { api } from "../api/client";
  import { session } from "../stores/session.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import EmptyState from "../components/ui/EmptyState.svelte";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import Panel from "../components/ui/Panel.svelte";
  import LockedReason from "../components/access/LockedReason.svelte";
  import { bytes, int64, timeAgo } from "../format";
  import { guard, timeout } from "../net";
  import {
    ciUploadCommand,
    generatedFileFor,
    hasMap,
    missingSummary,
    pickVersion,
    requestFailure,
    sourceMapProblem,
    versionLabel,
    versionParam,
    withVersionParam,
    type MissingScripts,
    type SymbolVersion,
  } from "../symbols";

  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  const DOCS_URL = "https://github.com/tamp-build/tamp-observer/blob/main/docs/deployment.md";

  let versions = $state<SymbolVersion[]>([]);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let selectedId = $state<string | null>(versionParam(window.location.search));

  let missing = $state<MissingScripts | null>(null);
  let missingLoading = $state(false);
  let missingError = $state<string | null>(null);

  // Upload form: the chosen map file and the generated script it belongs to.
  let fileInput = $state<HTMLInputElement | null>(null);
  let mapFile = $state<File | null>(null);
  let target = $state("");
  let uploading = $state(false);
  let deleting = $state<string | null>(null);
  let notice = $state<{ ok: boolean; text: string } | null>(null);

  const canEdit = $derived(session.can("EditCapturePolicy", { project: projectId }));
  const selected = $derived(pickVersion(versions, selectedId));
  const replacing = $derived(hasMap(selected, target.trim()));

  async function loadOverview() {
    loading = true;
    error = await guard("load symbols", async () => {
      const { data, response } = await api.GET("/api/projects/{projectId}/symbols", {
        params: { path: { projectId } },
        ...timeout(),
      });
      if (data) versions = data.versions;
      return response;
    });
    loading = false;
  }

  async function loadMissing(versionId: string) {
    missingLoading = true;
    missingError = await guard("load missing scripts", async () => {
      const { data, response } = await api.GET("/api/projects/{projectId}/versions/{versionId}/symbols/missing", {
        params: { path: { projectId, versionId } },
        ...timeout(),
      });
      // Drop a late answer for a release the user has already moved away from.
      if (data && data.versionId === selected?.versionId) missing = data;
      return response;
    });
    missingLoading = false;
  }

  function select(v: SymbolVersion) {
    selectedId = v.versionId;
    notice = null;
    window.history.replaceState({}, "", window.location.pathname + withVersionParam(window.location.search, v.versionId));
  }

  function chooseFor(file: string) {
    target = file;
    fileInput?.click();
  }

  function onFileChosen(e: Event) {
    const f = (e.currentTarget as HTMLInputElement).files?.[0] ?? null;
    mapFile = f;
    notice = null;
    if (f && !target.trim()) target = generatedFileFor(f.name);
  }

  async function upload(e: Event) {
    e.preventDefault();
    if (!selected || !mapFile || !target.trim()) return;
    const text = await mapFile.text();
    const problem = sourceMapProblem(text);
    if (problem) {
      notice = { ok: false, text: problem };
      return;
    }
    uploading = true;
    const file = target.trim();
    const versionId = selected.versionId;
    const { error: refusal, response } = await api.PUT("/api/projects/{projectId}/versions/{versionId}/symbols", {
      params: { path: { projectId, versionId }, query: { file } },
      // Send the map exactly as uploaded: it is already JSON, so skip the client's JSON.stringify.
      body: text as unknown,
      bodySerializer: (b: unknown) => b as string,
      ...timeout(),
    });
    uploading = false;
    // A refusal carries problem details whose detail says why (a 413 states the size limit): show that.
    notice = response.ok
      ? { ok: true, text: `Source map for ${file} uploaded.` }
      : { ok: false, text: requestFailure("Upload", response.status, response.statusText, refusal) };
    if (response.ok) {
      mapFile = null;
      target = "";
      if (fileInput) fileInput.value = "";
      await refresh();
    }
  }

  async function remove(file: string) {
    if (!selected || !confirm(`Delete the source map for ${file} in ${versionLabel(selected)}?`)) return;
    deleting = file;
    const versionId = selected.versionId;
    const err = await guard("delete source map", async () => {
      const { response } = await api.DELETE("/api/projects/{projectId}/versions/{versionId}/symbols", {
        params: { path: { projectId, versionId }, query: { file } },
        ...timeout(),
      });
      return response;
    });
    deleting = null;
    notice = err ? { ok: false, text: `Delete failed (${err}).` } : { ok: true, text: `Source map for ${file} deleted.` };
    if (!err) await refresh();
  }

  // Reloading the overview re-derives the selected release, which re-runs the missing-scripts load below.
  async function refresh() {
    await loadOverview();
  }

  $effect(() => {
    loadOverview();
  });

  // Load the missing scripts whenever the selected release changes.
  $effect(() => {
    const id = selected?.versionId;
    missing = null;
    if (id) loadMissing(id);
  });
</script>

<header class="surface-head">
  <h1>Symbols</h1>
  <p class="muted sub">Source maps de-minify browser stack traces. Each map belongs to one script of one release.</p>
</header>

{#if loading && versions.length === 0}
  <LoadingState rows={4} />
{:else if error}
  <ErrorState message={`Could not load symbols (${error}).`} onretry={loadOverview} />
{:else if versions.length === 0}
  <EmptyState message="No releases seen for this project yet. Releases appear once telemetry carrying a service.version arrives." />
{:else}
  <div class="layout">
    <section class="panel releases" aria-label="Releases">
      <h2 class="h list-h">Releases</h2>
      {#each versions as v (v.versionId)}
        <button class="rel" class:on={selected?.versionId === v.versionId} onclick={() => select(v)}>
          <span class="mono rel-name">{versionLabel(v)}</span>
          <span class="ct">{v.maps.length}</span>
        </button>
      {/each}
    </section>

    {#if selected}
      <div class="detail">
        {#if notice}<p class="notice" class:bad={!notice.ok} role="status">{notice.text}</p>{/if}

        <Panel label={`Source maps · ${versionLabel(selected)}`} pad={false}>
          {#if selected.maps.length === 0}
            <p class="muted empty">No source maps uploaded for this release.</p>
          {:else}
            <div class="tr th"><span>Script</span><span>Size</span><span>Uploaded</span><span>By</span><span></span></div>
            {#each selected.maps as m (m.id)}
              <div class="tr">
                <span class="mono cell">{m.generatedFile}</span>
                <span class="num">{bytes(m.bytes)}</span>
                <span class="muted" title={m.uploadedAtUtc}>{timeAgo(m.uploadedAtUtc)}</span>
                <span class="muted cell">{m.uploadedBy ?? "unknown"}</span>
                <span class="acts">
                  <button class="btn" disabled={!canEdit} onclick={() => chooseFor(m.generatedFile)}>Replace</button>
                  <button class="btn" disabled={!canEdit || deleting === m.generatedFile} onclick={() => remove(m.generatedFile)}>Delete</button>
                </span>
              </div>
            {/each}
          {/if}
        </Panel>

        <Panel label="Scripts without a source map" pad={false}>
          {#if missingLoading && !missing}
            <LoadingState rows={2} />
          {:else if missingError}
            <ErrorState message={`Could not check captured stack traces (${missingError}).`} onretry={() => loadMissing(selected.versionId)} />
          {:else if missing}
            <p class="muted summary">{missingSummary(missing)}</p>
            {#each missing.scripts as s (s.file)}
              <div class="tr miss">
                <span class="mono cell">{s.file}</span>
                <span class="muted">in {int64(s.stacks)} stack trace{int64(s.stacks) === 1 ? "" : "s"}</span>
                <span class="acts">
                  <button class="btn pri" disabled={!canEdit} onclick={() => chooseFor(s.file)}>Upload map</button>
                </span>
              </div>
            {/each}
          {/if}
        </Panel>

        <Panel label="Upload a source map">
          {#if !canEdit}
            <p class="locked-row"><LockedReason reason="Uploading, replacing and deleting source maps needs the Editor role." /></p>
          {/if}
          <form class="upload" onsubmit={upload}>
            <label class="grow">
              <span class="lbl">Map file</span>
              <span class="field"><input bind:this={fileInput} type="file" accept=".map,application/json" disabled={!canEdit} onchange={onFileChosen} /></span>
            </label>
            <label class="grow">
              <span class="lbl">For script</span>
              <span class="field"><input bind:value={target} placeholder="app.min.js" disabled={!canEdit} /></span>
            </label>
            <button class="btn pri" disabled={!canEdit || uploading || !mapFile || !target.trim()}>
              {uploading ? "Uploading…" : replacing ? "Replace map" : "Upload map"}
            </button>
          </form>
          <p class="muted hint">
            The script name is the file name the browser loaded (query strings are ignored), e.g. <span class="mono">app.min.js</span> for
            <span class="mono">https://host/assets/app.min.js?v=3</span>. Uploading again for the same script replaces its map.
          </p>
        </Panel>

        <Panel label="Upload from CI">
          <p class="ci-text">
            Upload maps from your build pipeline rather than by hand. CI uploads authenticate with a machine identity issued by
            your IdP, given the Editor role here; see <a href={DOCS_URL} target="_blank" rel="noopener noreferrer">docs/deployment.md</a>
            for setting one up. The job then runs, per script:
          </p>
          <pre class="mono cmd">{ciUploadCommand(window.location.origin, projectId, selected.versionId)}</pre>
        </Panel>
      </div>
    {/if}
  </div>
{/if}

<style>
  .surface-head h1 {
    margin: 0;
  }
  .sub {
    margin: var(--gap-1) 0 0;
  }
  .layout {
    display: grid;
    grid-template-columns: minmax(180px, 260px) minmax(0, 1fr);
    gap: var(--gap-4);
    align-items: start;
  }
  @media (max-width: 760px) {
    .layout {
      grid-template-columns: minmax(0, 1fr);
    }
  }
  .releases {
    display: flex;
    flex-direction: column;
    padding: var(--gap-2) 0;
  }
  .list-h {
    padding: 0 var(--gap-4) var(--gap-2);
    margin: 0;
  }
  .rel {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: var(--gap-2);
    padding: 7px var(--gap-4);
    background: none;
    border: 0;
    color: var(--text);
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  .rel:hover {
    background: var(--surface-hover);
  }
  .rel.on {
    background: var(--surface-sel);
  }
  .rel-name {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .detail {
    display: flex;
    flex-direction: column;
    gap: var(--gap-4);
    min-width: 0;
  }
  .notice {
    margin: 0;
    color: var(--res-fg);
  }
  .notice.bad {
    color: var(--err);
  }
  .empty,
  .summary {
    margin: 0;
    padding: var(--gap-3) var(--gap-4);
  }
  .tr {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 80px 90px minmax(0, 160px) auto;
    gap: var(--gap-3);
    align-items: center;
    padding: 8px var(--gap-4);
    border-top: 1px solid var(--divider);
  }
  .tr.miss {
    grid-template-columns: minmax(0, 1fr) auto auto;
  }
  .th {
    font-size: var(--fs-label);
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: var(--muted);
    font-weight: 600;
    border-top: 0;
  }
  .cell {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .acts {
    display: flex;
    gap: var(--gap-2);
    justify-content: flex-end;
  }
  .upload {
    display: flex;
    gap: var(--gap-2);
    flex-wrap: wrap;
    align-items: flex-end;
  }
  .grow {
    flex: 1;
    min-width: 200px;
    display: flex;
    flex-direction: column;
    gap: var(--gap-1);
  }
  .lbl {
    font-size: var(--fs-label);
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: var(--muted);
    font-weight: 600;
  }
  .locked-row {
    margin: 0 0 var(--gap-3);
  }
  .hint {
    margin: var(--gap-3) 0 0;
    font-size: 12px;
  }
  .ci-text {
    margin: 0 0 var(--gap-3);
  }
  .cmd {
    margin: 0;
    padding: var(--gap-3);
    background: var(--bg-sunken);
    border-radius: var(--r-ctl);
    overflow-x: auto;
    white-space: pre;
    color: var(--text-2);
  }
</style>
