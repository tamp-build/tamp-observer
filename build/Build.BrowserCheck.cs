using Tamp;
using Tamp.NetCli.V10;

/// <summary>
/// The real-browser replay check (TOBS-237, ADR 0010), nightly. Headless Chromium, driven by Playwright for .NET, records
/// a fixture page seeded with marker strings through the committed recorder bundle and the real replay front door, at
/// strict and then default masking; the stored blobs are searched for every marker; then the SPA's replay page plays
/// each session and seeks. The test project (tests/Tamp.Observer.Browser.Tests) is outside the solution, so Compile,
/// UnitTest and the PR lanes never restore its ~200 MB Playwright package or install a browser.
/// </summary>
partial class Build
{
    AbsolutePath BrowserTestsProject =>
        RootDirectory / "tests" / "Tamp.Observer.Browser.Tests" / "Tamp.Observer.Browser.Tests.csproj";

    AbsolutePath BrowserTestsBin =>
        RootDirectory / "tests" / "Tamp.Observer.Browser.Tests" / "bin" / $"{Configuration}" / "net10.0";

    /// <summary>Where the check writes each level's marker table and a screenshot of each replay.</summary>
    AbsolutePath BrowserCheckReport => Artifacts / "replay-browser-check";

    // Playwright for .NET installs browsers through the playwright.ps1 its package drops next to the test binaries.
    // Optional so no other lane needs PowerShell; GitHub's runners and Windows hosts have it.
    [FromPath("pwsh", Optional = true)] readonly Tool PwshBin = null!;

    [Parameter("BrowserInstall: also install the operating system packages the browser needs (apt, through sudo). For a fresh Linux CI runner.")]
    readonly bool PlaywrightWithDeps = false;

    Target BrowserTestsCompile => _ => _
        .Description("Build the real-browser replay check (tests/Tamp.Observer.Browser.Tests, outside the solution).")
        .Executes(() => DotNet.Build(s => s
            .SetProject(BrowserTestsProject.Value)
            .SetConfiguration(Configuration)));

    Target BrowserInstall => _ => _
        .DependsOn(nameof(BrowserTestsCompile))
        .Description("Install headless Chromium for the browser check with the Playwright version the test project pins. "
            + "Cached: Playwright keeps browsers in its own per-user cache (ms-playwright) and skips the download when the "
            + "version is already there; the Nightly job also restores that cache between runs.")
        .Executes(() =>
        {
            if (PwshBin is null)
                throw new InvalidOperationException("BrowserInstall needs PowerShell 7 (pwsh) on PATH to run Playwright's installer.");
            var script = BrowserTestsBin / "playwright.ps1";
            if (!System.IO.File.Exists(script.Value))
                throw new InvalidOperationException($"BrowserInstall: {script} is missing; BrowserTestsCompile should have produced it.");
            // The headless shell only: the check never runs a headed browser, and it is a fraction of the full download.
            string[] args = PlaywrightWithDeps
                ? ["-NoProfile", "-File", script.Value, "install", "--with-deps", "--only-shell", "chromium"]
                : ["-NoProfile", "-File", script.Value, "install", "--only-shell", "chromium"];
            return PwshBin.Plan(args);
        });

    Target ReplayBrowserCheck => _ => _
        .DependsOn(nameof(FrontendBuild), nameof(ConnectorBundleCheck), nameof(BrowserInstall))
        .Description("ADR 0010 in a real browser (TOBS-237): headless Chromium records a fixture page seeded with marker strings "
            + "(text, input values, attributes, an image, a canvas, a shadow tree, the page URL, console and network rows) through "
            + "the committed recorder bundle and the real replay front door, at strict and then default masking, and the "
            + "stored blobs are searched for every marker: none at strict, and at default exactly the ones its documented "
            + "limitation leaves visible. Then the SPA's replay page plays each session and seeks. Writes each level's marker "
            + "table and a screenshot of each replay to artifacts/replay-browser-check. Needs Docker (Postgres). Nightly.")
        .Executes(() =>
        {
            if (System.IO.Directory.Exists(BrowserCheckReport.Value))
                System.IO.Directory.Delete(BrowserCheckReport.Value, recursive: true);
            try
            {
                PreferIpv4ForTestcontainers();
                ProcessRunner.Run(DotNet.Test(s => s
                    .SetProject(BrowserTestsProject.Value)
                    .SetConfiguration(Configuration)
                    .SetNoBuild(true)
                    .SetFilter("Category=Browser")), sourceTargetName: nameof(ReplayBrowserCheck));
            }
            finally
            {
                // The marker tables are the spike's evidence: print them whether the check passed or not.
                if (System.IO.Directory.Exists(BrowserCheckReport.Value))
                    foreach (var table in System.IO.Directory.GetFiles(BrowserCheckReport.Value, "*.txt").Order(StringComparer.Ordinal))
                        Console.WriteLine(System.IO.File.ReadAllText(table));
            }
        });
}
