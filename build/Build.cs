using System.Text.RegularExpressions;
using Tamp;
using Tamp.Go;
using Tamp.Helm.V3;
using Tamp.NetCli.V10;
using Tamp.Npm.V10;
using Tamp.SonarScanner.V10;

/// <summary>
/// tamp-observer's self-hosted build script. tamp drives the project's own pipeline (rule #3).
/// Run via <c>dotnet run --project build -- &lt;target&gt;</c>, or, after
/// <c>dotnet tool install -g Tamp.Cli</c>, via <c>tamp &lt;target&gt;</c>.
/// </summary>
partial class Build : TampBuild
{
    public static int Main(string[] args)
    {
        // Export the build's own ADR 0018 telemetry to tamp-observer when a collector is configured (CI dogfood).
        using var telemetry = BuildTelemetry.Start();
        return Execute<Build>(args);
    }

    [Parameter("Build configuration")]
    readonly Configuration Configuration = IsLocalBuild ? Configuration.Debug : Configuration.Release;

    [Solution] readonly Solution Solution = null!;

    // ----- Narrowing a test run (TOBS-61). Both default to unset, which runs exactly what CI runs. -----

    [Parameter("Run UnitTest/IntegrationTest/Test for one test project: a project name in the solution or a path. Default: the whole solution.")]
    readonly string? TestProject = null;

    [Parameter("Extra `dotnet test --filter` expression, ANDed with the target's own Category filter. Default: none.")]
    readonly string? TestFilter = null;

    // ----- SonarCloud (SonarQube Cloud) -----

    // dotnet-sonarscanner is a DLL-based .NET tool; install it globally in CI
    // (`dotnet tool install --global dotnet-sonarscanner`) and resolve the apphost from PATH.
    // Optional so the fast unit lane (which never runs Sonar) does not require it to be installed.
    [FromPath("dotnet-sonarscanner", Optional = true)]
    readonly Tool SonarTool = null!;

    [Secret("SonarCloud token", EnvironmentVariable = "SONAR_TOKEN")]
    readonly Secret SonarToken = null!;

    [Parameter("Sonar host URL", EnvironmentVariable = "SONAR_HOST_URL")]
    readonly string SonarHostUrl = "https://sonarcloud.io";

    [Parameter("SonarCloud organization")]
    readonly string SonarOrganization = "tamp-build";

    [Parameter("SonarCloud project key")]
    readonly string SonarProjectKey = "tamp-build_tamp-observer";

    AbsolutePath CoverageDir => RootDirectory / "artifacts" / "coverage";

    // ----- Go collector (ADR 0003) -----

    // Optional so non-Go lanes (unit tests) do not require the Go toolchain on PATH.
    [FromPath("go", Optional = true)] readonly Tool GoBin = null!;

    // Optional so .NET-only lanes do not require Node/npm on PATH (ADR 0014: Svelte frontend, rule #3 dogfood).
    [FromPath("npm", Optional = true)] readonly Tool NpmBin = null!;

    AbsolutePath Frontend => RootDirectory / "frontend";
    // Written by `npm run test:coverage` (reportsDirectory in frontend/vite.config.ts).
    AbsolutePath FrontendLcov => Artifacts / "test-results" / "frontend" / "lcov.info";

    // Optional so .NET-only lanes do not require helm on PATH (k8s deploy chart, rule #3 dogfood).
    [FromPath("helm", Optional = true)] readonly Tool HelmBin = null!;

    AbsolutePath Chart => RootDirectory / "deploy" / "helm" / "tamp-observer";

    const string OcbVersion = "v0.166.0";

    AbsolutePath Collector => RootDirectory / "src" / "collector";
    AbsolutePath CollectorDist => Collector / "_dist";
    AbsolutePath Artifacts => RootDirectory / "artifacts";
    AbsolutePath GoCoverageDir => CoverageDir / "go";

    // Every Go module under src/collector (each exporter is its own module, so there is no single `./...`
    // that spans them). Discovered rather than listed so a new exporter is tested and covered without a
    // build change. _dist is the ocb-generated distribution, not ours to test.
    AbsolutePath[] CollectorModules => Collector.EnumerateDirectories()
        .Where(d => System.IO.File.Exists((d / "go.mod").Value))
        .Where(d => !System.IO.Path.GetFileName(d.Value).StartsWith('_'))
        .OrderBy(d => d.Value, StringComparer.Ordinal)
        .ToArray();

    AbsolutePath GoCoverageOf(AbsolutePath module) =>
        GoCoverageDir / $"{System.IO.Path.GetFileName(module.Value)}.coverage.out";
    string HostCollector => OperatingSystem.IsWindows() ? "tamp-observer-collector.exe" : "tamp-observer-collector";

    Target Info => _ => _
        .Description("Print build context.")
        .Executes(() =>
        {
            Console.WriteLine($"  Configuration: {Configuration}");
            Console.WriteLine($"  Solution:      {Solution.Name} ({Solution.Projects.Count} projects)");
            Console.WriteLine($"  Local build:   {IsLocalBuild}");
        });

    Target Clean => _ => _
        .Description("Delete bin/obj across the tree.")
        .Executes(() =>
        {
            foreach (var d in RootDirectory.GlobDirectories("**/bin", "**/obj"))
                d.Delete();
        });

    Target Restore => _ => _
        .Description("dotnet restore the solution.")
        .Executes(() => DotNet.Restore(s => s.SetProject(Solution.Path)));

    Target Compile => _ => _
        .DependsOn(nameof(Restore))
        .Description("dotnet build the solution.")
        .Executes(() => DotNet.Build(s => s
            .SetProject(Solution.Path)
            .SetConfiguration(Configuration)
            .SetNoRestore(true)));

    Target Test => _ => _
        .DependsOn(nameof(Compile))
        .Description("Run the full test suite (unit + integration) with coverage. Integration tests need Docker.")
        .Executes(() =>
        {
            PreferIpv4ForTestcontainers();
            return DotNet.Test(s => TestSettings(s, categoryFilter: null));
        });

    Target UnitTest => _ => _
        .DependsOn(nameof(Compile))
        .Description("Run unit tests only (no Testcontainers; fast, for local builds and PR checks).")
        .Executes(() => DotNet.Test(s => TestSettings(s, "Category!=Integration")));

    Target IntegrationTest => _ => _
        .DependsOn(nameof(Compile))
        .Description("Run integration tests only (Testcontainers: Postgres/ClickHouse/Valkey). Nightly.")
        .Executes(() =>
        {
            PreferIpv4ForTestcontainers();
            return DotNet.Test(s => TestSettings(s, "Category=Integration"));
        });

