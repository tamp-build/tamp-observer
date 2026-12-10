namespace Tamp.Observer.Domain;

/// <summary>
/// An unrecovered Go panic (TOBS-247) or a fatal error (TOBS-248) as the Go runtime writes it to stderr when it kills
/// the process, read back from a log body. A log collected from a crashed Go program's stderr carries no
/// <c>exception.*</c> attributes, so this is the only place its type, message and stack can come from.
/// </summary>
/// <remarks>
/// <para>The shape, from the Go runtime (<c>runtime/panic.go</c> <c>fatalpanic</c>, <c>printpanics</c>,
/// <c>dopanic_m</c>; <c>runtime/error.go</c> <c>printpanicval</c>; <c>runtime/traceback.go</c>):</para>
/// <list type="number">
/// <item>One <c>"panic: value"</c> line per active panic, oldest first; every one after the first is indented by a tab
/// (<c>"\tpanic: value"</c>). A recovered panic is suffixed <c>" [recovered]"</c>, and since Go 1.25 a panic recovered
/// and raised again with the same value is printed once, suffixed <c>" [recovered, repanicked]"</c>. Since Go 1.23 a
/// newline inside a value is printed as a newline and a tab, so its later lines are tab-indented too.</item>
/// <item><c>"[signal SIGSEGV: segmentation violation code=0x1 addr=0x0 pc=0x...]"</c> when a signal raised it.</item>
/// <item>Unless <c>GOTRACEBACK=none</c>: a blank line, the panicking goroutine's header
/// (<c>"goroutine 1 [running]:"</c>, with <c>gp=</c> and <c>m=</c> fields at <c>GOTRACEBACK=system</c>), and its
/// frames, a function line then a tab-indented <c>"file.go:line +0xoffset"</c>, ending with
/// <c>"created by ..."</c> for any goroutine but the main one. Other goroutines may follow.</item>
/// <item><c>"exit status 2"</c> when the program ran under <c>go run</c>.</item>
/// </list>
/// <para><b>Fatal errors.</b> A fatal error cannot be recovered and is not a panic: <c>throw</c> (the runtime's own
/// failures) and <c>fatal</c> (failures user code is expected to cause, such as racing map writes) in
/// <c>runtime/panic.go</c> print <c>"fatal error: "</c> and the message, a newline in it printed as a newline and a
/// tab (<c>printindented</c>), then call <c>fatalthrow</c>, which prints through the same <c>dopanic_m</c>: the signal
/// line, then the crashing goroutine, or when the throw ran on the system stack <c>"runtime stack:"</c> and its frames
/// first, then other goroutines (all of them for any fatal error). A throw always prints runtime frames with the
/// <c>GOTRACEBACK=system</c> header and location forms whatever <c>GOTRACEBACK</c> says (<c>runtime1.go</c>
/// <c>gotraceback</c>); a <c>fatal</c> does so only at <c>system</c>. Some throws print diagnostic lines starting
/// <c>"runtime: "</c> just before (<c>stack.go</c> <c>newstack</c> before <c>"stack overflow"</c>, <c>mheap.go</c>
/// before <c>"out of memory"</c>), which are part of the shape. The crash's stack is the first goroutine's block,
/// else the runtime stack.</para>
/// <para>Only a body that is that shape from its first line qualifies, and it must have more than a single
/// <c>"panic: "</c> or <c>"fatal error: "</c> line (a goroutine block or runtime stack, a signal line, an exit status
/// or a chained panic), so an application log that merely says <c>"panic: ..."</c> is not one. A pre-1.23 multi-line
/// panic value, whose later lines are not indented, does not qualify either.</para>
/// <para><b>Type.</b> The runtime prints an <c>error</c> value as its <c>Error()</c> and a <c>Stringer</c> as its
/// <c>String()</c> (<c>preprintpanics</c>), so the value's Go type is gone. A <c>runtime.Error</c>'s message names
/// its type, and is given the type name the OTel Go SDK's <c>typeStr</c> records for the same panic when it is
/// recovered, so an unrecovered and a recovered panic at one site share an Issue: <c>runtime.boundsError</c>
/// (<c>"runtime error: index out of range ..."</c>, <c>"slice bounds out of range ..."</c>,
/// <c>"cannot convert slice ..."</c>), <c>runtime.errorString</c> (every other <c>"runtime error: "</c>, nil
/// dereference and integer divide by zero included), <c>*runtime.TypeAssertionError</c>
/// (<c>"interface conversion: ..."</c>) and <c>runtime.plainError</c> (the runtime's unprefixed messages, such as
/// <c>"assignment to entry in nil map"</c>). Any other value, a <c>panic(string)</c> and a <c>panic(err)</c> alike, is
/// of type <see cref="PanicType"/>, which is the same whatever the value.</para>
/// <para><b>Fatal error type.</b> A fatal error's value is a constant string, so it is typed by its message class,
/// a stable name of the form <c>"fatal error: class"</c>, and groups by type and site alone; see <see cref="TypeOfFatal"/>
/// for the classes. Any other message is of type <see cref="FatalErrorType"/> and groups by message as a
/// <see cref="PanicType"/> does.</para>
/// <para><b>Which panic.</b> With several panics the first printed, the oldest, is the root cause: the later ones were
/// raised while it unwound (a deferred handler re-panicking, often with a wrapped value). It gives the type and the
/// message, and the stack's frames below the last <c>panic(...)</c> frame are where it was raised, which is what
/// <see cref="ExceptionStack"/> reads a Go throw site from.</para>
/// </remarks>
/// <param name="Type">The type, as above.</param>
/// <param name="Message">The root panic's value or the fatal error's message as printed, a multi-line value's lines
/// joined by <c>\n</c>.</param>
/// <param name="Stacktrace">The panicking goroutine's block, header and frames (for a fatal error, else the runtime
/// stack's), or null when none was printed.</param>
public sealed record GoCrash(string Type, string Message, string? Stacktrace)
{
    /// <summary>The type of a panic value that is not a runtime error: a string, an error or any other value.</summary>
    public const string PanicType = "panic";

