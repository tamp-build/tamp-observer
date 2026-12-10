namespace Tamp.Observer.Domain;

/// <summary>
/// An unrecovered Go panic as the Go runtime writes it to stderr when it kills the process, read back from a log body
/// (TOBS-247). A log collected from a crashed Go program's stderr carries no <c>exception.*</c> attributes, so this is
/// the only place its type, message and stack can come from.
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
/// <para>Only a body that is that shape from its first line qualifies, and it must have more than a single
/// <c>"panic: "</c> line (a goroutine block, a signal line, an exit status or a chained panic), so an application log
/// that merely says <c>"panic: ..."</c> is not one. A pre-1.23 multi-line panic value, whose later lines are not
/// indented, does not qualify either.</para>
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
/// <para><b>Which panic.</b> With several panics the first printed, the oldest, is the root cause: the later ones were
/// raised while it unwound (a deferred handler re-panicking, often with a wrapped value). It gives the type and the
/// message, and the stack's frames below the last <c>panic(...)</c> frame are where it was raised, which is what
/// <see cref="ExceptionStack"/> reads a Go throw site from.</para>
/// </remarks>
/// <param name="Type">The type, as above.</param>
/// <param name="Message">The root panic's value as printed, a multi-line value's lines joined by <c>\n</c>.</param>
/// <param name="Stacktrace">The panicking goroutine's block, header and frames, or null when none was printed.</param>
public sealed record GoCrash(string Type, string Message, string? Stacktrace)
{
    /// <summary>The type of a panic value that is not a runtime error: a string, an error or any other value.</summary>
    public const string PanicType = "panic";

    /// <summary>
    /// The message the Go grouping rule adds to the key, or null when the type names the error. A
    /// <see cref="PanicType"/> covers every value, so it groups by message, as a Go error type does
    /// (<see cref="ExceptionTypeName.IsGoErrorType"/>, which also covers <c>*runtime.TypeAssertionError</c>); the
    /// other runtime error types group by type and site alone, as the same panic recovered and recorded by the SDK
    /// does.
    /// </summary>
    public string? GroupingMessage => Type == PanicType || ExceptionTypeName.IsGoErrorType(Type) ? Message : null;

    private const string PanicPrefix = "panic: ";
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
        if (start < 0 || !body.AsSpan(start).StartsWith(PanicPrefix, StringComparison.Ordinal))
            return null;
        var text = body.Substring(start, Math.Min(body.Length - start, ExceptionStack.MaxParsedLength));

        var lines = text.Split('\n');
        for (var n = 0; n < lines.Length; n++)
            lines[n] = lines[n].TrimEnd('\r');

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

        // 2. The signal line.
        var signal = i < lines.Length && lines[i].StartsWith("[signal ", StringComparison.Ordinal) && lines[i].EndsWith(']');
        if (signal)
            i++;

        // 3. The panicking goroutine, or with no traceback nothing but an exit status.
        string? stack = null;
        var exit = false;
        if (i + 1 < lines.Length && lines[i].Length == 0 && IsGoroutineHeader(lines[i + 1]))
        {
            stack = GoroutineBlock(lines, i + 1);
            if (stack is null)
                return null;
        }
        else
        {
            for (; i < lines.Length; i++)
            {
                if (lines[i].Length == 0)
                    continue;
                if (exit || !IsExitStatus(lines[i]))
                    return null;
                exit = true;
            }
        }

        if (stack is null && !signal && !exit && panics.Count < 2)
            return null;

        var root = Unmarked(panics[0]);
        if (string.IsNullOrWhiteSpace(root))
            return null;
        return new GoCrash(TypeOf(root), root, stack);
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

    // A value without the " [recovered]" or " [recovered, repanicked]" printpanics appends after it.
    private static string Unmarked(string value)
    {
        if (value.EndsWith(RepanickedSuffix, StringComparison.Ordinal))
            return value[..^RepanickedSuffix.Length];
        if (value.EndsWith(RecoveredSuffix, StringComparison.Ordinal))
            return value[..^RecoveredSuffix.Length];
        return value;
    }

    // The block from its header to the first blank line or exit status, every line a frame's, at least one frame; null when it is
    // not that. A GOTRACEBACK=system location's " fp=... sp=... pc=..." is dropped, so the stack parser reads it.
    private static string? GoroutineBlock(string[] lines, int header)
    {
        var block = new List<string> { lines[header] };
        var frames = 0;
        var i = header + 1;
        // go run's "exit status 2" follows the last frame with no blank line between.
        while (i < lines.Length && lines[i].Length > 0 && !IsExitStatus(lines[i]))
        {
            var line = lines[i];
            if (line == "...additional frames elided..." || line.StartsWith("goroutine running on other thread", StringComparison.Ordinal))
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
        return frames == 0 ? null : string.Join('\n', block) + "\n";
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