    // Docker Desktop on Windows forwards published ports on both loopbacks, and the IPv6 one (::1, which "localhost"
    // resolves to first) intermittently accepts a connection and never answers it, so integration tests fail with
    // read timeouts at random (TOBS-89). Point Testcontainers at IPv4 unless the caller already chose a host.
    static void PreferIpv4ForTestcontainers()
    {
        if (OperatingSystem.IsWindows()
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TESTCONTAINERS_HOST_OVERRIDE")))
            Environment.SetEnvironmentVariable("TESTCONTAINERS_HOST_OVERRIDE", "127.0.0.1");
    }

    DotNetTestSettings TestSettings(DotNetTestSettings s, string? categoryFilter)
    {
        s = s
            .SetProject(TestTarget())
            .SetConfiguration(Configuration)
            .SetNoBuild(true)
            .AddDataCollector("XPlat Code Coverage")
            .SetSettings((RootDirectory / "build" / "coverlet.runsettings").Value)
            .SetResultsDirectory(CoverageDir);
        // The extra filter narrows the target's category, never replaces it: UnitTest can't pull in integration tests.
        var filter = (categoryFilter, string.IsNullOrWhiteSpace(TestFilter) ? null : TestFilter.Trim()) switch
        {
            (null, null) => null,
            ({ } category, null) => category,
            (null, { } extra) => extra,
            ({ } category, { } extra) => $"({category})&({extra})",
        };
        return filter is null ? s : s.SetFilter(filter);
    }

    string TestTarget()
    {
        if (string.IsNullOrWhiteSpace(TestProject))
            return Solution.Path;
        if (Solution.GetProject(TestProject) is { } project)
            return project.Path;
        var path = System.IO.Path.GetFullPath(TestProject, RootDirectory.Value);
        if (File.Exists(path) || Directory.Exists(path))
            return path;
        throw new InvalidOperationException(
            $"--test-project '{TestProject}' is neither a project in {Solution.Name} nor an existing path.");
    }

    Target Ci => _ => _
        .DependsOn(nameof(Info), nameof(UnitTest))
        .Description("Fast lane (PR / push): info, build, unit tests only. (No Clean: it would delete the running build app's own bin.)");

    // ----- NuGet release (the .NET connector, ADR 0018) -----

    // Only the connectors ship as packages; every other project is IsPackable=false. Listed explicitly so a
    // project that forgets IsPackable=false can never ride along into a release.
    static readonly string[] PackableProjects =
    [
        "src/Tamp.Observer.Connector.AspNetCore/Tamp.Observer.Connector.AspNetCore.csproj",
        "src/Tamp.Observer.Connector.Blazor/Tamp.Observer.Connector.Blazor.csproj",
    ];

    [Secret("NuGet API key", EnvironmentVariable = "NUGET_API_KEY")]
    readonly Secret NuGetApiKey = null!;

    AbsolutePath PackagesDir => Artifacts / "packages";

    // Version: the release workflow exports PACKAGE_VERSION from the tag (v0.2.0 -> 0.2.0), and
    // Directory.Build.props maps it onto <Version>, so Compile and Pack agree (assembly and package version
    // match). Unset, the central <Version> applies.
    Target Pack => _ => _
        .DependsOn(nameof(Compile))
        .Description("Pack the publishable packages (the ASP.NET Core and Blazor connectors) into artifacts/packages.")
        .Executes(() =>
        {
            foreach (var old in PackagesDir.GlobFiles("*.nupkg", "*.snupkg"))
                old.Delete();

            return PackableProjects.Select(project => DotNet.Pack(s => s
                .SetProject((RootDirectory / project).Value)
                .SetConfiguration(Configuration)
                .SetNoBuild(true)
                .SetOutput(PackagesDir.Value))).ToList();
        });

    Target Push => _ => _
        .DependsOn(nameof(Pack))
        .Requires(() => NuGetApiKey != null)
        .Description("Push the packed package(s) to nuget.org (SkipDuplicate).")
        .Executes(() => PackagesDir.GlobFiles("*.nupkg")
            .Select(p => DotNet.NuGetPush(s => s
                .SetPackagePath(p)
                .SetSource("https://api.nuget.org/v3/index.json")
                .SetApiKey(NuGetApiKey)
                .SetSkipDuplicate(true))));

    // SonarCloud analysis is a two-phase scan: Begin before the build, End after tests, with the
    // build and tests running between so the scanner collects MSBuild inputs and coverage.

    Target SonarBegin => _ => _
        .Description("Initialize the SonarCloud pre-build phase.")
        .Before(nameof(Compile))
        .Requires(() => SonarToken != null)
        .Executes(() => SonarScanner.Begin(SonarTool, s => s
            .SetProjectKey(SonarProjectKey)
            .SetOrganization(SonarOrganization)
            .SetHostUrl(SonarHostUrl)
            .SetToken(SonarToken)
            // build/**           : build tooling (NUKE-style DSL), not shipped product code.
            // src/*.TestIngestor/**: a synthetic-telemetry generator (IsPackable=false, Exe) used
            //                       to put fake spans through the pipeline during development. Its
            //                       findings are noise in every category: csharpsquid:S2245 fires on
            //                       `new Random(1337)`, whose fixed seed is the entire point, since
            //                       generated telemetry has to be reproducible. Excluding the project
            //                       is more honest than suppressing that rule one call at a time.
            .SetProperty("sonar.exclusions",
                // build/**           : build tooling, not shipped product code.
                // TestIngestor/**    : a synthetic-telemetry generator; its fixed RNG seed is the point.
                // design/**          : UI design mockups (19 standalone .html files, nothing references
                //                       them). They were 12.8% of the project's duplication and the entire
                //                       reason the gate's duplication condition failed: source/*.dc.html
                //                       and static/*.html are two renderings of the SAME page, so they
                //                       duplicate each other 40-90% BY CONSTRUCTION. Measuring code
                //                       duplication across design mockups answers no question anyone has.
                // Connector.Blazor/wwwroot/** : the generated browser bundle (ConnectorBundle). Its sources
                //                       (frontend/src/lib/connector, frontend/src/lib/replay) are analyzed.
                "build/**,src/Tamp.Observer.TestIngestor/**,design/**,src/Tamp.Observer.Connector.Blazor/wwwroot/**")
            .SetProperty("sonar.cs.opencover.reportsPaths", $"{CoverageDir.Value}/**/coverage.opencover.xml")
            .SetProperty("sonar.go.coverage.reportPaths",
                string.Join(",", CollectorModules.Select(m => GoCoverageOf(m).Value)))
            // Go tests are not lines to cover. SonarScanner for .NET computes sonar.sources/sonar.tests itself
            // (it ignores both if set) and only recognizes JS/TS *.test.*/*.spec.* files as tests, so every
            // *_test.go lands in the main sources and is counted as uncovered code (TOBS-62). Excluding them from
            // coverage is the classification this scanner allows.
            .SetProperty("sonar.coverage.exclusions", "**/*_test.go")
            // The SPA's vitest coverage (FrontendTest). Its SF paths are repo-relative (frontend/src/...),
            // matching the files the scan indexes from the repo root.
            .SetProperty("sonar.javascript.lcov.reportPaths", FrontendLcov.Value)
));

    Target SonarEnd => _ => _
        .After(nameof(Test), nameof(CollectorCoverageMap), nameof(FrontendTest))
        .DependsOn(nameof(SonarBegin))
        .Description("Finalize SonarCloud and submit results.")
        .Executes(() => SonarScanner.End(SonarTool, s => s.SetToken(SonarToken)));

    Target Sonar => _ => _
        .DependsOn(nameof(SonarBegin), nameof(Test), nameof(CollectorCoverageMap), nameof(FrontendTest), nameof(SonarEnd))
        .Description("Full SonarCloud analysis: begin, .NET build + test coverage, Go test coverage, frontend test coverage, end.");

    // ----- Go collector targets (dogfood Tamp.Go, rule #3) -----

    Target CollectorGenerate => _ => _
        .Description("Generate the custom OTel Collector distribution with ocb (via `go run`), no compile.")
        .Executes(() => Go.Run_(GoBin, s => s
            .SetWorkingDirectory(Collector)
            .AddPackage($"go.opentelemetry.io/collector/cmd/builder@{OcbVersion}")
            .AddProgramArgs("--config", "otelcol-builder.yaml", "--skip-compilation")));

    Target CollectorBuild => _ => _
        .DependsOn(nameof(CollectorGenerate))
        .Description("Compile the generated collector for the host (so `components` can be smoke-run).")
        .Executes(() => Go.Build(GoBin, s => s
            .SetWorkingDirectory(CollectorDist)
            .SetCgoEnabled(false)
            .SetTrimpath()
            .SetOutput((Artifacts / HostCollector).Value)
            .AddPackage(".")));

    Target CollectorTest => _ => _
        .Description("Run every collector module's Go unit tests with coverage (feeds SonarCloud Go coverage), "
            + "including the config tests that run the shipped collector configs in-process (ingest auth, ADR 0020).")
        .Executes(() =>
        {
            System.IO.Directory.CreateDirectory(GoCoverageDir.Value);
            return CollectorModules.Select(module => Go.Test(GoBin, s =>
            {
                s.SetWorkingDirectory(module)
                    .SetCover()
                    .SetCoverMode("atomic")
                    .SetCoverProfile(GoCoverageOf(module).Value)
                    .AllPackages();
                // configtest's inputs are the YAML configs one directory up, not Go source: never serve it from the
                // test cache.
                if (System.IO.Path.GetFileName(module.Value) == "configtest")
                    s.Count = 1;
            })).ToList();
        });

    Target CollectorCoverageMap => _ => _
        .DependsOn(nameof(CollectorTest))
        .Description("Rewrite Go coverage paths from module import paths to repo-relative paths for SonarCloud.")
        .Executes(() =>
        {
            // go writes coverage paths as module import paths; rewrite the module prefix to the
            // repo-relative source path so SonarCloud maps coverage onto the indexed Go files. Every
            // collector module is github.com/tamp-build/tamp-observer/collector/<dir>.
            foreach (var module in CollectorModules)
            {
                var cov = GoCoverageOf(module).Value;
                var text = System.IO.File.ReadAllText(cov).Replace(
                    "github.com/tamp-build/tamp-observer/collector/",
                    "src/collector/",
                    StringComparison.Ordinal);
                System.IO.File.WriteAllText(cov, text);
            }
        });

    Target CollectorBuildLinux => _ => _
        .DependsOn(nameof(CollectorGenerate))
        .Description("Cross-compile the collector for the Linux pod target (ADR 0003: linux, CGO disabled, static).")
        .Executes(() => Go.Build(GoBin, s => s
            .SetWorkingDirectory(CollectorDist)
            .SetPlatform("linux", "amd64")
            .SetCgoEnabled(false)
            .SetTrimpath()
            .StripDebugInfo()
            .SetOutput((Artifacts / "tamp-observer-collector-linux-amd64").Value)
            .AddPackage(".")));

    // ----- Svelte frontend targets (dogfood Tamp.Npm, rule #3; ADR 0014) -----

    Target FrontendRestore => _ => _
        .Description("Install frontend dependencies from the lockfile (npm ci).")
        .Executes(() => Npm.Ci(NpmBin, s => s.SetWorkingDirectory(Frontend)));

    Target FrontendApiClient => _ => _
        .DependsOn(nameof(Compile), nameof(FrontendRestore))
        .Description("Regenerate the typed TS client from the API's build-time OpenAPI document (ADR 0014).")
        .Executes(() => Npm.Run(NpmBin, s =>
        {
            s.SetWorkingDirectory(Frontend);
            s.Script = "gen:api";
        }));

    Target FrontendCheck => _ => _
        .DependsOn(nameof(FrontendApiClient))
        .Description("Type-check the Svelte SPA against the generated client (svelte-check).")
        .Executes(() => Npm.Run(NpmBin, s =>
        {
            s.SetWorkingDirectory(Frontend);
            s.Script = "check";
        }));

    Target FrontendTest => _ => _
        .DependsOn(nameof(FrontendCheck))
        .Description("Run the SPA's unit tests (vitest) with coverage; the lcov feeds SonarCloud.")
        .Executes(() => Npm.Run(NpmBin, s =>
        {
            s.SetWorkingDirectory(Frontend);
            // With coverage, so every lane that runs the tests also proves the coverage configuration still
            // works: the Sonar target consumes the same lcov (sonar.javascript.lcov.reportPaths), and a
            // coverage setup that only runs nightly would break silently between scans (TOBS-51).
            s.Script = "test:coverage";
        }));

    Target FrontendBuild => _ => _
        .DependsOn(nameof(FrontendTest))
        .Description("Build the Svelte SPA to static assets in frontend/dist (ADR 0014).")
        .Executes(() => Npm.Run(NpmBin, s =>
        {
            s.SetWorkingDirectory(Frontend);
            s.Script = "build";
        }));

    // ----- Blazor connector browser module (TOBS-22) -----

    // The bundle is committed (frontend/vite.connector.config.ts says why): the .NET lanes and the release pack it
    // without Node. ConnectorBundle regenerates it after a change under frontend/src/lib/connector or
    // frontend/src/lib/replay; ConnectorBundleCheck, run by the frontend CI lane, fails when the committed copy is stale.
    AbsolutePath ConnectorBundleFile => RootDirectory / "src" / "Tamp.Observer.Connector.Blazor" / "wwwroot"
        / "Tamp.Observer.Connector.Blazor.lib.module.js";

    CommandPlan ConnectorBundlePlan() => Npm.Run(NpmBin, s =>
    {
        s.SetWorkingDirectory(Frontend);
        s.Script = "build:connector";
    });

    Target ConnectorBundle => _ => _
        .DependsOn(nameof(FrontendRestore))
        .Description("Bundle the Blazor connector's browser module (the SPA's rrweb recorder plus error capture) into its package's wwwroot.")
        .Executes(ConnectorBundlePlan);

    Target ConnectorBundleCheck => _ => _
        .DependsOn(nameof(FrontendRestore))
        .Description("Rebuild the Blazor connector's browser module and fail when the committed copy differs from the sources.")
        .Executes(() =>
        {
            var committed = ReadBundle();
            ProcessRunner.Run(ConnectorBundlePlan(), sourceTargetName: nameof(ConnectorBundleCheck));
            if (ReadBundle() != committed)
                throw new InvalidOperationException(
                    $"ConnectorBundleCheck: the committed {System.IO.Path.GetRelativePath(RootDirectory.Value, ConnectorBundleFile.Value)} "
                    + "does not match its sources. Run `dotnet run --project build -- ConnectorBundle` and commit the result.");
            Console.WriteLine("  connector bundle matches its sources");
        });

    // Line endings normalized: a Windows checkout may hold CRLF (core.autocrlf) while vite writes LF.
    string ReadBundle() => System.IO.File.Exists(ConnectorBundleFile.Value)
        ? System.IO.File.ReadAllText(ConnectorBundleFile.Value).Replace("\r\n", "\n", StringComparison.Ordinal)
        : "";

    // ----- Helm chart (dogfood Tamp.Helm, rule #3; k8s deploy) -----

    Target HelmRender => _ => _
        .Description("Lint (strict) and render the tamp-observer Helm chart once per OTLP ingest-auth mode (ADR 0020).")
        .Executes(() => HelmModes.SelectMany(mode =>
        {
            // helm template --output-dir appends hook manifests (the provision Job) to a file that already exists, so a
            // re-render would carry the previous run's Job into HelmLint's checks: start each mode from an empty dir.
            var outDir = Artifacts / "helm" / mode.Name;
            if (System.IO.Directory.Exists(outDir.Value))
                outDir.Delete();
            return new[]
            {
                Helm.Lint(HelmBin, s =>
                {
                    s.Chart = Chart.Value;
                    s.Strict = true;
                    foreach (var (key, value) in mode.Values)
                        s.Values[key] = value;
                }),
                // Lint reports a failed `required` only as INFO; a render fails on it, so render every mode as well.
                Helm.Template(HelmBin, s =>
                {
                    s.Release = "lint";
                    s.Chart = Chart.Value;
                    s.OutputDir = outDir.Value;
                    foreach (var (key, value) in mode.Values)
                        s.Values[key] = value;
                }),
            };
        }));

    Target HelmLint => _ => _
        .DependsOn(nameof(HelmRender))
        .Description("Lint and render the Helm chart per mode, then check the api gets the ingest token exactly when "
            + "auth is on (TOBS-92), an nginx ingress's body-size limit follows the larger of the upload and replay chunk caps (TOBS-97, TOBS-125), the raw bucket "
            + "is Valkey on every component, every pod with a writable PVC sets fsGroup, and an unsupported or "
            + "contradictory raw-bucket choice fails the render with its reason (TOBS-115), every pod but the listed "
            + "root ones sets runAsNonRoot and the non-root components run hardened containers, and a leftover "
            + "valkey.enabled=false is refused (TOBS-122), and Valkey keeps its stream in an append-only file on a PVC "
            + "unless persistence is turned off, with Valkey and the evaluator one pod at a time (TOBS-132), and the "
            + "evaluator gets its Valkey reader settings with a fixed consumer name, the browser-telemetry relay follows "
            + "the collector's HTTP port, and imagePullSecrets and each workload's extraEnv reach every pod (TOBS-178), and "
            + "every log-agent container gets K8S_NODE_NAME from spec.nodeName for its node-scoped pod watch (TOBS-196), and "
            + "the api reads spans and logs from the tier the evaluator writes them to, with a mismatched or unconnected "
            + "storage tier refused at render time (TOBS-208), and the api and the evaluator carry the same credential scan "
            + "settings from credentialScan, with an extraEnv entry for either variable or an out-of-range maxChars refused "
            + "at render time (TOBS-235).")
        .Executes(() =>
        {
            foreach (var mode in HelmModes)
            {
                var api = Artifacts / "helm" / mode.Name / "tamp-observer" / "templates" / "api.yaml";
                if (!System.IO.File.Exists(api.Value))
                    throw new InvalidOperationException($"HelmLint: {mode.Name} rendered no api manifest at {api}.");
                var text = System.IO.File.ReadAllText(api.Value);
                var sendsToken = text.Contains("- name: OBSERVER_OTLP_TOKEN\n", StringComparison.Ordinal)
                    || text.Contains("- name: OBSERVER_OTLP_TOKEN\r\n", StringComparison.Ordinal);
                if (sendsToken != mode.ApiToken)
                    throw new InvalidOperationException(mode.ApiToken
                        ? $"HelmLint: {mode.Name} turns ingest auth on, but the api has no OBSERVER_OTLP_TOKEN env."
                        : $"HelmLint: {mode.Name} leaves ingest auth off, but the api has an OBSERVER_OTLP_TOKEN env.");
                Console.WriteLine($"  {mode.Name}: api OBSERVER_OTLP_TOKEN {(sendsToken ? "wired" : "absent")}, as expected");
                HelmCheckRawBucket(mode.Name);
                HelmCheckValkeyPersistence(mode.Name, mode.Values.GetValueOrDefault("valkey.persistence.enabled") != "false");
                HelmCheckWritableVolumes(mode.Name);
                HelmCheckPodSecurity(mode.Name);
                HelmCheckEvaluatorSettings(mode.Name, mode.Values);
                HelmCheckSelfTelemetryRelay(mode.Name, mode.Values);
                HelmCheckPullSecretsAndExtraEnv(mode.Name, mode.Values);
                HelmCheckLogAgentNodeName(mode.Name, mode.Values);
                HelmCheckStorageTiers(mode.Name, mode.Values);
                HelmCheckCredentialScan(mode.Name, mode.Values);

                if (mode.IngressBodySize is not { } expected)
                    continue;
                var ingress = Artifacts / "helm" / mode.Name / "tamp-observer" / "templates" / "ingress.yaml";
                if (!System.IO.File.Exists(ingress.Value))
                    throw new InvalidOperationException($"HelmLint: {mode.Name} enables the ingress, but rendered no manifest at {ingress}.");
                var bodySize = Regex.Match(System.IO.File.ReadAllText(ingress.Value),
                    @"^\s+nginx\.ingress\.kubernetes\.io/proxy-body-size:\s*[""']?([^""'\s]+)[""']?\s*$",
                    RegexOptions.Multiline);
                var actual = bodySize.Success ? bodySize.Groups[1].Value : "";
                if (actual != expected)
                    throw new InvalidOperationException(
                        $"HelmLint: {mode.Name} expects the ingress proxy-body-size annotation to be "
                        + $"{(expected.Length == 0 ? "absent" : $"'{expected}'")}, but it is "
                        + $"{(actual.Length == 0 ? "absent" : $"'{actual}'")}.");
                Console.WriteLine($"  {mode.Name}: ingress proxy-body-size {(actual.Length == 0 ? "absent" : actual)}, as expected");
            }
            HelmCheckRefusals();
            HelmCheckCredentialScanValuesFile();
        });

    static string ReadRendered(string file) =>
        System.IO.File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);

