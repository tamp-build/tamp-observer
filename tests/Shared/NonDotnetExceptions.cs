namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// One exception as an OTel SDK records it: the <c>exception.type</c>, <c>exception.message</c> and
/// <c>exception.stacktrace</c> attribute values. <see cref="Type"/> is null when the SDK sets no <c>exception.type</c>.
/// </summary>
public sealed record ExceptionFixture(string Language, string? Type, string Message, string? Stacktrace);

/// <summary>
/// Realistic exceptions from the Java, Python, Node.js and Go OTel SDKs (TOBS-243), for a sample "orders" service.
/// Each builder takes the volatile parts as parameters: the throw site's line numbers and the ids in the message, which
/// change between deployments of the same bug, and which of two throw sites raised it, which makes a different bug.
/// Every fixture cites the SDK code that produces its shape.
/// </summary>
public static class NonDotnetExceptions
{
    /// <summary>
    /// Java. opentelemetry-java <c>SdkSpan.recordException</c> delegates to <c>DefaultExceptionAttributeResolver</c>
    /// (sdk/common/.../internal/DefaultExceptionAttributeResolver.java): <c>exception.type</c> is
    /// <c>getClass().getCanonicalName()</c>, <c>exception.message</c> is <c>getMessage()</c>, and
    /// <c>exception.stacktrace</c> is <c>StackTraceRenderer</c>, a copy of <c>Throwable.printStackTrace()</c>:
    /// <c>toString()</c>, then <c>"\tat " + StackTraceElement</c> per frame (JDK frames carry their module,
    /// <c>java.base/</c>), then <c>"Caused by: "</c> blocks whose frames shared with the parent fold into
    /// <c>"\t... N more"</c>.
    /// </summary>
    public static ExceptionFixture Java(int shipLine = 87, string orderId = "1042", bool otherSite = false)
    {
        var site = otherSite
            ? $"\tat com.example.orders.InventoryService.reserve(InventoryService.java:{shipLine})\n"
            : $"\tat com.example.orders.OrderService.ship(OrderService.java:{shipLine})\n";
        var stack =
            $"java.lang.IllegalStateException: order {orderId} cannot be shipped\n" +
            site +
            "\tat com.example.orders.OrderController.lambda$ship$0(OrderController.java:41)\n" +
            "\tat java.base/java.util.Optional.map(Optional.java:260)\n" +
            "\tat com.example.orders.OrderController.ship(OrderController.java:41)\n" +
            "\tat java.base/jdk.internal.reflect.DirectMethodHandleAccessor.invoke(DirectMethodHandleAccessor.java:103)\n" +
            "\tat java.base/java.lang.reflect.Method.invoke(Method.java:580)\n" +
            "\tat org.springframework.web.method.support.InvocableHandlerMethod.doInvoke(InvocableHandlerMethod.java:255)\n" +
            "\tat org.springframework.web.servlet.FrameworkServlet.service(FrameworkServlet.java:885)\n" +
            "\tat org.apache.catalina.core.ApplicationFilterChain.doFilter(ApplicationFilterChain.java:162)\n" +
            "\tat java.base/java.lang.Thread.run(Thread.java:1583)\n" +
            $"Caused by: java.sql.SQLException: connection {orderId} closed\n" +
            "\tat org.postgresql.jdbc.PgConnection.checkClosed(PgConnection.java:1013)\n" +
            "\tat com.example.orders.OrderRepository.load(OrderRepository.java:55)\n" +
            "\tat com.example.orders.OrderService.ship(OrderService.java:80)\n" +
            "\t... 9 more\n";
        return new("java", "java.lang.IllegalStateException", $"order {orderId} cannot be shipped", stack);
    }