    /// <summary>The type of a fatal error whose message is in none of the classes of <see cref="TypeOfFatal"/>.</summary>
    public const string FatalErrorType = "fatal error";

    /// <summary>
    /// The message the Go grouping rule adds to the key, or null when the type names the error. A
    /// <see cref="PanicType"/> covers every value, and a <see cref="FatalErrorType"/> every unclassified message, so
    /// they group by message, as a Go error type does (<see cref="ExceptionTypeName.IsGoErrorType"/>, which also covers
    /// <c>*runtime.TypeAssertionError</c>); the other runtime error types group by type and site alone, as the same
    /// panic recovered and recorded by the SDK does, and so does a classified fatal error.
    /// </summary>
    public string? GroupingMessage =>
        Type is PanicType or FatalErrorType || ExceptionTypeName.IsGoErrorType(Type) ? Message : null;

    private const string PanicPrefix = "panic: ";
    private const string FatalPrefix = "fatal error: ";
    private const string RuntimeDiagnosticPrefix = "runtime: ";
    private const string RuntimeStackHeader = "runtime stack:";
    private const string ChainedPanicPrefix = "\tpanic: ";
    private const string RuntimeErrorPrefix = "runtime error: ";
    private const string RecoveredSuffix = " [recovered]";
    private const string RepanickedSuffix = " [recovered, repanicked]";

    // runtime.plainError values (runtime/chan.go, map*.go, malloc.go, proc.go): the runtime errors whose Error() has no
    // "runtime error: " prefix. panicwrap's "value method ... called using nil *T pointer" is matched separately.
    private static readonly HashSet<string> PlainErrors = new(StringComparer.Ordinal)
    {
        "assignment to entry in nil map", "send on closed channel", "close of nil channel", "close of closed channel",
        "makechan: size out of range", "runtime: allocation size out of range", "arg size to reflect.call more than 1GB",
    };

