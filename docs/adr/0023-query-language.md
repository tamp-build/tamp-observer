# ADR 0023: One filter language across issues, logs, spans and sessions, grown from the issue search grammar

* Status: Proposed
* Date: 2026-12-09
* Deciders: scott
* Tracking: TOBS-37

## Context and Problem Statement

The architecture note lists search as a core feature: "a filter language/UI over the event streams (Area,
Environment, Version, attributes feed it). Without good search nobody finds the session worth replaying"
(`docs/holdfast-architecture.md`, App feature inventory). Today there are three search surfaces, and they do not
agree with each other:

* **Issues** have a real grammar. `IssueQueryParser` (`src/Tamp.Observer.Api/IssueQuery.cs`) accepts
  `is:`, `service:`, `version:`, `area:`, `id:`, bare `ISS-1042` and free text, with comma lists OR-ing inside
  a key and keys AND-ing together. Its doc comment says it is "deliberately NOT the cross-signal search language
  (TOBS-37)". A malformed term is refused with a 400 naming it, never half-applied (`Program.cs`, the
  `ListIssues` endpoint), and a name that matches nothing yields an empty constraint so the list is honestly
  empty (`IssueFilter.MatchesNothing`, `src/Tamp.Observer.Storage.Abstractions/IssueFilter.cs`). The frontend
  only edits query strings with the same tokenizing rules and leaves the grammar to the server
  (`frontend/src/lib/issueQuery.ts`).
* **Logs** take a `q` parameter too, but there it is a plain case-insensitive body substring (`LogQuery.Search`,
  `src/Tamp.Observer.Storage.Abstractions/IObservabilityStore.cs`), and every other narrowing (service,
  category, minimum severity, environment, version, trace, session) is its own query-string parameter
  (`Program.cs`, the `ProjectLogs` endpoint). The same name, `q`, means two different things.
* **Sessions** have no query text at all: `IReplaySessionStore.ListAsync(projectId, limit, filter)`
  (`src/Tamp.Observer.Storage.Abstractions/IReplayStore.cs`) behind `ListReplaySessions`, where `filter` is a
  `ReplaySessionFilter` carrying only the global environment, version and service labels (TOBS-141, TOBS-161).
* **Spans** have no search; they are reached only through aggregates (`SpanQuery` is project, window and one
  optional service) and by trace id.

Global filters (environment, time window, version) live in the URL, outside any query text
(`frontend/src/lib/stores/filters.svelte.ts`).

Two decisions already constrain the answer. ADR 0006 says reads are intent, not SQL, with "no shared query string
and no generic cross-engine query builder; there are small per-provider translators". ADR 0021 says indicator
`source` filters are "deliberately a small structured form that a later query language can generate, not a
second syntax". And dashboards (ADR 0022) need a way to express what a raw-chart panel shows.

The question: is the issue grammar the seed of one cross-signal language, and if so, what is its grammar, how
does it reach three storage engines safely, what stops it from being expensive, and how do dashboards and
indicators reuse it?

## Decision Drivers

* **One syntax for users.** Someone who learned `service:api version:1.8.2` on the Issues page should be able
  to type the same thing on Logs, Sessions and a dashboard panel.
* **ADR 0006 holds.** No SQL from users, no single query string shared across engines. The language must
  compile to intent that each provider translates.
* **Safe by construction.** Every user value is a bound parameter; field names come from a closed allowlist;
  nothing user-typed is ever spliced into SQL text.
* **Cheap on the floor.** The Postgres tier has no full-text or trigram index on telemetry (the Marten indexes
  in `src/Tamp.Observer.Storage.Postgres/ObserverStoreConfiguration.cs` are service, version, trace and time),
  so unbounded substring search over raw logs is a sequential scan. Limits are part of the language, not an
  afterthought.
* **Identical answers across tiers.** The parity suites (`tests/Tamp.Observer.Storage.ClickHouse.Tests/RollupParityTests.cs`,
  `IssueReadParityTests.cs`, and the DuckDB parity tests) already hold reads to the same answer on every tier; a
  query must not mean different things on different engines.
* **Existing links keep working.** Release pages build `version:... service:...` links
  (`releaseQuery` in `frontend/src/lib/issueQuery.ts`); saved URLs and muscle memory must survive.

## Considered Options

1. **Grow the issue grammar into a cross-signal filter language**, parsed once into a typed tree that each tier
   translates.