    // TOBS-115: Valkey is the only raw bucket on Kubernetes, and the collector, evaluator and Valkey itself must agree.
    void HelmCheckRawBucket(string mode)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var collector = ReadRendered((templates / "collector.yaml").Value);
        var evaluator = ReadRendered((templates / "evaluator.yaml").Value);
        var problems = new List<string>();
        if (!collector.Contains("- \"/etc/observer/collector.valkey.yaml\"\n", StringComparison.Ordinal))
            problems.Add("the collector does not run the Valkey config");
        if (!collector.Contains("- name: OBSERVER_VALKEY_ADDR\n", StringComparison.Ordinal))
            problems.Add("the collector has no OBSERVER_VALKEY_ADDR");
        if (!Regex.IsMatch(evaluator, @"- name: OBSERVER_RAWBUCKET\n\s+value: ""valkey""\n"))
            problems.Add("the evaluator's OBSERVER_RAWBUCKET is not \"valkey\"");
        if (!evaluator.Contains("- name: OBSERVER_VALKEY\n", StringComparison.Ordinal))
            problems.Add("the evaluator has no OBSERVER_VALKEY");
        if (!System.IO.File.Exists((templates / "valkey.yaml").Value))
            problems.Add("no Valkey is deployed");
        if (problems.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: raw bucket is inconsistent: {string.Join("; ", problems)}.");
        Console.WriteLine($"  {mode}: raw bucket is Valkey on the collector and evaluator, and Valkey is deployed");
    }