    // The fatal error classes (TypeOfFatal), by exact message, from the Go runtime, release-branch.go1.25.
    private static readonly Dictionary<string, string> FatalClasses = new(StringComparer.Ordinal)
    {
        // runtime/proc.go checkdead, fatal.
        ["all goroutines are asleep - deadlock!"] = "fatal error: deadlock",
        ["no goroutines (main called runtime.Goexit) - deadlock!"] = "fatal error: deadlock",
        // internal/runtime/maps (and the pre-1.24 runtime/map*.go), fatal; "concurrent map " messages by prefix too.
        ["small map with no empty slot (concurrent map writes?)"] = "fatal error: concurrent map access",
        // runtime/mcache.go and arena.go, and mem_*.go sysMapOS, throw; malloc.go, mheap.go and mprof.go persistent
        // allocations, throw; "out of memory allocating " messages by prefix too.
        ["out of memory"] = "fatal error: out of memory",
        ["runtime: out of memory"] = "fatal error: out of memory",
        ["runtime: cannot allocate memory"] = "fatal error: out of memory",
        // runtime/stack.go newstack, throw.
        ["stack overflow"] = "fatal error: stack overflow",
        // runtime/signal_unix.go sigpanic and signal_windows.go, throw.
        ["unexpected signal during runtime execution"] = "fatal error: unexpected signal",
        // internal/sync/mutex.go and sync/rwmutex.go, fatal (linked to runtime.fatal).
        ["sync: unlock of unlocked mutex"] = "fatal error: unlock of unlocked mutex",
        ["sync: RUnlock of unlocked RWMutex"] = "fatal error: unlock of unlocked mutex",
        ["sync: Unlock of unlocked RWMutex"] = "fatal error: unlock of unlocked mutex",
    };

    /// <summary>
    /// The crash <paramref name="body"/> is, or null when it is not the whole shape described on <see cref="GoCrash"/>.
    /// Never throws. Only the first <see cref="ExceptionStack.MaxParsedLength"/> characters are read.
    /// </summary>
    public static GoCrash? Parse(string? body)
    {
        if (string.IsNullOrEmpty(body))
            return null;
        // Every error log without exception.* attributes comes through here, so anything else is turned away first.
        var start = body.AsSpan().IndexOfAnyExcept('\r', '\n');
        if (start < 0)
            return null;
        var head = body.AsSpan(start);
        var panic = head.StartsWith(PanicPrefix, StringComparison.Ordinal);
        if (!panic && !head.StartsWith(FatalPrefix, StringComparison.Ordinal)
            && !head.StartsWith(RuntimeDiagnosticPrefix, StringComparison.Ordinal))
            return null;
        var text = body.Substring(start, Math.Min(body.Length - start, ExceptionStack.MaxParsedLength));

        var lines = text.Split('\n');
        for (var n = 0; n < lines.Length; n++)
            lines[n] = lines[n].TrimEnd('\r');
        return panic ? ParsePanic(lines) : ParseFatal(lines);
    }

    private static GoCrash? ParsePanic(string[] lines)
    {
        // 1. The panic lines. A tab-indented line that is not a chained panic continues the current value.
        var panics = new List<string>();
        var i = 0;
        for (; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith(PanicPrefix, StringComparison.Ordinal))
                panics.Add(line[PanicPrefix.Length..]);
            else if (line.StartsWith(ChainedPanicPrefix, StringComparison.Ordinal))
                panics.Add(line[ChainedPanicPrefix.Length..]);
            else if (line.StartsWith('\t'))
                panics[^1] += "\n" + line[1..];
            else
                break;
        }

        // 2 and 3. The signal line and the traceback.
        if (!Traceback(lines, i, out var stack, out var more))
            return null;
        if (!more && panics.Count < 2)
            return null;

