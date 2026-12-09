<script lang="ts">
  // What each enabled channel did with one recorded alert (TOBS-99), one chip per channel: "slack: Failed", with
  // the reason in the tooltip. Shared by the Alerts page (issue alerts) and the Storage & health event log (health
  // alerts, TOBS-101), so both read the same. An alert with no deliveries fired while no channel was enabled.
  import { deliveryTitle, outcomeLabel, outcomeTone, type DeliveryLike } from "../../alerts";

  interface Props {
    deliveries: readonly DeliveryLike[];
  }
  let { deliveries }: Props = $props();
</script>

<span class="deliveries">
  {#if deliveries.length === 0}
    <span class="delivery muted" title="No notification channel was enabled when this alert fired.">No channel enabled</span>
  {:else}
    {#each deliveries as d (d.channel)}
      <span class="delivery {outcomeTone(d.outcome)}" title={deliveryTitle(d)} data-outcome={d.outcome}>{d.channel}: {outcomeLabel(d.outcome)}</span>
    {/each}
  {/if}
</span>

<style>
  .deliveries {
    display: flex;
    flex-wrap: wrap;
    gap: var(--gap-2);
    font-size: var(--fs-label);
  }
  .delivery.ok {
    color: var(--res-fg);
  }
  .delivery.err {
    color: var(--err);
  }
  .delivery.warn {
    color: var(--warn);
  }
  .delivery.muted {
    color: var(--muted);
  }
</style>