    // TOBS-132: the collector acknowledges a sender once its XADD succeeds, so Valkey keeps the stream in an append-only
    // file on a PVC unless persistence is turned off. The root filesystem is read-only, so the data directory has to be
    // the mounted volume, and uid 999 can only write it through fsGroup. Valkey and the evaluator each run one pod at a
    // time: the volume is ReadWriteOnce, and the evaluator reads the stream under one fixed consumer name.
    void HelmCheckValkeyPersistence(string mode, bool persist)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var valkey = ReadRendered((templates / "valkey.yaml").Value);
        var evaluator = ReadRendered((templates / "evaluator.yaml").Value);
        var problems = new List<string>();
        var hasPvc = Regex.IsMatch(valkey, @"^kind: PersistentVolumeClaim\s*$", RegexOptions.Multiline);
        var args = Regex.Match(valkey, @"^\s+args: \[(.*)\]\s*$", RegexOptions.Multiline).Groups[1].Value;
        if (persist)
        {
            if (!hasPvc)
                problems.Add("no Valkey PersistentVolumeClaim");
            foreach (var flag in new[] { @"""--dir"", ""/data""", @"""--appendonly"", ""yes""", @"""--appendfsync"", ""everysec""" })
                if (!args.Contains(flag, StringComparison.Ordinal))
                    problems.Add($"Valkey's args lack {flag} (args: {args})");
            if (!HasYamlLine(valkey, "mountPath: /data") || !Regex.IsMatch(valkey, @"^\s+claimName: \S+-valkey-data\s*$", RegexOptions.Multiline))
                problems.Add("Valkey does not mount its data PVC at /data");
            if (!HasYamlLine(YamlBlocks(valkey, 6, "securityContext"), "fsGroup: 1000"))
                problems.Add("the Valkey pod sets no fsGroup: 1000, so uid 999 cannot write a root-owned volume");
        }
        else
        {
            if (hasPvc || HasYamlLine(valkey, "mountPath: /data"))
                problems.Add("persistence is off but Valkey still has a data PVC");
            if (!args.Contains(@"""--appendonly"", ""no""", StringComparison.Ordinal))
                problems.Add($"persistence is off but Valkey's args do not turn the append-only file off (args: {args})");
        }
        foreach (var (name, doc) in new[] { ("valkey", valkey), ("evaluator", evaluator) })
            if (!Regex.IsMatch(doc, @"^  strategy:\n    type: Recreate\s*$", RegexOptions.Multiline))
                problems.Add($"the {name} Deployment does not use the Recreate strategy");
        if (problems.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: Valkey persistence: {string.Join("; ", problems)}.");
        Console.WriteLine(persist
            ? $"  {mode}: Valkey keeps its stream in an AOF on a PVC at /data (fsGroup 1000); Valkey and evaluator recreate"
            : $"  {mode}: Valkey persistence off, memory only, no PVC; Valkey and evaluator recreate");
    }

    // Pods allowed to mount a writable PVC without fsGroup, and why. Anything else that mounts one must set it.
    static readonly Dictionary<string, string> HelmRootStartPods = new()
    {
        // The official image's entrypoint starts as root, takes ownership of PGDATA and sets it 0700, then drops to
        // the postgres user; a kubelet group change would only fight that mode.
        ["postgres"] = "the image starts as root and owns its own data directory",
    };

    // TOBS-115: a non-root pod writing a PVC needs fsGroup, or a storage class that provisions root-owned volumes
    // leaves it unwritable. Checks every rendered workload, so a PVC added later is held to the same rule.
    void HelmCheckWritableVolumes(string mode)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var checkedPods = new List<string>();
        foreach (var file in System.IO.Directory.EnumerateFiles(templates.Value, "*.yaml").Order(StringComparer.Ordinal))
        {
            foreach (var doc in Regex.Split(ReadRendered(file), @"^---\s*$", RegexOptions.Multiline))
            {
                var kind = Regex.Match(doc, @"^kind:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value;
                if (kind is not ("Deployment" or "StatefulSet" or "DaemonSet" or "Job" or "CronJob"))
                    continue;
                if (!Regex.IsMatch(doc, @"^\s+(persistentVolumeClaim|volumeClaimTemplates):", RegexOptions.Multiline))
                    continue;
                var component = Regex.Match(doc, @"app\.kubernetes\.io/component:\s*(\S+)").Groups[1].Value;
                if (HelmRootStartPods.TryGetValue(component, out var reason))
                {
                    checkedPods.Add($"{component} (exempt: {reason})");
                    continue;
                }
                if (!Regex.IsMatch(doc, @"^\s+fsGroup:\s*\d+\s*$", RegexOptions.Multiline))
                    throw new InvalidOperationException(
                        $"HelmLint: {mode}: the {kind} '{component}' in {System.IO.Path.GetFileName(file)} mounts a PVC but its pod "
                        + "sets no securityContext.fsGroup, so a root-owned volume is unwritable to its non-root user.");
                checkedPods.Add($"{component} (fsGroup set)");
            }
        }

        // The api writes replay chunks as the image's uid 1654: its group, the bounded ownership change, never root.
        var api = ReadRendered((templates / "api.yaml").Value);
        foreach (var line in new[] { "fsGroup: 1654", "fsGroupChangePolicy: OnRootMismatch", "runAsNonRoot: true" })
            if (!Regex.IsMatch(api, $@"^\s+{Regex.Escape(line)}\s*$", RegexOptions.Multiline))
                throw new InvalidOperationException($"HelmLint: {mode}: the api pod securityContext is missing '{line}'.");
        Console.WriteLine($"  {mode}: writable PVCs: {string.Join(", ", checkedPods)}");
    }

