<script lang="ts">
  // Storage & health (README 7.8): the pipeline-health dashboard, matched to the design. Live data where the API
  // can source it (Valkey, Postgres, pipeline, KPIs, per-component CPU/memory/restarts/uptime from the k8s metrics
  // API, and from TOBS-33 the throughput, freshness and raw-bucket lag history from the rollup plus the retention
  // schedule the evaluator reports, and the persisted health-event log the API's health watcher keeps). What has
  // no honest source yet (volume capacity, replay throughput) shows "not collected" rather than fabricated
  // numbers. Polls every 15s while visible. Each logged event that raised an alert shows what every channel did with
  // it (TOBS-101), rendered as the Alerts page renders issue alerts; an admin's "send to a channel" is listed there too,
  // labelled as a manual send (TOBS-102), and the log reloads after a send so it appears straight away.
  import { api } from "../../api/client";
  import type { components } from "../../api/schema";
  import LoadingState from "../../components/ui/LoadingState.svelte";
  import ErrorState from "../../components/ui/ErrorState.svelte";
  import Icon from "../../components/ui/Icon.svelte";
  import HealthChart from "../../components/ui/HealthChart.svelte";
  import DeliveryList from "../../components/alerts/DeliveryList.svelte";
  import { healthAlertLabel, healthAlertTitle } from "../../alerts";
  import { bytes, int64, timeAgo } from "../../format";
  import { age, bannerLink, clickHouseCard, componentLabel, duckDbCard, evaluatorCard, eventDuration, eventStatus, eventTime, keep, kpiTiles, mixedStores, num, rate, seconds, sendableChannels, severityName, stageClass, stageLabel, storeName, until } from "../../health";

  type Health = components["schemas"]["HealthView"];
  type HealthEvents = components["schemas"]["HealthEventsView"];
  type Channel = { type: string; label: string };
  type HistoryWindow = "1h" | "6h" | "24h";
  const windows: HistoryWindow[] = ["1h", "6h", "24h"];

  let data = $state<Health | null>(null);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let autoRefresh = $state(true);
  let checkedAt = $state<number>(Date.now());
  let tick = $state(0); // drives the "checked Ns ago" label
  let win = $state<HistoryWindow>("1h");
  let events = $state<HealthEvents | null>(null);
  let eventsError = $state<string | null>(null);
  let channels = $state<Channel[] | null>(null);
  let channelsError = $state<string | null>(null);
  let sendingFor = $state<string | null>(null); // event id whose send menu is open
  let sendChoice = $state<string>("");
  let sendBusy = $state(false);
  let sendResult = $state<Record<string, { ok: boolean; text: string }>>({});

  const statusClass: Record<string, string> = { ok: "ok", warn: "warn", crit: "crit", off: "off", healthy: "ok", degraded: "warn", critical: "crit" };
  function pill(s: string): string {
    return statusClass[s] ?? "off";
  }
  const checkedAgo = $derived.by(() => {
    void tick;
    return Math.max(0, Math.round((Date.now() - checkedAt) / 1000));
  });

  async function loadEvents() {
    const { data: d, response } = await api.GET("/api/health/events", { params: { query: { hours: 24 } } });
    if (d) {
      events = d;
      eventsError = null;
    } else {
      eventsError = `${response.status} ${response.statusText}`;
    }
  }

  async function openSend(id: string) {
    sendingFor = sendingFor === id ? null : id;
    if (channels === null) {
      const { data: d, response } = await api.GET("/api/channels");
      if (d) {
        channels = sendableChannels(d.channels);
        channelsError = null;
      } else {
        channelsError = `${response.status} ${response.statusText}`;
      }
    }
    sendChoice = channels?.[0]?.type ?? "";
  }

  async function send(id: string) {
    if (!sendChoice) return;
    sendBusy = true;
    const { data: d, response } = await api.POST("/api/health/events/{id}/send/{type}", { params: { path: { id: Number(id), type: sendChoice } } });
    const label = channels?.find((c) => c.type === sendChoice)?.label ?? sendChoice;
    sendResult = {
      ...sendResult,
      [id]: d ? { ok: d.ok, text: d.ok ? `Sent to ${label}.` : `Not sent: ${d.error ?? "unknown error"}` } : { ok: false, text: `Not sent (${response.status}).` },
    };
    sendBusy = false;
    sendingFor = null;
    // The send is recorded against the event (TOBS-102): reload the log so it appears under the event.
    if (d) await loadEvents();
  }

  async function load() {
    error = null;
    loadEvents();
    const { data: d, response } = await api.GET("/api/health/overview", { params: { query: { window: win } } });
    if (d) {
      data = d;
      checkedAt = Date.now();
    } else {
      error = `${response.status} ${response.statusText}`;
    }
    loading = false;
  }

  $effect(() => {
    load();
    const poll = window.setInterval(() => {
      if (autoRefresh && document.visibilityState === "visible") load();
    }, 15000);
    const label = window.setInterval(() => (tick = Date.now()), 1000);
    return () => {
      window.clearInterval(poll);
      window.clearInterval(label);
    };
  });

  function copyDiagnostics() {
    try {
      navigator.clipboard.writeText(JSON.stringify(data, null, 2));
    } catch {
      /* clipboard blocked */
    }
  }
  function pickWindow(w: HistoryWindow) {
    if (w === win) return;
    win = w;
    load();
  }
  // Every panel reads the one tier record the API reports (TOBS-147), so none can contradict another.
  const tiles = $derived(data ? kpiTiles(data.kpis, data.tiers, data.history?.freshnessTargetSec ?? 10) : []);
  const duck = $derived(data ? duckDbCard(data.tiers) : null);
  const clickHouse = $derived(data ? clickHouseCard(data.tiers) : null);
  // What the evaluator itself reports it writes to and drains (TOBS-206), which can differ from the API's own dials.
  const evaluator = $derived(data ? evaluatorCard(data.tiers) : null);
  const link = $derived(data ? bannerLink(data.tiers, int64(data.valkey?.laggingCount ?? 0)) : null);
  function perSec(v: number | string | null | undefined): string {
    return `${rate(v)}/s`;
  }
  function pct(used: number, max: number): number {
    return max > 0 ? Math.min(100, Math.round((used / max) * 100)) : 0;
  }
