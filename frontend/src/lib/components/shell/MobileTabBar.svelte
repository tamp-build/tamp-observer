<script lang="ts">
  // Mobile triage bottom tab bar (README 7.7 / TOBS-31). Shown only at phone width with the design's tabs:
  // Issues, Alerts, Overview, Search (44px+ targets). Search opens the Issues list with its server-side query
  // field focused. Session replay needs a larger screen, so it stays in the menu drawer rather than a tab.
  import { router, link } from "../../router.svelte";
  import Icon from "../ui/Icon.svelte";
  import { mobileTabs } from "../../mobile";

  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  // router.route is replaced on every navigation, so reading it here re-derives the tabs (and the URL's search).
  const items = $derived.by(() => {
    const route = router.route;
    return mobileTabs(router.projectHref(projectId), route.name, window.location.search);
  });
</script>

<nav class="tabbar" aria-label="Sections">
  {#each items as item (item.name)}
    <a href={item.href} use:link data-keep-filters="true" class:on={item.on} aria-current={item.on ? "page" : undefined}>
      <Icon name={item.icon} size={18} />
      <span>{item.label}</span>
    </a>
  {/each}
</nav>

<style>
  .tabbar {
    position: fixed;
    bottom: 0;
    left: 0;
    right: 0;
    z-index: 50;
    display: none;
    background: var(--bg-chrome);
    border-top: 1px solid var(--border);
    padding-bottom: env(safe-area-inset-bottom, 0);
  }
  .tabbar a {
    flex: 1;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 3px;
    min-height: 52px;
    color: var(--text-nav);
    font-size: 11px;
  }
  .tabbar a.on {
    color: var(--accent);
  }
  @media (max-width: 640px) {
    .tabbar {
      display: flex;
    }
  }
</style>
