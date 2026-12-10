using System.IO.Compression;
using System.Text.RegularExpressions;
using Tamp;

/// <summary>
/// TOBS-216: ADR 0014 chose Svelte over Blazor WASM because locked-down browsers may block WebAssembly and the
/// product targets modest air-gapped hardware. <see cref="FrontendBundleCheck"/> holds the built SPA to both claims:
/// no WebAssembly anywhere in frontend/dist, and a gzip size budget on what the index page loads up front.
/// TOBS-218: it also holds the built HTML to the API's Content-Security-Policy, whose <c>script-src 'self'</c> has no
/// <c>'unsafe-inline'</c>: no inline script, no inline event handler and no <c>javascript:</c> URL in any built page.
/// </summary>
partial class Build
{
    // Gzip budgets for the JS and the CSS that index.html loads before the app can render (its scripts, stylesheets
    // and module preloads, plus every chunk those scripts import statically). Lazy chunks are reported, not budgeted.
    // Set on 2026-12-09 from a fresh FrontendBuild with about 25 percent headroom:
    //   initial JS  656,585 bytes raw, 208,583 gzip -> budget 261,000
    //   initial CSS  66,692 bytes raw,  11,371 gzip -> budget  14,250
    // The target prints the measured numbers on every run; tighten these as the bundle shrinks, and raise them only
    // with a reason recorded here.
    const long InitialJsGzipBudget = 261_000;
    const long InitialCssGzipBudget = 14_250;

    AbsolutePath FrontendDist => Frontend / "dist";

