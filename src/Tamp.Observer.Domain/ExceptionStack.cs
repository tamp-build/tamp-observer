using System.Text.RegularExpressions;

namespace Tamp.Observer.Domain;

/// <summary>The shape an <c>exception.stacktrace</c> value was recognized as (TOBS-243).</summary>
public enum StackFormat
{
    /// <summary>Nothing recognizable, or no frames at all.</summary>
    Unknown = 0,
    /// <summary>A .NET <c>Exception.ToString()</c>.</summary>
    DotNet = 1,
    /// <summary>A browser <c>Error.stack</c>: V8 frames over http(s), or Gecko / WebKit <c>fn@url:line:col</c> frames.</summary>
    Browser = 2,
    /// <summary>A Node.js <c>err.stack</c>: V8 frames over local paths and <c>node:</c> internals.</summary>
    Node = 3,
    /// <summary>A JVM <c>Throwable.printStackTrace()</c>.</summary>
    Java = 4,
    /// <summary>A Python <c>traceback.format_exception()</c>.</summary>
    Python = 5,
    /// <summary>A Go <c>runtime.Stack</c> / <c>debug.Stack</c> goroutine dump, or a panic's.</summary>
    Go = 6,
}

/// <summary>
/// One parsed stack frame. <see cref="File"/> is the path as written in the trace (not shortened), so callers can
/// classify on it. <see cref="Script"/> marks a V8 or Gecko frame, the only kind a source map can apply to.
/// </summary>
public sealed record StackFrameInfo(string Function, string? File, int? Line, int? Column, bool InApp, bool Script);

/// <summary>
/// A parsed <c>exception.stacktrace</c>. <see cref="Frames"/> is every frame in the order written, chained causes
/// included, for display. <see cref="Thrown"/> is the frames of the exception that was recorded (not its causes),
/// innermost first whatever order the language prints them in; it is what a throw site is read from.
/// </summary>
public sealed record ParsedStack(StackFormat Format, IReadOnlyList<StackFrameInfo> Frames, IReadOnlyList<StackFrameInfo> Thrown)
{
    /// <summary>An empty stack.</summary>
    public static readonly ParsedStack Empty = new(StackFormat.Unknown, [], []);
}

/// <summary>
/// Where an exception was thrown, for Issue grouping (TOBS-243). <see cref="Signature"/> is what the fingerprint
/// hashes: the frame's function (and for Python and Node, its file name), never its line, so an edit that moves the
/// throw down a few lines keeps the Issue. <see cref="Function"/> is a short form for the Issue title.
/// </summary>
public sealed record ThrowSite(string Signature, string Function);

/// <summary>
/// Parses <c>exception.stacktrace</c> as the OTel SDKs of several languages record it (TOBS-243), for the stack-trace
/// panel and for Issue grouping. Formats:
/// <list type="bullet">
/// <item>.NET: <c>Exception.ToString()</c>, <c>"   at Ns.Type.Method(Arg a) in /src/File.cs:line 42"</c>.</item>
/// <item>JavaScript: V8 <c>"    at fn (file:12:34)"</c> (browser over http(s), Node over local paths and
/// <c>node:</c> internals) and Gecko / WebKit <c>"fn@url:12:34"</c>.</item>
/// <item>Java: <c>Throwable.printStackTrace()</c>, <c>"\tat pkg.Class.method(File.java:42)"</c>, with
/// <c>"Caused by:"</c>, <c>"Suppressed:"</c> and <c>"... N more"</c>.</item>
/// <item>Python: <c>traceback.format_exception()</c>, <c>"  File \"/app/x.py\", line 12, in fn"</c>, most recent
/// call last, chained blocks separated by "During handling of the above exception" or "The above exception was the
/// direct cause".</item>
/// <item>Go: a goroutine dump, a function line followed by a tab-indented <c>"/app/main.go:12 +0x1d"</c>, with the
/// <c>gp=</c> header fields and <c>" fp=... sp=... pc=..."</c> location suffix of <c>GOTRACEBACK=system</c>.</item>
/// </list>
/// It never throws: anything unrecognized is skipped, and an unrecognized stack has no frames.
/// </summary>
public static partial class ExceptionStack
{
    // The value comes from any sender and is parsed on the evaluator's admit path, so the input is bounded three ways:
    // the total length, the length of a line (no real frame is longer; a longer line is skipped, which bounds every
    // match below), and a per-match timeout, after which the stack counts as unrecognized.

