using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.RawBucket.Valkey;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Evaluator.Host;

// Runnable evaluator (ADR 0004): drains the raw bucket the Go collector lands into and promotes
// entities into the Postgres/Marten store. Floor config via env vars; no cloud anything.

var connectionString = Environment.GetEnvironmentVariable("OBSERVER_DB")
    ?? "Host=localhost;Port=5432;Database=observer;Username=observer;Password=observer";
var spoolDirectory = Environment.GetEnvironmentVariable("OBSERVER_SPOOL")
    ?? "./_spool";
// Tier dials, resolved before anything else so a misspelled value stops the evaluator here instead of silently
// writing the floor while the API reads another tier (TOBS-137). Unset keeps the floor; values match
// case-insensitively; anything else throws with the valid values.
// Raw-bucket tier dial (ADR 0004 section 2): "file" (floor) or "valkey" (high).
var rawBucketTier = TierDials.RawBucket(Environment.GetEnvironmentVariable(TierDials.RawBucketVariable));
// Storage-tier write dial (ADR 0005/0006, TOBS-19): "postgres" (floor) or "clickhouse".
var sinkTier = TierDials.Sink(Environment.GetEnvironmentVariable(TierDials.SinkVariable));
var valkeyConnection = Environment.GetEnvironmentVariable("OBSERVER_VALKEY") ?? "localhost:6379";
// Valkey only (TOBS-132). The consumer name must stay the same across restarts, so the entries a stopped evaluator left
// pending are redelivered to its successor at once. A standby evaluator can share it, since it reads only once it holds
// the writer lock (TOBS-136). Entries another consumer has left pending longer than the claim idle time are claimed. An
// entry delivered more than the max deliveries without being consumed is quarantined with its last error instead of
// blocking the stream.
var valkeyConsumer = Environment.GetEnvironmentVariable("OBSERVER_VALKEY_CONSUMER");
var valkeyClaimIdle = TimeSpan.FromSeconds(
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_VALKEY_CLAIM_IDLE_SEC"), out var ci) && ci > 0
        ? ci
        : (int)ValkeyRawBucketReader.DefaultClaimIdle.TotalSeconds);
var valkeyMaxDeliveries =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_VALKEY_MAX_DELIVERIES"), out var md) && md > 0
        ? md
        : ValkeyRawBucketReader.DefaultMaxDeliveries;
// File spool only (TOBS-118): an unpaired spool file (an envelope whose payload is gone, a payload with no envelope, an
// abandoned .tmp) is removed once its last write is older than this many seconds. Default 600; at least 60, far above
// the collector's write window, so a pair still being written is never taken for an orphan.
var spoolOrphanGrace = TimeSpan.FromSeconds(
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_SPOOL_ORPHAN_GRACE_SEC"), out var og) && og > 0
        ? Math.Max(og, 60)
        : (int)FileSpoolRawBucketReader.DefaultOrphanGrace.TotalSeconds);
// File spool only (TOBS-133), the counterpart of OBSERVER_VALKEY_MAX_DELIVERIES: an event the evaluator fails to consume
// this many times, not counting transient failures (the store unreachable or timed out), is quarantined with its last
// error instead of stopping the spool. Default 10, the same as the Valkey tier.
var spoolMaxAttempts =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_SPOOL_MAX_ATTEMPTS"), out var sma) && sma > 0
        ? sma
        : FileSpoolRawBucketReader.DefaultMaxAttempts;
// Quarantined bytes kept for replay (TOBS-133): pruned past this many days, and past this many MB in total (oldest
// first). The quarantine records themselves have their own, longer window (TOBS-154, default 90 days), and a record's
// bytes go with it at the latest.
var quarantinePayloadRetentionDays =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_QUARANTINE_PAYLOAD_RETENTION_DAYS"), out var qd) && qd > 0 ? qd : 30;
var quarantinePayloadMaxMb =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_QUARANTINE_PAYLOAD_MAX_MB"), out var qm) && qm > 0 ? qm : 1024;
var quarantineRetentionDays =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_QUARANTINE_RETENTION_DAYS"), out var qr) && qr > 0 ? qr : 90;
// Retention windows (TOBS-24 raw telemetry + TOBS-25 rollup). Raw spans/logs/metrics default to 30 days; the
// rollup is kept longer (default 90) so aggregates outlive the raw events. Used by both the ClickHouse TTL and
// the Postgres prune service below.
var telemetryRetentionDays = int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_TELEMETRY_RETENTION_DAYS"), out var td) && td > 0 ? td : 30;
var rollupRetentionDays = int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_ROLLUP_RETENTION_DAYS"), out var rd) && rd > 0 ? rd : 90;
// How long an admitted receipt is remembered (TOBS-134): an item the raw bucket delivers again within this many days of
// its admission is acknowledged without being admitted again. Default 7. It has to outlast every way an admitted item
// can come back (the next drain after a failed acknowledgement, or the next restart for a spool file the evaluator
// could not delete, TOBS-116), and it costs one small row per raw item admitted in the window.
var admissionLedgerRetentionDays =
    int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS"), out var ald) && ald > 0 ? ald : 7;