    // Signs that emitted JS uses or carries WebAssembly. A bare identifier is enough: a minifier can alias the global
    // (const W = WebAssembly; W.instantiate(...)), so matching only the call sites would miss it. AGFzbQ is the base64
    // of the module magic "\0asm", which is how a bundler inlines a .wasm file into a JS chunk as a data URL.
    static readonly (string What, Regex Pattern)[] WasmMarkers =
    [
        ("a WebAssembly API reference (WebAssembly.instantiate, .compile, .Module, ...)", new Regex(@"\bWebAssembly\b", RegexOptions.Compiled)),
        ("the application/wasm MIME type", new Regex(@"application/wasm", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("a .wasm file reference", new Regex(@"\.wasm(?=[""'`?#)]|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline)),
        ("an inlined WebAssembly module (base64 of the \\0asm magic)", new Regex(@"AGFzbQ", RegexOptions.Compiled)),
    ];

    Target FrontendBundleCheck => _ => _
        .DependsOn(nameof(FrontendBuild))
        .Description("Check the built SPA against ADR 0014: no .wasm file and no WebAssembly reference in any emitted JS "
            + "or HTML (lazy chunks included), and the gzip size of the JS and CSS the index page loads stays within "
            + "budget (TOBS-216), and no built page carries inline script the Content-Security-Policy would refuse (TOBS-218).")
        .Executes(() =>
        {
            var dist = FrontendDist.Value;
            var index = System.IO.Path.Combine(dist, "index.html");
            if (!System.IO.File.Exists(index))
                throw new InvalidOperationException($"FrontendBundleCheck: no built SPA at {index}. Run FrontendBuild first.");

            var problems = new List<string>();
            CheckNoWasm(dist, problems);
            CheckInitialSize(dist, index, problems);
            CheckNoInlineScript(dist, problems);
            if (problems.Count > 0)
                throw new InvalidOperationException(
                    $"FrontendBundleCheck: the built SPA breaks ADR 0014:{Environment.NewLine}  - "
                    + string.Join($"{Environment.NewLine}  - ", problems));
            Console.WriteLine("  built SPA carries no WebAssembly or inline script, and its initial JS and CSS are within budget");
        });

    void CheckNoWasm(string dist, List<string> problems)
    {
        var files = System.IO.Directory.GetFiles(dist, "*", System.IO.SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();
        foreach (var file in files.Where(f => f.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase)))
            problems.Add($"{DistRelative(dist, file)} is a WebAssembly module");

        // Every file the browser could execute, lazy chunks and workers included. Source maps are never executed.
        var scanned = 0;
        foreach (var file in files.Where(IsExecutableAsset))
        {
            scanned++;
            var text = System.IO.File.ReadAllText(file);
            foreach (var (what, pattern) in WasmMarkers)
            {
                var hit = pattern.Match(text);
                if (hit.Success)
                    problems.Add($"{DistRelative(dist, file)} contains {what}: ...{Snippet(text, hit.Index)}...");
            }
        }
        Console.WriteLine($"  scanned {scanned} JS/HTML file(s) and {files.Length} file(s) in total for WebAssembly");
    }

    // Script the API's Content-Security-Policy refuses (script-src 'self', no 'unsafe-inline'; TOBS-218). Vite emits the
    // entry as <script type="module" src>, with its module preload polyfill inside that chunk, so none of these should
    // ever appear; a plugin or an index.html edit that adds one would leave the app dead under the policy.
    static readonly (string What, Regex Pattern)[] InlineScriptMarkers =
    [
        ("an inline <script> (one with no src)", new Regex(@"<script\b(?![^>]*\bsrc\s*=)[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("an inline event handler attribute", new Regex(@"<[a-z][^>]*\son[a-z]+\s*=", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("a javascript: URL", new Regex(@"\b(?:href|src|action|formaction)\s*=\s*[""']?\s*javascript:", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
    ];

    void CheckNoInlineScript(string dist, List<string> problems)
    {
        var pages = System.IO.Directory.GetFiles(dist, "*.html", System.IO.SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();
        foreach (var page in pages)
        {
            var html = System.IO.File.ReadAllText(page);
            foreach (var (what, pattern) in InlineScriptMarkers)
            {
                var hit = pattern.Match(html);
                if (hit.Success)
                    problems.Add($"{DistRelative(dist, page)} carries {what}, which the Content-Security-Policy refuses: ...{Snippet(html, hit.Index)}...");
            }
        }
        Console.WriteLine($"  checked {pages.Length} HTML page(s) for inline script");
    }

    static bool IsExecutableAsset(string file) =>
        file.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".html", StringComparison.OrdinalIgnoreCase);

    void CheckInitialSize(string dist, string index, List<string> problems)
    {
        var initial = InitialAssets(dist, index, problems);
        var js = initial.Where(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)).ToArray();
        var css = initial.Where(f => f.EndsWith(".css", StringComparison.OrdinalIgnoreCase)).ToArray();

        var jsGzip = ReportSizes("initial JS", dist, js);
        var cssGzip = ReportSizes("initial CSS", dist, css);
        if (js.Length == 0)
            problems.Add("index.html loads no JS at all, so the size budget measured nothing");
        if (jsGzip > InitialJsGzipBudget)
            problems.Add($"the initial JS is {jsGzip:N0} bytes gzipped, over its {InitialJsGzipBudget:N0} byte budget");
        if (cssGzip > InitialCssGzipBudget)
            problems.Add($"the initial CSS is {cssGzip:N0} bytes gzipped, over its {InitialCssGzipBudget:N0} byte budget");
        Console.WriteLine($"  budget: initial JS {jsGzip:N0} / {InitialJsGzipBudget:N0} gzip bytes, "
            + $"initial CSS {cssGzip:N0} / {InitialCssGzipBudget:N0} gzip bytes");

        // Not budgeted, but printed so growth behind a dynamic import() is visible too.
        var lazy = System.IO.Directory.GetFiles(dist, "*", System.IO.SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            .Where(f => !initial.Contains(f))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();
        ReportSizes("lazy JS/CSS (not budgeted)", dist, lazy);
    }

    // What index.html makes the browser fetch before the app runs: <script src>, <link rel=stylesheet> and
    // <link rel=modulepreload>, then, transitively, every chunk a loaded JS file imports statically. A dynamic
    // import() is lazy and is not followed.
    static HashSet<string> InitialAssets(string dist, string index, List<string> problems)
    {
        var html = System.IO.File.ReadAllText(index);
        var queue = new Queue<string>();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string from, string reference)
        {
            if (Regex.IsMatch(reference, @"^(?:[a-z][a-z0-9+.-]*:)?//", RegexOptions.IgnoreCase))
            {
                problems.Add($"{DistRelative(dist, from)} loads {reference} from another origin, which an air-gapped install cannot reach");
                return;
            }
            var path = reference.Split('?', '#')[0];
            var full = path.StartsWith('/')
                ? System.IO.Path.GetFullPath(System.IO.Path.Combine(dist, path.TrimStart('/')))
                : System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(from)!, path));
            if (!System.IO.File.Exists(full))
            {
                problems.Add($"{DistRelative(dist, from)} loads {reference}, which is not in the built output");
                return;
            }
            if (found.Add(full))
                queue.Enqueue(full);
        }

        foreach (Match tag in Regex.Matches(html, @"<script\b[^>]*\bsrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase))
            Add(index, tag.Groups[1].Value);
        foreach (Match tag in Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase))
        {
            var rel = Regex.Match(tag.Value, @"\brel\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase).Groups[1].Value;
            var href = Regex.Match(tag.Value, @"\bhref\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase).Groups[1].Value;
            if (href.Length > 0 && Regex.IsMatch(rel, @"(?:^|\s)(?:stylesheet|modulepreload)(?:\s|$)", RegexOptions.IgnoreCase))
                Add(index, href);
        }

        // Static imports and re-exports in minified ES modules: import{a as b}from"./x.js", import"./x.js",
        // export{a}from"./x.js". import("./x.js") does not match: the quote must follow import or from directly.
        var staticImport = new Regex(@"\b(?:import|export)\s*(?:[\w$*{}\s,]*?\bfrom\s*)?[""'](\.{0,2}/[^""']+)[""']");
        while (queue.TryDequeue(out var file))
        {
            if (!file.EndsWith(".js", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (Match import in staticImport.Matches(System.IO.File.ReadAllText(file)))
                Add(file, import.Groups[1].Value);
        }
        return found;
    }

    static long ReportSizes(string label, string dist, string[] files)
    {
        long raw = 0, gzip = 0;
        foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            var bytes = System.IO.File.ReadAllBytes(file);
            var zipped = GzipLength(bytes);
            raw += bytes.Length;
            gzip += zipped;
            Console.WriteLine($"    {DistRelative(dist, file),-48} {bytes.Length,12:N0} raw {zipped,12:N0} gzip");
        }
        Console.WriteLine($"  {label}: {files.Length} file(s), {raw:N0} bytes raw, {gzip:N0} bytes gzip");
        return gzip;
    }

    // Gzip at the default level (6), the same setting Vite's own size report and a typical server use.
    static long GzipLength(byte[] bytes)
    {
        using var buffer = new System.IO.MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            zip.Write(bytes);
        return buffer.Length;
    }

    static string DistRelative(string dist, string file) =>
        System.IO.Path.GetRelativePath(dist, file).Replace('\\', '/');

    static string Snippet(string text, int at)
    {
        var start = Math.Max(0, at - 30);
        var end = Math.Min(text.Length, at + 50);
        return Regex.Replace(text[start..end], @"\s+", " ");
    }
}