    /// <summary>The most of a stack that is parsed: its head, or for a Python traceback, which prints the recorded
    /// exception last, its tail.</summary>
    public const int MaxParsedLength = 64 * 1024;

    /// <summary>Lines longer than this are not frames and are skipped.</summary>
    public const int MaxLineLength = 1024;

    private const int MatchTimeoutMs = 100;

    // .NET:  "   at Ns.Type.Method(ArgType a) in C:\path\File.cs:line 42"
    [GeneratedRegex(@"^\s*at\s+(?<fn>.+?)(?:\s+in\s+(?<file>.+):line\s+(?<line>\d+))?\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex DotNetFrame();

    // V8:  "    at fn (https://host/app.js:12:34)"  or  "    at https://host/app.js:12:34"
    [GeneratedRegex(@"^\s*at\s+(?:(?<fn>.+?)\s+\()?(?<file>[^\s()]+?):(?<line>\d+):(?<col>\d+)\)?\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex V8Frame();

    // Gecko / WebKit:  "fn@https://host/app.js:12:34"  or  "@https://host/app.js:12:34"
    [GeneratedRegex(@"^\s*(?<fn>[^@]*)@(?<file>\S+?):(?<line>\d+):(?<col>\d+)\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex GeckoFrame();

    // Java:  "\tat com.acme.Svc.place(Svc.java:42)", "\tat java.base/java.lang.Thread.run(Thread.java:1583)"
    [GeneratedRegex(@"^\s*at\s+(?<fn>[^\s()]+)\((?<src>[^()]*)\)\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex JavaFrame();

    // What only a JVM frame has in its parentheses: a JVM-language source file, or the JVM's placeholders. A .NET frame
    // has parameters there ("Order o") or nothing, so this tells the two apart.
    [GeneratedRegex(@"^(?:[^\s():]+\.(?:java|kt|kts|scala|groovy|clj)(?::\d+)?|Native Method|Unknown Source(?::\d+)?|SourceFile(?::\d+)?)$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex JavaSource();

    // Python:  '  File "/app/orders.py", line 12, in place_order', also inside an exception group's "|" margin.
    [GeneratedRegex(@"^[\s|]*File ""(?<file>[^""]+)"", line (?<line>\d+)(?:, in (?<fn>.+?))?\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex PythonFrame();

    // Go:  "\t/app/main.go:12 +0x1d" (the location line under a function line), and at GOTRACEBACK=system or in a
    // runtime throw "\t/app/main.go:12 +0x1d fp=0xc000067f20 sp=0xc000067e70 pc=0x46d8e8" (runtime/traceback.go
    // traceback2), the frame's addresses, which change from run to run and are not read (TOBS-248).
    [GeneratedRegex(@"^\s+(?<file>\S.*?\.go):(?<line>\d+)(?:\s+\+0x[0-9a-fA-F]+)?(?:\s+fp=0x[0-9a-fA-F]+\s+sp=0x[0-9a-fA-F]+\s+pc=0x[0-9a-fA-F]+)?\s*$", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex GoLocation();

    // "goroutine 1 [running]:", and at GOTRACEBACK=system or in a runtime throw
    // "goroutine 1 gp=0xc000002380 m=0 mp=0x5c3a20 [running]:" or "... gp=0xc000003180 m=nil [...]:"
    // (runtime/traceback.go goroutineheader, TOBS-248).
    [GeneratedRegex(@"^goroutine \d+ (?:gp=0x[0-9a-fA-F]+ m=(?:\d+ mp=0x[0-9a-fA-F]+|nil) )?\[", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex GoGoroutine();

    // A Python standard library path: ".../lib/python3.12/..." (POSIX) or "...\Python312\Lib\..." (Windows).
    [GeneratedRegex(@"[\\/]lib[\\/]python\d|[\\/]python\d+[\\/]lib[\\/]", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex PythonStdlib();

    // A Go module cache path, a -trimpath module@version path or a vendored one:
    // "/go/pkg/mod/github.com/x/y@v1.2.3/z.go", "github.com/x/y@v1.2.3/z.go", "/app/vendor/github.com/x/y/z.go".
    [GeneratedRegex(@"[\\/]pkg[\\/]mod[\\/]|@v\d|(?:^|[\\/])vendor[\\/]", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex GoDependency();

    // Numbered synthetic names that change when code nearby changes: Java "Outer$1", "lambda$place$0",
    // "$$SpringCGLIB$$0"; Go "handler.func1", "handler.gowrap2".
    [GeneratedRegex(@"\$\d+", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex JavaSyntheticNumber();

    [GeneratedRegex(@"\.(func|gowrap)\d+", RegexOptions.None, matchTimeoutMilliseconds: MatchTimeoutMs)]
    private static partial Regex GoClosureNumber();

    // The generic .NET / browser rule the stack-trace panel has always used (TOBS-27).
    private static readonly string[] Framework =
        ["System.", "Microsoft.", "Npgsql.", "node:", "node_modules", "internal/", "anonymous"];

    private static readonly string[] JavaLibraryPackages =
    [
        "java.", "javax.", "jakarta.", "jdk.", "sun.", "com.sun.", "kotlin.", "kotlinx.", "scala.", "groovy.",
        "org.springframework.", "org.apache.", "org.hibernate.", "org.eclipse.", "org.glassfish.", "org.junit.",
        "org.postgresql.", "org.slf4j.", "io.netty.", "io.grpc.", "io.opentelemetry.", "io.micrometer.", "io.undertow.",
        "io.vertx.", "io.quarkus.", "reactor.", "okhttp3.", "com.fasterxml.", "com.google.", "com.zaxxer.",
    ];

    // Go's standard library, by first import path segment. A frame whose package starts with one is not the app's.
    private static readonly HashSet<string> GoStdlib = new(StringComparer.Ordinal)
    {
        "archive", "bufio", "builtin", "bytes", "cmp", "compress", "container", "context", "crypto", "database",
        "debug", "embed", "encoding", "errors", "expvar", "flag", "fmt", "go", "hash", "html", "image", "index",
        "internal", "io", "iter", "log", "maps", "math", "mime", "net", "os", "path", "plugin", "reflect", "regexp",
        "runtime", "slices", "sort", "strconv", "strings", "structs", "sync", "syscall", "testing", "text", "time",
        "unicode", "unique", "unsafe", "vendor", "weak",
    };

    /// <summary>The frames of <paramref name="raw"/>, recognizing the format from its lines.</summary>
    public static ParsedStack Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ParsedStack.Empty;
        try
        {
            var lines = Lines(raw.Length > MaxParsedLength ? raw[..MaxParsedLength] : raw);
            if (lines.Any(l => PythonFrame().IsMatch(l)))
                return ParsePython(raw.Length > MaxParsedLength ? Lines(raw[^MaxParsedLength..]) : lines);
            if (lines.Any(l => GoGoroutine().IsMatch(l) || GoLocation().IsMatch(l)))
                return ParseGo(lines);
            if (lines.Any(l => JavaFrame().Match(l) is { Success: true } m && JavaSource().IsMatch(m.Groups["src"].Value)))
                return ParseJava(lines);
            return ParseLineByLine(lines);
        }
        catch (RegexMatchTimeoutException)
        {
            return ParsedStack.Empty;
        }
    }

    private static string[] Lines(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            lines[i] = lines[i].Length > MaxLineLength ? "" : lines[i].TrimEnd('\r');
        return lines;
    }

    /// <summary>
    /// The throw site of a Java, Python, Go or Node.js stack: its innermost in-app frame of the recorded exception,
    /// else its innermost frame. Null for a .NET or browser stack, or when no frame was found, so those keep grouping
    /// by type alone: .NET to keep every existing fingerprint, the browser because its frames are minified and their
    /// names and file hashes change with every release.
    /// </summary>
    public static ThrowSite? ThrowSiteOf(string? raw) => ThrowSiteOf(Parse(raw));

    /// <inheritdoc cref="ThrowSiteOf(string?)"/>
    public static ThrowSite? ThrowSiteOf(ParsedStack stack)
    {
        ArgumentNullException.ThrowIfNull(stack);
        if (stack.Format is not (StackFormat.Java or StackFormat.Python or StackFormat.Go or StackFormat.Node)
            || stack.Thrown.Count == 0)
            return null;
        var frame = stack.Thrown.FirstOrDefault(f => f.InApp) ?? stack.Thrown[0];
        try
        {
            return stack.Format switch
            {
                StackFormat.Java => new ThrowSite(JavaSyntheticNumber().Replace(frame.Function, "$$#"), LastSegments(frame.Function, '.', 2)),
                StackFormat.Go => new ThrowSite(GoClosureNumber().Replace(frame.Function, ".$1#"), GoShortFunction(frame.Function)),
                _ => new ThrowSite($"{FileName(frame.File)}:{frame.Function}", frame.Function),
            };
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>True unless the function or file looks like .NET runtime/framework or JavaScript vendor code.</summary>
    public static bool IsInApp(string function, string? file) =>
        !Framework.Any(p => function.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                            || (file?.Contains(p, StringComparison.OrdinalIgnoreCase) ?? false));

    // ---- .NET and JavaScript: one line, one frame (the panel's original TOBS-27 parsing) ----

    private static ParsedStack ParseLineByLine(string[] lines)
    {
        var frames = new List<StackFrameInfo>();
        bool dotnet = false, remote = false, local = false, gecko = false;
        foreach (var text in lines)
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            if (!text.TrimStart().StartsWith("at ", StringComparison.Ordinal))
            {
                var g = GeckoFrame().Match(text);
                if (!g.Success)
                    continue;
                gecko = true;
                var name = g.Groups["fn"].Value.Trim();
                frames.Add(Script(name.Length > 0 ? name : "(anonymous)", g));
                continue;
            }

            // A V8 frame ends in ":line:column", which a .NET frame never does, so a scheme-less script path
            // ("at foo (app.js:12:34)") is still a script frame.
            var js = V8Frame().Match(text);
            if (js.Success)
            {
                var frame = Script(js.Groups["fn"].Success ? js.Groups["fn"].Value : "(anonymous)", js);
                if (IsHttp(frame.File!))
                    remote = true;
                else
                    local = true;
                frames.Add(frame);
                continue;
            }

            var net = DotNetFrame().Match(text);
            if (!net.Success)
                continue;
            var fn = net.Groups["fn"].Value.Trim();
            var path = net.Groups["file"].Success ? net.Groups["file"].Value : null;
            dotnet |= path is not null; // " in File.cs:line 42" is only ever a .NET frame's
            int? ln = net.Groups["line"].Success && int.TryParse(net.Groups["line"].Value, out var l) ? l : null;
            frames.Add(new StackFrameInfo(fn, path, ln, null, IsInApp(fn, path), false));
        }

        if (frames.Count == 0)
            return ParsedStack.Empty;
        if (local && !remote && !gecko && !dotnet)
            return Node(frames);
        var format = remote || gecko ? StackFormat.Browser : dotnet || frames.Any(f => !f.Script) ? StackFormat.DotNet : StackFormat.Unknown;
        return new ParsedStack(format, frames, frames);
    }

    private static StackFrameInfo Script(string fn, Match m)
    {
        var file = m.Groups["file"].Value;
        int? ln = int.TryParse(m.Groups["line"].Value, out var l) ? l : null;
        int? col = int.TryParse(m.Groups["col"].Value, out var c) ? c : null;
        return new StackFrameInfo(fn, file, ln, col, IsInApp(fn, file), true);
    }

    // A Node err.stack: the script frames classified the Node way, and the V8 lines that are not code locations
    // ("at async Promise.all (index 0)", "at new Promise (<anonymous>)") kept for display but never a throw site.
    private static ParsedStack Node(List<StackFrameInfo> parsed)
    {
        var frames = parsed
            .Select(f => f.Script ? f with { Function = NodeFunction(f.Function), InApp = NodeInApp(f.File!) } : f with { InApp = false })
            .ToList();
        return new ParsedStack(StackFormat.Node, frames, frames.Where(f => f.Script).ToList());
    }

    // V8 prefixes an awaited frame with "async ", which says how it was reached, not where it is.
    private static string NodeFunction(string fn) =>
        fn.StartsWith("async ", StringComparison.Ordinal) ? fn["async ".Length..] : fn;

    private static bool NodeInApp(string file) =>
        !(file.Contains("node_modules", StringComparison.Ordinal)
          || file.StartsWith("node:", StringComparison.Ordinal)
          || file.StartsWith("internal/", StringComparison.Ordinal));

    private static bool IsHttp(string file) =>
        file.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || file.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    // ---- Java ----

    private static ParsedStack ParseJava(string[] lines)
    {
        var frames = new List<StackFrameInfo>();
        var thrown = new List<StackFrameInfo>();
        var inThrown = true;
        foreach (var text in lines)
        {
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith("Caused by:", StringComparison.Ordinal) || trimmed.StartsWith("Suppressed:", StringComparison.Ordinal))
            {
                inThrown = false;
                continue;
            }
            var m = JavaFrame().Match(text);
            if (!m.Success)
                continue;
            var frame = JavaFrameOf(m.Groups["fn"].Value, m.Groups["src"].Value);
            frames.Add(frame);
            if (inThrown)
                thrown.Add(frame);
        }
        return new ParsedStack(StackFormat.Java, frames, thrown);
    }

    // "java.base/java.lang.Thread.run" or "app.loader//com.acme.Main.run": the class loader and module before the
    // last '/' are dropped from the function; a JDK module there marks a library frame.
    private static StackFrameInfo JavaFrameOf(string fn, string src)
    {
        var slash = fn.LastIndexOf('/');
        var module = slash >= 0 ? fn[..slash] : "";
        var function = fn[(slash + 1)..];
        string? file = null;
        int? line = null;
        if (src.Length > 0 && src != "Native Method" && !src.StartsWith("Unknown Source", StringComparison.Ordinal))
        {
            var colon = src.LastIndexOf(':');
            if (colon > 0 && int.TryParse(src.AsSpan(colon + 1), out var l))
            {
                file = src[..colon];
                line = l;
            }
            else
                file = src;
        }
        var moduleName = module[(module.LastIndexOf('/') + 1)..];
        var jdkModule = moduleName.StartsWith("java.", StringComparison.Ordinal) || moduleName.StartsWith("jdk.", StringComparison.Ordinal);
        var library = jdkModule || JavaLibraryPackages.Any(p => function.StartsWith(p, StringComparison.Ordinal));
        return new StackFrameInfo(function, file, line, null, !library, false);
    }

    // ---- Python ----

    private static ParsedStack ParsePython(string[] lines)
    {
        var frames = new List<StackFrameInfo>();
        var current = new List<StackFrameInfo>();
        var cut = false;
        foreach (var text in lines)
        {
            // A chained exception starts a new block; only the last block is the exception that was recorded. A
            // separator inside an exception group's "|" margin belongs to a sub-exception, not to the chain.
            if (!text.TrimStart().StartsWith('|')
                && (text.Contains("During handling of the above exception", StringComparison.Ordinal)
                    || text.Contains("The above exception was the direct cause", StringComparison.Ordinal)))
            {
                current = [];
                cut = false;
                continue;
            }
            // An exception group lists its sub-exceptions after "+-+---- 1 ----": their frames are not the group's.
            if (text.TrimStart().StartsWith("+-", StringComparison.Ordinal))
                cut = true;
            var m = PythonFrame().Match(text);
            if (!m.Success)
                continue;
            var file = m.Groups["file"].Value;
            var fn = m.Groups["fn"].Success ? m.Groups["fn"].Value : "<unknown>";
            int? line = int.TryParse(m.Groups["line"].Value, out var l) ? l : null;
            var frame = new StackFrameInfo(fn, file, line, null, PythonInApp(file), false);
            frames.Add(frame);
            if (!cut)
                current.Add(frame);
        }
        current.Reverse(); // most recent call last -> innermost first
        return new ParsedStack(StackFormat.Python, frames, current);
    }

    private static bool PythonInApp(string file) =>
        !(file.StartsWith('<') // "<frozen importlib._bootstrap>", "<string>"
          || file.Contains("site-packages", StringComparison.Ordinal)
          || file.Contains("dist-packages", StringComparison.Ordinal)
          || PythonStdlib().IsMatch(file));

    // ---- Go ----

    private static ParsedStack ParseGo(string[] lines)
    {
        var frames = new List<StackFrameInfo>();
        var firstGoroutine = new List<StackFrameInfo>();
        var goroutines = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (GoGoroutine().IsMatch(lines[i]))
            {
                goroutines++;
                continue;
            }
            var loc = GoLocation().Match(lines[i]);
            if (!loc.Success || i == 0 || string.IsNullOrWhiteSpace(lines[i - 1]) || char.IsWhiteSpace(lines[i - 1][0]))
                continue;
            var created = lines[i - 1].StartsWith("created by ", StringComparison.Ordinal);
            var fn = GoFunction(created ? lines[i - 1]["created by ".Length..] : lines[i - 1]);
            var file = loc.Groups["file"].Value;
            int? line = int.TryParse(loc.Groups["line"].Value, out var l) ? l : null;
            var frame = new StackFrameInfo(created ? "created by " + fn : fn, file, line, null, !created && GoInApp(fn, file), false);
            frames.Add(frame);
            // The goroutine that recorded the error is the first; "created by" is where it was started, not a call.
            if (goroutines <= 1 && !created)
                firstGoroutine.Add(frame);
        }

        // A recovered panic's stack shows the deferred handler, then panic(), then the code that panicked: the throw
        // site is below the last panic frame.
        var panic = firstGoroutine.FindLastIndex(f => f.Function is "panic" or "runtime.gopanic");
        var thrown = panic >= 0 ? firstGoroutine.Skip(panic + 1).ToList() : firstGoroutine;
        return new ParsedStack(StackFormat.Go, frames, thrown);
    }

    // "main.handler(0xc000010000, {0x1, 0x2})" -> "main.handler"; "store.(*Repo).Save(...)" keeps its receiver.
    // Go 1.21 also suffixes a creation site with " in goroutine 7".
    private static string GoFunction(string text)
    {
        var s = text.Trim();
        var inGoroutine = s.IndexOf(" in goroutine ", StringComparison.Ordinal);
        if (inGoroutine > 0)
            s = s[..inGoroutine];
        if (!s.EndsWith(')'))
            return s;
        var depth = 0;
        for (var i = s.Length - 1; i >= 0; i--)
        {
            if (s[i] == ')')
                depth++;
            else if (s[i] == '(' && --depth == 0)
                return i > 0 ? s[..i] : s;
        }
        return s;
    }

    private static bool GoInApp(string function, string file)
    {
        if (GoDependency().IsMatch(file))
            return false;
        // The package path is everything before the first '.' after the last '/': "net/http.(*conn).serve" is in
        // "net/http", "github.com/acme/orders/store.(*Repo).Save" in "github.com/acme/orders/store".
        var slash = function.LastIndexOf('/');
        var dot = function.IndexOf('.', slash + 1);
        if (dot < 0)
            return false; // "panic" and other runtime builtins
        var packagePath = function[..dot];
        var firstSegment = packagePath.Split('/')[0];
        return !GoStdlib.Contains(firstSegment);
    }

    private static string GoShortFunction(string function) => function[(function.LastIndexOf('/') + 1)..];

    // ---- helpers ----

    private static string FileName(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return "";
        var slash = path.LastIndexOfAny(['/', '\\']);
        return slash >= 0 && slash < path.Length - 1 ? path[(slash + 1)..] : path;
    }

    private static string LastSegments(string name, char separator, int count)
    {
        var index = name.Length;
        for (var n = 0; n < count; n++)
        {
            index = name.LastIndexOf(separator, index - 1);
            if (index <= 0)
                return name;
        }
        return name[(index + 1)..];
    }
}