2. **Adopt an existing language**: Lucene/KQL-style query strings, LogQL or PromQL, or SQL passthrough.
3. **No text language**: structured filter chips only, stored as JSON.
4. **Per-signal grammars**: keep the issue grammar for issues and design separate ones for logs and sessions.

### Option 1: grow the issue grammar

* Good: users already know it; the hard rules (refuse rather than half-apply, empty means empty, unknown prefixes
  are text so error messages never need escaping) are proven in code and tests (`IssueQueryTests.cs`,
  `IssueQueryApiTests.cs`, `IssueQueryIntegrationTests.cs`).
* Good: `field:value` with comma OR is the shape every modern observability search box uses, so it needs little
  teaching.
* Bad: we own a parser, a printer, a binder and three translators. That is the ADR 0006 cost, accepted there.
* Bad: a few additions (negation with a leading `-`, `OR`, parentheses) change the meaning of strings that are
  free text today. See Compatibility below.

### Option 2: an existing language

* Lucene/KQL query strings are close to option 1 syntactically, but bring semantics we would then have to
  reproduce exactly (analyzers, fuzzy and proximity operators) on engines that have none of them. We would
  implement a subset and call it by a name that promises more.
* LogQL and PromQL are pipeline languages bound to one signal each (logs, metrics); neither covers issues or
  sessions, and both put aggregation in the text, which is what ADR 0006 keeps out of a shared string.
* SQL passthrough violates ADR 0006 outright, cannot be made tier-identical, and is an injection and
  cost-control problem that no amount of review closes in an accredited setting.

### Option 3: chips only

* Good: nothing to parse; impossible to type an invalid query.
* Bad: slow for experts, impossible to paste into a ticket or chat, and it throws away the grammar that already
  exists. Chips are a fine editor for the language; they are not a replacement for it.

### Option 4: per-signal grammars

* Bad: exactly the drift that exists now (`q` meaning two things), multiplied. Rejected.

## Decision Outcome

Recommended option: **1, grow the issue grammar into one cross-signal filter language.** This is a proposal for
the decider; nothing below is built, and the grammar details are expected to move during a spike.

### 1. It is a filter language, not a query language

The text says **which events**. It does not say how to aggregate, group or chart them. Aggregation stays a
structured choice made by the surface that runs the query: a list page (newest first, bounded), an indicator
(ADR 0021 `source` aggregation) or a dashboard panel (ADR 0022). This keeps every read an ADR 0006 intent of the
shape "filter + fixed operation", and keeps the language small enough to translate identically on three engines.
Pipelines (`| count by service`) are explicitly out of scope; see Follow-ups.

### 2. Grammar

A strict superset of today's issue grammar:

```
query     := or-expr?
or-expr   := and-expr ( 'OR' and-expr )*
and-expr  := unary ( 'AND'? unary )*             (juxtaposition is AND, as today)
unary     := ( '-' | 'NOT' ) unary | atom
atom      := '(' or-expr ')' | term
term      := field op values | short-id | text
field     := known-key | '@' attribute-key          (known keys are per signal, case-insensitive)
op        := ':' | ':>' | ':>=' | ':<' | ':<='
values    := value ( ',' value )*                   (OR within a field, as today)
value     := bare-word | '"' quoted '"' | range | 'now' ( '-' duration )? | iso-8601
range     := scalar '..' scalar                     (inclusive lower, exclusive upper)
bare-word := may end in '*' for a prefix match; a leading '*' is refused
quoted    := any text; '\"' and '\\' are the only escapes
short-id  := 'ISS-' number                          (as today)
text      := any token that is not a term           (as today)
duration  := number ( 'ms' | 's' | 'm' | 'h' | 'd' )
```

Rules carried over unchanged from `IssueQueryParser`:

* A token whose prefix is not a known key and does not start with `@` is **free text**, so `57014: canceling`
  and URLs never need escaping.
* A token that **starts** with a quote is text, so `"is:open"` searches for that literal.
* Values within one field OR together; terms AND together.
* A term that cannot be understood (an unknown status, an operator a field does not support, a key with no value)
  is an **error that refuses the whole query** with a message naming it. Nothing is silently dropped.
* A name that resolves to nothing (`service:nope`) is an **empty constraint**, so the result is honestly empty.

Additions, all opt-in by syntax:

