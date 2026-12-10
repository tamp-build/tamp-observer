using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Tamp;
using Tamp.Docker.V27;

/// <summary>
/// The single-host compose stack (ADR 0001), checked through the dogfooded Tamp.Docker (rule #3).
/// TOBS-112: the shared file spool must be writable by the collector and the evaluator, neither of which runs as
/// root. <see cref="ComposeLint"/> checks the resolved config of every supported stacking on each PR;
/// <see cref="ComposeSmoke"/> runs the real images end to end (nightly).
/// </summary>
partial class Build
{
    const string SpoolVolume = "observer-spool";
    const string SpoolInit = "spool-init";

    AbsolutePath ComposeFile => RootDirectory / "docker-compose.yml";

    // Every supported stacking of the floor: alone, with each tier overlay in deploy/ (discovered, so a new overlay is
    // linted without a build change), and the documented dogfood instance, which only makes sense on top of the tiers.
    (string Name, AbsolutePath[] Files)[] ComposeStacks()
    {
        var deploy = RootDirectory / "deploy";
        var tiers = System.IO.Directory.GetFiles(deploy.Value, "compose.*.yml")
            .Select(System.IO.Path.GetFileName)
            .Where(f => f != "compose.dogfood.yml")
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Name: f!["compose.".Length..^".yml".Length], Files: new[] { ComposeFile, deploy / f! }));
        return
        [
            ("floor", [ComposeFile]),
            .. tiers,
            ("dogfood", [ComposeFile, deploy / "compose.valkey.yml", deploy / "compose.clickhouse.yml", deploy / "compose.dogfood.yml"]),
        ];
    }

    Target ComposeLint => _ => _
        .Description("Resolve the compose stack alone and with each overlay, and check every service that mounts the shared "
            + "spool can use it without root: it waits for spool-init and joins the spool group spool-init grants (TOBS-112), "
            + "and that a stack with Valkey runs it with the append-only file on, fsynced at least every second, on a named "
            + "volume (TOBS-132), and that the api reads spans and logs from the tier the evaluator writes them to, with the "
            + "ClickHouse connection on both, and that stacking the DuckDB overlay on the ClickHouse one is caught (TOBS-208), "
            + "and that the api and the evaluator resolve the same credential scan settings, with a mismatch caught (TOBS-235). "
            + "Needs the docker CLI, not a daemon.")
        .Executes(() =>
        {
            var failures = new List<string>();
            foreach (var (name, files) in ComposeStacks())
            {
                using var config = ComposeConfig(files);
                var services = config.RootElement.GetProperty("services");
                var problems = SpoolPermissionProblems(services);
                problems.AddRange(RawBucketWiringProblems(services));
                problems.AddRange(StorageTierProblems(services));
                problems.AddRange(CredentialScanProblems(services));
                failures.AddRange(problems.Select(p => $"{name}: {p}"));
                Console.WriteLine(problems.Count == 0
                    ? $"  {name}: spool permissions, raw bucket, storage tiers and credential scan wired ({StorageTiers(services)}; "
                        + $"{CredentialScanSummary(services)})"
                    : $"  {name}: {problems.Count} problem(s)");

                if (!services.TryGetProperty(ValkeyService, out var valkey))
                    continue;
                var valkeyProblems = ValkeyPersistenceProblems(valkey);
                failures.AddRange(valkeyProblems.Select(p => $"{name}: {p}"));
                Console.WriteLine(valkeyProblems.Count == 0
                    ? $"  {name}: valkey persists its stream (AOF on a named volume)"
                    : $"  {name}: {valkeyProblems.Count} valkey persistence problem(s)");
            }

            // TOBS-208: the DuckDB overlay sets only the api's read tier, so stacked on the ClickHouse overlay it points the
            // api back at Postgres while the evaluator keeps writing spans and logs to ClickHouse. Compose cannot refuse
            // that, so the check above has to catch it.
            var deploy = RootDirectory / "deploy";
            using (var misStacked = ComposeConfig([ComposeFile, deploy / "compose.clickhouse.yml", deploy / "compose.duckdb.yml"]))
            {
                var caught = StorageTierProblems(misStacked.RootElement.GetProperty("services"));
                if (caught.Count == 0)
                    failures.Add("clickhouse+duckdb: the DuckDB overlay stacked on the ClickHouse one leaves the api reading "
                        + "Postgres while the evaluator writes ClickHouse, but the storage tier check reported nothing.");
                else
                    Console.WriteLine($"  clickhouse+duckdb: caught, as expected: {caught[0]}");
            }

            // TOBS-235: the api and the evaluator take the credential scan settings from one shared block, but an overlay
            // (or an edit) can still give one service its own value. Compose cannot refuse that either, so prove the check
            // catches a mismatch in each variable.
            using (var mismatched = ComposeConfig([ComposeFile, WriteCredentialScanMismatchOverlay()]))
            {
                var caught = CredentialScanProblems(mismatched.RootElement.GetProperty("services"));
                var missed = CredentialScanKeys.Where(key => !caught.Any(p => p.Contains(key, StringComparison.Ordinal))).ToList();
                if (missed.Count > 0)
                    failures.Add($"credential-scan-mismatch: an overlay giving the api and the evaluator different {string.Join(" and ", missed)} "
                        + $"was not caught by the credential scan check (it reported: {(caught.Count == 0 ? "nothing" : string.Join(" | ", caught))}).");
                else
                    foreach (var problem in caught)
                        Console.WriteLine($"  credential-scan-mismatch: caught, as expected: {problem}");
            }

            if (failures.Count > 0)
                throw new InvalidOperationException("ComposeLint:\n  " + string.Join("\n  ", failures));
        });

    JsonDocument ComposeConfig(AbsolutePath[] files)
    {
        var output = new StringWriter();
        ProcessRunner.Run(Docker.Compose.Config(s =>
        {
            foreach (var f in files)
                s.AddFile(f.Value);
            s.SetFormat("json");
        }), stdout: output, sourceTargetName: nameof(ComposeLint));
        return JsonDocument.Parse(output.ToString());
    }

    // The evaluator's write tier and the api's read tier as the hosts read them: blank is the Postgres floor, and any
    // case matches (TOBS-137).
    static (string Sink, string Store) TierPair(JsonElement services)
    {
        static string Tier(JsonElement services, string service, string variable) =>
            services.TryGetProperty(service, out var s) && Env(s, variable) is { } v && v.Trim().Length > 0
                ? v.Trim().ToLowerInvariant()
                : "postgres";
        return (Tier(services, "evaluator", "OBSERVER_SINK"), Tier(services, "api", "OBSERVER_STORE"));
    }

    static string StorageTiers(JsonElement services)
    {
        var (sink, store) = TierPair(services);
        return $"evaluator writes {sink}, api reads {store}";
    }

    /// <summary>
    /// TOBS-208: the api must read spans and logs where the evaluator writes them. postgres and duckdb both read
    /// Postgres, so they pair with sink postgres; clickhouse pairs only with itself. On the ClickHouse tier both
    /// services need OBSERVER_CLICKHOUSE (the hosts refuse to start without it), and the same server.
    /// </summary>
    static List<string> StorageTierProblems(JsonElement services)
    {
        var problems = new List<string>();
        if (!services.TryGetProperty("evaluator", out var evaluator) || !services.TryGetProperty("api", out var api))
            return problems;
        var (sink, store) = TierPair(services);
        if (sink == "clickhouse" && store != "clickhouse")
            problems.Add($"the evaluator writes spans and logs to ClickHouse (OBSERVER_SINK=clickhouse) but the api reads {store} "
                + "(OBSERVER_STORE), so new spans and logs are never shown.");
        else if (sink != "clickhouse" && store == "clickhouse")
            problems.Add($"the api reads ClickHouse (OBSERVER_STORE=clickhouse) but the evaluator writes {sink} "
                + "(OBSERVER_SINK), so ClickHouse receives no new spans or logs.");
        var evaluatorClickHouse = Env(evaluator, "OBSERVER_CLICKHOUSE");
        var apiClickHouse = Env(api, "OBSERVER_CLICKHOUSE");
        if (sink == "clickhouse" && string.IsNullOrWhiteSpace(evaluatorClickHouse))
            problems.Add("the evaluator writes ClickHouse but has no OBSERVER_CLICKHOUSE.");
        if (store == "clickhouse" && string.IsNullOrWhiteSpace(apiClickHouse))
            problems.Add("the api reads ClickHouse but has no OBSERVER_CLICKHOUSE.");
        if (sink == "clickhouse" && store == "clickhouse" && !string.IsNullOrWhiteSpace(evaluatorClickHouse)
            && !string.IsNullOrWhiteSpace(apiClickHouse) && evaluatorClickHouse != apiClickHouse)
            problems.Add($"the api reads ClickHouse at '{apiClickHouse}' but the evaluator writes '{evaluatorClickHouse}'.");
        return problems;
    }

    static readonly string[] CredentialScanKeys = ["OBSERVER_CREDENTIAL_SCAN_ENABLED", "OBSERVER_CREDENTIAL_SCAN_MAX_CHARS"];

    // A credential scan setting as CredentialScan.FromEnvironment reads it: ENABLED as on or off (blank, 0, false, off
    // and no are off; 1, true, on and yes are on), MAX_CHARS as a whole number in range, blank being the built-in
    // default. Null for a value the host would refuse at startup.
    static string? CredentialScanSetting(string key, string? raw)
    {
        var value = raw?.Trim() ?? "";
        if (key == "OBSERVER_CREDENTIAL_SCAN_ENABLED")
            return value.ToLowerInvariant() switch
            {
                "" or "0" or "false" or "off" or "no" => "off",
                "1" or "true" or "on" or "yes" => "on",
                _ => null,
            };
        if (value.Length == 0)
            return "1048576";
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var chars) && chars is >= 1024 and <= 16_777_216
            ? chars.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    static string CredentialScanSummary(JsonElement services) =>
        services.TryGetProperty("evaluator", out var evaluator)
            ? $"credential scan {CredentialScanSetting(CredentialScanKeys[0], Env(evaluator, CredentialScanKeys[0])) ?? "invalid"}, "
                + $"max chars {CredentialScanSetting(CredentialScanKeys[1], Env(evaluator, CredentialScanKeys[1])) ?? "invalid"}"
            : "no evaluator";

    /// <summary>
    /// TOBS-235: the evaluator scans telemetry and the api scans replay session fields, and each reads
    /// OBSERVER_CREDENTIAL_SCAN_ENABLED and OBSERVER_CREDENTIAL_SCAN_MAX_CHARS itself, so the two must resolve to the
    /// same settings. Values are compared as the hosts read them (1 and true are the same, blank is the default); one a
    /// host would refuse at startup is reported as well.
    /// </summary>
    static List<string> CredentialScanProblems(JsonElement services)
    {
        var problems = new List<string>();
        if (!services.TryGetProperty("evaluator", out var evaluator) || !services.TryGetProperty("api", out var api))
            return problems;
        foreach (var key in CredentialScanKeys)
        {
            var evaluatorRaw = Env(evaluator, key);
            var apiRaw = Env(api, key);
            var evaluatorSetting = CredentialScanSetting(key, evaluatorRaw);
            var apiSetting = CredentialScanSetting(key, apiRaw);
            if (evaluatorSetting is null)
                problems.Add($"the evaluator's {key} is '{evaluatorRaw}', which it refuses at startup.");
            if (apiSetting is null)
                problems.Add($"the api's {key} is '{apiRaw}', which it refuses at startup.");
            if (evaluatorSetting is not null && apiSetting is not null && evaluatorSetting != apiSetting)
                problems.Add($"the api and the evaluator disagree on {key}: the api resolves "
                    + $"{(apiRaw is null ? "unset" : $"'{apiRaw}'")} ({apiSetting}), the evaluator "
                    + $"{(evaluatorRaw is null ? "unset" : $"'{evaluatorRaw}'")} ({evaluatorSetting}). Set it once, for both, "
                    + "through the shared x-credential-scan block (OBSERVER_CREDENTIAL_SCAN_* in .env).");
        }
        return problems;
    }

    // An overlay that gives the two services their own values for both credential scan variables: the api has the scan
    // on and a 4096 cap, the evaluator off and a 2048 cap. Both are set on both services, so the result does not depend
    // on what .env or the shell sets. ComposeLint must report both.
    AbsolutePath WriteCredentialScanMismatchOverlay()
    {
        var dir = Artifacts / "compose-lint";
        System.IO.Directory.CreateDirectory(dir.Value);
        var path = dir / "credential-scan-mismatch.yml";
        System.IO.File.WriteAllText(path.Value, "# Generated by ComposeLint. Do not edit.\n"
            + "services:\n"
            + "  api:\n    environment:\n"
            + "      OBSERVER_CREDENTIAL_SCAN_ENABLED: \"1\"\n      OBSERVER_CREDENTIAL_SCAN_MAX_CHARS: \"4096\"\n"
            + "  evaluator:\n    environment:\n"
            + "      OBSERVER_CREDENTIAL_SCAN_ENABLED: \"0\"\n      OBSERVER_CREDENTIAL_SCAN_MAX_CHARS: \"2048\"\n");
        return path;
    }

    /// <summary>
    /// TOBS-145: when the evaluator drains Valkey, the API must be given the same Valkey address, or Storage and
    /// health reports the raw bucket as the file spool and stream lag can never raise the degraded banner.
    /// </summary>
    static List<string> RawBucketWiringProblems(JsonElement services)
    {
        var problems = new List<string>();
        if (!services.TryGetProperty("evaluator", out var evaluator) || Env(evaluator, "OBSERVER_RAWBUCKET") != "valkey")
            return problems;
        var evaluatorValkey = Env(evaluator, "OBSERVER_VALKEY");
        if (!services.TryGetProperty("api", out var api))
            return problems;
        var apiValkey = Env(api, "OBSERVER_VALKEY");
        if (string.IsNullOrEmpty(apiValkey))
            problems.Add("the evaluator drains Valkey but the api has no OBSERVER_VALKEY, so Storage and health reports the file spool.");
        else if (apiValkey != evaluatorValkey)
            problems.Add($"the api reads Valkey at '{apiValkey}' but the evaluator drains '{evaluatorValkey}'.");
        return problems;
    }

    static string? Env(JsonElement service, string name) =>
        service.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.Object
            && env.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// What would stop a non-root service from using the shared spool in one resolved compose config. Docker creates
    /// a named volume root-owned 0755, so spool-init has to hand it to a group (chown, then a group-writable setgid
    /// chmod), and every other service mounting it has to join that group and start only after spool-init succeeded.
    /// </summary>
    static List<string> SpoolPermissionProblems(JsonElement services)
    {
        var problems = new List<string>();
        var mounting = services.EnumerateObject().Where(s => MountsSpool(s.Value)).ToList();
        if (mounting.Count == 0)
            return problems;

        if (!services.TryGetProperty(SpoolInit, out var init))
        {
            problems.Add($"services mount {SpoolVolume} but there is no {SpoolInit} service to make it writable.");
            return problems;
        }
        if (!MountsSpool(init))
            problems.Add($"{SpoolInit} does not mount {SpoolVolume}.");
        if (!IsRoot(init))
            problems.Add($"{SpoolInit} must run as root to change the volume's owner; it sets user '{User(init)}'.");

        var gid = init.TryGetProperty("environment", out var env) && env.TryGetProperty("SPOOL_GID", out var g)
            ? g.GetString() ?? ""
            : "";
        if (!uint.TryParse(gid, out _))
            problems.Add($"{SpoolInit} has no numeric SPOOL_GID environment value (got '{gid}').");

        var command = init.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Array
            ? string.Join(' ', cmd.EnumerateArray().Select(a => a.GetString()))
            : "";
        if (!command.Contains("chown 0:$$SPOOL_GID /spool", StringComparison.Ordinal)
            && !command.Contains("chown 0:$SPOOL_GID /spool", StringComparison.Ordinal))
            problems.Add($"{SpoolInit} does not chown /spool to the SPOOL_GID group (command: {command}).");
        if (!command.Contains("chmod 2770 /spool", StringComparison.Ordinal))
            problems.Add($"{SpoolInit} does not make /spool group-writable setgid with chmod 2770 (command: {command}).");

        foreach (var service in mounting.Where(s => s.Name != SpoolInit))
        {
            var groups = service.Value.TryGetProperty("group_add", out var ga) && ga.ValueKind == JsonValueKind.Array
                ? ga.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetRawText() : x.GetString()).ToList()
                : [];
            if (!groups.Contains(gid))
                problems.Add($"{service.Name} mounts {SpoolVolume} but does not join the spool group {gid} (group_add).");

            var condition = service.Value.TryGetProperty("depends_on", out var deps)
                && deps.TryGetProperty(SpoolInit, out var dep)
                && dep.TryGetProperty("condition", out var c)
                ? c.GetString()
                : null;
            if (condition != "service_completed_successfully")
                problems.Add($"{service.Name} mounts {SpoolVolume} but does not wait for {SpoolInit} "
                    + "(depends_on condition service_completed_successfully).");

            if (service.Value.TryGetProperty("user", out _) && IsRoot(service.Value))
                problems.Add($"{service.Name} runs as root; only {SpoolInit} may.");
        }
        return problems;

        static bool MountsSpool(JsonElement service) =>
            service.TryGetProperty("volumes", out var volumes)
            && volumes.EnumerateArray().Any(v =>
                v.TryGetProperty("type", out var t) && t.GetString() == "volume"
                && v.TryGetProperty("source", out var src) && src.GetString() == SpoolVolume);

        static string User(JsonElement service) =>
            service.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "";

        // No user means the image's, and busybox runs as root.
        static bool IsRoot(JsonElement service) =>
            User(service).Split(':')[0] is "" or "0" or "root";
    }

    const string ValkeyService = "valkey";

    /// <summary>
    /// TOBS-132: what would make Valkey lose the raw bucket on a restart. The collector acknowledges a sender once its
    /// XADD succeeds, so the stream has to be on disk: the append-only file on, fsynced every second (or every write),
    /// in Valkey's data directory /data, which has to be a named volume so it outlives the container.
    /// </summary>
    static List<string> ValkeyPersistenceProblems(JsonElement valkey)
    {
        var problems = new List<string>();
        var args = valkey.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Array
            ? cmd.EnumerateArray().Select(a => a.GetString() ?? "").ToList()
            : [];
        string? Flag(string name)
        {
            var i = args.LastIndexOf(name);
            return i >= 0 && i + 1 < args.Count ? args[i + 1] : null;
        }
        if (Flag("--appendonly") != "yes")
            problems.Add($"{ValkeyService} does not run with --appendonly yes, so a restart loses every undrained entry "
                + $"(command: {string.Join(' ', args)}).");
        if (Flag("--appendfsync") is not ("everysec" or "always"))
            problems.Add($"{ValkeyService} does not set --appendfsync everysec (or always) (command: {string.Join(' ', args)}).");

        var dataVolume = valkey.TryGetProperty("volumes", out var volumes)
            && volumes.EnumerateArray().Any(v =>
                v.TryGetProperty("type", out var t) && t.GetString() == "volume"
                && v.TryGetProperty("source", out var src) && !string.IsNullOrEmpty(src.GetString())
                && v.TryGetProperty("target", out var target) && target.GetString() == "/data");
        if (!dataVolume)
            problems.Add($"{ValkeyService} does not mount a named volume at /data, so its append-only file dies with the container.");
        return problems;
    }

    // ----- Smoke: the real images against a real spool volume, read back as a signed-in user (nightly) -----

    [Parameter("ComposeSmoke: compose project name. Isolates the smoke stack's containers, network, volumes and images.")]
    readonly string ComposeSmokeProject = "tobs-smoke";

    [Parameter("ComposeSmoke: loopback host port for the collector's OTLP/HTTP receiver.")]
    readonly int ComposeSmokeOtlpPort = 34318;

    [Parameter("ComposeSmoke: loopback host port for the api, which the smoke reads back through as a signed-in user.")]
    readonly int ComposeSmokeApiPort = 38080;

    [Parameter("ComposeSmoke: loopback host port for the bundled Dex, which the smoke signs in at.")]
    readonly int ComposeSmokeDexPort = 35556;

    [Parameter("ComposeSmoke: build the images without the layer cache, to time a first build on a host that has built before.")]
    readonly bool ComposeSmokeNoCache = false;

    AbsolutePath ComposeSmokeDir => Artifacts / "compose-smoke";

    Target ComposeSmoke => _ => _
        .Description("Install the whole floor compose stack (postgres, dex, spool-init, collector, evaluator, api) as a first "
            + "install would, under an isolated project (ADR 0001, TOBS-229): build the images, start from a root-owned spool "
            + "volume as Docker or an older release leaves it (TOBS-112), create a project and admit the dev user with the "
            + "evaluator one-shots, sign in at the bundled Dex with the authorization code flow the UI uses, send one OTLP span "
            + "and one log, and read both back through the api as that user; then check the log reached Postgres and the "
            + "spool drained. Prints how long each step took. ComposeSmokeTeardown removes the stack afterwards, also on a "
            + "failure or Ctrl+C. Needs Docker.")
        .Triggers(nameof(ComposeSmokeTeardown))
        .Executes(async ct =>
        {
            var files = ComposeSmokeFileSet();
            var marker = $"compose-smoke {Guid.NewGuid():N}";
            const string project = "compose-smoke";
            var timings = new List<(string Step, TimeSpan Took)>();

            // Start clean, in case an earlier run was killed before its own teardown.
            ProcessRunner.Run(ComposeSmokeDown(files), sourceTargetName: nameof(ComposeSmoke));
            try
            {
                var step = Stopwatch.StartNew();
                ProcessRunner.Run(Docker.Compose.BuildImages(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.NoCache = ComposeSmokeNoCache;
                }), sourceTargetName: nameof(ComposeSmoke));
                timings.Add(($"images built (collector, evaluator, api, dex{(ComposeSmokeNoCache ? "; no layer cache" : "")})", step.Elapsed));

                // Create the spool volume in the state that broke ingest: root-owned 0755, as Docker creates a named
                // volume and as older releases left it. The up below has to repair it with no manual step.
                ProcessRunner.Run(Docker.Compose.Run(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.SetService(SpoolInit).SetRm().SetNoDeps().SetNoTty().SetCommand("sh");
                    s.AddCommandArg("-c").AddCommandArg("chown 0:0 /spool && chmod 0755 /spool");
                }), sourceTargetName: nameof(ComposeSmoke));

                // Every service, as `docker compose up` starts them. Pulls postgres and busybox only if missing.
                var up = Stopwatch.StartNew();
                ProcessRunner.Run(Docker.Compose.Up(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.SetDetach().SetWait().SetWaitTimeout(180);
                }), sourceTargetName: nameof(ComposeSmoke));
                using var http = ComposeSmokeHttp();
                await ComposeSmokeAnswering(http, ct);
                timings.Add(("stack up and answering (api /health, Dex discovery)", up.Elapsed));

                step.Restart();
                ComposeSmokeOneShot(files, "create-project", project, "Compose smoke");
                ComposeSmokeOneShot(files, "allow-user", ComposeSmokeDevEmail, "viewer");
                timings.Add(("project created and dev user admitted (two evaluator one-shots)", step.Elapsed));

                step.Restart();
                var idToken = await ComposeSmokeSignIn(http, ct);
                timings.Add(("signed in at the bundled Dex (authorization code + PKCE)", step.Elapsed));

                var traceId = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                var sent = Stopwatch.StartNew();
                await SendSmokeSpan(http, project, marker, traceId, ct);
                await SendSmokeLog(http, project, marker, ct);
                var seen = await ComposeSmokeReadBack(http, idToken, project, marker, traceId, sent, ct);
                timings.Add(("first span visible through the api, after it was sent", seen.Span));
                timings.Add(("first log visible through the api, after it was sent", seen.Log));
                timings.Add(("from `up` to both visible through the api", up.Elapsed));

                var deadline = DateTime.UtcNow.AddSeconds(90);
                var landed = false;
                var drained = false;
                while (DateTime.UtcNow < deadline && !(landed && drained))
                {
                    landed = landed || ComposeSmokeQuery(files,
                        $"select count(*) from observer.mt_doc_ingestedlog where data->>'Body' = '{marker}'") == "1";
                    drained = landed && ComposeSmokeSpoolListing(files).Length == 0;
                    if (!(landed && drained))
                        await Task.Delay(TimeSpan.FromSeconds(3), ct);
                }
                if (!landed)
                    throw new InvalidOperationException(
                        "ComposeSmoke: the OTLP log never reached Postgres. A spool the collector cannot write logs "
                        + "'rawfile: land payload: ... permission denied' in the collector output above.");
                if (!drained)
                    throw new InvalidOperationException(
                        $"ComposeSmoke: the log was ingested but the spool still holds [{ComposeSmokeSpoolListing(files)}]: "
                        + "the evaluator cannot delete what it drained, so it would ingest it again.");
                Console.WriteLine("  OTLP span and log read back through the api as the signed-in dev user; "
                    + "the log is in Postgres once and the spool drained");
            }
            catch when (!ct.IsCancellationRequested)
            {
                ProcessRunner.Execute(Docker.Compose.Logs(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.Tail = "80";
                    s.NoColor = true;
                    s.Services.AddRange([SpoolInit, "collector", "evaluator", "api", "dex"]);
                }), sourceTargetName: nameof(ComposeSmoke));
                throw;
            }
            finally
            {
                ComposeSmokePrintTimings(timings);
            }
        });

    // Removes the smoke stack: containers, network, volumes and the images it built. Triggered by ComposeSmoke and
    // assured, so it runs when the smoke passes, fails or is interrupted: on Ctrl+C (or SIGTERM) Tamp cancels the smoke,
    // stops the process it was running, and gives this target its own token for the shutdown grace period (10 s unless
    // --shutdown-timeout says otherwise; a second Ctrl+C forces the exit at once). Anything a forced exit leaves behind
    // is removed by the down the next ComposeSmoke starts with.
    Target ComposeSmokeTeardown => _ => _
        .Description("Remove the ComposeSmoke stack: its containers, network, volumes and built images. Runs after ComposeSmoke "
            + "whether it passed, failed or was interrupted.")
        .AssuredAfterFailure()
        .Executes(() => ProcessRunner.Run(ComposeSmokeDown(ComposeSmokeFileSet()), sourceTargetName: nameof(ComposeSmokeTeardown)));

    AbsolutePath[] ComposeSmokeFileSet() => [ComposeFile, WriteComposeSmokeOverride()];

    void ComposeSmokeOneShot(AbsolutePath[] files, string command, params string[] args) =>
        ProcessRunner.Run(Docker.Compose.Run(s =>
        {
            ComposeSmokeFiles(s, files);
            s.SetService("evaluator").SetRm().SetNoTty().SetCommand(command);
            foreach (var arg in args)
                s.AddCommandArg(arg);
        }), sourceTargetName: nameof(ComposeSmoke));

    static void ComposeSmokePrintTimings(List<(string Step, TimeSpan Took)> timings)
    {
        if (timings.Count == 0)
            return;
        Console.WriteLine("  ComposeSmoke timings:");
        foreach (var (step, took) in timings)
            Console.WriteLine($"    {took.TotalSeconds,7:F1} s  {step}");
    }

    // Isolates the smoke stack from any stack already running on the host: the project name scopes the network,
    // volumes and built images; this renames every container and publishes only the collector's OTLP/HTTP port, the
    // api and Dex, each on a loopback port of its own.
    AbsolutePath WriteComposeSmokeOverride()
    {
        var output = new StringWriter();
        ProcessRunner.Run(Docker.Compose.Config(s => s.AddFile(ComposeFile.Value).SetServicesListOnly()),
            stdout: output, sourceTargetName: nameof(ComposeSmoke));
        var yaml = new StringBuilder("# Generated by ComposeSmoke. Do not edit.\nservices:\n");
        foreach (var service in output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .Order(StringComparer.Ordinal))
        {
            yaml.Append($"  {service}:\n    container_name: {ComposeSmokeProject}-{service}\n");
            yaml.Append(service switch
            {
                "collector" => $"    ports: !override\n      - \"127.0.0.1:{ComposeSmokeOtlpPort}:4318\"\n",
                "api" => $"    ports: !override\n      - \"127.0.0.1:{ComposeSmokeApiPort}:8080\"\n",
                "dex" => $"    ports: !override\n      - \"127.0.0.1:{ComposeSmokeDexPort}:5556\"\n",
                _ => "    ports: !reset []\n",
            });
            // The token issuer is http://id.localhost:5556/dex. The floor reaches it through the host's published Dex port
            // (the api's host-gateway alias); the smoke publishes Dex elsewhere, so the api reaches the smoke's own Dex
            // by that name on the project network instead, and never a Dex another stack on this host publishes.
            if (service == "dex")
                yaml.Append($"    networks:\n      default:\n        aliases: [\"{ComposeSmokeIssuerHost}\"]\n");
            if (service == "api")
                yaml.Append("    extra_hosts: !reset []\n");
        }
        System.IO.Directory.CreateDirectory(ComposeSmokeDir.Value);
        var path = ComposeSmokeDir / "isolate.yml";
        System.IO.File.WriteAllText(path.Value, yaml.ToString());
        return path;
    }

    void ComposeSmokeFiles(DockerComposeBaseSettings s, AbsolutePath[] files)
    {
        foreach (var f in files)
            s.AddFile(f.Value);
        s.SetProjectName(ComposeSmokeProject);
    }

    // --rmi local removes only the images this project built (named after the project), never pulled ones.
    CommandPlan ComposeSmokeDown(AbsolutePath[] files) => Docker.Compose.Down(s =>
    {
        ComposeSmokeFiles(s, files);
        // A short stop timeout: after Ctrl+C this runs inside Tamp's shutdown grace period (ComposeSmokeTeardown).
        s.SetVolumes().SetRmi("local").SetRemoveOrphans().SetTimeout(3);
    });

    // The ingested-log table is created on first write, so a failed query means "not yet", not an error.
    string ComposeSmokeQuery(AbsolutePath[] files, string sql)
    {
        var output = new StringWriter();
        var exit = ProcessRunner.Execute(Docker.Compose.Exec(s =>
        {
            ComposeSmokeFiles(s, files);
            s.SetService("postgres").SetNoTty().SetCommand("psql");
            foreach (var arg in new[] { "-U", "observer", "-d", "observer", "-tAc", sql })
                s.AddCommandArg(arg);
        }), stdout: output, stderr: TextWriter.Null, sourceTargetName: nameof(ComposeSmoke));
        return exit == 0 ? output.ToString().Trim() : "";
    }

    // Lists the spool through the one-shot spool-init container (busybox has ls; the collector image has no shell).
    string ComposeSmokeSpoolListing(AbsolutePath[] files)
    {
        var output = new StringWriter();
        ProcessRunner.Run(Docker.Compose.Run(s =>
        {
            ComposeSmokeFiles(s, files);
            s.SetService(SpoolInit).SetRm().SetNoDeps().SetNoTty().SetCommand("ls").AddCommandArg("-A").AddCommandArg("/spool");
        }), stdout: output, sourceTargetName: nameof(ComposeSmoke));
        return output.ToString().Trim();
    }
}