// Keep window of the health-event log (TOBS-33): closed events older than this are pruned; open ones never are.
var healthEventRetentionDays = int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_HEALTH_EVENT_RETENTION_DAYS"), out var hd) && hd > 0 ? hd : 30;
// Keep window of the alert history (TOBS-99): alerts fired longer ago than this are pruned.
var alertRetentionDays = int.TryParse(Environment.GetEnvironmentVariable("OBSERVER_ALERT_HISTORY_RETENTION_DAYS"), out var ad) && ad > 0 ? ad : 30;
// How far an event's own time may sit from when the collector received it before the agent's clock is taken to be
// wrong and the event is charted at its received time instead (TOBS-156): OBSERVER_CLOCK_SKEW_PAST_MINUTES (default a
// day) and OBSERVER_CLOCK_SKEW_FUTURE_MINUTES (default 15). The rollup is bucketed with it, its retention allows the
// past bound on top of the window, and the API must be given the same values for the reads it answers from raw rows.
var clockSkew = ClockSkewTolerance.FromEnvironment(Environment.GetEnvironmentVariable);
// The credential scan (TOBS-213): off unless OBSERVER_CREDENTIAL_SCAN_ENABLED turns it on. On, it masks credential-shaped
// text (JWTs, bearer tokens, values of sensitive keys, AWS access key ids, private keys, URL passwords) in log bodies
// and string attribute values, scanning at most OBSERVER_CREDENTIAL_SCAN_MAX_CHARS characters of each value. A value
// that does not read stops the evaluator here rather than leaving the scan silently off.
var credentialScan = CredentialScan.FromEnvironment(Environment.GetEnvironmentVariable);

// The admin one-shots below apply the schema too, so after an upgrade one of them may be the first process to start
// and so the one that performs the version sequence repair (TOBS-136): log it as the hosts do (TOBS-157).
static async Task ApplySchemaAsync(IDocumentStore store, string connectionString)
{
    using var loggers = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
    await ObserverSchemaStartup.ApplyAndLogAsync(store, connectionString, loggers.CreateLogger<ObserverSchemaStartup>());
}

// Admin one-shot: create the trust-root Project (ADR 0007: a human creates projects; they are never
// auto-created from telemetry). Usage: create-project <key> [name]
if (args.Length >= 2 && args[0] == "create-project")
{
    // Stored trimmed, as every lookup trims the key it is given (TOBS-192); a blank key names no project.
    if (Project.NormalizeKey(args[1]) is not { } key)
    {
        Console.Error.WriteLine("create-project: the project key is empty");
        Environment.ExitCode = 2;
        return;
    }
    var name = args.Length >= 3 ? args[2] : key;
    using var store = ObserverStore.For(connectionString);
    await ApplySchemaAsync(store, connectionString);
    await using var admin = store.LightweightSession();
    admin.Store(new Project { Key = key, Name = name, CreatedAtUtc = DateTimeOffset.UtcNow });
    await admin.SaveChangesAsync();
    Console.WriteLine($"created project '{key}' ({name})");
    return;
}

// Admin one-shot: pre-register an identity on the admission list (ADR 0013). No self-service accounts; an admin
// adds the email here. Usage: allow-user <email> [viewer|editor|admin]
if (args.Length >= 2 && args[0] == "allow-user")
{
    var email = args[1];
    // A role by name only (TOBS-130): a number such as "7" would store a role that grants nothing.
    var role = Role.Viewer;
    if (args.Length >= 3 && !EnumNames.TryParse(args[2], out role))
    {
        Console.Error.WriteLine($"unknown role '{args[2]}': must be one of {string.Join(", ", EnumNames.Lower<Role>())}");
        Environment.ExitCode = 2;
        return;
    }
    using var store = ObserverStore.For(connectionString);
    await ApplySchemaAsync(store, connectionString);
    await new MartenAllowedIdentityStore(store).AddAsync(email, role);
    Console.WriteLine($"allowed '{AllowedIdentity.Normalize(email)}' as {role}");
    return;
}

