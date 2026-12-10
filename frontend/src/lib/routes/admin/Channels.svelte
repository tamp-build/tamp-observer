<script lang="ts">
  // Notification channels (README 7.5, TOBS-29). GET /api/channels + PUT /api/channels/config, PUT
  // /api/channels/routing, POST /api/channels/{type}/test. AdministerInstance only. A reachback channel (one that
  // reaches an outside host) is shown disabled with the reason under enforcing/locked, never hidden. Secrets
  // (Slack webhook, Telegram bot token, SMTP password) are never sent to the browser: the field shows only whether one
  // is set, and a blank value on save keeps the stored secret. Each stored secret can also be cleared on purpose
  // (TOBS-219, TOBS-221), for a relay that no longer needs a login or a retired webhook or bot. Clearing a reachback
  // secret, turning an enabled reachback channel off, and blanking the Telegram chat id (TOBS-223) are tightenings, so
  // they stay available under enforcing; a new or changed chat id is refused in the form before it is sent. The
  // SMTP card also carries the TLS choice (TOBS-221), on by default; a login needs it. A save the server refuses
  // (TOBS-148) is a 400 keyed by field: nothing is stored, the form keeps what was typed, and each message shows next
  // to its field.
  import { api } from "../../api/client";
  import type { components } from "../../api/schema";
  import LoadingState from "../../components/ui/LoadingState.svelte";
  import ErrorState from "../../components/ui/ErrorState.svelte";
  import LockedReason from "../../components/access/LockedReason.svelte";
  import { router } from "../../router.svelte";
  import { guard, timeout } from "../../net";
  import { timeAgo } from "../../format";
  import { chatIdRefused, errorKey, INVALID_NOTICE, refusedUnder, routingOutcome, saveOutcome, type FieldErrors } from "../../channels";

  type ChannelsView = components["schemas"]["ChannelsView"];
  type ChannelConfigView = components["schemas"]["ChannelConfigView"];
  type ChannelFieldView = components["schemas"]["ChannelFieldView"];
  type ChannelTestView = components["schemas"]["ChannelTestView"];

  let view = $state<ChannelsView | null>(null);
  let loading = $state(true);
  let error = $state<string | null>(null);

  // Editable form state. Secret fields start blank and only overwrite the stored value when filled.
  let smtp = $state({ enabled: false, host: "", from: "", to: "", username: "", password: "", clearPassword: false, useSsl: true });
  let slack = $state({ enabled: false, webhookUrl: "", clearWebhookUrl: false });
  let telegram = $state({ enabled: false, botToken: "", chatId: "", clearBotToken: false });
  let routing = $state<Record<string, Set<string>>>({});

  let savingConfig = $state(false);
  let savingRouting = $state(false);
  // The routing save reports beside its own button (TOBS-153), naming any kind or channel the server refused.
  let routingNotice = $state<string | null>(null);
  let routingBad = $state(false);
  let testing = $state<string | null>(null);
  let notice = $state<string | null>(null);
  let noticeBad = $state(false);
  // What the last save refused, plus the chat id the mode refuses as it is typed (TOBS-223), so the refusal shows
  // beside the field before any save and goes as soon as the value is blanked or put back.
  let savedErrors = $state<FieldErrors>({});
  let chatIdRefusal = $derived(
    view && chatIdRefused(view.reachbackAllowed, telegram.chatId, storedChatId(view)) ? refusedUnder(view.mode) : null,
  );
  let fieldErrors = $derived<FieldErrors>(
    chatIdRefusal ? { ...savedErrors, [errorKey("telegram", "chatId")]: chatIdRefusal } : savedErrors,
  );

  function field(ch: ChannelConfigView, key: string): ChannelFieldView | undefined {
    return ch.fields.find((f) => f.key === key);
  }
  function storedChatId(v: ChannelsView): string | null | undefined {
    const tg = v.channels.find((c) => c.type === "telegram");
    return tg ? field(tg, "chatId")?.value : null;
  }
  function channel(type: string): ChannelConfigView | undefined {
    return view?.channels.find((c) => c.type === type);
  }

  function hydrate(v: ChannelsView) {
    view = v;
    const s = v.channels.find((c) => c.type === "smtp");
    const sl = v.channels.find((c) => c.type === "slack");
    const tg = v.channels.find((c) => c.type === "telegram");
    smtp = {
      enabled: s?.enabled ?? false,
      host: field(s!, "host")?.value ?? "",
      from: field(s!, "from")?.value ?? "",
      to: field(s!, "to")?.value ?? "",
      username: field(s!, "username")?.value ?? "",
      password: "",
      clearPassword: false,
      useSsl: s?.useSsl ?? true,
    };
    slack = { enabled: sl?.enabled ?? false, webhookUrl: "", clearWebhookUrl: false };
    telegram = { enabled: tg?.enabled ?? false, botToken: "", chatId: field(tg!, "chatId")?.value ?? "", clearBotToken: false };
    const map: Record<string, Set<string>> = {};
    for (const row of v.routing) map[row.kind] = new Set(row.channels);
    routing = map;
  }

  async function load() {
    loading = true;
    error = null;
    error = await guard("load channels", async () => {
      const { data, response } = await api.GET("/api/channels", { ...timeout() });
      if (data) hydrate(data);
      return response;
    });
    loading = false;
  }

  async function saveConfig() {
    notice = null;
    if (chatIdRefusal) {
      // The server would refuse the whole write on this field; say so without sending it.
      notice = INVALID_NOTICE;
      noticeBad = true;
      return;
    }
    savingConfig = true;
    let problem: unknown = undefined;
    const err = await guard("save channel config", async () => {
      const { data, error: body, response } = await api.PUT("/api/channels/config", {
        body: {
          smtp: {
            enabled: smtp.enabled,
            host: smtp.host,
            from: smtp.from,
            to: smtp.to,
            username: smtp.username,
            password: smtp.clearPassword ? null : smtp.password || null,
            clearPassword: smtp.clearPassword,
            useSsl: smtp.useSsl,
          },
          slack: {
            enabled: slack.enabled,
            webhookUrl: slack.clearWebhookUrl ? null : slack.webhookUrl || null,
            clearWebhookUrl: slack.clearWebhookUrl,
          },
          telegram: {
            enabled: telegram.enabled,
            botToken: telegram.clearBotToken ? null : telegram.botToken || null,
            chatId: telegram.chatId,
            clearBotToken: telegram.clearBotToken,
          },
        },
        ...timeout(),
      });
      // Only a saved write re-hydrates; on a refusal the inputs keep what the admin typed.
      if (data) hydrate(data);
      problem = body;
      return response;
    });
    savingConfig = false;
    const outcome = saveOutcome(err, problem);
    savedErrors = outcome.errors;
    notice = outcome.notice;
    noticeBad = err !== null;
  }

  async function saveRouting() {
    savingRouting = true;
    routingNotice = null;
    const rows = (view?.alertKinds ?? []).map((k) => ({ kind: k.key, channels: [...(routing[k.key] ?? [])] }));
    let problem: unknown = undefined;
    const err = await guard("save routing", async () => {
      const { data, error: body, response } = await api.PUT("/api/channels/routing", { body: { rows }, ...timeout() });
      // Only a saved write re-hydrates; on a refusal the matrix keeps what the admin ticked.
      if (data) hydrate(data);
      problem = body;
      return response;
    });
    savingRouting = false;
    const outcome = routingOutcome(err, problem);
    routingNotice = outcome.notice;
    routingBad = outcome.bad;
  }

  async function sendTest(type: string) {
    testing = type;
    const err = await guard("send test", async () => {
      const { data, response } = await api.POST("/api/channels/{type}/test", {
        params: { path: { type } },
        ...timeout(),
      });
      if (data && view) {
        // Splice the fresh test result into the matching channel without a full reload.
        view = { ...view, channels: view.channels.map((c) => (c.type === type ? { ...c, lastTest: data } : c)) };
      }
      return response;
    });
    testing = null;
    if (err) {
      notice = `Test failed to run (${err}).`;
      noticeBad = true;
    }
  }

  function enabledFor(type: string): boolean {
    return type === "smtp" ? smtp.enabled : type === "slack" ? slack.enabled : telegram.enabled;
  }
  // A channel the mode refuses can still be turned off (and back to its stored state), since disabling is a
  // tightening; it cannot be turned on from off.
  function toggleLocked(ch: ChannelConfigView): boolean {
    return !ch.allowedUnderMode && !ch.enabled;
  }
  function setEnabled(type: string, on: boolean) {
    if (type === "smtp") smtp = { ...smtp, enabled: on };
    else if (type === "slack") slack = { ...slack, enabled: on };
    else telegram = { ...telegram, enabled: on };
  }

  function toggleRoute(kind: string, type: string, on: boolean) {
    const set = new Set(routing[kind] ?? []);
    if (on) set.add(type);
    else set.delete(type);
    routing = { ...routing, [kind]: set };
  }

  function testLabel(t: ChannelTestView | null | undefined): string {
    if (!t) return "No test run yet";
    const when = timeAgo(t.atUtc);
    return t.ok ? `Last test delivered ${when} · ${t.ms} ms` : `Last test failed ${when}: ${t.error ?? "unknown error"}`;
  }

  $effect(() => {
    load();
  });