    /// <summary>
    /// Java, an exception declared as a static nested class (TOBS-245), thrown from a method of another nested class.
    /// On a span, opentelemetry-java's <c>DefaultExceptionAttributeResolver</c> (as above) records
    /// <c>exception.type</c> as <c>getCanonicalName()</c>, <c>OrderService.ShipmentRejected</c>. A log record from
    /// opentelemetry-java-instrumentation's Log4j (<c>log4j-appender-2.17</c>, <c>LogEventMapper.setThrowable</c>) or
    /// Logback (<c>logback-appender-1.0</c>, <c>LoggingEventMapper.setThrowable</c>) appender, through v2.20.0 and
    /// until #16423 replaced <c>setThrowable</c> with <c>LogRecordBuilder.setException</c>, records it as
    /// <c>getClass().getName()</c>, the binary name <c>OrderService$ShipmentRejected</c>, whenever the builder is not
    /// an <c>ExtendedLogRecordBuilder</c> (and always, through v2.10.0). Either way the stack trace is the same:
    /// its first line is <c>Throwable.toString()</c>, which uses <c>getName()</c>, and its frames are
    /// <c>StackTraceElement.toString()</c>, whose class name is the binary one too.
    /// </summary>
    public static ExceptionFixture JavaNested(bool binaryName = false, int line = 112, string orderId = "1042")
    {
        var stack =
            $"com.example.orders.OrderService$ShipmentRejected: order {orderId} was rejected by the carrier\n" +
            $"\tat com.example.orders.OrderService$CarrierClient.book(OrderService.java:{line})\n" +
            "\tat com.example.orders.OrderService.ship(OrderService.java:87)\n" +
            "\tat com.example.orders.OrderController.ship(OrderController.java:41)\n" +
            "\tat java.base/jdk.internal.reflect.DirectMethodHandleAccessor.invoke(DirectMethodHandleAccessor.java:103)\n" +
            "\tat java.base/java.lang.reflect.Method.invoke(Method.java:580)\n" +
            "\tat org.springframework.web.method.support.InvocableHandlerMethod.doInvoke(InvocableHandlerMethod.java:255)\n" +
            "\tat java.base/java.lang.Thread.run(Thread.java:1583)\n";
        var type = binaryName ? "com.example.orders.OrderService$ShipmentRejected" : "com.example.orders.OrderService.ShipmentRejected";
        return new("java", type, $"order {orderId} was rejected by the carrier", stack);
    }

    /// <summary>
    /// Java, an anonymous exception class (<c>throw new IllegalStateException(...) {}</c>, TOBS-245). It has no
    /// canonical name, so <c>DefaultExceptionAttributeResolver</c> (as above) skips <c>exception.type</c>
    /// (<c>if (exceptionType != null)</c>), on spans and, through <c>LogRecordBuilder.setException</c>, on the
    /// appenders' log records alike. The stack trace still names it: its first line is <c>Throwable.toString()</c>,
    /// <c>getClass().getName()</c>, the binary name <c>OrderService$1</c>, numbered by the compiler in order of
    /// appearance in the enclosing class.
    /// </summary>
    public static ExceptionFixture JavaAnonymous(int classNumber = 1, int line = 87, string orderId = "1042") => new(
        "java", null, $"order {orderId} has no carrier",
        $"com.example.orders.OrderService${classNumber}: order {orderId} has no carrier\n" +
        $"\tat com.example.orders.OrderService.ship(OrderService.java:{line})\n" +
        "\tat com.example.orders.OrderController.ship(OrderController.java:41)\n" +
        "\tat java.base/java.lang.reflect.Method.invoke(Method.java:580)\n" +
        "\tat org.springframework.web.method.support.InvocableHandlerMethod.doInvoke(InvocableHandlerMethod.java:255)\n" +
        "\tat java.base/java.lang.Thread.run(Thread.java:1583)\n");

    /// <summary>
    /// Python. opentelemetry-python <c>Span.record_exception</c> (opentelemetry-sdk/src/opentelemetry/sdk/trace/
    /// __init__.py) and the logs handler's <c>_get_exception_attributes</c> (sdk/logs/_internal/_exceptions.py):
    /// <c>exception.type</c> is <c>f"{module}.{qualname}"</c>, or the bare qualname for a builtin,
    /// <c>exception.message</c> is <c>str(exception)</c>, and <c>exception.stacktrace</c> is
    /// <c>"".join(traceback.format_exception(exception))</c>: most recent call last, the 3.11+ caret lines under a
    /// source line, and a chained exception printed first, followed by "During handling of the above exception,
    /// another exception occurred:" and the recorded one. The final line names the type module-qualified.
    /// </summary>
    public static ExceptionFixture Python(int raiseLine = 37, string orderId = "1042", bool otherSite = false)
    {
        var (file, fn, caller) = otherSite
            ? ("/app/orders/refunds.py", "refund", "        refund = refunds.refund(order_id)\n")
            : ("/app/orders/service.py", "ship", "        order = service.ship(order_id)\n");
        var stack =
            "Traceback (most recent call last):\n" +
            $"  File \"{file}\", line {raiseLine - 2}, in {fn}\n" +
            "    row = self._repository.load(order_id)\n" +
            "  File \"/app/orders/repository.py\", line 21, in load\n" +
            "    return self._rows[order_id]\n" +
            "           ~~~~~~~~~~^^^^^^^^^^\n" +
            $"KeyError: 'ord-{orderId}'\n" +
            "\n" +
            "During handling of the above exception, another exception occurred:\n" +
            "\n" +
            "Traceback (most recent call last):\n" +
            "  File \"/usr/local/lib/python3.12/site-packages/flask/app.py\", line 1473, in wsgi_app\n" +
            "    response = self.full_dispatch_request()\n" +
            "               ^^^^^^^^^^^^^^^^^^^^^^^^^^^^\n" +
            "  File \"/usr/local/lib/python3.12/site-packages/flask/app.py\", line 882, in full_dispatch_request\n" +
            "    rv = self.dispatch_request()\n" +
            "         ^^^^^^^^^^^^^^^^^^^^^^^\n" +
            "  File \"/app/orders/views.py\", line 14, in post\n" +
            caller +
            "                ^^^^^^^^^^^^^^^^^^^^^\n" +
            $"  File \"{file}\", line {raiseLine}, in {fn}\n" +
            "    raise OrderNotFound(f\"order {order_id} not found\")\n" +
            $"orders.service.OrderNotFound: order {orderId} not found\n";
        return new("python", "orders.service.OrderNotFound", $"order {orderId} not found", stack);
    }