        var root = Unmarked(panics[0]);
        if (string.IsNullOrWhiteSpace(root))
            return null;
        return new GoCrash(TypeOf(root), root, stack);
    }

    private static GoCrash? ParseFatal(string[] lines)
    {
        // 1. Any "runtime: " lines the runtime printed before throwing, then the one fatal error, its later lines
        // tab-indented.
        var i = 0;
        while (i < lines.Length && lines[i].StartsWith(RuntimeDiagnosticPrefix, StringComparison.Ordinal))
            i++;
        if (i >= lines.Length || !lines[i].StartsWith(FatalPrefix, StringComparison.Ordinal))
            return null;
        var message = lines[i++][FatalPrefix.Length..];
        for (; i < lines.Length && lines[i].StartsWith('\t'); i++)
            message += "\n" + lines[i][1..];

        // 2 and 3. The signal line and the traceback.
        if (!Traceback(lines, i, out var stack, out var more) || !more || string.IsNullOrWhiteSpace(message))
            return null;
        return new GoCrash(TypeOfFatal(message), message, stack);
    }

    // What dopanic_m prints after the value, from line i: an optional "[signal ...]" line, then a blank line and the
    // runtime stack, a blank line and the first goroutine's block, followed by anything (other goroutines); or with
    // neither, nothing but an exit status. False when the lines are not that. stack is the goroutine's block, else the
    // runtime stack's; more is whether there was anything at all.
    private static bool Traceback(string[] lines, int i, out string? stack, out bool more)
    {
        stack = null;
        more = false;
        if (i < lines.Length && lines[i].StartsWith("[signal ", StringComparison.Ordinal) && lines[i].EndsWith(']'))
        {
            more = true;
            i++;
        }

        if (i + 1 < lines.Length && lines[i].Length == 0 && lines[i + 1] == RuntimeStackHeader)
        {
            stack = Block(lines, i + 1, out i);
            if (stack is null)
                return false;
            more = true;
        }

        if (i + 1 < lines.Length && lines[i].Length == 0 && IsGoroutineHeader(lines[i + 1]))
        {
            stack = Block(lines, i + 1, out _);
            more = true;
            return stack is not null;
        }

        var exit = false;
        for (; i < lines.Length; i++)
        {
            if (lines[i].Length == 0)
                continue;
            if (exit || !IsExitStatus(lines[i]))
                return false;
            exit = more = true;
        }
        return true;
    }

    /// <summary>The type a root panic value's text gives, as described on <see cref="GoCrash"/>.</summary>
    public static string TypeOf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.StartsWith(RuntimeErrorPrefix, StringComparison.Ordinal))
        {
            // runtime/error.go boundsErrorFmts and boundsNegErrorFmts.
            var rest = value.AsSpan(RuntimeErrorPrefix.Length);
            return rest.StartsWith("index out of range [", StringComparison.Ordinal)
                   || rest.StartsWith("slice bounds out of range [", StringComparison.Ordinal)
                   || rest.StartsWith("cannot convert slice with length ", StringComparison.Ordinal)
                ? "runtime.boundsError"
                : "runtime.errorString";
        }
        if (value.StartsWith("interface conversion: ", StringComparison.Ordinal))
            return "*runtime.TypeAssertionError";
        if (PlainErrors.Contains(value)
            || (value.StartsWith("value method ", StringComparison.Ordinal)
                && value.Contains(" called using nil *", StringComparison.Ordinal)
                && value.EndsWith(" pointer", StringComparison.Ordinal)))
            return "runtime.plainError";
        return PanicType;
    }

    /// <summary>
    /// The type a fatal error's message gives: its class, from the Go runtime's <c>throw</c> and <c>fatal</c> calls
    /// (release-branch.go1.25), or <see cref="FatalErrorType"/>.
    /// <list type="bullet">
    /// <item><c>"fatal error: deadlock"</c>: <c>"all goroutines are asleep - deadlock!"</c> and
    /// <c>"no goroutines (main called runtime.Goexit) - deadlock!"</c> (<c>proc.go</c> <c>checkdead</c>).</item>
    /// <item><c>"fatal error: concurrent map access"</c>: every <c>"concurrent map ..."</c> message (writes, read and
    /// map write, iteration and map write, clone and map write) and <c>"small map with no empty slot (concurrent map
    /// writes?)"</c> (<c>internal/runtime/maps</c>, and the runtime's own map code before Go 1.24).</item>
    /// <item><c>"fatal error: out of memory"</c>: <c>"out of memory"</c>, <c>"runtime: out of memory"</c>,
    /// <c>"runtime: cannot allocate memory"</c> and every <c>"out of memory allocating ..."</c> (<c>mcache.go</c>,
    /// <c>arena.go</c>, <c>mem_*.go</c> <c>sysMapOS</c>, <c>malloc.go</c>, <c>mheap.go</c>, <c>mprof.go</c>).</item>
    /// <item><c>"fatal error: stack overflow"</c>: <c>"stack overflow"</c> (<c>stack.go</c> <c>newstack</c>).</item>
    /// <item><c>"fatal error: unexpected signal"</c>: <c>"unexpected signal during runtime execution"</c>
    /// (<c>signal_unix.go</c>, <c>signal_windows.go</c>).</item>
    /// <item><c>"fatal error: unlock of unlocked mutex"</c>: <c>"sync: unlock of unlocked mutex"</c>,
    /// <c>"sync: RUnlock of unlocked RWMutex"</c> and <c>"sync: Unlock of unlocked RWMutex"</c>
    /// (<c>internal/sync/mutex.go</c>, <c>sync/rwmutex.go</c>).</item>
    /// </list>
    /// The class names are part of every such Issue's fingerprint: never rename one.
    /// </summary>
    public static string TypeOfFatal(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (FatalClasses.TryGetValue(message, out var type))
            return type;
        if (message.StartsWith("concurrent map ", StringComparison.Ordinal))
            return "fatal error: concurrent map access";
        if (message.StartsWith("out of memory allocating ", StringComparison.Ordinal))
            return "fatal error: out of memory";
        return FatalErrorType;
    }

    // A value without the " [recovered]" or " [recovered, repanicked]" printpanics appends after it.
    private static string Unmarked(string value)
    {
        if (value.EndsWith(RepanickedSuffix, StringComparison.Ordinal))
            return value[..^RepanickedSuffix.Length];
        if (value.EndsWith(RecoveredSuffix, StringComparison.Ordinal))
            return value[..^RecoveredSuffix.Length];
        return value;
    }

    // The block from its header (a goroutine's or "runtime stack:") to the first blank line or exit status, every line
    // a frame's, at least one frame; null when it is not that. end is the index of the line after it. A GOTRACEBACK=system
    // location's " fp=... sp=... pc=..." is dropped.
    private static string? Block(string[] lines, int header, out int end)
    {
        var block = new List<string> { lines[header] };
        var frames = 0;
        var i = header + 1;
        end = i;
        // go run's "exit status 2" follows the last frame with no blank line between.
        while (i < lines.Length && lines[i].Length > 0 && !IsExitStatus(lines[i]))
        {
            var line = lines[i];
            if (IsElision(line) || line.StartsWith("\tgoroutine running on other thread", StringComparison.Ordinal))
            {
                block.Add(line);
                i++;
                continue;
            }
            if (char.IsWhiteSpace(line[0]) || i + 1 >= lines.Length || Location(lines[i + 1]) is not { } location)
                return null;
            block.Add(line);
            block.Add(location);
            frames++;
            i += 2;
        }
        end = i;
        return frames == 0 ? null : string.Join('\n', block) + "\n";
    }

    // "...additional frames elided..." and "...12345 frames elided..." (traceback.go traceback1, printAncestorTraceback).
    private static bool IsElision(string line)
    {
        if (line == "...additional frames elided...")
            return true;
        const string suffix = " frames elided...";
        if (!line.StartsWith("...", StringComparison.Ordinal) || !line.EndsWith(suffix, StringComparison.Ordinal))
            return false;
        var count = line.AsSpan(3, Math.Max(0, line.Length - 3 - suffix.Length));
        return count.Length > 0 && count.IndexOfAnyExceptInRange('0', '9') < 0;
    }

    // "goroutine 1 [running]:", "goroutine 7 gp=0xc000002380 m=0 mp=0x5c3a20 [running]:" (traceback.go goroutineheader).
    private static bool IsGoroutineHeader(string line)
    {
        const string prefix = "goroutine ";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith("]:", StringComparison.Ordinal))
            return false;
        var digits = 0;
        while (prefix.Length + digits < line.Length && char.IsAsciiDigit(line[prefix.Length + digits]))
            digits++;
        var after = prefix.Length + digits;
        return digits > 0 && line[after] == ' ' && line.IndexOf(" [", after, StringComparison.Ordinal) >= 0;
    }

    // "\t/src/app/main.go:12 +0x1d" or an inlined "\t/src/app/main.go:12", without any " fp=..." suffix; null when
    // the line is not a frame location.
    private static string? Location(string line)
    {
        if (line.Length < 2 || line[0] != '\t')
            return null;
        var fp = line.IndexOf(" fp=", StringComparison.Ordinal);
        var location = fp > 0 ? line[..fp] : line;
        var end = location.Length;
        var offset = location.LastIndexOf(" +0x", StringComparison.Ordinal);
        if (offset > 0 && location.AsSpan(offset + 4).Length > 0 && IsHex(location.AsSpan(offset + 4)))
            end = offset;
        var colon = location.LastIndexOf(':', end - 1);
        if (colon <= 1 || colon == end - 1)
            return null;
        for (var c = colon + 1; c < end; c++)
            if (!char.IsAsciiDigit(location[c]))
                return null;
        return location;
    }

    private static bool IsHex(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
            if (!char.IsAsciiHexDigit(c))
                return false;
        return true;
    }

    private static bool IsExitStatus(string line) =>
        line.StartsWith("exit status ", StringComparison.Ordinal)
        && line.Length > "exit status ".Length
        && line.AsSpan("exit status ".Length).IndexOfAnyExceptInRange('0', '9') < 0;
}