    // TOBS-115: values the chart must refuse at render time, and a phrase the refusal must carry so the reason reaches
    // the operator. Each is rendered on its own; the render must fail and stderr must name the problem.
    static readonly (string Name, string ExpectedMessage, Dictionary<string, string> Values)[] HelmRefusals =
    [
        // The file spool needs a volume both pods share; on Kubernetes they are separate pods.
        ("raw-bucket-file", "collector.rawBucket=file is not supported by this chart", new()
        {
            ["collector.rawBucket"] = "file",
        }),
        // Contradictory: the file spool and no Valkey. The unsupported tier is the reason given.
        ("raw-bucket-file-no-valkey", "collector.rawBucket=file is not supported by this chart", new()
        {
            ["collector.rawBucket"] = "file",
            ["valkey.enabled"] = "false",
        }),
        // TOBS-122: valkey.enabled was removed; a site file that still turns Valkey off is told so, since there is no
        // external Valkey setting to fall back on.
        ("valkey-enabled-false", "valkey.enabled was removed from this chart", new()
        {
            ["valkey.enabled"] = "false",
        }),
        // A tier the chart has never had.
        ("raw-bucket-unknown", "collector.rawBucket must be valkey", new()
        {
            ["collector.rawBucket"] = "kafka",
        }),
        // TOBS-207: logAgent.extraEnv renders after the chart's own env, so a K8S_NODE_NAME there would replace the
        // spec.nodeName value the log agent's node-filtered pod watch needs (TOBS-196).
        ("log-agent-extra-env-node-name", "logAgent.extraEnv must not set K8S_NODE_NAME", new()
        {
            ["logAgent.enabled"] = "true",
            ["logAgent.extraEnv[0].name"] = "K8S_NODE_NAME",
            ["logAgent.extraEnv[0].value"] = "lint-node",
        }),
        // TOBS-208: the api must read spans and logs from the tier the evaluator writes them to. ClickHouse writes read
        // from Postgres (directly or through DuckDB) are never shown, and a ClickHouse read of Postgres writes gets nothing new.
        ("sink-clickhouse-store-duckdb", "api.store=duckdb does not match evaluator.sink=clickhouse", new()
        {
            ["evaluator.sink"] = "clickhouse",
            ["api.store"] = "duckdb",
            ["clickhouse.enabled"] = "true",
            ["secrets.clickhouseConnectionString"] = HelmLintClickHouse,
        }),
        ("sink-clickhouse-store-postgres", "api.store=postgres does not match evaluator.sink=clickhouse", new()
        {
            ["evaluator.sink"] = "clickhouse",
            ["api.store"] = "postgres",
            ["clickhouse.enabled"] = "true",
            ["secrets.clickhouseConnectionString"] = HelmLintClickHouse,
        }),
        ("sink-postgres-store-clickhouse", "api.store=clickhouse does not match evaluator.sink=postgres", new()
        {
            ["api.store"] = "clickhouse",
            ["clickhouse.enabled"] = "true",
            ["secrets.clickhouseConnectionString"] = HelmLintClickHouse,
        }),
        // The ClickHouse tier with no connection: neither pod would be given OBSERVER_CLICKHOUSE, and both refuse to start.
        ("sink-clickhouse-not-enabled", "evaluator.sink=clickhouse needs clickhouse.enabled=true", new()
        {
            ["evaluator.sink"] = "clickhouse",
        }),
        ("clickhouse-tier-not-enabled", "evaluator.sink=clickhouse needs clickhouse.enabled=true", new()
        {
            ["evaluator.sink"] = "clickhouse",
            ["api.store"] = "clickhouse",
        }),
        ("sink-clickhouse-no-connection", "evaluator.sink=clickhouse needs a ClickHouse connection string", new()
        {
            ["evaluator.sink"] = "clickhouse",
            ["clickhouse.enabled"] = "true",
        }),
        // Tiers the hosts do not have; they would refuse to start with them, so the render says so first.
        ("sink-unknown", "evaluator.sink must be postgres or clickhouse", new()
        {
            ["evaluator.sink"] = "duckdb",
        }),
        ("store-unknown", "api.store must be empty (follow evaluator.sink), postgres, duckdb or clickhouse", new()
        {
            ["api.store"] = "flatfile",
        }),
        // TOBS-235: the api and the evaluator read the credential scan settings separately. extraEnv renders after the
        // chart's own variables, so an entry for either would change one pod only; the chart sets both from credentialScan.
        ("api-extra-env-scan-enabled", "api.extraEnv must not set OBSERVER_CREDENTIAL_SCAN_ENABLED", new()
        {
            ["api.extraEnv[0].name"] = "OBSERVER_CREDENTIAL_SCAN_ENABLED",
            ["api.extraEnv[0].value"] = "1",
        }),
        ("api-extra-env-scan-max-chars", "api.extraEnv must not set OBSERVER_CREDENTIAL_SCAN_MAX_CHARS", new()
        {
            ["api.extraEnv[0].name"] = "OBSERVER_CREDENTIAL_SCAN_MAX_CHARS",
            ["api.extraEnv[0].value"] = "2048",
        }),
        // Found past the first entry, and with credentialScan itself on (the refusal is not just the default case).
        ("evaluator-extra-env-scan-enabled", "evaluator.extraEnv must not set OBSERVER_CREDENTIAL_SCAN_ENABLED", new()
        {
            ["credentialScan.enabled"] = "true",
            ["evaluator.extraEnv[0].name"] = "LINT_EXTRA_EVALUATOR",
            ["evaluator.extraEnv[0].value"] = "evaluator",
            ["evaluator.extraEnv[1].name"] = "OBSERVER_CREDENTIAL_SCAN_ENABLED",
            ["evaluator.extraEnv[1].value"] = "0",
        }),
        ("evaluator-extra-env-scan-max-chars", "evaluator.extraEnv must not set OBSERVER_CREDENTIAL_SCAN_MAX_CHARS", new()
        {
            ["evaluator.extraEnv[0].name"] = "OBSERVER_CREDENTIAL_SCAN_MAX_CHARS",
            ["evaluator.extraEnv[0].value"] = "2048",
        }),
        // maxChars outside what CredentialScan.FromEnvironment accepts (MinMaxChars to MaxMaxChars, a plain whole
        // number): both hosts would refuse to start, so the render says so first.
        ("scan-max-chars-below-range", CredentialScanMaxCharsRefusal, new()
        {
            ["credentialScan.maxChars"] = "1023",
        }),
        ("scan-max-chars-above-range", CredentialScanMaxCharsRefusal, new()
        {
            ["credentialScan.maxChars"] = "16777217",
        }),
        ("scan-max-chars-negative", CredentialScanMaxCharsRefusal, new()
        {
            ["credentialScan.maxChars"] = "-2048",
        }),
        ("scan-max-chars-not-a-number", CredentialScanMaxCharsRefusal, new()
        {
            ["credentialScan.maxChars"] = "lots",
        }),
        ("scan-enabled-not-a-bool", "credentialScan.enabled must be true or false", new()
        {
            ["credentialScan.enabled"] = "yes",
        }),
    ];

    const string CredentialScanMaxCharsRefusal =
        "credentialScan.maxChars must be a whole number of characters from 1024 to 16777216";

    // A ClickHouse connection string for the lint renders; nothing connects to it.
    const string HelmLintClickHouse = "Host=lint-clickhouse;Port=8123;Database=observer";