    /// <summary>
    /// Python, a builtin exception raised inside the standard library (opentelemetry-python, as above): the
    /// innermost frame is <c>json/decoder.py</c>, which is not the app's, so the throw site is the app frame that
    /// called it. A builtin's type is its bare qualname.
    /// </summary>
    public static ExceptionFixture PythonStdlib(int callLine = 12, string column = "1") => new(
        "python", "json.decoder.JSONDecodeError", $"Expecting value: line 1 column {column} (char 0)",
        "Traceback (most recent call last):\n" +
        $"  File \"/app/orders/payload.py\", line {callLine}, in parse_order\n" +
        "    return json.loads(body)\n" +
        "           ^^^^^^^^^^^^^^^^\n" +
        "  File \"/usr/local/lib/python3.12/json/__init__.py\", line 346, in loads\n" +
        "    return _default_decoder.decode(s)\n" +
        "  File \"/usr/local/lib/python3.12/json/decoder.py\", line 338, in decode\n" +
        "    obj, end = self.raw_decode(s, idx=_w(s, 0).end())\n" +
        "  File \"/usr/local/lib/python3.12/json/decoder.py\", line 356, in raw_decode\n" +
        "    raise JSONDecodeError(\"Expecting value\", s, err.value) from None\n" +
        $"json.decoder.JSONDecodeError: Expecting value: line 1 column {column} (char 0)\n");

    /// <summary>
    /// Node.js. opentelemetry-js <c>Span.recordException</c> (packages/sdk-trace/src/Span.ts): <c>exception.type</c>
    /// is <c>exception.code</c> when set, else <c>exception.name</c>; <c>exception.message</c> is
    /// <c>exception.message</c>; <c>exception.stacktrace</c> is <c>exception.stack</c>, V8's
    /// <c>"Name: message"</c> then <c>"    at fn (path:line:column)"</c> frames, <c>async</c> frames and
    /// non-location lines such as <c>"at async Promise.all (index 0)"</c> included.
    /// </summary>
    public static ExceptionFixture Node(int line = 18, string property = "total", bool otherSite = false)
    {
        var site = otherSite
            ? $"    at applyDiscount (/app/src/orders/discounts.js:{line}:31)\n"
            : $"    at computeTotals (/app/src/orders/totals.js:{line}:27)\n";
        var message = $"Cannot read properties of undefined (reading '{property}')";
        var stack =
            $"TypeError: {message}\n" +
            site +
            "    at OrderService.ship (/app/src/orders/service.js:42:19)\n" +
            "    at async Promise.all (index 0)\n" +
            "    at async OrderRoutes.ship (/app/src/internal/routes/orders.js:12:5)\n" +
            "    at Layer.handle [as handle_request] (/app/node_modules/express/lib/router/layer.js:95:5)\n" +
            "    at process.processTicksAndRejections (node:internal/process/task_queues:95:5)";
        return new("node", "TypeError", message, stack);
    }

    /// <summary>
    /// Node.js, a system error (opentelemetry-js, as above): it has a <c>code</c>, so <c>exception.type</c> is the code,
    /// and every frame is Node's own, so the throw site is the innermost frame.
    /// </summary>
    public static ExceptionFixture NodeSystemError(string address = "10.0.0.5:5432") => new(
        "node", "ECONNREFUSED", $"connect ECONNREFUSED {address}",
        $"Error: connect ECONNREFUSED {address}\n" +
        "    at TCPConnectWrap.afterConnect [as oncomplete] (node:net:1607:16)");