| Addition | Example | Notes |
| --- | --- | --- |
| Negation | `-service:api`, `NOT is:resolved`, `-"health check"` | Applies to any term or group |
| Explicit OR and groups | `(service:api OR service:web) level:>=warn` | `AND`, `OR`, `NOT` are operators only in upper case; lower case stays text |
| Comparisons | `duration:>500ms`, `events:>=100` | Numeric and duration fields only |
| Ranges | `duration:100ms..2s` | Inclusive lower, exclusive upper, matching `TimeWindow` |
| Prefix match | `service:orders-*`, `@http.route:/api/*` | Trailing `*` only; leading wildcards are refused (cost) |
| Attributes | `@http.route:/checkout`, `@outcome:won,lost` | Any OTLP attribute key; equality, prefix and existence (`@key:*`) |
| Escapes | `"say \"hi\""` | Today quotes cannot be escaped (`queryTerm` drops them); this closes that gap |

### 3. Time

The **time window is not part of the text**. It stays a separate, always-required parameter (`[start, end)` in
Unix nanoseconds, `TimeWindow` in `IObservabilityStore.cs`), set by the global window picker or the dashboard
range. A query can only **narrow** inside the window, never widen it. That keeps cost bounded (see section 6)
and keeps the time picker the one place time is chosen.

Time-valued fields (`first_seen`, `last_seen` on issues, `started` on sessions) accept comparisons against
absolute ISO-8601 instants or `now-<duration>`: `first_seen:>now-24h` is "new in the last day".

### 4. Fields per signal

The binder knows, for each signal, a closed set of fields with a type (name, enum, number, duration, instant,
id, text). Anything else is refused for that signal.

| Field | Issues | Logs | Spans | Sessions | Metrics | Resolves to |
| --- | :-: | :-: | :-: | :-: | :-: | --- |
| `service:` | yes | yes | yes | (1) | yes | Service ids, exact name first, else substring (`IssueQueryResolver.ServicesNamed`) |
| `env:` | (2) | yes | yes | (1) | yes | Environment ids by name |
| `version:` | yes | yes | yes | (1) | yes | Version refs; per-Service sequences for issues (ADR 0008) |
| `area:` | yes | yes | yes | (1) | yes | Issues: triage tag or namespace (TOBS-72). Raw signals: `service.namespace` only |
| `is:` | yes | | | | | Status words, as today |
| `id:`, `ISS-n` | yes | | | | | Issue short number (TOBS-65) |
| `issue:` | | yes | yes | yes | | `ISS-n` or fingerprint, matched on the event's stored `Fingerprint` |
| `type:` | yes | | | | | `Issue.ErrorType` |
| `assignee:` | yes | | | | | `IssueTriage.AssigneeEmail` |
| `first_seen:`, `last_seen:` | yes | | | | | Instants |
| `events:` | yes | | | yes | | `Issue.Count`, `ReplaySession.EventCount` |
| `level:` | | yes | | | | OTLP severity ranges (`trace`..`fatal`); `level:>=warn` replaces `minSeverity` |
| `category:` | | yes | | | | `attributes["log.category"]`, as `LogQuery.Category` today |
| `name:` | | | yes | | yes | Span name (operation) or metric name |
| `kind:` | | | yes | | | Span kind (server, client, internal, producer, consumer) |
| `status:` | | | yes | | | `ok`, `error`, `unset` (OTLP status code) |
| `duration:` | | | yes | yes | | Span `DurationNano`; session last-event minus start |
| `trace:` | | yes | yes | | | Trace id |
| `session:` | | yes | yes | yes | | `attributes["tamp.session.id"]` or `ReplaySession.SessionId` |
| `url:`, `ua:` | | | | yes | | `ReplaySession.StartUrl`, `UserAgent` |
| `errors:` | | | | yes | | Distinct issues hit (`GetSessionIssueCountsAsync`) |
| `@key:` | | yes | yes | yes | yes | The event's attribute map |
| free text | title, error type, fingerprint prefix (as today) | body | span name, status message | start URL | metric name | |

(1) Sessions carry no service, environment or version today (`ReplaySession` has project, URL, user agent,
times, counts and attributes); these fields become available only if the session front door (ADR 0009) starts
stamping them. Until then they are refused for sessions, not ignored.
(2) An Issue has no environment of its own; environment for issues goes through occurrences
(`GetIssueEnvironmentCountsAsync`) and is a later addition.

Identity-bearing attributes follow ADR 0013 section 4: a user or segment field is only offered when the
environment's identity mode is not off, so the language never becomes a way around the capture policy.

### 5. Compilation: parse, bind, translate

```
text --parse--> syntax tree --bind (per signal, catalog)--> resolved filter --translate (per tier)--> parameterized query
```