</script>

<header class="head">
  <div class="titles">
    <h1>Storage &amp; health</h1>
    <span class="muted">Instance-wide · every project shares this pipeline</span>
  </div>
  <div class="controls">
    <span class="muted small">Checked {checkedAgo}s ago</span>
    <label class="chk"><input type="checkbox" bind:checked={autoRefresh} /> Auto-refresh 15s</label>
    <button class="btn" onclick={copyDiagnostics}>Copy diagnostics</button>
  </div>
</header>

{#if loading}
  <LoadingState rows={8} />
{:else if error}
  <ErrorState message={`Could not load health (${error}).`} onretry={load} />
{:else if data}
  <!-- Overall status -->
  {#if data.overallStatus === "healthy"}
    <p class="all-ok"><span class="dot"></span> All systems healthy</p>
  {:else}
    <section class="banner {pill(data.overallStatus)}">
      <span class="pill {pill(data.overallStatus)}"><Icon name="alert" size={12} />{data.overallStatus === "critical" ? "Critical" : "Degraded"}</span>
      <p class="msg">{data.overallMessage}</p>
      {#if link}<a class="btn" href={link.href}>{link.label}</a>{/if}
    </section>
  {/if}

  <!-- KPI tiles -->
  <div class="tiles">
    {#each tiles as t (t.key)}
      <div class="tile" data-kpi={t.key}><span class="h">{t.label}</span><span class="big">{t.value}{#if t.unit}<span class="unit">{t.unit}</span>{/if}</span><span class="muted small">{t.note}</span></div>
    {/each}
  </div>

  <!-- Pipeline -->
  <section class="panel pad pipeline">
    <div class="row-between"><h2 class="h">Ingest pipeline · live</h2></div>
    <div class="stages">
      {#each data.pipeline as stage, i (stage.name)}
        <div class="stage {stageClass(stage.status)}">
          <div class="stage-top">
            <strong>{stage.name}</strong>
            {#if stage.tag}<span class="tag">{stage.tag}</span>{/if}
            <span class="pill {pill(stage.status)}" style="margin-left:auto">{stageLabel(stage.status, stage.reason)}</span>
          </div>
          {#each stage.facts as f (f)}<span class="muted small">{f}</span>{/each}
        </div>
        {#if i < data.pipeline.length - 1}
          <div class="flow"><Icon name="chevron-right" size={16} /></div>
        {/if}
      {/each}
    </div>
  </section>

  <!-- History (TOBS-33): throughput small multiples, then freshness and raw-bucket wait, one series per chart -->
  <section class="history">
    <div class="row-between">
      <h2 class="section-title">Throughput &amp; freshness <span class="muted small">bucketed by event time, from the rollup</span></h2>
      <div class="seg" role="group" aria-label="Chart window">
        {#each windows as w (w)}
          <button class="seg-btn" class:on={win === w} aria-pressed={win === w} onclick={() => pickWindow(w)}>{w}</button>
        {/each}
      </div>
    </div>
    {#if data.history}
      {@const h = data.history}
      <div class="panel pad">
        <h3 class="h">Throughput by signal <span class="muted small">events/s, each on its own scale</span></h3>
        <div class="multiples">
          {#each h.throughput as t (t.signal)}
            {#if t.perSecond}
              <HealthChart label={t.label} values={t.perSecond} startUnixNano={h.startUnixNano} bucketSeconds={h.bucketSeconds} format={perSec} empty="No events in this window" />
            {:else}
              <div class="nochart"><span class="small muted2">{t.label}</span><span class="muted small">{t.note ?? "Not collected yet."}</span></div>
            {/if}
          {/each}
        </div>
      </div>
      <div class="multiples two">
        <div class="panel pad">
          <HealthChart label="Freshness p95 · received → queryable" values={h.freshnessP95Sec} startUnixNano={h.startUnixNano} bucketSeconds={h.bucketSeconds} format={seconds} threshold={num(h.freshnessTargetSec)} thresholdLabel={`target ${seconds(h.freshnessTargetSec)}`} empty="No admissions recorded in this window" />
        </div>
        <div class="panel pad">
          <HealthChart label="Raw-bucket wait · longest per bucket" values={h.rawBucketWaitMaxSec} startUnixNano={h.startUnixNano} bucketSeconds={h.bucketSeconds} format={seconds} threshold={num(h.lagThresholdSec)} thresholdLabel={`lag threshold ${seconds(h.lagThresholdSec)}`} empty="No admissions recorded in this window" />
          <p class="muted small foot-note">How long events sat in the raw bucket before the evaluator admitted them. A rising line with pending entries in Valkey means the evaluator is falling behind.</p>
        </div>
      </div>
    {:else}
      <div class="panel pad"><p class="muted">History is not collected yet: the rollup has no data to read (the evaluator creates and fills it on admit).</p></div>
    {/if}
  </section>

  <!-- Valkey: only when it is configured (on the floor tier the raw bucket is the file spool, as the pipeline says) -->
  {#if data.tiers.valkey}
  <section id="streams" class="valkey">
    <div class="row-between"><h2 class="section-title">Valkey <span class="muted small">memory streams between the collector and the evaluator</span></h2>{#if data.valkey && int64(data.valkey.laggingCount) > 0}<span class="pill warn">{data.valkey.laggingCount} stream lagging</span>{/if}</div>
    {#if data.valkey}
      <div class="valkey-grid">
        <div class="panel pad server">
          <h3 class="h">Server</h3>
          <div class="usage">
            <div class="row-between"><span>Memory</span><span class="mono">{bytes(data.valkey.server.usedMemoryBytes)}{int64(data.valkey.server.maxMemoryBytes) > 0 ? ` of ${bytes(data.valkey.server.maxMemoryBytes)}` : ""}</span></div>
            {#if int64(data.valkey.server.maxMemoryBytes) > 0}<div class="bar"><span style="width:{pct(int64(data.valkey.server.usedMemoryBytes), int64(data.valkey.server.maxMemoryBytes))}%;background:var(--res-fg)"></span></div>{/if}
          </div>
          <div class="kvs">
            <div class="kv"><span class="muted">Eviction policy</span><span class="mono">{data.valkey.server.evictionPolicy}</span></div>
            <div class="kv"><span class="muted">Persistence</span><span class="mono">{data.valkey.server.persistence}</span></div>
            <div class="kv"><span class="muted">Ops/s</span><span class="mono">{int64(data.valkey.server.opsPerSec).toLocaleString()}</span></div>
            <div class="kv"><span class="muted">Clients</span><span class="mono">{data.valkey.server.clients}</span></div>
            <div class="kv"><span class="muted">Version · uptime</span><span class="mono">{data.valkey.server.version} · {Number(data.valkey.server.uptimeDays).toFixed(0)}d</span></div>
          </div>
        </div>
        <div class="panel streams">
          <div class="scroll-x"><div class="st-wrap">
            <div class="st th"><span>Stream</span><span class="num">Length</span><span class="num">Pending</span><span class="num">Consumers</span><span>Status</span></div>
            {#each data.valkey.streams as s (s.name)}
              <div class="st" class:warnrow={s.status === "warn"}>
                <span class="mono">{s.name}</span>
                <span class="num mono">{int64(s.length).toLocaleString()}</span>
                <span class="num mono" class:warntext={s.status === "warn"}>{int64(s.pending).toLocaleString()}</span>
                <span class="num mono">{s.consumers} of {s.consumersExpected}</span>
                <span><span class="pill {pill(s.status)}">{s.status === "ok" ? "OK" : "Lagging"}</span></span>
              </div>
            {/each}
          </div></div>
          <p class="muted small foot">Trimmed with <span class="mono">MAXLEN ~</span>. Pending = unacknowledged entries in the <span class="mono">evaluator</span> consumer group. In/s, out/s and lag-seconds need rate history (not collected yet).</p>
        </div>
      </div>
    {:else}
      <div class="panel pad"><p class="muted">Valkey is unreachable from the API.</p></div>
    {/if}
  </section>
  {/if}

  <!-- Storage tiers -->
  <section class="tiers">
    <h2 class="section-title">Storage tiers</h2>
    <div class="tier-grid">
      <div class="panel pad">
        <div class="tier-head"><strong>Postgres</strong><span class="tag">write store · system of record</span><span class="pill {data.postgres ? 'ok' : 'crit'}" style="margin-left:auto">{data.postgres ? "Healthy" : "Down"}</span></div>
        {#if data.postgres}
          <div class="usage"><div class="row-between"><span>Connections</span><span class="mono">{data.postgres.connections} of {data.postgres.maxConnections}</span></div><div class="bar"><span style="width:{pct(int64(data.postgres.connections), int64(data.postgres.maxConnections))}%;background:var(--res-fg)"></span></div></div>
          <div class="kvs">
            <div class="kv"><span class="muted">Database size</span><span class="mono">{bytes(data.postgres.dbSizeBytes)}</span></div>
            <div class="kv"><span class="muted">Cache hit ratio</span><span class="mono">{(Number(data.postgres.cacheHitRatio) * 100).toFixed(1)}%</span></div>
            <div class="kv"><span class="muted">Version</span><span class="mono">{data.postgres.version}</span></div>
          </div>
          <h3 class="h" style="margin-top:4px">Largest tables</h3>
          {#each data.postgres.largestTables as t (t.name)}
            <div class="table-bar"><span class="mono">{t.name}</span><div class="bar"><span style="width:{pct(int64(t.bytes), int64(data.postgres.largestTables[0]?.bytes ?? 1))}%;background:var(--accent)"></span></div><span class="mono num">{bytes(t.bytes)}</span></div>
          {/each}
        {/if}
      </div>
      {#if duck}
      <div class="panel pad" class:dashed={duck.dashed} data-tier="duckdb">
        <div class="tier-head"><strong class:muted2={duck.dashed}>DuckDB</strong><span class="tag">read store · in-process · optional</span><span class="pill {duck.pill}" style="margin-left:auto">{duck.label}</span></div>
        {#if data.tiers.duckDb}
          <div class="kvs">
            <div class="kv"><span class="muted">Mode</span><span class="mono">active (reads Postgres)</span></div>
            <div class="kv"><span class="muted">Read store dial</span><span class="mono">{data.tiers.readStore}</span></div>
            <div class="kv"><span class="muted">Copies</span><span>one per API instance</span></div>
            <div class="kv"><span class="muted">Query p95 · behind Postgres</span><span class="muted">not collected yet</span></div>
          </div>
        {:else}
          <p class="dim">{duck.note}</p>
        {/if}
      </div>
      {/if}
      {#if evaluator}
      <div class="panel pad" data-tier="evaluator">
        <div class="tier-head"><strong>Evaluator</strong><span class="tag">what it writes to · reported by the evaluator</span><span class="pill {evaluator.pill}" style="margin-left:auto">{evaluator.label}</span></div>
        <div class="kvs">
          <div class="kv"><span class="muted">Writes to</span><span class="mono" data-kv="writes">{evaluator.writes}</span></div>
          <div class="kv"><span class="muted">Raw bucket</span><span class="mono" data-kv="raw-bucket">{evaluator.rawBucket}</span></div>
          {#if evaluator.reportedAt}<div class="kv"><span class="muted">Reported</span><span class="mono">{timeAgo(evaluator.reportedAt)}</span></div>{/if}
        </div>
        {#each evaluator.warnings as w (w)}<p class="small warntext" data-evaluator-warning>{w}</p>{/each}
        {#if evaluator.note}<p class="muted small">{evaluator.note}</p>{/if}
      </div>
      {/if}
      {#if clickHouse}
      <div class="panel pad" class:dashed={clickHouse.dashed} data-tier="clickhouse">
        <div class="tier-head"><strong class:muted2={clickHouse.dashed}>ClickHouse</strong><span class="tag">analytical tier · optional</span><span class="pill {clickHouse.pill}" style="margin-left:auto">{clickHouse.label}</span></div>
        <p class="dim">{clickHouse.note}</p>
        {#if !data.tiers.clickHouse}<p class="muted small">Consider it when query times or Postgres growth become the bottleneck. It's switched on in deployment configuration, not from this page.</p>{/if}
      </div>
      {/if}
    </div>
  </section>

  <!-- Retention + Components -->
  <div class="two-col">
    {#if data.retention}
    {@const r = data.retention}
    {@const tagStores = mixedStores(r.types)}
    <section class="panel retention">
      <div class="pad ret-head">
        <h2 class="h">Retention &amp; disk</h2>
        <span class="pill {pill(r.status)}">{r.status === "ok" ? "On schedule" : r.status === "warn" ? "Attention" : "Not reported"}</span>
      </div>
      <div class="pad ret-sched">
        {#if r.lastPurgeAt}
          <span class="small">Last purge <span class="mono">{timeAgo(r.lastPurgeAt)}</span>{r.lastPurgeRemoved != null ? ` · ${int64(r.lastPurgeRemoved).toLocaleString()} rows removed` : ""}</span>
          <span class="small">Next purge <span class="mono">{until(r.nextPurgeAt, Date.now())}</span>{r.intervalMinutes != null ? ` · every ${r.intervalMinutes} min` : ""}</span>
        {/if}
        {#if r.note}<span class="small" class:warntext={r.status === "warn"} class:muted={r.status !== "warn"}>{r.note}</span>{/if}
      </div>
      <div class="scroll-x"><div class="ret-wrap">
        <div class="ret th"><span>Data</span><span class="num">Keep</span><span class="num">Size</span><span class="num">Oldest</span><span>Status</span></div>
        {#each r.types as t (`${storeName(t.store)}:${t.type}`)}
          <div class="ret" class:warnrow={t.status === "warn"}>
            <span>{t.label}{#if tagStores}<span class="store-tag muted small">{storeName(t.store)}</span>{/if}</span>
            <span class="num mono">{keep(t.keepDays)}{#if t.capBytes != null}<span class="cap muted small">max {bytes(t.capBytes)}</span>{/if}</span>
            <span class="num mono">{t.sizeBytes != null ? bytes(t.sizeBytes) : "n/a"}</span>
            <span class="num mono">{t.oldest ? age(t.oldest, Date.now()) : "none"}</span>
            <span title={t.note ?? ""}><span class="pill {pill(t.status)}">{t.status === "ok" ? "OK" : t.status === "warn" ? "Overdue" : "Unknown"}</span></span>
          </div>
        {:else}
          <div class="ret"><span class="muted">Table sizes could not be read from Postgres.</span></div>
        {/each}
      </div></div>
      <div class="pad">
        <div class="usage"><div class="row-between"><span>Postgres database (used)</span><span class="mono">{data.postgres ? bytes(data.postgres.dbSizeBytes) : "n/a"}</span></div></div>
        <p class="muted small">{r.volumeNote}</p>
      </div>
    </section>
    {/if}

    <section id="components" class="panel comp-panel">
      <div class="pad"><h2 class="h">Components</h2></div>
      <div class="scroll-x"><div class="cmp-wrap">
        <div class="cmp th"><span>Component</span><span class="num">Running</span><span>Status</span><span class="num">CPU</span><span class="num">Memory</span><span class="num">Restarts</span><span class="num">Uptime</span></div>
        {#each data.components as c (c.name)}
          <div class="cmp">
            <span class="cname"><span>{c.name}</span><span class="mono muted tiny">{c.subtitle}</span></span>
            <span class="num mono">{c.runningDesired ?? "n/a"}</span>
            <span><span class="pill {pill(c.status)}">{componentLabel(c.status)}</span></span>
            <span class="num mono">{c.cpuMillicores != null ? `${Math.round(Number(c.cpuMillicores))}m` : "n/a"}</span>
            <span class="num mono">{c.memoryBytes ? bytes(c.memoryBytes) : "n/a"}</span>
            <span class="num mono">{c.restarts != null ? c.restarts : "n/a"}</span>
            <span class="num mono">{c.uptime ?? "n/a"}</span>
          </div>
        {/each}
      </div></div>
    </section>
  </div>

  <!-- Health events (TOBS-33): the persisted log the API's health watcher keeps, newest first -->
  <section id="health-events" class="panel events">
    <div class="pad ev-head">
      <h2 class="h">Health events · last 24h</h2>
      <a class="small" href="/admin/channels">Route health alerts to a channel</a>
    </div>
    {#if eventsError}
      <p class="pad muted small">Could not load the health-event log ({eventsError}).</p>
    {:else if !events}
      <p class="pad muted small">Loading…</p>
    {:else}
      {#if !events.watcherEnabled}
        <p class="pad muted small" style="padding-top:0">The health watcher is turned off on this instance (OBSERVER_HEALTH_WATCH_ENABLED), so no new warnings are logged.</p>
      {:else}
        <p class="pad muted small" style="padding-top:0">Checked every {events.intervalSec}s. A warning opens after holding {events.openAfterSec}s and resolves after {events.closeAfterSec}s clear. Times are UTC.</p>
      {/if}
      <div class="scroll-x"><div class="ev-wrap">
        <div class="ev th"><span>Start</span><span>Status</span><span>Component</span><span>Rule</span><span>Severity</span><span>End</span><span class="num">Duration</span><span></span></div>
        {#each events.events as e (e.id)}
          {@const st = eventStatus(e)}
          {@const id = String(e.id)}
          <div class="ev" class:warnrow={e.ongoing && e.severity === "warn"} class:critrow={e.ongoing && e.severity === "crit"}>
            <span class="mono">{eventTime(e.startedAt, Date.now())}</span>
            <span><span class="pill {st.pill}">{st.label}</span></span>
            <span>{e.component}</span>
            <span class="evrule">
              <span>{e.ruleLabel}</span><span class="muted tiny">{e.message}</span>
              {#each e.alerts as a (a.id)}
                <span class="evalert" data-alert-id={a.id} data-manual={a.manual ? "true" : undefined}>
                  <span class="muted tiny" title={healthAlertTitle(a)}>{healthAlertLabel(a)} · {eventTime(a.atUtc, Date.now())}</span>
                  <DeliveryList deliveries={a.deliveries} />
                </span>
              {/each}
            </span>
            <span>{severityName(e.severity)}</span>
            <span class="mono">{e.severity === "info" ? "" : e.ongoing ? "ongoing" : eventTime(e.endedAt, Date.now())}</span>
            <span class="num mono">{eventDuration(e.durationSec)}{e.ongoing ? " so far" : ""}</span>
            <span class="send">
              <button class="btn small" onclick={() => openSend(id)} aria-expanded={sendingFor === id}>Send to a channel</button>
              {#if sendingFor === id}
                {#if channelsError}
                  <span class="muted tiny">Channels unavailable ({channelsError}).</span>
                {:else if channels && channels.length === 0}
                  <span class="muted tiny">No channel is enabled. <a href="/admin/channels">Set one up</a>.</span>
                {:else if channels}
                  <select bind:value={sendChoice} aria-label="Channel">
                    {#each channels as c (c.type)}<option value={c.type}>{c.label}</option>{/each}
                  </select>
                  <button class="btn small" disabled={sendBusy || !sendChoice} onclick={() => send(id)}>Send</button>
                {/if}
              {/if}
              {#if sendResult[id]}<span class="tiny" class:muted={sendResult[id].ok} class:warntext={!sendResult[id].ok}>{sendResult[id].text}</span>{/if}
            </span>
          </div>
        {:else}
          <div class="ev"><span class="muted small">No health events in the last 24 hours.</span></div>
        {/each}
      </div></div>
    {/if}
  </section>
{/if}

<style>
  .head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: var(--gap-3); }
  .titles { display: flex; flex-direction: column; gap: 2px; }
  .titles h1 { margin: 0; }
  .controls { display: flex; flex-wrap: wrap; gap: var(--gap-2); align-items: center; }
  .small { font-size: var(--fs-label); }
  .tiny { font-size: 11px; }
  .chk { display: inline-flex; align-items: center; gap: var(--gap-2); color: var(--text-2); }
  .pad { padding: var(--gap-4); }

  /* status pills (status palette only, always with a label) */
  .pill.ok { background: var(--res-bg); color: var(--res-fg); }
  .pill.warn { background: #33290f; color: var(--warn); }
  .pill.crit { background: var(--err-bg); color: var(--err); }
  .pill.off { background: var(--surface-2); color: var(--text-2); }

  .all-ok { display: flex; align-items: center; gap: var(--gap-2); color: var(--res-fg); margin: 0; }
  .all-ok .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--res-fg); }
  .banner { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-3) var(--gap-4); padding: var(--gap-3) var(--gap-4); border: 1px solid; border-radius: var(--r-panel); }
  .banner.warn { border-color: #5c4a1a; background: #1a160b; }
  .banner.crit { border-color: var(--err-outline); background: var(--err-bg); }
  .banner .msg { margin: 0; flex: 1 1 420px; color: var(--text); }

  .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(200px, 100%), 1fr)); gap: var(--gap-3); }
  .tile { display: flex; flex-direction: column; gap: var(--gap-1); padding: 14px 16px; background: var(--surface); border: 1px solid var(--border); border-radius: var(--r-panel); }
  .big { font-size: 24px; font-weight: 650; letter-spacing: -0.01em; font-variant-numeric: tabular-nums; }
  .unit { font-size: 13px; font-weight: 500; color: var(--muted); }

  .row-between { display: flex; justify-content: space-between; gap: var(--gap-3); flex-wrap: wrap; align-items: baseline; }
  .pipeline { display: flex; flex-direction: column; gap: var(--gap-3); }
  .stages { display: flex; flex-wrap: wrap; align-items: stretch; gap: var(--gap-1); }
  .stage { flex: 1 1 130px; min-width: 0; display: flex; flex-direction: column; gap: 6px; padding: 12px 14px; background: var(--surface); border: 1px solid var(--border); border-radius: var(--r-panel); }
  .stage.w { border-color: #5c4a1a; background: #1a160b; }
  .stage.c { border-color: var(--err-outline); background: var(--err-bg); }
  .stage.x { border-style: dashed; background: transparent; }
  .stage-top { display: flex; align-items: center; gap: 6px; }
  .flow { display: flex; align-items: center; color: var(--muted); }

  .bar { height: 6px; border-radius: 3px; background: var(--table-bg); overflow: hidden; }
  .bar span { display: block; height: 6px; border-radius: 3px; }
  .usage { display: flex; flex-direction: column; gap: 6px; }
  .kvs { display: flex; flex-direction: column; }
  .kv { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: var(--gap-3); padding: 6px 0; border-top: 1px solid var(--divider); align-items: baseline; }

  .section-title { margin: 0; font-size: 16px; }
  .valkey { display: flex; flex-direction: column; gap: var(--gap-3); }
  .valkey-grid { display: flex; flex-wrap: wrap; gap: var(--gap-3); align-items: flex-start; }
  .server { flex: 1 1 280px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-2); }
  .streams { flex: 999 1 560px; min-width: 0; overflow: hidden; }
  .st-wrap { min-width: 560px; }
  .st { display: grid; grid-template-columns: minmax(160px, 1.5fr) 100px 100px 110px 90px; gap: var(--gap-3); align-items: center; padding: 9px 14px; border-top: 1px solid var(--divider); }
  .st.th { border-top: 0; padding: 8px 14px; font-size: var(--fs-label); color: var(--muted); text-transform: uppercase; letter-spacing: 0.06em; font-weight: 600; }
  .warnrow { background: #1a160b; }
  .warntext { color: var(--warn); }
  .foot { margin: 0; padding: 10px 14px; border-top: 1px solid var(--divider); }

  .tiers { display: flex; flex-direction: column; gap: var(--gap-3); }
  .tier-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(320px, 100%), 1fr)); gap: var(--gap-3); }
  .tier-head { display: flex; align-items: center; gap: var(--gap-2); }
  .tier-head strong { font-size: 15px; }
  .dashed { border-style: dashed; background: transparent; }
  .muted2 { color: var(--text-2); }
  .dim { margin: 0; color: var(--text-2); }
  .table-bar { display: grid; grid-template-columns: 110px minmax(0, 1fr) 70px; gap: var(--gap-2); align-items: center; }

  .history { display: flex; flex-direction: column; gap: var(--gap-3); }
  .history .h { margin: 0 0 var(--gap-3); }
  .multiples { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(220px, 100%), 1fr)); gap: var(--gap-4) var(--gap-3); }
  .multiples.two { grid-template-columns: repeat(auto-fit, minmax(min(360px, 100%), 1fr)); }
  .nochart { display: flex; flex-direction: column; gap: 6px; justify-content: center; padding: 8px 0; }
  .foot-note { margin: var(--gap-2) 0 0; }
  .seg { display: inline-flex; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; }
  .seg-btn { background: transparent; border: 0; padding: 4px 12px; color: var(--text-2); cursor: pointer; font: inherit; }
  .seg-btn + .seg-btn { border-left: 1px solid var(--border); }
  .seg-btn.on { background: var(--surface-2); color: var(--text); }
  .retention { overflow: hidden; }
  .ret-head { display: flex; align-items: center; justify-content: space-between; gap: var(--gap-2); padding-bottom: 0; }
  .ret-head .h { margin: 0; }
  .ret-sched { display: flex; flex-direction: column; gap: 2px; padding-top: var(--gap-2); }
  .ret-wrap { min-width: 520px; }
  .ret { display: grid; grid-template-columns: minmax(150px, 1.4fr) 100px 84px 84px 90px; gap: var(--gap-3); align-items: center; padding: 9px 14px; border-top: 1px solid var(--divider); }
  .ret .store-tag { margin-left: 6px; }
  .ret .cap { display: block; }
  .ret.th { padding: 8px 14px; font-size: var(--fs-label); color: var(--muted); text-transform: uppercase; letter-spacing: 0.06em; font-weight: 600; }

  .two-col { display: flex; flex-wrap: wrap; gap: var(--gap-3); align-items: flex-start; }
  .two-col > * { flex: 1 1 400px; min-width: 0; }
  .comp-panel { overflow: hidden; }
  .cmp-wrap { min-width: 680px; }
  .cmp { display: grid; grid-template-columns: minmax(140px, 1.4fr) 80px 104px 72px 92px 76px 88px; gap: var(--gap-3); align-items: center; padding: 9px 14px; border-top: 1px solid var(--divider); }
  .cmp.th { border-top: 0; padding: 8px 14px; font-size: var(--fs-label); color: var(--muted); text-transform: uppercase; letter-spacing: 0.06em; font-weight: 600; }
  .cname { display: flex; flex-direction: column; }

  .tile .big, .big { line-height: 1.1; }

  .events { overflow: hidden; }
  .ev-head { display: flex; align-items: baseline; justify-content: space-between; gap: var(--gap-2); flex-wrap: wrap; }
  .ev-head .h { margin: 0; }
  .ev-wrap { min-width: 980px; }
  .ev { display: grid; grid-template-columns: 96px 92px minmax(100px, 0.8fr) minmax(220px, 2fr) 80px 96px 96px minmax(150px, 1fr); gap: var(--gap-3); align-items: center; padding: 9px 14px; border-top: 1px solid var(--divider); }
  .ev.th { padding: 8px 14px; font-size: var(--fs-label); color: var(--muted); text-transform: uppercase; letter-spacing: 0.06em; font-weight: 600; }
  .evrule { display: flex; flex-direction: column; min-width: 0; }
  .evalert { display: flex; flex-wrap: wrap; align-items: baseline; gap: 2px var(--gap-2); margin-top: 4px; }
  .critrow { background: var(--err-bg); }
  .send { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
  .btn.small { padding: 2px 8px; font-size: var(--fs-label); }
</style>