// Admin one-shot (TOBS-66 / TOBS-74): backfill the TOBS-25 rollup from stored spans/logs so historical windows are
// not blank before the rollup started being maintained on admit. Both tiers fold through the evaluator's own
// RollupAccumulator into the rollup's backfill twins, never into the live rollup. Each run rebuilds the twins from
// scratch and writes only what the live rollup has not counted, so running it again never adds to what an earlier run
// wrote, and it may run while the evaluator is admitting. A re-run is still not free of effects (docs/deployment.md,
// "Backfilling the rollup"): it rebuilds from the raw spans/logs still stored, so history whose raw rows retention has
// pruned since drops out of the twins. On the Postgres floor two more limits apply (TOBS-170): a minute holding both
// an event an evaluator from before TOBS-156 counted at the agent's own time and an event stored before the rollup
// existed, from the same service, keeps the right total but can show each in the other's minute, so one minute reads
// low; and live counts made under narrower clock-skew bounds are not reconciled after the bounds are widened, so a run
// over history admitted before the widening counts those events again. It does not take the writer lock, so its ClickHouse
// schema ensure is not the sole writer: it never drops a rollup view, only alters one in place (TOBS-171), and leaves
// one the server will not alter to the evaluator. Events older than the rollup retention
// (OBSERVER_ROLLUP_RETENTION_DAYS) are skipped. Usage: rollup-backfill (Postgres floor), or
// OBSERVER_SINK=clickhouse rollup-backfill (ClickHouse tier, where the raw spans/logs live in ClickHouse).
RollupFold NewRollupFold()
{
    var fold = new RollupAccumulator(clockSkew: clockSkew);
    return new RollupFold(fold.AddStoredSpan, fold.AddStoredLog, fold.Build);
}

if (args.Length >= 1 && args[0] == "rollup-backfill" && sinkTier == "clickhouse")
{
    // Empty or whitespace counts as unset and refuses to start here (TOBS-209).
    var clickHouse = TierDials.RequireClickHouse(
        TierDials.SinkVariable, Environment.GetEnvironmentVariable(TierDials.ClickHouseVariable));
    await ClickHouseSchema.EnsureAsync(clickHouse, telemetryRetentionDays, rollupRetentionDays, clockSkew);
    var result = await ClickHouseRollupBackfill.RunAsync(clickHouse, NewRollupFold, rollupRetentionDays, clockSkew: clockSkew);
    Console.WriteLine($"rollup-backfill (clickhouse): folded {result.Spans} spans + {result.Logs} logs into "
        + $"{result.RollupRows} rollup rows (events since {DateTimeOffset.FromUnixTimeMilliseconds(result.CutoffUnixNano / 1_000_000):u})");
    return;
}

if (args.Length >= 1 && args[0] == "rollup-backfill")
{
    using var store = ObserverStore.For(connectionString);
    await ApplySchemaAsync(store, connectionString);
    var result = await PostgresRollupBackfill.RunAsync(store, connectionString, NewRollupFold, rollupRetentionDays, clockSkew: clockSkew);
    Console.WriteLine($"rollup-backfill: reconciled {result.Spans} spans + {result.Logs} logs against the live rollup into "
        + $"{result.RollupRows} backfill rows (events since {DateTimeOffset.FromUnixTimeMilliseconds(result.CutoffUnixNano / 1_000_000):u})");
    return;
}

