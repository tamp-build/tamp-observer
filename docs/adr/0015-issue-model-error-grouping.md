# ADR 0015: Issue model (error grouping, fingerprinting, resolved/regressed state machine)

* Status: Proposed
* Date: 2026-10-02
* Deciders: scott
* Tracking: TOBS-16

## Context and Problem Statement

The pipeline now stores spans and logs stamped with Project / Service / Environment / Version (ADR
0004/0007). But a stream of individual error occurrences is a log pile, not an error monitor. The core
product value (architecture doc, "App feature inventory") is the **Issue**: collapse the N occurrences
of the same bug into one record with a count, first/last-seen, the affected versions, and a status, and
make "resolved in version N, regressed in N+2" computable.

This ADR decides what an Issue is, how occurrences are grouped (fingerprinting), where it is computed,
and the status state machine.

## Decision Drivers

* **Grouping must be stable and language-agnostic.** The same bug across many occurrences and languages
  must land on one Issue; the fingerprint works on OTLP data regardless of source (ADR 0009).
* **Resolved/regressed must be computable, not guessed.** The server-assigned monotonic Version sequence
  (ADR 0008) is the ordering that makes "regressed in a later version" decidable.
* **Compute where the domain logic already lives.** The evaluator already resolves entities and sees
  every admitted event; the Issue projection belongs there, not in a separate service.
* **Human status is authoritative; recurrence is observed.** Resolve/Ignore are human acts; Regressed is
  derived from new occurrences, never set by hand.

## Decision

### 1. The Issue entity

An `Issue` is a per-(Project, Service) document keyed by a fingerprint:

* identity: `ProjectId`, `ServiceId`, `Fingerprint` (unique together);
* grouping display: `Title`, `ErrorType`;
* lifecycle: `Status` (`Unresolved` / `Resolved` / `Ignored` / `Regressed`);
* counts/time: `Count`, `FirstSeenAtUtc`, `LastSeenAtUtc`;
* version axis (ADR 0008): `FirstSeenVersionSequence`, `LastSeenVersionSequence`,
  `ResolvedInVersionSequence?`, and the set of `AffectedVersionSequences`.

### 2. Error signals

An Issue occurrence is derived from admitted telemetry that denotes an error:

* a span with `StatusCode == 2` (ERROR), or
* a log record with `SeverityNumber >= 17` (ERROR and above).

Both may carry exception detail in attributes (`exception.type`, `exception.message`), per ADR 0009's
attribute-carried exception richness. A span may instead carry it in an OTel `exception` event; section 6
folds that form into the attribute form on admit.

### 3. Fingerprint

The fingerprint is a stable hash over `ServiceId` plus a **grouping key**, chosen in priority order:

1. `exception.type` (plus a normalized message / top frame when present, section 8), spelled one way per
   section 7, else
2. on a span, an `error.type` that names an exception type (section 7), else
3. the span `Name` + status message, or the log's normalized body (unless the body is a Go runtime crash dump,
   which is read as a Go exception, section 8).

It is deterministic and language-agnostic (works on OTLP attributes, not per-language SDK internals).

### 4. Projection on admit (upsert by natural key)

The evaluator, after promoting telemetry, projects error signals into Issues in the same admit pass:
resolve-or-create by `(ProjectId, ServiceId, Fingerprint)`, then

* **new:** `Status = Unresolved`, `Count = 1`, first/last-seen set, `FirstSeenVersionSequence` set;
* **existing:** increment `Count`, update `LastSeen*`, union the version into `AffectedVersionSequences`;
* **regression:** if `Status == Resolved` and the occurrence's version sequence `> ResolvedInVersionSequence`,
  flip to `Regressed`.

Occurrences are aggregated within a single event (one Issue incremented once per distinct fingerprint per
admit) before the write, mirroring the entity resolver (ADR 0004).

### 5. Status transitions

`Unresolved -> Resolved` / `Ignored` are human actions (recorded with the resolving version, which sets
`ResolvedInVersionSequence`). `Resolved -> Regressed` is observed (section 4). `Regressed` is treated as
active (like Unresolved) for alerting.

### 6. Exceptions recorded as span events (TOBS-91)