    void HelmCheckRefusals()
    {
        foreach (var refusal in HelmRefusals)
        {
            var stderr = new StringWriter();
            var exit = ProcessRunner.Execute(Helm.Template(HelmBin, s =>
            {
                s.Release = "lint";
                s.Chart = Chart.Value;
                foreach (var (key, value) in refusal.Values)
                    s.Values[key] = value;
            }), stdout: TextWriter.Null, stderr: stderr, sourceTargetName: nameof(HelmLint));
            if (exit == 0)
                throw new InvalidOperationException($"HelmLint: {refusal.Name} must fail the render, but it rendered.");
            if (!stderr.ToString().Contains(refusal.ExpectedMessage, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"HelmLint: {refusal.Name} failed the render without saying '{refusal.ExpectedMessage}':\n{stderr}");
            Console.WriteLine($"  {refusal.Name}: render refused, as expected: {refusal.ExpectedMessage}");
        }

        // TOBS-122: a site file written for the older chart may still say valkey.enabled=true, which is what the chart
        // does anyway, so it must keep rendering.
        var leftoverStderr = new StringWriter();
        var leftover = ProcessRunner.Execute(Helm.Template(HelmBin, s =>
        {
            s.Release = "lint";
            s.Chart = Chart.Value;
            s.Values["valkey.enabled"] = "true";
        }), stdout: TextWriter.Null, stderr: leftoverStderr, sourceTargetName: nameof(HelmLint));
        if (leftover != 0)
            throw new InvalidOperationException($"HelmLint: a leftover valkey.enabled=true must still render:\n{leftoverStderr}");
        Console.WriteLine("  valkey-enabled-true: renders, as expected (the leftover value is ignored)");
    }

    // Pods that run as root, and why. Every other rendered workload must set runAsNonRoot (TOBS-122).
    static readonly Dictionary<string, string> HelmRootPods = new()
    {
        ["postgres"] = "the image starts as root and owns its own data directory before dropping to postgres",
        ["log-agent"] = "it reads root-owned node log files",
    };

    // TOBS-122: components whose containers run hardened, with the pod securityContext lines each needs beyond
    // runAsNonRoot (a pinned uid where the image starts as root or names its user instead of a uid) and any other
    // line its manifest needs (Dex's entrypoint writes its rendered config to /tmp, so that stays writable).
    static readonly Dictionary<string, (string[] PodLines, string[] ManifestLines)> HelmHardenedPods = new()
    {
        ["collector"] = ([], []),
        ["evaluator"] = ([], []),
        ["provision-sample"] = ([], []),
        ["valkey"] = (["runAsUser: 999", "runAsGroup: 1000"], []),
        ["dex"] = (["runAsUser: 1001", "runAsGroup: 1001"], ["mountPath: /tmp", "medium: Memory"]),
    };

    static readonly string[] HelmHardenedContainerLines =
        ["allowPrivilegeEscalation: false", "readOnlyRootFilesystem: true"];

    // The block under the first `key:` at exactly this indent, and every later one (one per container), as text.
    static string YamlBlocks(string doc, int indent, string key)
    {
        var blocks = new List<string>();
        var lines = doc.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i] != new string(' ', indent) + key + ":")
                continue;
            for (i++; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Trim().Length > 0 && line.Length - line.TrimStart(' ').Length <= indent)
                {
                    i--;
                    break;
                }
                blocks.Add(line);
            }
        }
        return string.Join("\n", blocks);
    }

    static bool HasYamlLine(string block, string line) =>
        Regex.IsMatch(block, $@"^\s+{Regex.Escape(line)}\s*$", RegexOptions.Multiline);

    // TOBS-122: if an image regressed to root, runAsNonRoot makes the kubelet refuse it instead of running it. Checks
    // every rendered workload, so one added later is held to the same rule unless it is listed as a root pod.
    void HelmCheckPodSecurity(string mode)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var report = new List<string>();
        var hardened = new HashSet<string>();
        foreach (var file in System.IO.Directory.EnumerateFiles(templates.Value, "*.yaml").Order(StringComparer.Ordinal))
        {
            foreach (var doc in Regex.Split(ReadRendered(file), @"^---\s*$", RegexOptions.Multiline))
            {
                var kind = Regex.Match(doc, @"^kind:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value;
                if (kind is not ("Deployment" or "StatefulSet" or "DaemonSet" or "Job"))
                    continue;
                var component = Regex.Match(doc, @"app\.kubernetes\.io/component:\s*(\S+)").Groups[1].Value;
                var where = $"the {kind} '{component}' in {System.IO.Path.GetFileName(file)}";
                if (HelmRootPods.TryGetValue(component, out var reason))
                {
                    report.Add($"{component} (root: {reason})");
                    continue;
                }
                // spec.template.spec.securityContext sits at indent 6 in every workload kind the chart renders.
                var pod = YamlBlocks(doc, 6, "securityContext");
                if (!HasYamlLine(pod, "runAsNonRoot: true"))
                    throw new InvalidOperationException(
                        $"HelmLint: {mode}: {where} sets no pod securityContext.runAsNonRoot: true, so a root image would run.");
                if (!HelmHardenedPods.TryGetValue(component, out var expected))
                {
                    report.Add($"{component} (runAsNonRoot)");
                    continue;
                }
                foreach (var line in expected.PodLines)
                    if (!HasYamlLine(pod, line))
                        throw new InvalidOperationException($"HelmLint: {mode}: {where}: the pod securityContext is missing '{line}'.");
                var container = YamlBlocks(doc, 10, "securityContext");
                foreach (var line in HelmHardenedContainerLines)
                    if (!HasYamlLine(container, line))
                        throw new InvalidOperationException($"HelmLint: {mode}: {where}: the container securityContext is missing '{line}'.");
                if (!Regex.IsMatch(container, @"^\s+drop:\n\s+- ALL\s*$", RegexOptions.Multiline))
                    throw new InvalidOperationException($"HelmLint: {mode}: {where}: the container does not drop ALL capabilities.");
                foreach (var line in expected.ManifestLines)
                    if (!HasYamlLine(doc, line))
                        throw new InvalidOperationException($"HelmLint: {mode}: {where} is missing '{line}'.");
                hardened.Add(component);
                report.Add($"{component} (runAsNonRoot, hardened container)");
            }
        }
        var missing = HelmHardenedPods.Keys.Where(c => !hardened.Contains(c)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: expected hardened workloads did not render: {string.Join(", ", missing)}.");
        Console.WriteLine($"  {mode}: pod security: {string.Join(", ", report)}");
    }

    // A container env entry's literal value in a rendered manifest, or null when the variable is absent or not a literal.
    static string? HelmEnvValue(string doc, string name)
    {
        var match = Regex.Match(doc, $@"^\s+- name: {Regex.Escape(name)}\n\s+value: ""?([^""\n]*)""?\s*$", RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value : null;
    }

    static bool HelmHasEnv(string doc, string name) =>
        Regex.IsMatch(doc, $@"^\s+- name: {Regex.Escape(name)}\s*$", RegexOptions.Multiline);

    // TOBS-178: the evaluator's Valkey reader settings reach it as values, the consumer name as a fixed literal. A consumer
    // named after the pod (a downward-API fieldRef) would change on every recreate, and the entries the old pod left
    // pending would wait out the claim idle time instead of being redelivered at once (TOBS-132). The admission ledger's
    // keep window (TOBS-134) is held to its value the same way.
    void HelmCheckEvaluatorSettings(string mode, Dictionary<string, string> values)
    {
        var evaluator = ReadRendered((Artifacts / "helm" / mode / "tamp-observer" / "templates" / "evaluator.yaml").Value);
        // The chart's defaults are the evaluator's own (ValkeyStream.DefaultConsumerName,
        // ValkeyRawBucketReader.DefaultClaimIdle and DefaultMaxDeliveries), unless the mode sets them.
        var expected = new Dictionary<string, string>
        {
            ["OBSERVER_VALKEY_CONSUMER"] = values.GetValueOrDefault("evaluator.valkey.consumer", "evaluator"),
            ["OBSERVER_VALKEY_CLAIM_IDLE_SEC"] = values.GetValueOrDefault("evaluator.valkey.claimIdleSec", "300"),
            ["OBSERVER_VALKEY_MAX_DELIVERIES"] = values.GetValueOrDefault("evaluator.valkey.maxDeliveries", "10"),
            ["OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS"] = values.GetValueOrDefault("evaluator.retention.admissionLedgerDays", "7"),
        };
        var problems = new List<string>();
        foreach (var (name, value) in expected)
        {
            var actual = HelmEnvValue(evaluator, name);
            if (actual != value)
                problems.Add($"{name} is {(actual is null ? "not set as a literal value" : $"'{actual}'")}, expected '{value}'");
        }
        if (problems.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: evaluator settings: {string.Join("; ", problems)}.");
        Console.WriteLine($"  {mode}: evaluator Valkey consumer '{expected["OBSERVER_VALKEY_CONSUMER"]}' (fixed), claim idle "
            + $"{expected["OBSERVER_VALKEY_CLAIM_IDLE_SEC"]} s, max deliveries {expected["OBSERVER_VALKEY_MAX_DELIVERIES"]}, "
            + $"admission ledger {expected["OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS"]} d");
    }

    // TOBS-178: with self-telemetry on and no explicit endpoints, the browser-telemetry relay is pointed at this release's
    // collector on its HTTP port. The api's own fallback swaps :4317 for :4318, which misses a collector on other ports.
    void HelmCheckSelfTelemetryRelay(string mode, Dictionary<string, string> values)
    {
        var api = ReadRendered((Artifacts / "helm" / mode / "tamp-observer" / "templates" / "api.yaml").Value);
        var enabled = values.GetValueOrDefault("api.selfTelemetry.enabled") == "true";
        var actual = HelmEnvValue(api, "OBSERVER_SELF_OTLP_HTTP");
        var expected = enabled
            ? $"http://lint-tamp-observer-collector:{values.GetValueOrDefault("collector.service.httpPort", "4318")}"
            : null;
        if (actual != expected)
            throw new InvalidOperationException($"HelmLint: {mode}: the api's OBSERVER_SELF_OTLP_HTTP is "
                + $"{(actual is null ? "absent" : $"'{actual}'")}, expected {(expected is null ? "absent" : $"'{expected}'")}.");
        Console.WriteLine($"  {mode}: browser-telemetry relay {(expected is null ? "unset (self-telemetry off)" : expected)}, as expected");
    }

    // TOBS-208: the api reads spans and logs where the evaluator writes them. postgres and duckdb both read Postgres, so
    // they pair with sink postgres; clickhouse pairs only with itself. An empty api.store follows the sink (duckdb on the
    // floor), a set one is kept, and both render in lower case, as the hosts read them. On the ClickHouse tier both pods
    // get the connection.
    void HelmCheckStorageTiers(string mode, Dictionary<string, string> values)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var api = ReadRendered((templates / "api.yaml").Value);
        var evaluator = ReadRendered((templates / "evaluator.yaml").Value);
        var expectedSink = values.GetValueOrDefault("evaluator.sink", "postgres").Trim().ToLowerInvariant();
        var setStore = values.GetValueOrDefault("api.store", "").Trim().ToLowerInvariant();
        var expectedStore = setStore.Length > 0 ? setStore : expectedSink == "clickhouse" ? "clickhouse" : "duckdb";
        var sink = HelmEnvValue(evaluator, "OBSERVER_SINK");
        var store = HelmEnvValue(api, "OBSERVER_STORE");
        var problems = new List<string>();
        if (sink != expectedSink)
            problems.Add($"the evaluator's OBSERVER_SINK is {(sink is null ? "not set" : $"'{sink}'")}, expected '{expectedSink}'");
        if (store != expectedStore)
            problems.Add($"the api's OBSERVER_STORE is {(store is null ? "not set" : $"'{store}'")}, expected '{expectedStore}'");
        string[] readable = sink == "clickhouse" ? ["clickhouse"] : ["postgres", "duckdb"];
        if (!readable.Contains(store))
            problems.Add($"the api reads '{store}' but the evaluator writes '{sink}', so new spans and logs are not shown");
        if (sink == "clickhouse" || store == "clickhouse")
        {
            if (!HelmHasEnv(evaluator, "OBSERVER_CLICKHOUSE"))
                problems.Add("the ClickHouse tier is on but the evaluator has no OBSERVER_CLICKHOUSE");
            if (!HelmHasEnv(api, "OBSERVER_CLICKHOUSE"))
                problems.Add("the ClickHouse tier is on but the api has no OBSERVER_CLICKHOUSE");
        }
        if (problems.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: storage tiers: {string.Join("; ", problems)}.");
        Console.WriteLine($"  {mode}: evaluator writes {sink}, api reads {store}{(setStore.Length == 0 ? " (follows the sink)" : "")}");
    }

    // TOBS-235: the api and the evaluator read OBSERVER_CREDENTIAL_SCAN_ENABLED and OBSERVER_CREDENTIAL_SCAN_MAX_CHARS
    // separately, so both pods must carry identical values, once each, from credentialScan: ENABLED always ("1" or "0"),
    // MAX_CHARS only when credentialScan.maxChars is set (unset, both use the built-in default).
    void HelmCheckCredentialScan(string mode, Dictionary<string, string> values)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var pods = new Dictionary<string, string>
        {
            ["api"] = ReadRendered((templates / "api.yaml").Value),
            ["evaluator"] = ReadRendered((templates / "evaluator.yaml").Value),
        };
        var setMaxChars = values.GetValueOrDefault("credentialScan.maxChars", "").Trim();
        var expected = new Dictionary<string, string?>
        {
            ["OBSERVER_CREDENTIAL_SCAN_ENABLED"] = values.GetValueOrDefault("credentialScan.enabled") == "true" ? "1" : "0",
            ["OBSERVER_CREDENTIAL_SCAN_MAX_CHARS"] = setMaxChars.Length > 0 ? setMaxChars : null,
        };
        var problems = new List<string>();
        foreach (var (name, value) in expected)
        {
            var seen = new Dictionary<string, string?>();
            foreach (var (pod, doc) in pods)
            {
                var count = Regex.Matches(doc, $@"^\s+- name: {Regex.Escape(name)}\s*$", RegexOptions.Multiline).Count;
                var actual = HelmEnvValue(doc, name);
                seen[pod] = actual;
                if (count > 1)
                    problems.Add($"the {pod} sets {name} {count} times");
                if (actual != value)
                    problems.Add($"the {pod}'s {name} is {(actual is null ? "unset" : $"'{actual}'")}, expected "
                        + (value is null ? "unset (the built-in default)" : $"'{value}'"));
            }
            if (seen["api"] != seen["evaluator"])
                problems.Add($"{name} differs: the api has {seen["api"] ?? "unset"}, the evaluator {seen["evaluator"] ?? "unset"}");
        }
        if (problems.Count > 0)
            throw new InvalidOperationException($"HelmLint: {mode}: credential scan: {string.Join("; ", problems)}.");
        Console.WriteLine($"  {mode}: credential scan {(expected["OBSERVER_CREDENTIAL_SCAN_ENABLED"] == "1" ? "on" : "off")}, "
            + $"max chars {expected["OBSERVER_CREDENTIAL_SCAN_MAX_CHARS"] ?? "default"}, identical on the api and the evaluator");
    }

    // TOBS-235: a number in a values file reaches the chart as a float64 (the int64 the --set modes give is the other
    // path), and a large one would print in exponent form. A whole maxChars from a file must render as the integer on
    // both pods; a fraction, or a number out of range, must be refused like the --set refusals above.
    void HelmCheckCredentialScanValuesFile()
    {
        var dir = Artifacts / "helm-values";
        System.IO.Directory.CreateDirectory(dir.Value);
        string WriteValues(string name, string maxChars)
        {
            var path = (dir / $"{name}.yaml").Value;
            System.IO.File.WriteAllText(path, $"# Generated by HelmLint. Do not edit.\ncredentialScan:\n  enabled: true\n  maxChars: {maxChars}\n");
            return path;
        }

        const string mode = "credential-scan-values-file";
        var outDir = Artifacts / "helm" / mode;
        if (System.IO.Directory.Exists(outDir.Value))
            outDir.Delete();
        var accepted = WriteValues(mode, "16777216");
        ProcessRunner.Run(Helm.Template(HelmBin, s =>
        {
            s.Release = "lint";
            s.Chart = Chart.Value;
            s.OutputDir = outDir.Value;
            s.ValuesFiles.Add(accepted);
        }), stdout: TextWriter.Null, sourceTargetName: nameof(HelmLint));
        HelmCheckCredentialScan(mode, new() { ["credentialScan.enabled"] = "true", ["credentialScan.maxChars"] = "16777216" });

        foreach (var (name, maxChars) in new[]
                 {
                     ("scan-max-chars-file-fraction", "2048.5"),
                     ("scan-max-chars-file-below-range", "1023"),
                     ("scan-max-chars-file-exponent", "1.0e12"),
                 })
        {
            var file = WriteValues(name, maxChars);
            var stderr = new StringWriter();
            var exit = ProcessRunner.Execute(Helm.Template(HelmBin, s =>
            {
                s.Release = "lint";
                s.Chart = Chart.Value;
                s.ValuesFiles.Add(file);
            }), stdout: TextWriter.Null, stderr: stderr, sourceTargetName: nameof(HelmLint));
            if (exit == 0)
                throw new InvalidOperationException($"HelmLint: {name} (maxChars: {maxChars} in a values file) must fail the render, but it rendered.");
            if (!stderr.ToString().Contains(CredentialScanMaxCharsRefusal, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"HelmLint: {name} failed the render without saying '{CredentialScanMaxCharsRefusal}':\n{stderr}");
            Console.WriteLine($"  {name}: render refused, as expected: {CredentialScanMaxCharsRefusal}");
        }
    }

    // Each workload's extraEnv values key, by component label. A workload added later must be listed here.
    static readonly Dictionary<string, string> HelmExtraEnvKeys = new()
    {
        ["api"] = "api",
        ["collector"] = "collector",
        ["evaluator"] = "evaluator",
        ["provision-sample"] = "evaluator",   // the evaluator image, so the evaluator's values
        ["valkey"] = "valkey",
        ["postgres"] = "postgres",
        ["dex"] = "dex",
        ["log-agent"] = "logAgent",
    };

    // TOBS-178: imagePullSecrets reach every pod spec the chart renders, the hook Job's included, and each workload's
    // extraEnv reaches its container. A mode that sets <key>.extraEnv[0].name expects that name on every workload using
    // the key; a mode that sets imagePullSecrets expects them on every pod, and one that does not expects none.
    void HelmCheckPullSecretsAndExtraEnv(string mode, Dictionary<string, string> values)
    {
        var templates = Artifacts / "helm" / mode / "tamp-observer" / "templates";
        var pullSecrets = values.Where(kv => Regex.IsMatch(kv.Key, @"^imagePullSecrets\[\d+\](\.name)?$"))
            .Select(kv => kv.Value).ToList();
        var workloads = new List<string>();
        foreach (var file in System.IO.Directory.EnumerateFiles(templates.Value, "*.yaml").Order(StringComparer.Ordinal))
        {
            foreach (var doc in Regex.Split(ReadRendered(file), @"^---\s*$", RegexOptions.Multiline))
            {
                var kind = Regex.Match(doc, @"^kind:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value;
                if (kind is not ("Deployment" or "StatefulSet" or "DaemonSet" or "Job" or "CronJob"))
                    continue;
                var component = Regex.Match(doc, @"app\.kubernetes\.io/component:\s*(\S+)").Groups[1].Value;
                var where = $"the {kind} '{component}' in {System.IO.Path.GetFileName(file)}";
                if (!HelmExtraEnvKeys.TryGetValue(component, out var key))
                    throw new InvalidOperationException($"HelmLint: {mode}: {where} has no extraEnv value listed in HelmExtraEnvKeys.");

                // spec.template.spec.imagePullSecrets sits at indent 6 in every workload kind the chart renders.
                var pulls = Regex.Matches(YamlBlocks(doc, 6, "imagePullSecrets"), @"^\s+- name: ""?([^""\n]+)""?\s*$", RegexOptions.Multiline)
                    .Select(m => m.Groups[1].Value).ToList();
                if (!pulls.SequenceEqual(pullSecrets))
                    throw new InvalidOperationException($"HelmLint: {mode}: {where} has imagePullSecrets "
                        + $"[{string.Join(", ", pulls)}], expected [{string.Join(", ", pullSecrets)}].");

                if (values.TryGetValue($"{key}.extraEnv[0].name", out var extra) && !HelmHasEnv(doc, extra))
                    throw new InvalidOperationException($"HelmLint: {mode}: {where} does not carry {key}.extraEnv ({extra}).");
                workloads.Add(component);
            }
        }
        var extras = values.Keys.Count(k => k.EndsWith(".extraEnv[0].name", StringComparison.Ordinal));
        Console.WriteLine($"  {mode}: imagePullSecrets [{string.Join(", ", pullSecrets)}] and {extras} extraEnv value(s) on: "
            + string.Join(", ", workloads));
    }

    // TOBS-196: the log agent's k8sattributes watches only its own node's pods, named by K8S_NODE_NAME, and refuses to
    // start without it. So every container of the log-agent DaemonSet, init containers included, must get it from the
    // downward API's spec.nodeName; a literal would pin every agent to one node.
    void HelmCheckLogAgentNodeName(string mode, Dictionary<string, string> values)
    {
        var file = Artifacts / "helm" / mode / "tamp-observer" / "templates" / "log-agent.yaml";
        var enabled = values.GetValueOrDefault("logAgent.enabled") == "true";
        if (!enabled)
        {
            if (System.IO.File.Exists(file.Value))
                throw new InvalidOperationException($"HelmLint: {mode}: the log agent is off but log-agent.yaml rendered.");
            return;
        }
        if (!System.IO.File.Exists(file.Value))
            throw new InvalidOperationException($"HelmLint: {mode}: logAgent.enabled is on but no log-agent.yaml rendered.");
        var daemonSet = Regex.Split(ReadRendered(file.Value), @"^---\s*$", RegexOptions.Multiline)
            .FirstOrDefault(doc => Regex.IsMatch(doc, @"^kind:\s*DaemonSet\s*$", RegexOptions.Multiline))
            ?? throw new InvalidOperationException($"HelmLint: {mode}: log-agent.yaml renders no DaemonSet.");
        var names = new List<string>();
        // spec.template.spec.containers and initContainers sit at indent 6; each container's `- name:` at indent 8.
        foreach (var key in new[] { "initContainers", "containers" })
        {
            foreach (var container in Regex.Split(YamlBlocks(daemonSet, 6, key), @"^(?=        - name: )", RegexOptions.Multiline)
                         .Where(c => c.StartsWith("        - name: ", StringComparison.Ordinal)))
            {
                var name = Regex.Match(container, @"^        - name: ""?([^""\n]+)""?").Groups[1].Value.Trim();
                if (!Regex.IsMatch(container,
                        @"^\s+- name: K8S_NODE_NAME\n\s+valueFrom:\n\s+fieldRef:\n\s+fieldPath: spec\.nodeName\s*$",
                        RegexOptions.Multiline))
                    throw new InvalidOperationException(
                        $"HelmLint: {mode}: log-agent container '{name}' does not get K8S_NODE_NAME from spec.nodeName, "
                        + "so its k8sattributes node filter cannot start.");
                names.Add(name);
            }
        }
        if (names.Count == 0)
            throw new InvalidOperationException($"HelmLint: {mode}: the log-agent DaemonSet renders no containers.");
        Console.WriteLine($"  {mode}: log-agent K8S_NODE_NAME from spec.nodeName on: {string.Join(", ", names)}");
    }

    // Name, whether the api must get the ingest token, the expected ingress proxy-body-size annotation (null: the
    // mode renders no ingress, empty: the ingress must not carry it), and the --set values.
    static readonly (string Name, bool ApiToken, string? IngressBodySize, Dictionary<string, string> Values)[] HelmModes =
    [
        // Defaults: ingest auth off, the floor. The api gets no token.
        ("ingest-auth-off", false, null, []),
        // Ingest auth on with a chart-created dev Secret (both tokens), plus the log-agent and the api's
        // self-telemetry, which must send the token.
        ("ingest-auth-chart-secret", true, null, new()
        {
            ["collector.ingestAuth.enabled"] = "true",
            ["collector.ingestAuth.token"] = "lint-current",
            ["collector.ingestAuth.previousToken"] = "lint-previous",
            ["logAgent.enabled"] = "true",
            ["api.selfTelemetry.enabled"] = "true",
        }),
        // Ingest auth on, token from an existing Secret (no chart-created Secret, no checksum annotation). The api
        // gets the token even with self-telemetry off: the browser-telemetry relay may still be configured.
        ("ingest-auth-existing-secret", true, null, new()
        {
            ["collector.ingestAuth.enabled"] = "true",
            ["collector.ingestAuth.existingSecret"] = "observer-ingest-auth",
            ["logAgent.enabled"] = "true",
        }),
        // CI source-map upload clients (ADR 0019): the value is rendered into the API container env. Commas
        // would need escaping for helm --set, so use a single client with a single project here. Ingest auth
        // stays off, so the api gets no token.
        ("symbol-upload-clients", false, null, new()
        {
            ["api.symbolUploadClients"] = "lint-ci=lint-project",
        }),
        // TOBS-97: an nginx ingress (the chart's default class) gets proxy-body-size from the source-map upload cap,
        // so ingress-nginx's 1m default does not refuse an upload the API would accept.
        ("ingress-nginx-upload-cap", false, "64m", new()
        {
            ["ingress.enabled"] = "true",
            ["api.symbols.maxUploadMb"] = "64",
        }),
        // A proxy-body-size the user sets in ingress.annotations wins over the cap, even a smaller one.
        ("ingress-nginx-user-body-size", false, "8m", new()
        {
            ["ingress.enabled"] = "true",
            ["api.symbols.maxUploadMb"] = "64",
            [@"ingress.annotations.nginx\.ingress\.kubernetes\.io/proxy-body-size"] = "8m",
        }),
        // The legacy class annotation counts as nginx when no class name is set, and an out-of-range cap renders the
        // API's own fallback of 20 MB rather than a limit the API would not enforce.
        ("ingress-nginx-legacy-class", false, "20m", new()
        {
            ["ingress.enabled"] = "true",
            ["ingress.className"] = "",
            [@"ingress.annotations.kubernetes\.io/ingress\.class"] = "nginx",
            ["api.symbols.maxUploadMb"] = "999",
        }),
        // TOBS-125: a replay chunk cap above the source-map cap raises the body limit to it, and an out-of-range one
        // counts as the API's own 16 MB fallback (below the source-map default, so 20m stays).
        ("ingress-nginx-replay-cap", false, "48m", new()
        {
            ["ingress.enabled"] = "true",
            ["api.ingest.replayMaxChunkMb"] = "48",
        }),
        ("ingress-nginx-replay-cap-invalid", false, "20m", new()
        {
            ["ingress.enabled"] = "true",
            ["api.ingest.replayMaxChunkMb"] = "999",
        }),
        // Another ingress controller: the chart leaves its body limit alone.
        ("ingress-other-class", false, "", new()
        {
            ["ingress.enabled"] = "true",
            ["ingress.className"] = "traefik",
        }),
        // TOBS-208: the floor read straight from Postgres instead of through DuckDB, a choice api.store keeps.
        ("store-postgres", false, null, new()
        {
            ["api.store"] = "postgres",
        }),
        // TOBS-208: the ClickHouse tier. api.store left empty follows the sink, and both pods get the connection.
        ("clickhouse-tier", false, null, new()
        {
            ["evaluator.sink"] = "clickhouse",
            ["clickhouse.enabled"] = "true",
            ["secrets.clickhouseConnectionString"] = HelmLintClickHouse,
        }),
        // The same tier spelled as the hosts also accept it (any case), api.store set to match, and the connection from
        // an existing Secret, so no connection string is needed in the values.
        ("clickhouse-tier-existing-secret", false, null, new()
        {
            ["evaluator.sink"] = "ClickHouse",
            ["api.store"] = "clickhouse",
            ["clickhouse.enabled"] = "true",
            ["secrets.existingSecret"] = "lint-observer-secrets",
        }),
        // TOBS-235: the credential scan on, with a maxChars, renders the same two values into the api and the evaluator.
        // The other modes leave it off with maxChars unset, which renders ENABLED "0" on both and no MAX_CHARS.
        ("credential-scan-on", false, null, new()
        {
            ["credentialScan.enabled"] = "true",
            ["credentialScan.maxChars"] = "2048",
        }),
        // The top of the accepted range renders, the scan left off.
        ("credential-scan-max-chars-top", false, null, new()
        {
            ["credentialScan.maxChars"] = "16777216",
        }),
        // TOBS-132: Valkey persistence turned off renders a memory-only Valkey with no volume.
        ("valkey-persistence-off", false, null, new()
        {
            ["valkey.persistence.enabled"] = "false",
        }),
        // TOBS-178: image pull secrets in both accepted shapes reach every pod (the log agent and the provision Job too), every
        // workload's extraEnv reaches its container (a secretKeyRef on the evaluator, which the provision Job shares),
        // the evaluator's Valkey settings and admission ledger window follow their values, and the browser-telemetry relay follows the collector's
        // HTTP port.
        ("extra-env-pull-secrets", false, null, new()
        {
            ["imagePullSecrets[0].name"] = "lint-regcred",
            ["imagePullSecrets[1]"] = "lint-mirror",
            ["logAgent.enabled"] = "true",
            ["api.extraEnv[0].name"] = "LINT_EXTRA_API",
            ["api.extraEnv[0].value"] = "api",
            ["collector.extraEnv[0].name"] = "LINT_EXTRA_COLLECTOR",
            ["collector.extraEnv[0].value"] = "collector",
            ["evaluator.extraEnv[0].name"] = "OBSERVER_ALERT_SLACK_WEBHOOK",
            ["evaluator.extraEnv[0].valueFrom.secretKeyRef.name"] = "lint-alert-channels",
            ["evaluator.extraEnv[0].valueFrom.secretKeyRef.key"] = "slack-webhook",
            ["valkey.extraEnv[0].name"] = "LINT_EXTRA_VALKEY",
            ["valkey.extraEnv[0].value"] = "valkey",
            ["postgres.extraEnv[0].name"] = "LINT_EXTRA_POSTGRES",
            ["postgres.extraEnv[0].value"] = "postgres",
            ["dex.extraEnv[0].name"] = "LINT_EXTRA_DEX",
            ["dex.extraEnv[0].value"] = "dex",
            ["logAgent.extraEnv[0].name"] = "LINT_EXTRA_LOG_AGENT",
            ["logAgent.extraEnv[0].value"] = "log-agent",
            ["evaluator.valkey.consumer"] = "lint-consumer",
            ["evaluator.valkey.claimIdleSec"] = "600",
            ["evaluator.valkey.maxDeliveries"] = "3",
            ["evaluator.retention.admissionLedgerDays"] = "14",
            ["api.selfTelemetry.enabled"] = "true",
            ["collector.service.httpPort"] = "14318",
        }),
    ];
}