// Admin one-shot (TOBS-214): re-admit into the ClickHouse telemetry tier the telemetry quarantined because it never
// reached it (the tier was switched off while an item owed its write, TOBS-206, or the tier refused the write until the
// raw bucket gave up, TOBS-134). Records quarantined for their content (an unknown project, a missing key, bytes that
// do not parse, an item the bucket gave up on before admitting it) are left alone. Only the telemetry tier is written:
// the Postgres Issues, rollup and admission ledger counted this telemetry at admission and are not touched. Each
// re-admitted record is removed from quarantine with its bytes, so a second run re-admits nothing; rows the tier
// already holds for a receipt are never written again, and one run writes at a time. Refuses to run without the tier.
// Like the other one-shots it does not take the writer lock, and it ensures the ClickHouse schema as rollup-backfill
// does.
// Usage: OBSERVER_SINK=clickhouse quarantine-readmit [--dry-run] [--since <time>] [--project <key>]
if (args.Length >= 1 && args[0] == "quarantine-readmit")
{
    if (!QuarantineReadmitOptions.TryParse(args[1..], out var readmitOptions, out var readmitError))
    {
        Console.Error.WriteLine($"quarantine-readmit: {readmitError}");
        Console.Error.WriteLine($"usage: {QuarantineReadmitOptions.Usage}");
        Environment.ExitCode = 2;
        return;
    }
    if (QuarantineReadmission.Refusal(sinkTier) is { } refusal)
    {
        Console.Error.WriteLine($"quarantine-readmit: {refusal}");
        Environment.ExitCode = 2;
        return;
    }
    // Empty or whitespace counts as unset and refuses to start here (TOBS-209).
    var clickHouse = TierDials.RequireClickHouse(
        TierDials.SinkVariable, Environment.GetEnvironmentVariable(TierDials.ClickHouseVariable));
    using var store = ObserverStore.For(connectionString);
    await ApplySchemaAsync(store, connectionString);
    await ClickHouseSchema.EnsureAsync(clickHouse, telemetryRetentionDays, rollupRetentionDays, clockSkew);
    QuarantineReadmitReport report;
    try
    {
        report = await new QuarantineReadmission(
            store, connectionString, new ClickHouseEventSink(clickHouse),
            (receipts, ct) => ClickHouseReceipts.LandedAsync(clickHouse, receipts, ct),
            clockSkew).RunAsync(readmitOptions);
    }
    catch (ReadmitInProgressException busy)
    {
        Console.Error.WriteLine($"quarantine-readmit: {busy.Message}");
        Environment.ExitCode = 1;
        return;
    }
    foreach (var line in report.Lines())
        Console.WriteLine(line);
    return;
}

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddTampObserverStore(connectionString);
// The admission ledger (TOBS-134): the evaluator looks receipts up in it before projecting, and the tiered sink below
// confirms a receipt's telemetry write in it, so a redelivered item is never projected twice.
builder.Services.AddSingleton<IAdmissionLedger>(sp => new PostgresAdmissionLedger(sp.GetRequiredService<IDocumentStore>()));

// Storage-tier write dial (ADR 0005/0006, TOBS-19): the floor writes everything to Postgres. Dialing the
// telemetry tier up to ClickHouse keeps entities/issues in Postgres (the system of record) and fans the
// high-volume spans/logs to ClickHouse via a composite sink. Absent OBSERVER_SINK = postgres floor; the
// loosening to a second tier is explicit, never defaulted on. The dial itself is read at the top.
Func<CancellationToken, Task>? ensureClickHouse = null;
if (sinkTier == "clickhouse")
{
    // Empty or whitespace counts as unset and refuses to start here (TOBS-209).
    var clickHouse = TierDials.RequireClickHouse(
        TierDials.SinkVariable, Environment.GetEnvironmentVariable(TierDials.ClickHouseVariable));
    // A ClickHouse write that fails after the Postgres commit is retried on its own (TOBS-134): the ledger records the
    // receipt as owing it, and the redelivery writes only the telemetry.
    builder.Services.AddSingleton<IEventSink>(sp => new CompositeTieredEventSink(
        new MartenEventSink(sp.GetRequiredService<IDocumentStore>()),
        new ClickHouseEventSink(clickHouse),
        sp.GetRequiredService<IAdmissionLedger>()));

    // The evaluator owns the telemetry-tier schema (it is the writer): the tables are created before draining, once
    // this evaluator holds the writer lock (below, TOBS-171), so a standby never alters the schema under the active
    // evaluator's inserts, and the ensure may replace a rollup view the server will not alter in place (soleWriter).
    // Retry briefly so a just-started ClickHouse that is healthy but not yet query-ready does not crash boot.
    ensureClickHouse = async ct =>
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ClickHouseSchema.EnsureAsync(clickHouse, telemetryRetentionDays, rollupRetentionDays, clockSkew, soleWriter: true, ct);
                return;
            }
            catch when (attempt < 15 && !ct.IsCancellationRequested) { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
        }
    };
}