    /// <summary>
    /// Go with <c>trace.WithStackTrace(true)</c>. opentelemetry-go <c>recordingSpan.RecordError</c>
    /// (sdk/trace/span.go): <c>exception.type</c> is <c>typeStr(err)</c>, <c>reflect.Type.String()</c> for a pointer
    /// (<c>*fmt.wrapError</c> for any <c>fmt.Errorf("...: %w")</c>), <c>exception.message</c> is <c>err.Error()</c>,
    /// and <c>exception.stacktrace</c> is <c>recordStackTrace()</c>, <c>runtime.Stack(buf[:2048], false)</c>: the
    /// goroutine header, then a function line and a tab-indented <c>file:line +0xoffset</c> per frame, innermost first,
    /// starting with the SDK's own frames, ending with <c>"created by ... in goroutine N"</c>. The stack is where
    /// <c>RecordError</c> was called, not where the error was made.
    /// </summary>
    public static ExceptionFixture Go(int line = 57, string orderId = "1042", bool otherSite = false)
    {
        var site = otherSite
            ? "example.com/orders/internal/service.(*RefundService).Refund(0xc000126000, {0xa45f08, 0xc0001b0000}, 0x412)\n" +
              $"\t/src/internal/service/refunds.go:{line} +0x1f4\n"
            : "example.com/orders/internal/service.(*OrderService).Ship(0xc000126000, {0xa45f08, 0xc0001b0000}, 0x412)\n" +
              $"\t/src/internal/service/orders.go:{line} +0x1f4\n";
        var stack =
            "goroutine 42 [running]:\n" +
            "go.opentelemetry.io/otel/sdk/trace.recordStackTrace()\n" +
            "\t/go/pkg/mod/go.opentelemetry.io/otel/sdk@v1.32.0/trace/span.go:452 +0x5b\n" +
            "go.opentelemetry.io/otel/sdk/trace.(*recordingSpan).RecordError(0xc0001a2000, {0xa3c1e0, 0xc000118040}, {0xc00009e0f0, 0x1, 0x1})\n" +
            "\t/go/pkg/mod/go.opentelemetry.io/otel/sdk@v1.32.0/trace/span.go:430 +0x2a5\n" +
            site +
            "example.com/orders/internal/api.(*Handler).ship(0xc00011c000, {0xa44d80, 0xc0001c2000}, 0xc0001d4000)\n" +
            "\t/src/internal/api/handler.go:33 +0xd1\n" +
            "net/http.HandlerFunc.ServeHTTP(0xc0001c4000?, {0xa44d80?, 0xc0001c2000?}, 0xc0001d4000?)\n" +
            "\t/usr/local/go/src/net/http/server.go:2220 +0x29\n" +
            "net/http.(*conn).serve(0xc0001b2000, {0xa45f08, 0xc0001a6000})\n" +
            "\t/usr/local/go/src/net/http/server.go:2092 +0x5d0\n" +
            "created by net/http.(*Server).Serve in goroutine 1\n" +
            "\t/usr/local/go/src/net/http/server.go:3360 +0x485\n";
        return new("go", "*fmt.wrapError", $"ship order {orderId}: load: sql: no rows in result set", stack);
    }

    /// <summary>
    /// Go with the default options (opentelemetry-go, as above): no <c>exception.stacktrace</c> at all, and an
    /// <c>errors.New</c> error's type is <c>*errors.errorString</c>, shared by every such error in the program.
    /// </summary>
    public static ExceptionFixture GoNoStack(string message = "payment a1b2c3d4 declined") =>
        new("go", "*errors.errorString", message, null);

    /// <summary>
    /// Go, a recovered runtime panic recorded from the deferred handler (opentelemetry-go, as above, with
    /// <c>WithStackTrace(true)</c>). The deferred function runs on the panicking stack, so the dump shows the SDK, the
    /// handler, <c>panic(...)</c> and then the code that panicked, an inlined frame without an offset included. A
    /// <c>runtime.Error</c> is a named non-pointer type, so <c>typeStr</c> gives <c>runtime.boundsError</c>.
    /// </summary>
    public static ExceptionFixture GoPanic(int line = 44, int index = 5) => new(
        "go", "runtime.boundsError", $"runtime error: index out of range [{index}] with length 3",
        "goroutine 7 [running]:\n" +
        "go.opentelemetry.io/otel/sdk/trace.recordStackTrace()\n" +
        "\t/go/pkg/mod/go.opentelemetry.io/otel/sdk@v1.32.0/trace/span.go:452 +0x5b\n" +
        "go.opentelemetry.io/otel/sdk/trace.(*recordingSpan).RecordError(0xc0001a2000, {0xa3c1e0, 0xc000118040}, {0xc00009e0f0, 0x1, 0x1})\n" +
        "\t/go/pkg/mod/go.opentelemetry.io/otel/sdk@v1.32.0/trace/span.go:430 +0x2a5\n" +
        "example.com/orders/internal/api.(*Handler).recoverPanic.func1()\n" +
        "\t/src/internal/api/recover.go:19 +0x6a\n" +
        "panic({0x9c2e40?, 0xc000016150?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:785 +0x132\n" +
        "example.com/orders/internal/pricing.Discount(...)\n" +
        $"\t/src/internal/pricing/discount.go:{line}\n" +
        "example.com/orders/internal/api.(*Handler).quote(0xc00011c000, {0xa44d80, 0xc0001c2000}, 0xc0001d4000)\n" +
        "\t/src/internal/api/handler.go:71 +0x1c5\n");

