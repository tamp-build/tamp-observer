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
            + "ClickHouse connection on both, and that stacking the DuckDB overlay on the ClickHouse one is caught (TOBS-208). "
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
                failures.AddRange(problems.Select(p => $"{name}: {p}"));
                Console.WriteLine(problems.Count == 0
                    ? $"  {name}: spool permissions, raw bucket and storage tiers wired ({StorageTiers(services)})"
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

    // ----- Smoke: the real images against a real spool volume (nightly) -----

    [Parameter("ComposeSmoke: compose project name. Isolates the smoke stack's containers, network, volumes and images.")]
    readonly string ComposeSmokeProject = "tobs-smoke";

    [Parameter("ComposeSmoke: loopback host port for the collector's OTLP/HTTP receiver.")]
    readonly int ComposeSmokeOtlpPort = 34318;

    AbsolutePath ComposeSmokeDir => Artifacts / "compose-smoke";

    Target ComposeSmoke => _ => _
        .Description("Build and run the floor compose stack (postgres, spool-init, collector, evaluator) under an isolated "
            + "project, starting from a root-owned spool volume as Docker or an older release leaves it, send one OTLP log "
            + "and check it reaches Postgres and leaves the spool empty (TOBS-112). Removes its containers, volumes and "
            + "images afterwards. Needs Docker.")
        .Executes(async () =>
        {
            var files = new[] { ComposeFile, WriteComposeSmokeOverride() };
            var marker = $"compose-smoke {Guid.NewGuid():N}";
            const string project = "compose-smoke";

            // Start clean, in case an earlier run was killed before its own teardown.
            ProcessRunner.Run(ComposeSmokeDown(files), sourceTargetName: nameof(ComposeSmoke));
            try
            {
                // Create the spool volume in the state that broke ingest: root-owned 0755, as Docker creates a named
                // volume and as older releases left it. The up below has to repair it with no manual step.
                ProcessRunner.Run(Docker.Compose.Run(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.SetService(SpoolInit).SetRm().SetNoDeps().SetNoTty().SetCommand("sh");
                    s.AddCommandArg("-c").AddCommandArg("chown 0:0 /spool && chmod 0755 /spool");
                }), sourceTargetName: nameof(ComposeSmoke));

                ProcessRunner.Run(Docker.Compose.Up(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.SetDetach().SetBuild().SetWait().SetWaitTimeout(180);
                    s.AddService("postgres").AddService("collector").AddService("evaluator");
                }), sourceTargetName: nameof(ComposeSmoke));

                ProcessRunner.Run(Docker.Compose.Run(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.SetService("evaluator").SetRm().SetNoTty().SetCommand("create-project");
                    s.AddCommandArg(project).AddCommandArg("Compose smoke");
                }), sourceTargetName: nameof(ComposeSmoke));

                await SendSmokeLog(project, marker);

                var deadline = DateTime.UtcNow.AddSeconds(90);
                var landed = false;
                var drained = false;
                while (DateTime.UtcNow < deadline && !(landed && drained))
                {
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    landed = landed || ComposeSmokeQuery(files,
                        $"select count(*) from observer.mt_doc_ingestedlog where data->>'Body' = '{marker}'") == "1";
                    drained = landed && ComposeSmokeSpoolListing(files).Length == 0;
                }
                if (!landed)
                    throw new InvalidOperationException(
                        "ComposeSmoke: the OTLP log never reached Postgres. A spool the collector cannot write logs "
                        + "'rawfile: land payload: ... permission denied' in the collector output above.");
                if (!drained)
                    throw new InvalidOperationException(
                        $"ComposeSmoke: the log was ingested but the spool still holds [{ComposeSmokeSpoolListing(files)}]: "
                        + "the evaluator cannot delete what it drained, so it would ingest it again.");
                Console.WriteLine("  OTLP log landed in Postgres and the spool drained");
            }
            catch
            {
                ProcessRunner.Execute(Docker.Compose.Logs(s =>
                {
                    ComposeSmokeFiles(s, files);
                    s.Tail = "80";
                    s.NoColor = true;
                    s.Services.AddRange([SpoolInit, "collector", "evaluator"]);
                }), sourceTargetName: nameof(ComposeSmoke));
                throw;
            }
            finally
            {
                ProcessRunner.Run(ComposeSmokeDown(files), sourceTargetName: nameof(ComposeSmoke));
            }
        });

    // Isolates the smoke stack from any stack already running on the host: the project name scopes the network,
    // volumes and built images; this renames every container and publishes only the collector's OTLP/HTTP port.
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
            yaml.Append(service == "collector"
                ? $"    ports: !override\n      - \"127.0.0.1:{ComposeSmokeOtlpPort}:4318\"\n"
                : "    ports: !reset []\n");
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
        s.SetVolumes().SetRmi("local").SetRemoveOrphans();
    });

    async Task SendSmokeLog(string project, string marker)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var body = JsonSerializer.Serialize(new
        {
            resourceLogs = new[]
            {
                new
                {
                    resource = new
                    {
                        attributes = new object[]
                        {
                            new { key = "service.name", value = new { stringValue = "compose-smoke" } },
                            new { key = "tamp.project.key", value = new { stringValue = project } },
                        },
                    },
                    scopeLogs = new[]
                    {
                        new
                        {
                            scope = new { name = "compose-smoke" },
                            logRecords = new[]
                            {
                                new { timeUnixNano = now.ToString(), severityNumber = 9, severityText = "INFO", body = new { stringValue = marker } },
                            },
                        },
                    },
                },
            },
        });
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var response = await http.PostAsync($"http://127.0.0.1:{ComposeSmokeOtlpPort}/v1/logs",
            new StringContent(body, Encoding.UTF8, "application/json"));
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"ComposeSmoke: the collector refused the OTLP log: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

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