// One evaluator writes at a time (TOBS-136): registered before every worker that writes, this holds a Postgres advisory
// lock for the life of the process and does not let the host go on until it has it. A second evaluator on the same
// database logs that it is standing by and takes over when the first stops. Boot work that writes data runs once the
// lock is held, before the first drain: the rollup's widened primary keys on Postgres (TOBS-161: the Environment and
// Version join the key the rollup upserts conflict on, which only the one writer may swap), the ClickHouse schema ensure
// on that tier (TOBS-171), and the Issue short
// numbers (TOBS-65), which the evaluator assigns as it creates Issues, so it owns the counter and ledger. The backfill
// numbers any Issue written before numbering existed: existing Issues take the low numbers in first-seen order, and new
// ones continue after them. Without the telemetry tier, it also says how many admitted receipts still owe a ClickHouse
// write from when the tier was on (TOBS-206): that telemetry is abandoned, never written to Postgres (tier moves are
// upward only, ADR 0005), and each such item the raw bucket still holds is quarantined with its bytes as it is
// delivered again (IngestEvaluator). The retention pass reports the count to the Storage and health page.
builder.Services.AddHostedService(sp => new EvaluatorWriterLock(
    connectionString,
    async ct =>
    {
        var log = sp.GetRequiredService<ILogger<EvaluatorWriterLock>>();
        await RollupSchema.EnsureDimensionKeysAsync(connectionString, ct: ct);
        if (ensureClickHouse is not null)
            await ensureClickHouse(ct);
        else if (await AdmissionLedgerSchema.CountTelemetryOwedAsync(connectionString, ct) is var owed and > 0)
            log.LogWarning(
                "{Count} admitted receipt(s) still owe their telemetry tier write, and this evaluator runs without the tier "
                + "({Variable}={Sink}): that telemetry is abandoned, not written to Postgres (tier moves are upward only). Each item "
                + "the raw bucket still holds is quarantined with its bytes as it is delivered again",
                owed, TierDials.SinkVariable, sinkTier);
        var backfilled = await IssueShortIds.BackfillAsync(sp.GetRequiredService<IDocumentStore>(), connectionString, ct);
        if (backfilled > 0)
            log.LogInformation("issue short ids: numbered {Count} existing issue(s)", backfilled);
    },
    sp.GetRequiredService<IHostApplicationLifetime>(),
    sp.GetRequiredService<ILogger<EvaluatorWriterLock>>()));

builder.Services.AddSingleton<IRawBucketReader>(sp => rawBucketTier switch
{
    "valkey" => new ValkeyRawBucketReader(valkeyConnection, consumerName: valkeyConsumer,
        logger: sp.GetRequiredService<ILogger<ValkeyRawBucketReader>>())
    {
        ClaimIdle = valkeyClaimIdle,
        MaxDeliveries = valkeyMaxDeliveries,
    },
    // "file", the only other value TierDials admits. A consumed spool file that cannot be deleted is held, never
    // admitted twice, and logged here (TOBS-116); orphans past the grace period are removed and unreadable files
    // skipped (TOBS-118).
    // An event that keeps failing is quarantined after OBSERVER_SPOOL_MAX_ATTEMPTS (TOBS-133).
    _ => new FileSpoolRawBucketReader(spoolDirectory, sp.GetRequiredService<ILogger<FileSpoolRawBucketReader>>())
    {
        OrphanGrace = spoolOrphanGrace,
        MaxAttempts = spoolMaxAttempts,
    },
});
// Alerting channels (ADR 0016, TOBS-29): configuration is the persisted ChannelSettings document, edited in the
// admin UI and read on every delivery attempt so changes take effect without restarting the evaluator. Env vars
// remain a fallback for a fresh install with no saved config. Cloud channels are reachback and get gated off under
// locked/enforcing. Delivery runs off the ingest path (TOBS-128): the admit transaction writes each alert to the
// outbox and the worker below sends it, each channel bounded by OBSERVER_ALERT_CHANNEL_TIMEOUT_SEC.
var alertHttp = new HttpClient();
var envChannels = new List<INotificationChannel>();
if (Environment.GetEnvironmentVariable("OBSERVER_ALERT_SLACK_WEBHOOK") is { Length: > 0 } slackUrl)
    envChannels.Add(new SlackChannel(alertHttp, slackUrl));
if (Environment.GetEnvironmentVariable("OBSERVER_ALERT_TELEGRAM_TOKEN") is { Length: > 0 } tgToken
    && Environment.GetEnvironmentVariable("OBSERVER_ALERT_TELEGRAM_CHAT") is { Length: > 0 } tgChat)
    envChannels.Add(new TelegramChannel(alertHttp, tgToken, tgChat));