    // ---- Go crash dumps written by the runtime to stderr and collected as a log body (TOBS-247) ----
    // Shapes from the Go runtime, release-branch.go1.25: runtime/panic.go fatalpanic -> printpanics (one "panic: "
    // line per active panic, oldest first, later ones tab-indented, " [recovered]" or " [recovered, repanicked]"
    // after a recovered value) -> dopanic_m ("[signal ...]" when a signal raised it, then a blank line, the
    // goroutine header and traceback); runtime/error.go printpanicval and printindented (a string as is, a newline
    // inside it as newline and tab) and preprintpanics in panic.go (an error printed as its Error()); and
    // runtime/traceback.go goroutineheader ("goroutine N [running]:"), printFuncName (runtime.gopanic printed as
    // "panic", shown when it is not the innermost frame) and printcreatedby1 ("created by ... in goroutine N").
    // The panicking frame itself (gopanic, goPanicIndex, panicmem, sigpanic) is runtime code, hidden at the default
    // GOTRACEBACK=single. "exit status 2" is printed by go run, not the runtime.

    /// <summary>
    /// An index out of range in a worker goroutine: <c>runtime/error.go</c> <c>boundsError.Error()</c>, format
    /// <c>"index out of range [%x] with length %y"</c> after <c>"runtime error: "</c>, panicked by the compiler's bounds
    /// check (<c>goPanicIndex</c>). <c>pricing.Discount</c> was inlined into its caller, so its location has no
    /// <c>+0x</c> offset. The same code as <see cref="GoPanic"/>, unrecovered.
    /// </summary>
    public static string GoCrashIndexOutOfRange(int line = 44, int index = 5, bool goRun = false) =>
        $"panic: runtime error: index out of range [{index}] with length 3\n" +
        "\n" +
        "goroutine 34 [running]:\n" +
        "example.com/orders/internal/pricing.Discount(...)\n" +
        $"\t/src/internal/pricing/discount.go:{line}\n" +
        "example.com/orders/internal/worker.(*Repricer).run(0xc0000b6000)\n" +
        "\t/src/internal/worker/repricer.go:58 +0x1c5\n" +
        "created by example.com/orders/internal/worker.Start in goroutine 1\n" +
        "\t/src/internal/worker/worker.go:22 +0x9d\n" +
        (goRun ? "exit status 2\n" : "");

    /// <summary>
    /// A nil pointer dereference: the fault is a SIGSEGV, <c>sigpanic</c> calls <c>panicmem</c>, which panics with
    /// <c>memoryError</c>, <c>errorString("invalid memory address or nil pointer dereference")</c>, printed with the
    /// <c>"runtime error: "</c> prefix; <c>dopanic_m</c> prints the signal line
    /// (<c>"[signal " signame " code=" " addr=" " pc=" "]"</c>) before the traceback. The method was called on a nil
    /// receiver, the <c>0x0</c> first argument.
    /// </summary>
    public static string GoCrashNilDereference(int line = 27, string address = "0x18", string pc = "0x6f2b54") =>
        "panic: runtime error: invalid memory address or nil pointer dereference\n" +
        $"[signal SIGSEGV: segmentation violation code=0x1 addr={address} pc={pc}]\n" +
        "\n" +
        "goroutine 51 [running]:\n" +
        "example.com/orders/internal/store.(*Cache).Get(0x0, {0xc0001a4030, 0x8})\n" +
        $"\t/src/internal/store/cache.go:{line} +0x34\n" +
        "example.com/orders/internal/worker.(*Repricer).run(0xc0000b6000)\n" +
        "\t/src/internal/worker/repricer.go:61 +0x8e\n" +
        "created by example.com/orders/internal/worker.Start in goroutine 1\n" +
        "\t/src/internal/worker/worker.go:22 +0x9d\n";

    /// <summary>
    /// <c>panic(fmt.Sprintf("order %s has no line items", id))</c> on the main goroutine, which has no
    /// <c>"created by"</c> line: <c>printpanicval</c> prints a string as is. <c>importer.Load</c> was inlined.
    /// </summary>
    public static string GoCrashPanicString(int line = 52, string orderId = "1042") =>
        $"panic: order {orderId} has no line items\n" +
        "\n" +
        "goroutine 1 [running]:\n" +
        "example.com/orders/internal/importer.mustParse({0xc000014090, 0x24})\n" +
        $"\t/src/internal/importer/parse.go:{line} +0x1b4\n" +
        "example.com/orders/internal/importer.Load(...)\n" +
        "\t/src/internal/importer/load.go:31\n" +
        "main.main()\n" +
        "\t/src/cmd/importer/main.go:18 +0x45\n" +
        "exit status 2\n";

