<script lang="ts">
  // An Issue's short id (TOBS-65), e.g. ISS-1042, as the list, the detail header and the replay pills show it. An
  // Issue that has no number yet shows the start of its id instead, marked so it is not mistaken for a key.
  import { issueKey, issueLabel } from "../../issueKey";

  interface Props {
    id?: string | null;
    shortId?: number | string | null;
    /** Extra classes for the span (e.g. "muted"). */
    class?: string;
  }
  let { id = null, shortId = null, class: cls = "" }: Props = $props();

  const key = $derived(issueKey(shortId));
  const text = $derived(issueLabel({ id, shortId }));
</script>

<span class="mono issue-key {cls}" class:unnumbered={!key} title={id ? `Issue id ${id}` : undefined} data-issue-key={key ?? ""}>{text}</span>

<style>
  .issue-key { white-space: nowrap; }
  .unnumbered { opacity: 0.85; }
</style>