The OTel convention records an exception on a span as a span **event** named `exception` carrying
`exception.type`, `exception.message` and `exception.stacktrace` (`Activity.AddException` in .NET, every
SDK's `recordException`, the tamp .NET connector). The evaluator reads span events far enough to find
these, and on admit, before fingerprinting or storage, **promotes** one into the span's own attributes:

* **Attributes win.** If the span already carries any of the three `exception.*` attributes, nothing is
  promoted. Senders that set the attributes today see no change, and an event's stack is never stitched
  onto a different exception's type.
* **The last `exception` event is promoted.** SDKs append the event when the exception is recorded, so
  the list is in recording order, and when a span records several (a handled exception, then the one
  that ended the request) the last is usually the one that escaped and set the Error status. List order
  is used rather than event timestamps, which a caller may set explicitly. An event naming neither a type
  nor a message (OTel requires one) is skipped.
* **Only the three keys are copied**, into the stored span's attributes. Other span events are still not
  stored.

Promoting at admit, rather than teaching each read path about events, keeps every storage tier in parity
with no read-path or schema change: the event form and the attribute form of the same exception get the
same fingerprint and the same Issue, and the latest-exception read, the stack-trace panel's symbolication
and the per-release stack set (Postgres, DuckDB and ClickHouse alike) read the promoted attributes as they
already read the attribute form.

`error.type` is not promoted into `exception.type`: it names a class of error that is often not an
exception type (an HTTP status code such as `500`, or `timeout`). Section 7 reads it for grouping only,
and only when it is an exception type.

### 7. One spelling per exception type, and `error.type` (TOBS-114)

The fingerprint hashes the type's name, so every spelling of one exception class must reduce to the same
string, or one exception shows as several Issues. Senders disagree:

* the tamp connector states the full name, a generic by its open definition (`App.Failure`1`);
* `Type.FullName` of a closed generic embeds assembly-qualified arguments, versions included
  (`App.Failure`1[[System.String, System.Private.CoreLib, Version=...]]`), and `Type.ToString()` the
  argument names (`App.Failure`1[System.String]`);
* the OTel .NET log exporter writes `exception.type` as the short `Type.Name` (`InvalidOperationException`),
  with the full name only at the head of `exception.stacktrace` (`Exception.ToString()`);
* frameworks that fail a span without recording an exception (a Blazor Server circuit's event span) state
  the full name in OTel `error.type` instead.

So, for spans and logs alike, the grouping name of an `exception.type` is its **open generic** form (a
closed generic's bracketed arguments removed), and a **short name** (no namespace) takes the full name
from the head of `exception.stacktrace` when that line names a namespaced type whose own name is exactly
the short name; any other stack (JavaScript, Python, a custom `ToString`) leaves the value as sent. A span
with no `exception.type` falls back to `error.type` when, in open generic form, it is a **namespaced type
name**: identifier segments joined by `.` (at least one), optional enclosing types joined by `+`, the type
itself starting with an upper-case letter, generic arity allowed, no spaces. HTTP status codes, `_OTHER`
and lower-case keywords (`timeout`, `name_resolution_error`) never qualify, and keep the name-and-status
key. The grouping name is also the Issue's `ErrorType` and title for a new Issue. The stored span and log
attributes are not rewritten.

Logs do not read `error.type`. The rule lives in one place (`IssueGrouping` over the shared
`ExceptionTypeName`), used for both the fingerprint stamped on an occurrence and the Issue it projects into.

Applying this regroups some existing Issues once, each into a new Issue under the full (open generic)
type name, while the old Issue keeps its history and stops receiving occurrences: error logs keyed by a
short .NET type name from the OTel log exporter, spans and logs keyed by a closed generic name from a
non-connector sender, and error spans with a qualifying `error.type` and no `exception.type`, which were
keyed by span name and status message. Types the connector states, and non-.NET short names, are unchanged.

### 8. Throw site and message for Java, Python, Node.js and Go (TOBS-243)

The type alone is too coarse outside .NET: a Node service throws `TypeError` from a hundred places, every Go
`errors.New` error is `*errors.errorString`, and a Python `KeyError` says nothing about where. So a typed
exception whose `exception.stacktrace` is one of these languages' also groups by its **throw site**, and a Go
error by its message:

* **Parsing** (`ExceptionStack`, shared with the stack-trace panel so both see the same frames) recognizes each
  SDK's format: Java `Throwable.printStackTrace()` (`"\tat pkg.Class.method(File.java:42)"`, `Caused by:`,
  `Suppressed:`, `... N more`), Python `traceback.format_exception()` (most recent call last, chained blocks
  after "During handling of the above exception" or "The above exception was the direct cause"), Node.js
  `err.stack` (V8 frames over local paths) and a Go goroutine dump (function line, then `\tfile.go:line +0x..`).
* **The recorded exception's own frames** are the ones read: Java's before the first `Caused by:`, Python's last
  block, Go's first goroutine below its last `panic(...)` frame, so a recovered panic is sited where it panicked.
* **In-app** excludes each language's standard library and dependencies: `java.*`, `jdk.*`, JDK modules and
  common framework packages; `site-packages`, `dist-packages`, `lib/pythonX` and `<frozen ...>`;
  `node_modules` and `node:` internals; Go's standard library packages, the module cache (`/pkg/mod/`,
  `module@vX`) and `vendor/`, which also drops the SDK's own `recordStackTrace` frames.
* **The site** is the innermost in-app frame, else the innermost frame, **without its line**: the function for
  Java (lambda and anonymous class numbers normalized) and Go (closure numbers normalized), file name and
  function for Python and Node. The key is `type|frame:site`, and a new Issue is titled `type in function`.
* **Go errors** (a type with a leading `*` or a `/`, which `typeStr` writes and no other language does) add
  `|message:` and the message normalized as a log body is, and are titled by the message's first line, because
  the type rarely names the error and one recording site often records every error a service returns. With the
  SDK default of no stack, a Go error groups by type and message alone.
* **Java type names** (TOBS-245) are keyed in canonical form: the SDK writes a span's `exception.type` with
  `getCanonicalName()` (`Outer.Inner`), while the Log4j and Logback appenders through v2.20.0 wrote
  `getName()` (`Outer$Inner`) unless the builder took `setException`, so a `$` joining a member class becomes
  `.` in the key, and an anonymous or local class number (`Outer$1`, `Outer$1Local`) becomes `#`, as a Java
  site's does. Such a class has no canonical name, so the SDK sets no `exception.type` at all; a Java stack's
  first line (`Throwable.toString()`, which uses `getName()`) still names it, and that name types the
  exception instead of the span-name or log-body fallback. The Issue's type and title keep the name as
  recorded. Frames need nothing: `StackTraceElement` always gives the binary name.
* **Go crash dumps** (TOBS-247). An unrecovered Go panic is written by the runtime to stderr, and a log
  collected from there has the dump as its body and no `exception.*` attribute. An error log with none of the
  three attributes whose body is the whole shape the runtime prints (`runtime/panic.go` `printpanics` and
  `dopanic_m`, `runtime/error.go` `printpanicval`, `runtime/traceback.go`) is keyed as a Go exception: one
  `panic: value` line per active panic, oldest first and later ones tab-indented, with ` [recovered]` or (Go
  1.25) ` [recovered, repanicked]`; an optional `[signal ...]` line; then a blank line and the panicking
  goroutine's header and frames, unless `GOTRACEBACK=none`; and an optional `exit status N` from `go run`. It
  must start with `panic: ` and have more than that one line, so an application log that says "panic:" in prose,
  or a lone `panic: ...` line, keeps its body key; a multi-line value from before Go 1.23, which did not indent
  its later lines, does not qualify either. The **oldest panic is the root cause** (later ones were raised while
  it unwound) and gives the type and message, and the stack is the panicking goroutine's block, sited as above
  below its last `panic(...)` frame, which is where that oldest panic was raised. The runtime prints an `error`
  as its `Error()` and a `Stringer` as its `String()`, so the value's type is gone: a `runtime.Error` is named by
  its message, with the type the SDK's `typeStr` records when the same panic is recovered (`runtime.boundsError`
  for index, slice and conversion bounds, `runtime.errorString` for every other `runtime error: `, nil
  dereference and divide by zero included, `*runtime.TypeAssertionError` for `interface conversion: `,
  `runtime.plainError` for the runtime's unprefixed messages such as `assignment to entry in nil map`), so a
  crash and a recovered panic at one site share an Issue; any other value, `panic(string)` and `panic(err)`
  alike, is of type `panic` and, like a Go error, also groups by its normalized message and is titled by it.
  A frame location's `+0x` offset is never part of the key, and neither is a block elided as
  `...N frames elided...` (TOBS-248).
* **Go fatal errors** (TOBS-248). The runtime's unrecoverable failures are not panics: `throw` (the runtime's
  own) and `fatal` (ones user code causes) in `runtime/panic.go` print `fatal error: ` and the message
  (`printindented`, so a newline in it is followed by a tab), then `fatalthrow` prints through the same
  `dopanic_m`: the optional `[signal ...]` line, then a blank line and the crashing goroutine, or, when the throw
  ran on the system stack, `runtime stack:` and its frames first, then every other goroutine. Some throws print
  `runtime: ` diagnostic lines just before (`stack.go` `newstack` before a stack overflow, `mheap.go` before an
  out of memory), which belong to the shape. A body that is that shape from its first line, with more than the one
  `fatal error:` line (a stack, a signal line or an `exit status`), is keyed as a Go exception the same way; its
  stack is the first goroutine's block (the crashing one, or for a deadlock, which has none, the main goroutine),
  else the runtime stack. A throw is always traced as at `GOTRACEBACK=system` (`runtime1.go` `gotraceback`), so its
  header carries `gp= m= mp=` and its locations ` fp= sp= pc=`, addresses that change from run to run and are
  dropped. A fatal error's value is a constant string, so its **type is its message class**, a stable name that is
  part of the fingerprint and is never renamed, and it groups by type and site alone:

  | Type | Messages (Go source, release-branch.go1.25) |
  |---|---|
  | `fatal error: deadlock` | `all goroutines are asleep - deadlock!`, `no goroutines (main called runtime.Goexit) - deadlock!` (`proc.go` `checkdead`) |
  | `fatal error: concurrent map access` | every `concurrent map ...` (writes; read and map write; iteration and map write; clone and map write) and `small map with no empty slot (concurrent map writes?)` (`internal/runtime/maps`, before Go 1.24 `runtime/map*.go`) |
  | `fatal error: out of memory` | `out of memory`, `runtime: out of memory`, `runtime: cannot allocate memory`, every `out of memory allocating ...` (`mcache.go`, `arena.go`, `mem_*.go`, `malloc.go`, `mheap.go`, `mprof.go`) |
  | `fatal error: stack overflow` | `stack overflow` (`stack.go` `newstack`) |
  | `fatal error: unexpected signal` | `unexpected signal during runtime execution` (`signal_unix.go`, `signal_windows.go`) |
  | `fatal error: unlock of unlocked mutex` | `sync: unlock of unlocked mutex`, `sync: RUnlock of unlocked RWMutex`, `sync: Unlock of unlocked RWMutex` (`internal/sync/mutex.go`, `sync/rwmutex.go`) |
  | `fatal error` | any other message; groups by its normalized message too and is titled by it, as `panic` does |

  A classified Issue is titled `type in function`, for example `fatal error: concurrent map access in
  cache.(*Prices).Put`.
* **The Issue detail of a crash dump** (TOBS-248). The stack-trace panel reads the latest occurrence's
  `exception.*` attributes, which a crash dump has none of. When none of the three was recorded and the
  occurrence is a log whose body is a crash dump, the detail's type, message and stack are read from the body
  exactly as grouping reads them (`ExceptionDetail.Of`, applied by every storage tier): the stack is the crashing
  goroutine's block with the frame addresses dropped. Nothing is stored; the API contract is unchanged.
* **`GOTRACEBACK=system` stacks** (TOBS-248). The stack parser also accepts the `gp= m= mp=` goroutine header and
  the ` fp= sp= pc=` location suffix, reading the same frames as the default form, so a stack recorded by
  `runtime.Stack` in a program run at that level is sited, and split into goroutines, like any other. Every
  existing fingerprint test, the pinned literals included, is unchanged; only Issues keyed from such a stack
  before, which read just its inlined frames, regroup once, as in section 7.

**.NET and browser exceptions keep grouping by type alone**, and their fingerprints are unchanged byte for
byte: a .NET stack is never given a site (splitting every existing .NET Issue is not acceptable), and a
browser stack's frames are minified, so their names and file hashes change with every release. A stack with
no frames keeps the type-only key too. Existing Issues of the four languages regroup once, as in section 7.

Known gaps: the stack is where Go's `RecordError` was called, not where the error was made; a truncated stack
(Go's 2048-byte buffer, a Java attribute length limit) is sited from whatever frames survive. Existing Java
Issues keyed by a `$` name regroup once, as in section 7. A Go crash dump is only read when it is the whole log
body from its first line: a collector that splits it into one record per line, or prefixes it with other output,
leaves each record keyed by its body. A fatal error the runtime prints after other diagnostics that do not start
with `runtime: ` (a Windows exception record, a bad pointer's object dump) is not read either, and a fatal error
with no traceback (`GOTRACEBACK=none` and not under `go run`) is one line and keeps its body key, as a lone
`panic:` line does. Existing Issues keyed by a crash dump's body regroup once, as in section 7.

## Consequences

### Positive

* Occurrences collapse into actionable Issues with counts, timing, and affected versions.
* Resolved/regressed is decidable from the Version sequence, not heuristics.
* No new service: the projection rides the existing admit pass and the capability store.

### Negative / accepted costs

* **Fingerprint quality is iterative.** The first grouping key is coarse; symbolication and stack-frame
  normalization (separate work) will refine it. Accepted: a coarse-but-stable fingerprint beats no Issue.
* **Projection adds work to the hot admit path.** Bounded: one upsert per distinct fingerprint per event,
  cached in-event like entity resolution.

### Neutral / future-facing

* Span `exception` events are read and promoted into attributes on admit (section 6). They are a
  fallback behind span attributes, not a preferred source: both forms fingerprint identically, so the
  order only decides which wins when a span carries both.
* Symbolication / source maps, alerting on new/regressed Issues, and the Issue UI are their own items.

## Links

* Version sequence that makes resolved/regressed computable: ADR 0008 (TOBS-8).
* Attribute-carried exception richness and the OTLP boundary: ADR 0009 (TOBS-9).
* Where the projection runs (the evaluator admit path): ADR 0004 (TOBS-4).
* Stored telemetry the signals come from: ADR 0004 / `IngestedSpan` / `IngestedLog`.
* Originating design note: `docs/holdfast-architecture.md`, "App feature inventory" (Issue model).