    /// <summary>
    /// <c>panic(fmt.Errorf("load config %q: %w", path, err))</c>: <c>preprintpanics</c> replaces an <c>error</c> value
    /// with its <c>Error()</c>, so the dump shows the message and nothing of the <c>*fmt.wrapError</c> type.
    /// </summary>
    public static string GoCrashPanicError(int line = 40, string path = "/etc/orders/config.yaml") =>
        $"panic: load config \"{path}\": open {path}: no such file or directory\n" +
        "\n" +
        "goroutine 1 [running]:\n" +
        "example.com/orders/internal/config.MustLoad({0x7a1b2c, 0x17})\n" +
        $"\t/src/internal/config/config.go:{line} +0x1a5\n" +
        "main.main()\n" +
        "\t/src/cmd/orders/main.go:14 +0x2f\n";

    /// <summary>
    /// A chained panic: the worker's deferred handler recovers the index out of range and panics again with it
    /// wrapped. <c>printpanics</c> prints the oldest panic first, marked <c>" [recovered]"</c>, then the new one after
    /// a tab. The handler runs on the panicking stack, so the traceback shows it, then <c>panic(...)</c> (gopanic,
    /// shown because it is not the innermost frame), then the code that panicked first. With
    /// <paramref name="repanicked"/> the handler re-panics with the same value instead, which Go 1.25 prints once as
    /// <c>" [recovered, repanicked]"</c> (<c>preprintpanics</c> marks it, <c>printpanics</c> skips the repeat).
    /// </summary>
    public static string GoCrashChained(bool repanicked = false, int line = 44, string batch = "77") =>
        (repanicked
            ? "panic: runtime error: index out of range [5] with length 3 [recovered, repanicked]\n"
            : "panic: runtime error: index out of range [5] with length 3 [recovered]\n" +
              $"\tpanic: reprice batch {batch}: runtime error: index out of range [5] with length 3\n") +
        "\n" +
        "goroutine 34 [running]:\n" +
        "example.com/orders/internal/worker.(*Repricer).run.func1()\n" +
        "\t/src/internal/worker/repricer.go:49 +0x7c\n" +
        "panic({0x7f2a40?, 0xc000130000?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:783 +0x132\n" +
        "example.com/orders/internal/pricing.Discount(...)\n" +
        $"\t/src/internal/pricing/discount.go:{line}\n" +
        "example.com/orders/internal/worker.(*Repricer).run(0xc0000b6000)\n" +
        "\t/src/internal/worker/repricer.go:58 +0x1c5\n" +
        "created by example.com/orders/internal/worker.Start in goroutine 1\n" +
        "\t/src/internal/worker/worker.go:22 +0x9d\n";

    // ---- Go fatal errors written by the runtime to stderr and collected as a log body (TOBS-248) ----
    // Shapes from the Go runtime, release-branch.go1.25, checked against go1.25.5 linux/amd64 output: runtime/panic.go
    // throw and fatal print "fatal error: " and the message (printindented), then fatalthrow -> dopanic_m prints the
    // "[signal ...]" line, then "\n" + goroutineheader + traceback for the crashing goroutine, or "\nruntime stack:\n"
    // and the system stack's frames when the throw ran there, then tracebackothers (every goroutine, since
    // gotraceback sets all for any fatal error). A throw (throwTypeRuntime) is traced at level 2 whatever GOTRACEBACK
    // says (runtime1.go gotraceback), so its header carries "gp= m= mp=" and its locations " fp= sp= pc="
    // (traceback.go goroutineheader, traceback2), and runtime frames show; a fatal (throwTypeUser) is traced at the
    // GOTRACEBACK level, by default single, which hides runtime frames other than the linkname'd fatal callers.

    /// <summary>
    /// <c>fatal("all goroutines are asleep - deadlock!")</c> from <c>runtime/proc.go</c> <c>checkdead</c>, raised on the
    /// scheduler's system stack, so with no crashing user goroutine: at the default level no runtime stack is printed
    /// and <c>tracebackothers</c> prints every goroutine, the main one first. <c>(*Pipeline).Wait</c> was inlined.
    /// </summary>
    public static string GoFatalDeadlock(int line = 31, bool goRun = false) =>
        "fatal error: all goroutines are asleep - deadlock!\n" +
        "\n" +
        "goroutine 1 [chan receive]:\n" +
        "example.com/orders/internal/importer.(*Pipeline).Wait(...)\n" +
        $"\t/src/internal/importer/pipeline.go:{line}\n" +
        "main.main()\n" +
        "\t/src/cmd/importer/main.go:22 +0xdf\n" +
        "\n" +
        "goroutine 18 [chan send]:\n" +
        "example.com/orders/internal/importer.(*Pipeline).parse(0xc0000a4000, {0xc0000b2000, 0x3, 0x4})\n" +
        "\t/src/internal/importer/pipeline.go:58 +0x9c\n" +
        "created by example.com/orders/internal/importer.(*Pipeline).Start in goroutine 1\n" +
        "\t/src/internal/importer/pipeline.go:24 +0x7a\n" +
        (goRun ? "exit status 2\n" : "");

