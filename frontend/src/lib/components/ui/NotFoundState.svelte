<script lang="ts">
  import { link } from "../../router.svelte";

  // A thing the address names does not exist (TOBS-146): a project, a trace or a replay session the API answered
  // 404 for. Said plainly, with a way back, instead of an empty page that reads as a real, quiet one.
  interface Props {
    title: string;
    /** Why it might be missing, in one or two sentences. */
    message: string;
    /** Where to go instead; both or neither. */
    href?: string;
    linkLabel?: string;
  }
  let { title, message, href, linkLabel }: Props = $props();
</script>

<div class="notfound" data-not-found>
  <h1>{title}</h1>
  <p class="muted">{message}</p>
  {#if href && linkLabel}
    <a class="btn" {href} use:link data-keep-filters="true">{linkLabel}</a>
  {/if}
</div>

<style>
  .notfound {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: var(--gap-3);
    padding: var(--gap-5) var(--gap-4);
    text-align: center;
  }
  h1 {
    margin: 0;
  }
  p {
    margin: 0;
    max-width: 52ch;
  }
</style>