// SMTP: host[:port], from and to; TLS unless OBSERVER_ALERT_SMTP_NO_TLS=1; a login from OBSERVER_ALERT_SMTP_USERNAME
// and _PASSWORD (TOBS-219). A host that does not parse, half a login, or a login without TLS fails startup.
if (SmtpEnvironment.Options(Environment.GetEnvironmentVariable) is { } smtpOptions)
    envChannels.Add(new SmtpChannel(smtpOptions));

// The address people open the UI at (TOBS-98), so a new / regressed Issue alert can link straight to /issues/ISS-n.
// Optional: unset or not an absolute http(s) URL, alerts name the Issue by its short id with no link.
var publicUrl = AlertLinks.ParsePublicUrl(Environment.GetEnvironmentVariable("OBSERVER_PUBLIC_URL"));

builder.Services.AddSingleton(alertHttp);
// The outbox delivery worker (TOBS-128): sends the evaluator's alerts with per-channel timeouts, retries a failed
// channel with a capped backoff, and records each alert once in the alert history (TOBS-99) with every channel's
// outcome. A hung channel delays only its own alert, never ingest.
var alertDelivery = AlertDeliveryOptions.From(Environment.GetEnvironmentVariable);
builder.Services.AddSingleton(sp => new AlertDelivery(
    new PostgresAlertOutbox(connectionString, AlertSources.Evaluator),
    AlertChannels.Resolver(sp.GetRequiredService<IDocumentStore>(), alertHttp, envChannels),
    alertDelivery,
    sp.GetRequiredService<ILogger<AlertDelivery>>(),
    publicUrl));
builder.Services.AddHostedService<AlertDeliveryWorker>();
builder.Services.AddSingleton(clockSkew);
builder.Services.AddSingleton(credentialScan);
builder.Services.AddSingleton<IngestEvaluator>();
builder.Services.AddHostedService<SpoolIngestWorker>();

// Retention (TOBS-24 raw telemetry + TOBS-25 rollup + TOBS-33 health events + TOBS-99 alert history + TOBS-133
// quarantined bytes + TOBS-154 quarantine records + TOBS-134 admitted receipts), pruned hourly. Windows are configured
// at the top; raw spans/logs/metrics default to 30 days, the rollup to 90, closed health events, the alert history and
// quarantined bytes to 30 (the bytes also to 1024 MB in total), the quarantine records to 90, admitted receipts to 7.
// Issues/entities/auth are never pruned. Each pass also reports the sink and raw-bucket tiers this evaluator runs with,
// and the receipts still owing a telemetry tier write, for the Storage and health page (TOBS-206).
builder.Services.AddHostedService(sp => new RetentionService(
    connectionString, sp.GetRequiredService<IDocumentStore>(),
    new RetentionPolicy(TimeSpan.FromDays(telemetryRetentionDays), TimeSpan.FromDays(rollupRetentionDays), TimeSpan.FromHours(1),
        TimeSpan.FromDays(healthEventRetentionDays), TimeSpan.FromDays(alertRetentionDays), clockSkew,
        QuarantinePayloads: TimeSpan.FromDays(quarantinePayloadRetentionDays),
        QuarantinePayloadMaxBytes: quarantinePayloadMaxMb * 1024L * 1024L,
        Quarantine: TimeSpan.FromDays(quarantineRetentionDays),
        AdmissionLedger: TimeSpan.FromDays(admissionLedgerRetentionDays),
        Sink: sinkTier, RawBucket: rawBucketTier)));

var host = builder.Build();

// Every Postgres schema object, applied before anything below or any worker touches the database (TOBS-152): the
// Marten documents, the rollup (TOBS-25, written on admit), the health-event log (TOBS-33, pruned and written with
// purges by the retention pass), the alert history (TOBS-99) and outbox (TOBS-128), and the Issue short numbers
// (TOBS-65). Postgres is always the system of record, so this runs whatever the telemetry-tier dial. Serialized with
// the API's own apply and any other evaluator's by an advisory lock; on an existing schema it creates nothing.
// It also repairs version sequences that concurrent evaluators duplicated before TOBS-136, before Marten builds the
// unique (ServiceId, Sequence) index the duplicates would refuse (whichever process applies the schema first does it).
await ObserverSchemaStartup.ApplyAndLogAsync(host.Services.GetRequiredService<IDocumentStore>(), connectionString,
    host.Services.GetRequiredService<ILogger<ObserverSchemaStartup>>());

await host.RunAsync();