    /// <summary>
    /// <c>fatal("concurrent map writes")</c> from <c>internal/runtime/maps</c> (linked to <c>runtime.fatal</c>, whose
    /// caller frame <c>internal/runtime/maps.fatal</c> is shown), on the writing goroutine, then the others.
    /// <c>(*Prices).Put</c> was inlined into the worker loop.
    /// </summary>
    public static string GoFatalConcurrentMapWrites(int line = 64, string message = "concurrent map writes") =>
        $"fatal error: {message}\n" +
        "\n" +
        "goroutine 23 [running]:\n" +
        "internal/runtime/maps.fatal({0x8a1f3c?, 0x0?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:1046 +0x18\n" +
        "example.com/orders/internal/cache.(*Prices).Put(...)\n" +
        $"\t/src/internal/cache/prices.go:{line}\n" +
        "example.com/orders/internal/worker.(*Repricer).run(0xc0000b6000)\n" +
        "\t/src/internal/worker/repricer.go:58 +0x1c5\n" +
        "created by example.com/orders/internal/worker.Start in goroutine 1\n" +
        "\t/src/internal/worker/worker.go:22 +0x9d\n" +
        "\n" +
        "goroutine 1 [sync.WaitGroup.Wait]:\n" +
        "sync.runtime_SemacquireWaitGroup(0xc0000100f0?, 0x80?)\n" +
        "\t/usr/local/go/src/runtime/sema.go:114 +0x2e\n" +
        "sync.(*WaitGroup).Wait(0xc000012060)\n" +
        "\t/usr/local/go/src/sync/waitgroup.go:206 +0x85\n" +
        "main.main()\n" +
        "\t/src/cmd/orders/main.go:30 +0x58\n";

    /// <summary>
    /// <c>throw("stack overflow")</c> from <c>runtime/stack.go</c> <c>newstack</c>, which first prints the two
    /// <c>"runtime: "</c> lines; it runs on the system stack (morestack), so <c>"runtime stack:"</c> comes first, then the
    /// overflowing goroutine at level 2, its middle elided (<c>"...N frames elided..."</c>, traceback.go traceback1).
    /// The addresses change from run to run.
    /// </summary>
    public static string GoFatalStackOverflow(int line = 17, string sp = "0xc020161410", string fp = "0xc020161420") =>
        "runtime: goroutine stack exceeds 1000000000-byte limit\n" +
        $"runtime: sp={sp} stack=[0xc020160000, 0xc040160000]\n" +
        "fatal error: stack overflow\n" +
        "\n" +
        "runtime stack:\n" +
        "runtime.throw({0x4a9682?, 0x200000008?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:1094 +0x4d fp=0x7ffd2c1e57f0 sp=0x7ffd2c1e57c0 pc=0x46964d\n" +
        "runtime.newstack()\n" +
        "\t/usr/local/go/src/runtime/stack.go:1159 +0x5cc fp=0x7ffd2c1e5920 sp=0x7ffd2c1e57f0 pc=0x450fcc\n" +
        "runtime.morestack()\n" +
        "\t/usr/local/go/src/runtime/asm_amd64.s:620 +0x7c fp=0x7ffd2c1e5928 sp=0x7ffd2c1e5920 pc=0x46e03c\n" +
        "\n" +
        "goroutine 1 gp=0xc0000021c0 m=0 mp=0x5c3a20 [running]:\n" +
        "example.com/orders/internal/catalog.(*Node).depth(0xc000120000?)\n" +
        $"\t/src/internal/catalog/tree.go:{line} +0x110 fp={fp} sp={sp} pc=0x4a6ff0\n" +
        "example.com/orders/internal/catalog.(*Node).depth(...)\n" +
        $"\t/src/internal/catalog/tree.go:{line + 3}\n" +
        "...1973675 frames elided...\n" +
        "main.main()\n" +
        "\t/src/cmd/orders/main.go:53 +0x95 fp=0xc04015ff50 sp=0xc04015fec0 pc=0x4a70d5\n" +
        "runtime.main()\n" +
        "\t/usr/local/go/src/runtime/proc.go:285 +0x27d fp=0xc04015ffe0 sp=0xc04015ff50 pc=0x43be7d\n" +
        "runtime.goexit({})\n" +
        "\t/usr/local/go/src/runtime/asm_amd64.s:1693 +0x1 fp=0xc04015ffe8 sp=0xc04015ffe0 pc=0x46ff21\n" +
        "\n" +
        "goroutine 2 gp=0xc0000028c0 m=nil [force gc (idle)]:\n" +
        "runtime.gopark(0x0?, 0x0?, 0x0?, 0x0?, 0x0?)\n" +
        "\t/usr/local/go/src/runtime/proc.go:460 +0xce fp=0xc00008dfa8 sp=0xc00008df88 pc=0x46972e\n" +
        "runtime.goexit({})\n" +
        "\t/usr/local/go/src/runtime/asm_amd64.s:1693 +0x1 fp=0xc00008dfe8 sp=0xc00008dfe0 pc=0x46ff21\n" +
        "created by runtime.init.7 in goroutine 1\n" +
        "\t/usr/local/go/src/runtime/proc.go:361 +0x1a\n";