</script>

{#snippet fieldError(type: string, key: string)}
  {#if fieldErrors[errorKey(type, key)]}
    <small class="ferr" id={`err-${type}-${key}`} data-field-error={errorKey(type, key)}>{fieldErrors[errorKey(type, key)]}</small>
  {/if}
{/snippet}

<header class="surface-head"><h1>Notification channels</h1></header>

{#if loading}
  <LoadingState rows={3} />
{:else if error}
  <ErrorState message={`Could not load channels (${error}).`} onretry={load} />
{:else if view}
  {#if !view.reachbackAllowed}
    <div class="panel posture">
      <LockedReason
        reason={`Mode is ${view.mode}: channels that reach an outside host are refused. Email through an in-enclave relay stays available.`}
      />
      <a
        href="/admin/enforcement"
        onclick={(e) => {
          e.preventDefault();
          router.navigate("/admin/enforcement");
        }}>About enforcement</a
      >
    </div>
  {/if}

  <div class="cards">
    {#each view.channels as ch (ch.type)}
      <section class="panel card" class:off={!ch.allowedUnderMode}>
        <header class="card-head">
          <h2 class="name">{ch.label}</h2>
          {#if ch.allowedUnderMode}
            <span class="pill res">Available</span>
          {:else}
            <span class="pill mask">Unavailable</span>
          {/if}
        </header>

        {#if !ch.allowedUnderMode}
          <p class="muted why">
            Refused under {view.mode} mode.
            {#if ch.outsideHost}Posts to <span class="mono">{ch.outsideHost}</span>, outside this network.{/if}
          </p>
        {/if}

        <label class="toggle">
          <input
            type="checkbox"
            name={`${ch.type}.enabled`}
            checked={enabledFor(ch.type)}
            disabled={toggleLocked(ch)}
            onchange={(e) => setEnabled(ch.type, (e.currentTarget as HTMLInputElement).checked)}
          />
          Enabled
        </label>
        {@render fieldError(ch.type, "enabled")}

        {#if ch.type === "smtp"}
          <label class="fl"><span>Relay host</span>
            <div class="field"><input class="mono" name="smtp.host" aria-invalid={fieldErrors[errorKey("smtp", "host")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("smtp", "host")] ? "err-smtp-host" : undefined} bind:value={smtp.host} placeholder={field(ch, "host")?.placeholder} disabled={!ch.allowedUnderMode} /></div>
            {@render fieldError("smtp", "host")}
          </label>
          <label class="fl"><span>From</span>
            <div class="field"><input class="mono" name="smtp.from" aria-invalid={fieldErrors[errorKey("smtp", "from")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("smtp", "from")] ? "err-smtp-from" : undefined} bind:value={smtp.from} placeholder={field(ch, "from")?.placeholder} disabled={!ch.allowedUnderMode} /></div>
            {@render fieldError("smtp", "from")}
          </label>
          <label class="fl"><span>To</span>
            <div class="field"><input class="mono" name="smtp.to" aria-invalid={fieldErrors[errorKey("smtp", "to")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("smtp", "to")] ? "err-smtp-to" : undefined} bind:value={smtp.to} placeholder={field(ch, "to")?.placeholder} disabled={!ch.allowedUnderMode} /></div>
            {@render fieldError("smtp", "to")}
          </label>
          <label class="fl"><span>Username</span>
            <div class="field"><input class="mono" name="smtp.username" autocomplete="off" aria-invalid={fieldErrors[errorKey("smtp", "username")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("smtp", "username")] ? "err-smtp-username" : undefined} bind:value={smtp.username} placeholder={field(ch, "username")?.placeholder} disabled={!ch.allowedUnderMode} /></div>
            {@render fieldError("smtp", "username")}
          </label>
          <label class="fl"><span>Password {#if field(ch, "password")?.set}<span class="tag">configured</span>{/if}</span>
            <div class="field"><input class="mono" name="smtp.password" autocomplete="new-password" aria-invalid={fieldErrors[errorKey("smtp", "password")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("smtp", "password")] ? "err-smtp-password" : undefined} type="password" bind:value={smtp.password} placeholder={field(ch, "password")?.set ? "•••••••• (leave blank to keep)" : field(ch, "password")?.placeholder} disabled={!ch.allowedUnderMode || smtp.clearPassword} /></div>
            {@render fieldError("smtp", "password")}
          </label>
          {#if field(ch, "password")?.set}
            <label class="toggle">
              <input
                type="checkbox"
                name="smtp.clearPassword"
                checked={smtp.clearPassword}
                disabled={!ch.allowedUnderMode}
                onchange={(e) => {
                  const on = (e.currentTarget as HTMLInputElement).checked;
                  smtp = { ...smtp, clearPassword: on, password: on ? "" : smtp.password };
                }}
              />
              Clear the stored password on save
            </label>
          {/if}
          <label class="toggle">
            <input
              type="checkbox"
              name="smtp.useSsl"
              aria-invalid={fieldErrors[errorKey("smtp", "useSsl")] ? "true" : undefined}
              aria-describedby={fieldErrors[errorKey("smtp", "useSsl")] ? "err-smtp-useSsl" : undefined}
              checked={smtp.useSsl}
              disabled={!ch.allowedUnderMode}
              onchange={(e) => (smtp = { ...smtp, useSsl: (e.currentTarget as HTMLInputElement).checked })}
            />
            Encrypt the connection to the relay (TLS)
          </label>
          {@render fieldError("smtp", "useSsl")}
          {#if !smtp.useSsl}
            <small class="muted hint">Without TLS, mail crosses the network in the clear. A login is refused.</small>
          {/if}
        {:else if ch.type === "slack"}
          <label class="fl"><span>Webhook URL {#if field(ch, "webhookUrl")?.set}<span class="tag">configured</span>{/if}</span>
            <div class="field"><input class="mono" name="slack.webhookUrl" aria-invalid={fieldErrors[errorKey("slack", "webhookUrl")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("slack", "webhookUrl")] ? "err-slack-webhookUrl" : undefined} type="password" bind:value={slack.webhookUrl} placeholder={field(ch, "webhookUrl")?.set ? "•••••••• (leave blank to keep)" : field(ch, "webhookUrl")?.placeholder} disabled={!ch.allowedUnderMode || slack.clearWebhookUrl} /></div>
            {@render fieldError("slack", "webhookUrl")}
          </label>
          {#if field(ch, "webhookUrl")?.set}
            <!-- Clearing is a tightening, so it stays available when the mode refuses the channel. -->
            <label class="toggle">
              <input
                type="checkbox"
                name="slack.clearWebhookUrl"
                checked={slack.clearWebhookUrl}
                onchange={(e) => {
                  const on = (e.currentTarget as HTMLInputElement).checked;
                  slack = { ...slack, clearWebhookUrl: on, webhookUrl: on ? "" : slack.webhookUrl };
                }}
              />
              Clear the stored webhook URL on save
            </label>
          {/if}
        {:else if ch.type === "telegram"}
          <label class="fl"><span>Bot token {#if field(ch, "botToken")?.set}<span class="tag">configured</span>{/if}</span>
            <div class="field"><input class="mono" name="telegram.botToken" aria-invalid={fieldErrors[errorKey("telegram", "botToken")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("telegram", "botToken")] ? "err-telegram-botToken" : undefined} type="password" bind:value={telegram.botToken} placeholder={field(ch, "botToken")?.set ? "•••••••• (leave blank to keep)" : field(ch, "botToken")?.placeholder} disabled={!ch.allowedUnderMode || telegram.clearBotToken} /></div>
            {@render fieldError("telegram", "botToken")}
          </label>
          {#if field(ch, "botToken")?.set}
            <!-- Clearing is a tightening, so it stays available when the mode refuses the channel. -->
            <label class="toggle">
              <input
                type="checkbox"
                name="telegram.clearBotToken"
                checked={telegram.clearBotToken}
                onchange={(e) => {
                  const on = (e.currentTarget as HTMLInputElement).checked;
                  telegram = { ...telegram, clearBotToken: on, botToken: on ? "" : telegram.botToken };
                }}
              />
              Clear the stored bot token on save
            </label>
          {/if}
          <label class="fl"><span>Chat id</span>
            <div class="field"><input class="mono" name="telegram.chatId" aria-invalid={fieldErrors[errorKey("telegram", "chatId")] ? "true" : undefined} aria-describedby={fieldErrors[errorKey("telegram", "chatId")] ? "err-telegram-chatId" : undefined} bind:value={telegram.chatId} placeholder={field(ch, "chatId")?.placeholder} /></div>
            {@render fieldError("telegram", "chatId")}
            {#if !ch.allowedUnderMode && !chatIdRefusal}
              <!-- Blanking is a tightening, so the input stays live when the mode refuses the channel; a change is not. -->
              <small class="muted hint">Refused under {view.mode} mode: the chat id can be cleared, not changed.</small>
            {/if}
          </label>
        {/if}

        <div class="card-foot">
          <button class="btn" disabled={!ch.allowedUnderMode || testing === ch.type} onclick={() => sendTest(ch.type)}>
            {testing === ch.type ? "Sending…" : "Send test"}
          </button>
          {#if ch.allowedUnderMode}
            <span class="muted test" class:bad={ch.lastTest && !ch.lastTest.ok}>{testLabel(ch.lastTest)}</span>
          {:else}
            <span class="muted test">Becomes available in advisory mode</span>
          {/if}
        </div>
      </section>
    {/each}
  </div>

  <div class="save-row">
    <button class="btn pri" disabled={savingConfig} onclick={saveConfig}>{savingConfig ? "Saving…" : "Save configuration"}</button>
    {#if notice}<span class="muted notice" class:bad={noticeBad} role="status">{notice}</span>{/if}
  </div>

  <section class="panel routing">
    <header class="routing-head">
      <h2 class="h">Routing · which alerts go where</h2>
      <span class="muted sub">applies to every project unless a project overrides it</span>
    </header>
    <div class="scroll">
      <div class="matrix">
        <div class="mrow mhead">
          <span>Alert kind</span>
          {#each view.channels as ch (ch.type)}<span class="col">{ch.label}</span>{/each}
        </div>
        {#each view.alertKinds as k (k.key)}
          <div class="mrow">
            <span class="kind">{k.name}{#if k.planned}<span class="tag">planned</span>{/if}</span>
            {#each view.channels as ch (ch.type)}
              <span class="col">
                <input
                  type="checkbox"
                  checked={routing[k.key]?.has(ch.type) ?? false}
                  disabled={!ch.allowedUnderMode}
                  aria-label={`Send ${k.name} by ${ch.label}`}
                  onchange={(e) => toggleRoute(k.key, ch.type, (e.currentTarget as HTMLInputElement).checked)}
                />
              </span>
            {/each}
          </div>
        {/each}
      </div>
    </div>
    <div class="routing-foot">
      <button class="btn pri" disabled={savingRouting} onclick={saveRouting}>{savingRouting ? "Saving…" : "Save routing"}</button>
      {#if routingNotice}<span class="muted notice routing-notice" class:bad={routingBad} role="status">{routingNotice}</span>{/if}
    </div>
  </section>
{/if}

<style>
  .surface-head h1 {
    margin: 0;
  }
  .posture {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: var(--gap-3);
    padding: var(--gap-3) var(--gap-4);
    background: var(--enf-wash);
    border-color: var(--enf-border);
    margin-bottom: var(--gap-3);
  }
  .cards {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(320px, 100%), 1fr));
    gap: var(--gap-3);
  }
  .card {
    padding: var(--gap-4);
    display: flex;
    flex-direction: column;
    gap: var(--gap-3);
  }
  .card.off {
    opacity: 0.85;
  }
  .card-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }
  .name {
    font-size: 15px;
    margin: 0;
  }
  .why {
    margin: 0;
  }
  .toggle {
    display: flex;
    align-items: center;
    gap: var(--gap-2);
    font-size: var(--fs-label);
    color: var(--text-2);
  }
  .fl {
    display: flex;
    flex-direction: column;
    gap: var(--gap-1);
    font-size: var(--fs-label);
    color: var(--muted);
  }
  .fl span {
    display: inline-flex;
    align-items: center;
    gap: var(--gap-2);
  }
  .card-foot {
    display: flex;
    align-items: center;
    gap: var(--gap-2);
    flex-wrap: wrap;
    margin-top: auto;
    padding-top: var(--gap-1);
  }
  .test {
    font-size: 12px;
  }
  .test.bad {
    color: var(--err);
  }
  .save-row {
    display: flex;
    align-items: center;
    gap: var(--gap-3);
    margin: var(--gap-3) 0;
  }
  .notice {
    font-size: var(--fs-label);
  }
  .notice.bad {
    color: var(--err);
  }
  .ferr {
    color: var(--err);
    font-size: 12px;
  }
  .hint {
    font-size: 12px;
  }
  .fl input[aria-invalid="true"] {
    border-color: var(--err);
  }
  .routing {
    overflow: hidden;
  }
  .routing-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: var(--gap-2);
    padding: var(--gap-3) var(--gap-4);
    flex-wrap: wrap;
  }
  .sub {
    font-size: 12px;
  }
  .scroll {
    overflow-x: auto;
  }
  .matrix {
    min-width: 560px;
  }
  .mrow {
    display: grid;
    grid-template-columns: minmax(0, 1fr) repeat(3, 110px);
    align-items: center;
    padding: 8px var(--gap-4);
    border-top: 1px solid var(--divider);
  }
  .mhead {
    font-size: var(--fs-label);
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: var(--muted);
    font-weight: 600;
  }
  .col {
    text-align: center;
  }
  .kind {
    display: flex;
    align-items: center;
    gap: var(--gap-2);
    flex-wrap: wrap;
  }
  .routing-foot {
    display: flex;
    align-items: center;
    gap: var(--gap-3);
    flex-wrap: wrap;
    padding: var(--gap-3) var(--gap-4);
    border-top: 1px solid var(--divider);
  }
</style>
