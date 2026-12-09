<script lang="ts">
  // The issue-detail stack trace (README 7.2, TOBS-27). Header: the Symbolicated pill with its source descriptor,
  // or a warning pill and a link to the release's Symbols settings when its bundles have no source map. In-app
  // frames are expanded with their source context (failing line highlighted) when the map embeds the source;
  // framework frames collapse behind "N framework frames". "Raw" shows the trace exactly as captured.
  import { link } from "../router.svelte";
  import { contextRows, frameLocation, splitFrames, symbolicationStatus, symbolsHref, type StackView } from "../stacktrace";

  interface Props {
    projectId: string;
    stack: StackView | null;
  }
  let { projectId, stack }: Props = $props();

  let showFramework = $state(false);
  let showRaw = $state(false);

  const split = $derived(splitFrames(stack?.frames ?? []));
  const status = $derived(stack ? symbolicationStatus(stack) : null);
</script>

{#if stack && status && stack.frames.length > 0}
  <div class="st-head">
    {#if status.warn}
      <span class="pill regr" title={status.detail ?? undefined}>{status.label}</span>
      <a class="symbols-link" href={symbolsHref(projectId, stack.versionId)} use:link>Upload source maps</a>
    {:else}
      <span class="pill {status.kind === 'symbolicated' ? 'res' : 'muted-pill'}">{status.label}</span>
    {/if}
    {#if status.detail}<span class="muted st-src">{status.detail}</span>{/if}
    <button class="btn raw-btn" onclick={() => (showRaw = !showRaw)}>{showRaw ? "Frames" : "Raw"}</button>
  </div>
  {#if stack.message}<p class="muted mono st-msg">{stack.errorType ? `${stack.errorType}: ` : ""}{stack.message}</p>{/if}
  {#if showRaw}
    <pre class="raw mono">{stack.raw}</pre>
  {:else}
    <div class="frames">
      {#each split.inApp as f, i (i)}
        {@const rows = contextRows(f)}
        <div class="frame-block">
          <div class="frame">
            <span class="fn mono">{f.function}</span>
            <span class="loc mono muted">
              {frameLocation(f) ?? ""}
              {#if f.generated}<span class="gen" title="minified location">({f.generated})</span>{/if}
            </span>
          </div>
          {#if rows.length > 0}
            <div class="ctx mono">
              {#each rows as r (r.n)}<div class="ctx-line" class:failing={r.failing}><span class="ln">{r.n}</span>{r.text}</div>{/each}
            </div>
          {/if}
        </div>
      {/each}
      {#if split.framework.length > 0}
        <button class="fw-toggle" onclick={() => (showFramework = !showFramework)}>{showFramework ? "Hide" : "Show"} {split.framework.length} framework frame{split.framework.length === 1 ? "" : "s"}</button>
        {#if showFramework}
          {#each split.framework as f, i (i)}
            <div class="frame fw"><span class="fn mono">{f.function}</span>{#if frameLocation(f)}<span class="loc mono muted">{frameLocation(f)}</span>{/if}</div>
          {/each}
        {/if}
      {/if}
    </div>
  {/if}
{:else}
  <p class="muted small">No stack trace captured on this issue's occurrences. Browser errors and exceptions with a captured <span class="mono">exception.stacktrace</span> show frames here.</p>
{/if}

<style>
  .st-head { display: flex; align-items: center; gap: var(--gap-2); margin-bottom: var(--gap-2); flex-wrap: wrap; }
  .st-src { font-size: 12px; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .symbols-link { font-size: 12px; color: var(--accent); }
  .st-msg { margin: 0 0 var(--gap-3); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .raw-btn { margin-left: auto; }
  .raw { margin: 0; padding: var(--gap-3); background: var(--bg-sunken); border-radius: var(--r-ctl); overflow-x: auto; white-space: pre; color: var(--text-2); }
  .frames { display: flex; flex-direction: column; }
  .frame-block { margin-bottom: 3px; }
  .frame { display: flex; justify-content: space-between; gap: var(--gap-3); padding: 7px 10px; border-left: 2px solid var(--accent); background: var(--surface); border-radius: 0 var(--r-tag) var(--r-tag) 0; margin-bottom: 3px; }
  .frame.fw { border-left-color: var(--divider); opacity: 0.75; }
  .fn { color: var(--text); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .loc { white-space: nowrap; }
  .gen { margin-left: 6px; opacity: 0.7; }
  .ctx { margin: 0 0 6px; padding: 6px 0; background: var(--bg-sunken); border-radius: var(--r-ctl); overflow-x: auto; color: var(--text-2); font-size: 12px; }
  .ctx-line { padding: 0 10px; white-space: pre; }
  .ctx-line.failing { background: var(--regr-wash); color: var(--text); border-left: 2px solid var(--regr-fg); padding-left: 8px; }
  .ln { display: inline-block; min-width: 3ch; margin-right: 12px; text-align: right; color: var(--muted); user-select: none; }
  .fw-toggle { background: none; border: 0; color: var(--accent); cursor: pointer; font: inherit; text-align: left; padding: 6px 0; }
</style>