    /// <summary>
    /// <c>throw("out of memory")</c> from <c>runtime/mcache.go</c> <c>allocLarge</c> after <c>mheap.go</c> printed the
    /// <c>"runtime: out of memory: cannot allocate"</c> line, on the allocating goroutine at level 2.
    /// <c>(*Writer).buffer</c> was inlined.
    /// </summary>
    public static string GoFatalOutOfMemory(int line = 88, long bytes = 2147483648) =>
        $"runtime: out of memory: cannot allocate {bytes}-byte block (3833856 in use)\n" +
        "fatal error: out of memory\n" +
        "\n" +
        "goroutine 1 gp=0xc000002380 m=0 mp=0x538b40 [running]:\n" +
        "runtime.throw({0x49f278?, 0x557800?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:1094 +0x48 fp=0xc000196dc0 sp=0xc000196d90 pc=0x46bcc8\n" +
        "runtime.(*mcache).allocLarge(0x47ebcf?, 0x80000000, 0x1)\n" +
        "\t/usr/local/go/src/runtime/mcache.go:238 +0x17c fp=0xc000196e10 sp=0xc000196dc0 pc=0x416bfc\n" +
        "runtime.mallocgcLarge(0x41c3d6?, 0x488760, 0x1)\n" +
        "\t/usr/local/go/src/runtime/malloc.go:1552 +0x79 fp=0xc000196e68 sp=0xc000196e10 pc=0x413ed9\n" +
        "runtime.mallocgc(0x80000000, 0x488760, 0x1)\n" +
        "\t/usr/local/go/src/runtime/malloc.go:1072 +0xcc fp=0xc000196e98 sp=0xc000196e68 pc=0x46a96c\n" +
        "runtime.makeslice(0x538b40?, 0xc00018c000?, 0xc00005e700?)\n" +
        "\t/usr/local/go/src/runtime/slice.go:116 +0x49 fp=0xc000196ec0 sp=0xc000196e98 pc=0x46d069\n" +
        "example.com/orders/internal/export.(*Writer).buffer(...)\n" +
        $"\t/src/internal/export/writer.go:{line}\n" +
        "main.main()\n" +
        "\t/src/cmd/orders/main.go:57 +0x11c fp=0xc000196f50 sp=0xc000196ec0 pc=0x47f1fc\n" +
        "runtime.main()\n" +
        "\t/usr/local/go/src/runtime/proc.go:285 +0x29d fp=0xc000196fe0 sp=0xc000196f50 pc=0x43c77d\n" +
        "runtime.goexit({})\n" +
        "\t/usr/local/go/src/runtime/asm_amd64.s:1693 +0x1 fp=0xc000196fe8 sp=0xc000196fe0 pc=0x471f01\n";

    /// <summary>
    /// <c>sync.fatal("sync: unlock of unlocked mutex")</c> (<c>internal/sync/mutex.go</c>, linked to
    /// <c>runtime.fatal</c>), on the main goroutine at the default level.
    /// </summary>
    public static string GoFatalUnlockOfUnlockedMutex(int line = 36) =>
        "fatal error: sync: unlock of unlocked mutex\n" +
        "\n" +
        "goroutine 1 [running]:\n" +
        "internal/sync.fatal({0x4bd3df?, 0x4a9d80?})\n" +
        "\t/usr/local/go/src/runtime/panic.go:1056 +0x18\n" +
        "internal/sync.(*Mutex).unlockSlow(0xc00010c060, 0xffffffff)\n" +
        "\t/usr/local/go/src/internal/sync/mutex.go:204 +0x35\n" +
        "internal/sync.(*Mutex).Unlock(...)\n" +
        "\t/usr/local/go/src/internal/sync/mutex.go:198\n" +
        "sync.(*Mutex).Unlock(...)\n" +
        "\t/usr/local/go/src/sync/mutex.go:65\n" +
        "example.com/orders/internal/ledger.(*Book).Close(0xc000014090)\n" +
        $"\t/src/internal/ledger/book.go:{line} +0x2e\n" +
        "main.main()\n" +
        "\t/src/cmd/orders/main.go:55 +0xb2\n";

    /// <summary>An application's own error log that mentions a panic in prose: not a runtime crash dump.</summary>
    public const string GoPanicProse = "worker 3 recovered from panic: order 1042 has no line items, restarting";
}