* **Parse** is pure and shared: the grammar above, producing a syntax tree plus errors. It moves out of the API
  assembly (`IssueQuery.cs` today) into a library both the API and the evaluator reference, because indicator
  materialisation (ADR 0021 section 4) runs in the evaluator. The frontend does not get a second parser: a small
  `POST /projects/{id}/query/parse` endpoint returns the tree, errors with positions and the known fields, which
  is enough for highlighting, chips and autocomplete. `issueQuery.ts` keeps its tokenizer for menu edits only.
* **Bind** is the generalisation of `IssueQueryResolver`: it checks every field against the signal's allowlist
  and type, resolves names to entity ids against the project catalog (services, environments, versions, areas),
  turns `ISS-n` into fingerprints for raw signals, and produces a **resolved filter**: a typed predicate tree
  whose leaves are `(field, operator, constant)` with ids instead of names. `IssueFilter` is the first,
  flat instance of this shape and stays as the issue store's input until the issue store takes the tree.
* **Translate** happens inside each `IObservabilityStore` provider (and `IIssueStore`, `IReplaySessionStore`),
  exactly as ADR 0006 prescribes. The project predicate is always added by the translator from the route's
  project id; there is no `project:` field.

How each tier stays injection-free:

| Tier | Values | Field names and attribute keys | Text and prefix match |
| --- | --- | --- | --- |
| Postgres / Marten | LINQ over captured locals, as `MartenIssueStore.QueryAsync` and `MartenObservabilityStore.GetLogsAsync` do today | Known fields map to fixed member expressions. An attribute key goes through `Attributes[key]` with the key captured; if the spike shows Marten does not parameterize the key, the Postgres translator uses raw SQL with `data -> 'Attributes' ->> $n`, key bound | Literal containment (`strpos(lower(x), lower($n)) > 0`) or `LIKE ... ESCAPE` with `%` and `_` escaped |
| DuckDB | `$name` placeholders and `DuckDBParameter`, as `DuckDbObservabilityStore` does today | Known fields map to fixed `json_extract_string(data, '$.X')` paths. User attribute keys are **bound**, never placed inside the JSON path literal the way the fixed `"log.category"` path is | Literal containment, or `LIKE` with escaping |
| ClickHouse | `{name:Type}` placeholders and `AddParameter`, as `ClickHouseObservabilityStore` does today | Known fields map to fixed columns; attribute keys bound as `JSONExtractString(attributes, {k:String})` | `positionCaseInsensitiveUTF8`, already literal |

Translators are generated from the resolved tree by walking it, never by concatenating user strings. A shared
test corpus (query text, seeded events, expected ids) runs against every tier in the existing parity suites, so
"means the same everywhere" is a test, not a hope. That corpus should include `%`, `_`, quotes, backslashes and
non-ASCII text; today the DuckDB log search binds `%term%` into `LIKE` unescaped, so `%` and `_` act as
wildcards there while ClickHouse matches them literally.

Issues stay a Postgres-only read (`MartenIssueStore` is the only `IIssueStore`), so the issue translator has one
target regardless of the telemetry tier.

### 6. Limits and cost controls

Enforced in the binder, so every surface gets them, with configurable defaults:

| Control | Proposed default | Why |
| --- | --- | --- |
| Query length | 2 KB | Bounds parse cost and URL size |
| Terms, after expansion | 32 | Bounds predicate width |
| Values per field list | 50 | `IN` lists stay index-friendly |
| Nesting depth | 4 | Keeps translation and explain readable |
| Leading wildcard | refused | Cannot use any index; turns into a full scan |
| Free-text minimum | 3 characters on raw signals | Substring scans over `lower(body)` have no index on the floor |
| Window on raw signals, Postgres floor | 7 days (config) | Raw scans are sequential within the time index; DuckDB and ClickHouse may allow the full telemetry retention |
| Result rows | per surface, clamped as today (issues 1..1000 in `IssueQueryResolver.Resolve`, logs up to 10 000 in the ClickHouse translator) | Lists are paged (keyset, `LogQuery.Before`, a `LogKey` of time and id since TOBS-150; first written here as `BeforeUnixNano`), never offset |
| Statement timeout | 10 s (config) | Postgres `SET LOCAL statement_timeout`, ClickHouse `max_execution_time` and `max_rows_to_read`, DuckDB a cancellation token. DuckDB serialises every read through one gated connection (`DuckDbObservabilityStore`, the `_gate` semaphore), so one slow query stalls every reader without it |

A refused query says which limit it hit and how to narrow it ("add `service:` or shorten the window"), in the same
400 shape the issue endpoint returns today. Limits are part of the parse endpoint's response so the UI can warn
before running.

### 7. Authorization

Each signal keeps its existing capability (ADR 0013, `Capability` in
`src/Tamp.Observer.Domain/Authorization.cs`): issues `ViewErrors`, logs `ViewLogs`, spans and metrics
`ViewTraces`, sessions `ViewReplay`. A cross-signal search (one box, results grouped per signal) runs the query
once per signal the caller may view, and reports the others as "not permitted" rather than empty. A field that
does not exist for a signal (for example `level:` against sessions) marks that signal "not applicable" for the
query rather than dropping the term. Both rules are the "never half-applied" principle extended across signals.

### 8. Reuse by indicators and dashboards

* **The stored form is the syntax tree before binding, as versioned JSON**, not the text and not ids.
  Text is a rendering of the tree (a printer, with a round-trip property test `parse(print(t)) == t`). Names, not
  ids, are stored so a definition keeps matching services and versions discovered after it was written, and so
  a YAML file (ADR 0021 section 3) is readable.
* **Indicators (ADR 0021)** use a restricted profile: equality and value lists on known fields and
  `@attribute` keys, AND and negation; no free text, no prefix match, no ranges. That is the "name and attribute
  equality" filter ADR 0021 describes, and the "small structured form" it asked for, and the evaluator evaluates it **in memory** against each admitted
  event (a fourth translator, over `IngestedSpan`, `IngestedLog` and `IngestedMetric`). The parity corpus runs
  against it too.
* **Dashboards (ADR 0022)** store a raw-chart panel as `(signal, filter tree, aggregation, groupBy)`. The
  filter is this language; the aggregation is the same closed vocabulary as an indicator `source`.
* **Saved views and URLs**: the text goes in the URL (`q=`), like the global filters do today, so a link
  reproduces the view. A saved view stores the tree.

### Compatibility

Every query the Issues page accepts today parses to the same filter under the new grammar, with three
exceptions, all of which are free-text edge cases:

* A text term starting with `-` (`-1`, `-foo`) becomes negation. Quote it to search for it.
* Upper-case `AND`, `OR`, `NOT` become operators. Lower case stays text.
* A token starting with `@` becomes an attribute field. Quote it to search for it.

The logs `q` parameter changes from "body substring" to the language. A plain word still means a body
substring, so existing links with single words keep working; the separate `service`, `category` and
`minSeverity` parameters stay accepted for a deprecation period and are AND-ed with the query.

## Consequences

### Positive

* One syntax across every list and every panel; the Issues page's grammar becomes the product's grammar.
* Injection safety is structural: a closed field allowlist, bound parameters, a tree walker per tier.
* Limits live in one binder, so a new surface cannot forget them.
* Indicators, dashboards and saved views share one stored filter form, so "turn this search into a chart" and
  "track this as an indicator" are copies, not translations.
* Tier parity of search becomes testable with one corpus.

### Negative

* A parser, printer, binder and four translators (three tiers plus in-memory) to own. Accepted under ADR 0006.
* Three free-text edge cases change meaning on the Issues page (see Compatibility).
* Substring search on the Postgres floor stays a bounded scan until a trigram or full-text index is added; the
  limits make that visible rather than slow.
* Fields depend on what each signal carries today; sessions in particular have few fields until the front door
  stamps service and environment on them.

## Follow-ups (not decided here)

* A spike, before this ADR moves out of Proposed: the logs explorer on the new grammar on all three tiers, with
  the parity corpus and the limits.
* Pipelines and aggregation in text (`| count by service`), if a power-user surface ever needs them.
* Full-text or trigram indexing on the Postgres floor for body search.
* Environment as an issue field, through occurrences.
* Session fields for service, environment and version, if the session front door begins to carry them.
* Alert rules (ADR 0016) that take a filter in this language.

## Links

* Existing grammar: `src/Tamp.Observer.Api/IssueQuery.cs`, `frontend/src/lib/issueQuery.ts` (TOBS-32, TOBS-65,
  TOBS-72).
* Read interface and translators: ADR 0006 (TOBS-6).
* Storage tiers: ADR 0005 (TOBS-5).
* Entities the binder resolves against: ADR 0007 (TOBS-7), ADR 0008 (TOBS-8).
* Capabilities per signal and identity mode: ADR 0013 (TOBS-13).
* Indicator source filters: ADR 0021 (TOBS-93).
* Dashboards that store filters in this language: ADR 0022 (TOBS-36).
