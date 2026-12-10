using Tamp.Observer.Tests.Shared;
using System.Text.Json;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OtlpMetrics = OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// Proves the evaluator (ADR 0004) consumes the spool end to end: OTLP resource attributes are
/// parsed from landed bytes, a trusted Project gates admission, Service/Environment/Version are
/// discovered and provisioned, and unknown projects are quarantined. Uses OTLP bytes built with the
/// official OTLP types (vendored opentelemetry-proto) or exported by the real OpenTelemetry .NET SDK, never
/// the evaluator's own trimmed schema (TOBS-138).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SpoolEvaluationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;

    public async Task InitializeAsync()
    {
        // A database of its own per test: the tests read back every project, version, Issue and span stored.
        _conn = await pg.CreateDatabaseAsync();
        // Admit upserts the materialized rollup (TOBS-25) in the same transaction as the docs, so the rollup
        // tables + observer_hist_add() must exist before the first DrainAsync, or the upsert 42P01s.
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-spool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task Admits_and_discovers_entities_under_a_trusted_project()
    {
        await SeedProjectAsync("acme");

        LandTraces("acme", service: "checkout-api", version: "2026.10.1+abc123", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), stats);
        Assert.Empty(Directory.GetFiles(_spoolDir)); // spool consumed

        await using var q = _store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == "acme");
        var services = await q.Query<Service>().Where(s => s.ProjectId == project.Id).ToListAsync();
        var envs = await q.Query<DeploymentEnvironment>().Where(e => e.ProjectId == project.Id).ToListAsync();
        var versions = await q.Query<ServiceVersion>().ToListAsync();

        Assert.Single(services);
        Assert.Equal("checkout-api", services[0].ServiceName);
        Assert.Single(envs);
        Assert.Equal("prod", envs[0].Name);
        Assert.Single(versions);
        Assert.Equal("2026.10.1+abc123", versions[0].VersionString);
        Assert.Equal(1, versions[0].Sequence); // first version gets sequence 1 (ADR 0008)
        Assert.False(versions[0].IsSynthetic);
    }

    [Fact]
    public async Task Quarantines_unknown_project()
    {
        // No project seeded named "ghost".
        LandTraces("ghost", service: "whatever", version: "1.0", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), stats);
        Assert.Empty(Directory.GetFiles(_spoolDir));

        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().ToListAsync();
        Assert.Single(quarantined);
        Assert.Contains("ghost", quarantined[0].Reason);
        Assert.Equal("ghost", quarantined[0].ClaimedProjectKey);
        Assert.Empty(await q.Query<Service>().ToListAsync()); // nothing provisioned
    }

    [Fact]
    public async Task Missing_project_key_is_quarantined()
    {
        LandTraces(projectKey: null, service: "svc", version: "1.0", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(1, stats.Quarantined);
        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Contains(ResourceKeys.ProjectKey, quarantined.Reason);
    }

    /// <summary>TOBS-182: a blank tamp.project.key names no project, exactly like a missing one: the resource is
    /// quarantined as missing the key, not as an unknown project with a blank name.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task A_blank_project_key_is_quarantined_as_missing(string projectKey)
    {
        LandTraces(projectKey, service: "svc", version: "1.0", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(($"missing {ResourceKeys.ProjectKey}", (string?)null, "svc"),
            (quarantined.Reason, quarantined.ClaimedProjectKey, quarantined.ClaimedServiceName));
    }

    /// <summary>TOBS-192: whitespace around a tamp.project.key is not part of it, so a padded key names the project
    /// the bare key does instead of being quarantined as an unknown project.</summary>
    [Theory]
    [InlineData(" acme")]
    [InlineData("acme ")]
    [InlineData("\tacme\n")]
    public async Task A_project_key_with_surrounding_whitespace_names_the_project(string sent)
    {
        await SeedProjectAsync("acme");
        LandTraces(sent, service: "svc", version: "1.0", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var project = await q.Query<Project>().SingleAsync();
        Assert.Equal(project.Id, (await q.Query<IngestedSpan>().SingleAsync()).ProjectId);
        Assert.Equal(project.Id, (await q.Query<Service>().SingleAsync()).ProjectId);
    }

    /// <summary>TOBS-192: a padded key that names no project is quarantined under the key it trims to.</summary>
    [Fact]
    public async Task An_unknown_padded_project_key_is_quarantined_under_its_trimmed_name()
    {
        LandTraces("  ghost  ", service: "svc", version: "1.0", environment: "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(("unknown project 'ghost'", "ghost"), (quarantined.Reason, quarantined.ClaimedProjectKey));
    }

    /// <summary>TOBS-193: OTLP times are unsigned 64-bit, and one past the signed range used to be stored negative.
    /// It is no real time, so a span, log record and metric point carrying one are stored at their received time,
    /// as one sent without a time is (TOBS-175).</summary>
    [Fact]
    public async Task Events_with_a_time_past_the_signed_range_are_stored_at_their_received_time()
    {
        await SeedProjectAsync("acme");
        var before = UnixNano(DateTimeOffset.UtcNow) - 1_000_000_000L;
        LandSpan("acme", "api", "v1", new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "far future",
            StartTimeUnixNano = ulong.MaxValue,
            EndTimeUnixNano = ulong.MaxValue,
        });
        var record = new LogRecord
        {
            TimeUnixNano = ulong.MaxValue, ObservedTimeUnixNano = 9_223_372_036_854_775_808UL,
            SeverityNumber = SeverityNumber.Info, Body = new AnyValue { StringValue = "far future" },
        };
        Land("logs", new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = BuildResource("acme", "api", "v1", "prod"), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        }.ToByteArray());
        var point = new OtlpMetrics.NumberDataPoint { TimeUnixNano = ulong.MaxValue, AsDouble = 1 };
        Land("metrics", new OtlpMetrics.MetricsData
        {
            ResourceMetrics =
            {
                new OtlpMetrics.ResourceMetrics
                {
                    Resource = BuildResource("acme", "api", "v1", "prod"),
                    ScopeMetrics =
                    {
                        new OtlpMetrics.ScopeMetrics
                        {
                            Metrics = { new OtlpMetrics.Metric { Name = "far.future", Gauge = new OtlpMetrics.Gauge { DataPoints = { point } } } },
                        },
                    },
                },
            },
        }.ToByteArray());
        var after = UnixNano(DateTimeOffset.UtcNow) + 1_000_000_000L;

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 3, Quarantined: 0), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var span = await q.Query<IngestedSpan>().SingleAsync();
        Assert.InRange(span.StartUnixNano, before, after);
        Assert.Equal((span.StartUnixNano, 0L), (span.EndUnixNano, span.DurationNano));
        Assert.InRange((await q.Query<IngestedLog>().SingleAsync()).TimeUnixNano, before, after);
        Assert.InRange((await q.Query<IngestedMetric>().SingleAsync()).TimeUnixNano, before, after);
    }

    private static long UnixNano(DateTimeOffset t) => (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;

    /// <summary>TOBS-189: a span with a start time and no end time, or one that ends before it starts, is stored with
    /// a duration of 0, as the rollup counts it, never a negative one. An end past the signed range is no end time
    /// (TOBS-193): stored as 0, never negative.</summary>
    [Theory]
    [InlineData(0UL)]
    [InlineData(4_000UL)]
    [InlineData(ulong.MaxValue)]
    [InlineData(9_223_372_036_854_775_808UL)]
    public async Task A_span_without_a_valid_end_is_stored_with_zero_duration(ulong end)
    {
        await SeedProjectAsync("acme");
        LandSpan("acme", "api", "v1", new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "unfinished",
            StartTimeUnixNano = 5_000,
            EndTimeUnixNano = end,
        });

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var span = await q.Query<IngestedSpan>().SingleAsync();
        Assert.Equal((5_000L, OtlpParser.UnixNano(end), 0L), (span.StartUnixNano, span.EndUnixNano, span.DurationNano));
    }

    /// <summary>A blank service.name names no service, exactly like a missing one: the resource is quarantined
    /// with the same reason, as docs/deployment.md promises, rather than admitted under a blank Service.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task A_blank_service_name_is_quarantined_as_missing(string service)
    {
        await SeedProjectAsync("acme");
        LandTraces("acme", service, "1.0", "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(($"missing {ResourceKeys.ServiceName}", "acme", (string?)null),
            (quarantined.Reason, quarantined.ClaimedProjectKey, quarantined.ClaimedServiceName));
        Assert.Empty(await q.Query<Service>().ToListAsync());
        Assert.Empty(await q.Query<IngestedSpan>().ToListAsync());
    }

    [Fact]
    public async Task Repeated_versions_get_monotonic_sequences_per_service()
    {
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "v1", "prod");
        LandTraces("acme", "api", "v2", "prod");
        LandTraces("acme", "api", "v1", "prod"); // repeat: should not create a third version

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(3, stats.Admitted);
        await using var q = _store.QuerySession();
        var versions = (await q.Query<ServiceVersion>().OrderBy(v => v.Sequence).ToListAsync());
        Assert.Equal(2, versions.Count);
        var expectedSequences = new long[] { 1, 2 };
        var expectedVersions = new[] { "v1", "v2" };
        Assert.Equal(expectedSequences, versions.Select(v => v.Sequence).ToArray());
        Assert.Equal(expectedVersions, versions.Select(v => v.VersionString).ToArray());
    }

    /// <summary>TOBS-236: the sequence is the order the server first saw versions in (ADR 0008), never an order of the
    /// strings. v10 then v9 then a commit sha number 1, 2, 3: sorted as text the sha would come first and v9 last, and
    /// read as semver v9 would come before v10. A later v9 is the version already numbered 2, not a new one.</summary>
    [Fact]
    public async Task Versions_are_numbered_in_arrival_order_not_by_their_strings()
    {
        const string sha = "3f9c2ab7e1d04c6b8a5f0e2d9c7b6a5f4e3d2c1b";
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "v10", "prod");
        LandTraces("acme", "api", "v9", "prod");
        LandTraces("acme", "api", sha, "prod");
        LandTraces("acme", "api", "v9", "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(4, stats.Admitted);
        await using var q = _store.QuerySession();
        var versions = await q.Query<ServiceVersion>().OrderBy(v => v.Sequence).ToListAsync();
        Assert.Equal([("v10", 1L), ("v9", 2L), (sha, 3L)], versions.Select(v => (v.VersionString, v.Sequence)).ToArray());

        // Both v9 items were stamped with the one v9 version, sequence 2.
        var v9 = versions.Single(v => v.VersionString == "v9");
        var spans = await q.Query<IngestedSpan>().ToListAsync();
        Assert.Equal(4, spans.Count);
        Assert.Equal(2, spans.Count(s => s.VersionId == v9.Id));
        Assert.Equal(versions.Select(v => v.Id).Order(), spans.Select(s => s.VersionId).Distinct().Order());
    }

    /// <summary>TOBS-156: an empty or whitespace-only service.version names no version, exactly like a missing one,
    /// so all of them file under the one synthetic unversioned bucket instead of a version per blank spelling.</summary>
    [Fact]
    public async Task Blank_versions_share_the_unversioned_bucket_with_a_missing_one()
    {
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "", "prod");
        LandTraces("acme", "api", "   ", "prod");
        LandTraces("acme", "api", "\t", "prod");
        LandTraces("acme", "api", "v1", "prod");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();

        Assert.Equal(4, stats.Admitted);
        await using var q = _store.QuerySession();
        var versions = await q.Query<ServiceVersion>().OrderBy(v => v.Sequence).ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal(Synthetic.UnversionedBuild, versions[0].VersionString);
        Assert.True(versions[0].IsSynthetic);
        Assert.Equal(("v1", false), (versions[1].VersionString, versions[1].IsSynthetic));
        var spans = await q.Query<IngestedSpan>().ToListAsync();
        Assert.Equal(3, spans.Count(s => s.VersionId == versions[0].Id));
    }

    [Fact]
    public async Task Admit_stores_spans_and_logs_stamped_with_entity_ids()
    {
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "v1", "prod");
        LandLogs("acme", "api", "v1", "prod", body: "hello from the admit path");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();
        Assert.Equal(2, stats.Admitted);

        await using var q = _store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == "acme");
        var service = await q.Query<Service>().SingleAsync(s => s.ProjectId == project.Id);
        var version = await q.Query<ServiceVersion>().SingleAsync(v => v.ServiceId == service.Id);

        var span = await q.Query<IngestedSpan>().SingleAsync();
        Assert.Equal(service.Id, span.ServiceId);
        Assert.Equal(version.Id, span.VersionId);
        Assert.NotNull(span.EnvironmentId);
        Assert.Equal("GET /checkout", span.Name);
        Assert.Equal(250, span.DurationNano);
        Assert.Equal(1, span.StatusCode);

        var log = await q.Query<IngestedLog>().SingleAsync();
        Assert.Equal(service.Id, log.ServiceId);
        Assert.Equal(version.Id, log.VersionId);
        Assert.Equal("hello from the admit path", log.Body);
        Assert.Equal("INFO", log.SeverityText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_instance_id_lands_in_the_unknown_instance_bucket(string? instance)
    {
        // TOBS-137: an empty service.instance.id was stored as an empty instance of its own, beside the
        // unknown-instance bucket that an absent one joined.
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "v1", "prod", instance);
        LandLogs("acme", "api", "v1", "prod", body: "no instance", instance);

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(2, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        Assert.Equal(Synthetic.UnknownInstance, (await q.Query<IngestedSpan>().SingleAsync()).InstanceId);
        Assert.Equal(Synthetic.UnknownInstance, (await q.Query<IngestedLog>().SingleAsync()).InstanceId);
    }

    [Fact]
    public async Task A_named_instance_id_is_stamped_as_sent()
    {
        await SeedProjectAsync("acme");
        LandTraces("acme", "api", "v1", "prod", "pod-7f9c");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        await evaluator.DrainAsync();

        await using var q = _store.QuerySession();
        Assert.Equal("pod-7f9c", (await q.Query<IngestedSpan>().SingleAsync()).InstanceId);
    }

    /// <summary>
    /// TOBS-138: a gauge and a sum exported by the real OpenTelemetry .NET SDK land as metric rows stamped with the
    /// resolved entities, and the metric reads the Overview panel uses (latest value per name and the per-name series)
    /// return them. Before the fix the parser read ScopeMetrics' instrumentation scope as the metric list, so no metric
    /// was ever stored and both reads came back empty.
    /// </summary>
    [Fact]
    public async Task Sdk_exported_gauge_and_sum_are_stored_and_read_back()
    {
        await SeedProjectAsync("acme");
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
        Land("metrics", SdkOtlpExport.Metrics(SdkOtlpExport.Resource("acme", "api", "v1", "prod"), meter =>
        {
            meter.CreateGauge<double>("queue.depth").Record(42.5, new KeyValuePair<string, object?>("queue", "orders"));
            var requests = meter.CreateCounter<long>("requests");
            requests.Add(3);
            requests.Add(4);
        }));

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        Guid projectId, serviceId, versionId;
        await using (var q = _store.QuerySession())
        {
            projectId = (await q.Query<Project>().SingleAsync(p => p.Key == "acme")).Id;
            serviceId = (await q.Query<Service>().SingleAsync(s => s.ProjectId == projectId)).Id;
            versionId = (await q.Query<ServiceVersion>().SingleAsync(v => v.ServiceId == serviceId)).Id;

            var rows = (await q.Query<IngestedMetric>().ToListAsync()).OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
            Assert.Equal([("queue.depth", 42.5), ("requests", 7.0)], rows.Select(m => (m.Name, m.Value)));
            Assert.All(rows, m =>
            {
                Assert.Equal(projectId, m.ProjectId);
                Assert.Equal(serviceId, m.ServiceId);
                Assert.Equal(versionId, m.VersionId);
                Assert.NotNull(m.EnvironmentId);
                Assert.Equal("instance-1", m.InstanceId);
                Assert.True(m.TimeUnixNano >= before, "the SDK stamps the collection time");
            });
            Assert.Equal("orders", rows[0].Attributes["queue"]);
        }

        var window = new TimeWindow(before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000 + 60_000_000_000);
        var reads = new MartenObservabilityStore(_store, _conn);

        var latest = await reads.GetLatestMetricsAsync(projectId, window);
        Assert.Equal([("queue.depth", serviceId, 42.5), ("requests", serviceId, 7.0)], latest.Select(m => (m.Name, m.ServiceId, m.Value)));

        var series = await reads.GetMetricSeriesAsync(projectId, "queue.depth", window, buckets: 4, serviceId);
        Assert.Equal(4, series.Count);
        Assert.Contains(series, b => b.Value == 42.5);
    }

    /// <summary>
    /// TOBS-169: a metric point's attributes are stored, so a credential-bearing one is gated to "not captured" like a
    /// span's or a log record's (TOBS-28): the key stays, the value is never written. Other attributes are kept.
    /// </summary>
    [Fact]
    public async Task A_credential_bearing_metric_attribute_is_stored_as_not_captured()
    {
        await SeedProjectAsync("acme");
        Land("metrics", SdkOtlpExport.Metrics(SdkOtlpExport.Resource("acme", "api", "v1", "prod"), meter =>
            meter.CreateGauge<double>("queue.depth").Record(42.5,
                new KeyValuePair<string, object?>("http.request.header.authorization", "Bearer secret-metric-token"),
                new KeyValuePair<string, object?>("queue", "orders"))));

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        await using var q = _store.QuerySession();
        var row = await q.Query<IngestedMetric>().SingleAsync();
        Assert.Equal(AttributeRedaction.NotCaptured, row.Attributes["http.request.header.authorization"]);
        Assert.Equal("orders", row.Attributes["queue"]);
        Assert.Equal(42.5, row.Value);
        Assert.DoesNotContain("secret-metric-token", await q.Json.FindByIdAsync<IngestedMetric>(row.Id));
    }

    /// <summary>
    /// TOBS-149: an SDK can export NaN or +/-Infinity (an observable gauge with no defined value reports NaN). JSON has
    /// no number for them, so before the fix the document serializer threw on the admitted batch: the whole payload,
    /// finite points included, failed on every delivery and held the raw bucket behind it. Now each point is stored
    /// exactly as sent, and the reads report a non-finite latest value but keep it out of a series.
    /// </summary>
    [Fact]
    public async Task Sdk_exported_non_finite_points_are_stored_as_sent_and_kept_out_of_series()
    {
        var admitted = await SdkMetricIngest.AdmitAsync(_store, new MartenEventSink(_store), "acme");

        await using (var q = _store.QuerySession())
        {
            var rows = await q.Query<IngestedMetric>().Where(m => m.ProjectId == admitted.ProjectId).ToListAsync();
            Assert.Equal(
                [
                    (SdkMetricIngest.Ratio, double.NaN),
                    (SdkMetricIngest.Ratio, 0.75),
                    ("queue.depth", 42.5),
                    ("rate.max", double.PositiveInfinity),
                    ("rate.min", double.NegativeInfinity),
                    ("requests", 7.0),
                ],
                rows.Select(m => (m.Name, m.Value)).OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.Value));

            // The stored document keeps a finite value a JSON number and names a non-finite one as a string.
            var nan = rows.Single(m => double.IsNaN(m.Value));
            var finite = rows.Single(m => m.Value == 42.5);
            Assert.Equal("\"NaN\"", ValueJson(await q.Json.FindByIdAsync<IngestedMetric>(nan.Id)));
            Assert.Equal("42.5", ValueJson(await q.Json.FindByIdAsync<IngestedMetric>(finite.Id)));
        }

        await SdkMetricIngest.AssertCredentialGatedAsync(_store, admitted);
        await SdkMetricIngest.AssertReadsAsync(new MartenObservabilityStore(_store, _conn), admitted);
    }

    /// <summary>
    /// TOBS-155: an SDK stamps every attribute set of a metric with one collection time, so its points tie; each is
    /// stored with the kind it came from (the reads add a sum's and average a gauge's). A point flagged
    /// FLAG_NO_RECORDED_VALUE is not stored at all: its unset value would otherwise be a 0 newer than the real reading.
    /// </summary>
    [Fact]
    public async Task Tied_points_keep_their_kind_and_no_recorded_value_points_are_not_stored()
    {
        var admitted = await SdkMetricIngest.AdmitTiesAsync(_store, new MartenEventSink(_store), "acme-ties");

        await using (var q = _store.QuerySession())
        {
            var rows = await q.Query<IngestedMetric>().Where(m => m.ProjectId == admitted.ProjectId).ToListAsync();
            Assert.Equal([5.0], rows.Where(m => m.Name == SdkMetricIngest.Connections).Select(m => m.Value));
            var jobs = rows.Where(m => m.Name == SdkMetricIngest.Jobs).ToList();
            Assert.Equal([3.0, 4, 5], jobs.Select(m => m.Value).Order());
            Assert.All(jobs, m => Assert.Equal(MetricKinds.Sum, m.Kind));
            Assert.Single(jobs.Select(m => m.TimeUnixNano).Distinct()); // the tie the reads have to resolve
            Assert.All(rows.Where(m => m.Name != SdkMetricIngest.Jobs), m => Assert.Equal(MetricKinds.Gauge, m.Kind));
        }

        await SdkMetricIngest.AssertTieReadsAsync(new MartenObservabilityStore(_store, _conn), admitted);
    }

    /// <summary>
    /// TOBS-158: each instance's points are stored with the instance they came from, which is what lets the reads
    /// combine instances reporting at different times, and a point that set neither value field is not stored at all:
    /// it would otherwise be a 0 newer than the real reading, just like a flagged one.
    /// </summary>
    [Fact]
    public async Task Instances_are_stored_apart_and_points_without_a_value_are_not_stored()
    {
        var admitted = await SdkMetricIngest.AdmitInstancesAsync(_store, new MartenEventSink(_store), "acme-instances");

        await using (var q = _store.QuerySession())
        {
            var rows = await q.Query<IngestedMetric>().Where(m => m.ProjectId == admitted.ProjectId).ToListAsync();
            Assert.Equal([4.0], rows.Where(m => m.Name == SdkMetricIngest.Idle).Select(m => m.Value));
            Assert.Equal(
                [("instance-1", 10.0), ("instance-2", 20.0), ("instance-gone", 100.0)],
                rows.Where(m => m.Name == SdkMetricIngest.Done && m.ServiceId == admitted.ApiId)
                    .Select(m => (m.InstanceId, m.Value)).OrderBy(r => r.InstanceId, StringComparer.Ordinal));
        }

        await SdkMetricIngest.AssertInstanceReadsAsync(new MartenObservabilityStore(_store, _conn), admitted);
    }

    /// <summary>
    /// TOBS-175: a log carrying only its observed time was stored at Unix time 0 (the trimmed schema dropped the
    /// field) and charted at its received time, so a chart bucket counted error logs a search over it never found. Now
    /// a log is stored at its observed time when it has no time, and a log, span or point with no time at all at its
    /// received time, where the rollup charts it; the rollup leaves an unknown time out of freshness.
    /// </summary>
    [Fact]
    public async Task Events_without_their_own_time_are_stored_where_they_are_charted()
    {
        var admitted = await LogEventTimeIngest.AdmitAsync(_store, new MartenEventSink(_store), "acme-logtime");

        await LogEventTimeIngest.AssertFindableAsync(new MartenObservabilityStore(_store, _conn), admitted);

        await using (var q = _store.QuerySession())
        {
            var span = await q.Query<IngestedSpan>().SingleAsync(s => s.ProjectId == admitted.ProjectId);
            Assert.InRange(span.StartUnixNano, admitted.ReceivedFrom, admitted.ReceivedTo);
            Assert.Equal((span.StartUnixNano, 0L), (span.EndUnixNano, span.DurationNano));
            var point = await q.Query<IngestedMetric>().SingleAsync(m => m.ProjectId == admitted.ProjectId);
            Assert.InRange(point.TimeUnixNano, admitted.ReceivedFrom, admitted.ReceivedTo);
        }

        // Freshness: only the two logs with a time of their own are measured, the observed-only one five minutes old.
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            $"SELECT signal, fresh_hist FROM observer.{RollupSchema.SignalTable} WHERE project_id = @p", conn);
        cmd.Parameters.AddWithValue("p", admitted.ProjectId);
        var fresh = new Dictionary<string, long>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                fresh[r.GetString(0)] = fresh.GetValueOrDefault(r.GetString(0)) + ((long[])r.GetValue(1)).Sum();
        Assert.Equal(2, fresh["log"]);
        Assert.Equal(0, fresh["span"]);
        Assert.Equal(0, fresh["metric"]);
    }

    private static string ValueJson(string? document)
    {
        using var doc = JsonDocument.Parse(document!);
        return doc.RootElement.GetProperty("Value").GetRawText();
    }

    /// <summary>The alerts the admit passes wrote to the outbox (TOBS-128), oldest first.</summary>
    private async Task<List<Tamp.Observer.Alerting.AlertEvent>> OutboxAlertsAsync() =>
        [.. (await AlertOutbox.ListAsync(_conn, Tamp.Observer.Alerting.AlertSources.Evaluator)).Select(r => r.Alert)];

    [Fact]
    public async Task Alerts_on_new_then_regressed_issue()
    {
        await SeedProjectAsync("acme");
        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        LandErrorTrace("acme", "api", "v1", "Boom");
        await evaluator.DrainAsync();
        var alerts = await OutboxAlertsAsync();
        Assert.Single(alerts);
        Assert.Equal(Tamp.Observer.Alerting.AlertKind.NewIssue, alerts[0].Kind);
        // TOBS-98: the alert is built in the write that numbered the new Issue, so it names it ISS-1.
        Assert.Equal(1, alerts[0].ShortId);
        Assert.StartsWith("[NEW] ISS-1 Boom", Tamp.Observer.Alerting.AlertText.Format(alerts[0]));

        await using (var s = _store.LightweightSession())
        {
            var issue = await s.Query<Issue>().SingleAsync();
            issue.Status = IssueStatus.Resolved;
            issue.ResolvedInVersionSequence = issue.FirstSeenVersionSequence;
            s.Store(issue);
            await s.SaveChangesAsync();
        }

        LandErrorTrace("acme", "api", "v2", "Boom");
        await evaluator.DrainAsync();
        alerts = await OutboxAlertsAsync();
        Assert.Equal(2, alerts.Count);
        Assert.Equal(Tamp.Observer.Alerting.AlertKind.RegressedIssue, alerts[1].Kind);
        Assert.Equal(1, alerts[1].ShortId);
    }

    private sealed class TestChannel(string name, bool reachback = false, Exception? fails = null) : Tamp.Observer.Alerting.INotificationChannel
    {
        private int _sent;
        private int _started;

        public string Name => name;
        public bool IsReachback => reachback;
        public int Sent => Volatile.Read(ref _sent);

        /// <summary>Sends begun, completed or not.</summary>
        public int Started => Volatile.Read(ref _started);

        /// <summary>When set, a send never completes and ignores its token, like a server that accepts the connection
        /// and then says nothing.</summary>
        public bool Hangs { get; set; }

        public Task SendAsync(Tamp.Observer.Alerting.AlertEvent alert, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _started);
            if (Hangs)
                return new TaskCompletionSource().Task;
            if (fails is not null)
                throw fails;
            Interlocked.Increment(ref _sent);
            return Task.CompletedTask;
        }
    }

    private Tamp.Observer.Alerting.AlertDelivery Delivery(
        IReadOnlyList<Tamp.Observer.Alerting.INotificationChannel> channels,
        Tamp.Observer.Alerting.AlertDeliveryOptions? options = null,
        IReadOnlyDictionary<Tamp.Observer.Alerting.AlertKind, IReadOnlySet<string>>? routing = null,
        EnforcementMode mode = EnforcementMode.Advisory) =>
        new(new PostgresAlertOutbox(_conn, Tamp.Observer.Alerting.AlertSources.Evaluator),
            _ => Task.FromResult(new Tamp.Observer.Alerting.AlertChannelSet(channels, routing, new EnforcementGate(mode))),
            options ?? new Tamp.Observer.Alerting.AlertDeliveryOptions(), NullLogger.Instance);

    /// <summary>TOBS-99, TOBS-128: the alert a pass raises is delivered by the outbox worker and recorded with what each
    /// enabled channel did, including a channel that failed (here on its only allowed attempt).</summary>
    [Fact]
    public async Task An_alert_fired_by_an_ingest_pass_is_recorded_with_each_channels_outcome()
    {
        await SeedProjectAsync("acme");
        var smtp = new TestChannel("smtp");
        var slack = new TestChannel("slack", reachback: true);
        var telegram = new TestChannel("telegram", reachback: true);
        var webhook = new TestChannel("webhook", fails: new HttpRequestException("Response status code does not indicate success: 502 (Bad Gateway)."));
        var routing = new Dictionary<Tamp.Observer.Alerting.AlertKind, IReadOnlySet<string>>
        {
            [Tamp.Observer.Alerting.AlertKind.NewIssue] = new HashSet<string> { "smtp", "slack", "webhook" },
        };
        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        LandErrorTrace("acme", "api", "v1", "Boom");
        var before = DateTimeOffset.UtcNow;
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        var delivery = Delivery([smtp, slack, telegram, webhook], new() { MaxAttempts = 1 }, routing, EnforcementMode.Enforcing);
        Assert.Equal(1, await delivery.DeliverDueAsync());

        var project = await ProjectIdAsync("acme");
        Issue issue;
        await using (var q = _store.QuerySession())
            issue = await q.Query<Issue>().SingleAsync();
        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, project, 10)).Rows);
        Assert.Equal(
            ("NewIssue", (Guid?)issue.Id, (long?)1, (Guid?)issue.ServiceId, (long?)1, "Boom", 1L),
            (row.Kind, row.IssueId, row.IssueShortId, row.ServiceId, row.VersionSequence, row.Title, row.Count));
        Assert.InRange(row.FiredAt, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(
            [
                new AlertDeliveryRow("smtp", "sent", null),
                new AlertDeliveryRow("slack", "skipped", "Reachback channel refused under Enforcing mode."),
                new AlertDeliveryRow("telegram", "not-routed", Tamp.Observer.Alerting.AlertDispatcher.NotRoutedReason),
                new AlertDeliveryRow("webhook", "failed", Tamp.Observer.Alerting.AlertDelivery.GaveUp(
                    "Response status code does not indicate success: 502 (Bad Gateway).", 1)),
            ],
            row.Deliveries);
        Assert.Equal((1, 0, 0), (smtp.Sent, slack.Sent, telegram.Sent));
        Assert.Equal(row.Id, (await AlertHistory.LatestForIssueAsync(_conn, project, issue.Id))!.Id);
    }

    /// <summary>TOBS-128: a channel that never answers holds up only its own alert. Ingest of the items after it
    /// carries on at full speed while the delivery worker is stuck on the hung send, and every item is acknowledged as
    /// soon as it is committed.</summary>
    [Fact]
    public async Task A_hung_channel_does_not_delay_ingest()
    {
        await SeedProjectAsync("acme");
        var smtp = new TestChannel("smtp") { Hangs = true };
        var delivery = Delivery([smtp], new() { ChannelTimeout = TimeSpan.FromMinutes(2), PollInterval = TimeSpan.FromMilliseconds(50) });
        var worker = new Tamp.Observer.Alerting.AlertDeliveryWorker(delivery, NullLogger<Tamp.Observer.Alerting.AlertDeliveryWorker>.Instance);
        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            LandErrorTrace("acme", "api", "v1", "FirstBoom");
            Assert.Equal(1, (await evaluator.DrainAsync()).Admitted);
            for (var i = 0; i < 200 && smtp.Started == 0; i++)
                await Task.Delay(25);
            Assert.Equal(1, smtp.Started); // the worker is now stuck on the first alert's send

            // Each later item, each raising a new Issue alert of its own, is admitted and acknowledged promptly. The
            // bound is generous for a slow CI box and far below the 2-minute channel timeout.
            for (var n = 0; n < 5; n++)
            {
                LandErrorTrace("acme", "api", "v1", $"LaterBoom{n}");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"drain took {clock.Elapsed}");
                Assert.Empty(Directory.GetFiles(_spoolDir));
            }

            Assert.Equal(1, smtp.Started); // still on the first alert
            Assert.Equal(6, (await AlertOutbox.ListAsync(_conn, Tamp.Observer.Alerting.AlertSources.Evaluator)).Count);
            await using var q = _store.QuerySession();
            Assert.Equal(6, await q.Query<Issue>().CountAsync());
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>TOBS-128: an evaluator that dies after the admit commit and before delivering leaves the alert in the
    /// outbox, committed with its Issue; the next process delivers it exactly once, and no later pass sends it
    /// again.</summary>
    [Fact]
    public async Task An_alert_committed_before_a_crash_is_delivered_once_after_the_restart()
    {
        await SeedProjectAsync("acme");
        LandErrorTrace("acme", "api", "v1", "Boom");
        // The first process admits the item and dies before any delivery ran (no worker here at all).
        Assert.Equal(1, (await new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance).DrainAsync()).Admitted);
        var pending = Assert.Single(await AlertOutbox.ListAsync(_conn));
        Assert.Null(pending.CompletedAt);

        // The restarted process delivers it.
        var smtp = new TestChannel("smtp");
        Assert.Equal(1, await Delivery([smtp]).DeliverDueAsync());
        // And no later pass, of this process or another, sends it again.
        Assert.Equal(0, await Delivery([smtp]).DeliverDueAsync());
        Assert.Equal(0, await Delivery([smtp]).DeliverDueAsync());

        Assert.Equal(1, smtp.Sent);
        var project = await ProjectIdAsync("acme");
        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, project, 10)).Rows);
        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null)], row.Deliveries);
        Assert.NotNull(Assert.Single(await AlertOutbox.ListAsync(_conn)).CompletedAt);
    }

    /// <summary>TOBS-128: a worker that dies part-way through delivering (one channel sent, the next hung) leaves its
    /// claim to lapse. The next worker sends only the channel that had not taken the alert, and the alert is recorded
    /// once with both outcomes.</summary>
    [Fact]
    public async Task A_worker_that_dies_mid_delivery_is_taken_over_without_a_second_send()
    {
        await SeedProjectAsync("acme");
        LandErrorTrace("acme", "api", "v1", "Boom");
        await new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance).DrainAsync();

        var smtp = new TestChannel("smtp");
        var slack = new TestChannel("slack") { Hangs = true };
        var options = new Tamp.Observer.Alerting.AlertDeliveryOptions { ChannelTimeout = TimeSpan.FromMinutes(2), Lease = TimeSpan.FromSeconds(2) };
        using (var death = new CancellationTokenSource())
        {
            var dying = Delivery([smtp, slack], options).DeliverNextAsync(death.Token);
            for (var i = 0; i < 200 && slack.Started == 0; i++)
                await Task.Delay(25);
            Assert.Equal((1, 1), (smtp.Sent, slack.Started));
            await death.CancelAsync(); // the process dies mid-send
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dying);
        }

        // Within the lease nobody takes it; once it lapses the next worker does.
        slack.Hangs = false;
        Assert.Equal(0, await Delivery([smtp, slack], options).DeliverDueAsync());
        await Task.Delay(options.Lease + TimeSpan.FromMilliseconds(500));
        Assert.Equal(1, await Delivery([smtp, slack], options).DeliverDueAsync());

        Assert.Equal((1, 1), (smtp.Sent, slack.Sent)); // smtp is not sent again
        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, await ProjectIdAsync("acme"), 10)).Rows);
        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null), new AlertDeliveryRow("slack", "sent", null)], row.Deliveries);
    }

    [Fact]
    public async Task Error_spans_create_and_increment_an_issue()
    {
        await SeedProjectAsync("acme");
        LandErrorTrace("acme", "api", "v1", "NullReferenceException");
        LandErrorTrace("acme", "api", "v1", "NullReferenceException");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(2, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.Equal(2, issue.Count);
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
        Assert.Equal("NullReferenceException", issue.ErrorType);
        Assert.Equal([1L], issue.AffectedVersionSequences);
    }

    /// <summary>TOBS-104: the browser relay now adds exception.message to error logs. Without an exception.type the
    /// fingerprint is the logger category plus the normalized body, so exception.message must not move it: a JS error
    /// relayed with it lands in the same Issue as one relayed without it.</summary>
    [Fact]
    public async Task Exception_message_does_not_change_how_an_untyped_error_log_groups()
    {
        await SeedProjectAsync("acme");
        LandErrorLog("acme", "web", "Cannot read properties of undefined (reading 'id') at row 41", exceptionMessage: null);
        LandErrorLog("acme", "web", "Cannot read properties of undefined (reading 'id') at row 42",
            exceptionMessage: "Cannot read properties of undefined (reading 'id') at row 42");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(2, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var service = await q.Query<Service>().SingleAsync();
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.Equal(2, issue.Count);
        Assert.Null(issue.ErrorType);
        var expected = IssueFingerprint.Compute(service.Id, LogGrouping.Key("Cannot read properties of undefined (reading 'id') at row 41", null));
        Assert.Equal(expected, issue.Fingerprint);
        Assert.All(await q.Query<IngestedLog>().ToListAsync(), l => Assert.Equal(expected, l.Fingerprint));
    }

    /// <summary>TOBS-65: the evaluator numbers each new Issue per Project, and a later pass that re-projects the
    /// Issue (rewriting the whole document) keeps its number.</summary>
    [Fact]
    public async Task New_issues_are_numbered_per_project_and_keep_their_number_across_passes()
    {
        await SeedProjectAsync("acme");
        await SeedProjectAsync("other");
        LandErrorTrace("acme", "api", "v1", "NullReferenceException");
        LandErrorTrace("other", "api", "v1", "NullReferenceException");
        LandErrorTrace("acme", "api", "v1", "TimeoutException");

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(3, (await evaluator.DrainAsync()).Admitted);

        LandErrorTrace("acme", "api", "v2", "NullReferenceException");
        LandErrorTrace("acme", "api", "v2", "TimeoutException");
        Assert.Equal(2, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var acme = await q.Query<Project>().SingleAsync(p => p.Key == "acme");
        var other = await q.Query<Project>().SingleAsync(p => p.Key == "other");
        var issues = await q.Query<Issue>().ToListAsync();
        var acmeNre = issues.Single(i => i.ProjectId == acme.Id && i.ErrorType == "NullReferenceException");
        var acmeTimeout = issues.Single(i => i.ProjectId == acme.Id && i.ErrorType == "TimeoutException");
        var otherNre = issues.Single(i => i.ProjectId == other.Id);

        // Both acme Issues were re-projected by the second drain (count 2) and kept the numbers the first drain gave.
        Assert.Equal(2, acmeNre.Count);
        Assert.Equal(1, acmeNre.ShortId);
        Assert.Equal(2, acmeTimeout.Count);
        Assert.Equal(2, acmeTimeout.ShortId);
        Assert.Equal(1, otherNre.ShortId);
    }

    private const string ExType = "System.InvalidOperationException";
    private const string ExMessage = "the cart is empty";
    private const string ExStack = "System.InvalidOperationException: the cart is empty\n   at Shop.Cart.Checkout() in Cart.cs:line 42";

    /// <summary>
    /// TOBS-91: an exception recorded the OTel way, as a span event with no exception.* attributes on the span, forms
    /// an Issue with the event's type, message and stack, under the same fingerprint as the attribute form of the
    /// same exception (so the two collapse into one Issue).
    /// </summary>
    [Fact]
    public async Task An_exception_span_event_forms_the_same_issue_as_the_attribute_form()
    {
        await SeedProjectAsync("acme");
        var eventForm = ErrorSpan(start: 1000);
        eventForm.Events.Add(ExceptionEvent(ExType, ExMessage, ExStack));
        LandSpan("acme", "api", "v1", eventForm);

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(1, (await evaluator.DrainAsync()).Admitted);

        var project = await ProjectIdAsync("acme");
        Issue issue;
        await using (var q = _store.QuerySession())
        {
            issue = await q.Query<Issue>().SingleAsync();
            Assert.Equal(ExType, issue.ErrorType);
            Assert.Equal(ExType, issue.Title);
            Assert.Equal(1, issue.Count);

            var stored = await q.Query<IngestedSpan>().SingleAsync();
            Assert.Equal(issue.Fingerprint, stored.Fingerprint);
            Assert.Equal(ExType, stored.Attributes["exception.type"]);
            Assert.Equal(ExMessage, stored.Attributes["exception.message"]);
            Assert.Equal(ExStack, stored.Attributes["exception.stacktrace"]);
        }

        // The stack-trace panel's read serves the event's exception.
        var reads = new MartenObservabilityStore(_store, _conn);
        var detail = await reads.GetLatestExceptionAsync(project, issue.Fingerprint);
        Assert.Equal((ExType, ExMessage, ExStack), (detail!.Type, detail.Message, detail.Stacktrace));

        // The attribute form of the same exception lands on the same Issue.
        var attributeForm = ErrorSpan(start: 2000);
        attributeForm.Attributes.Add(Attr("exception.type", ExType));
        attributeForm.Attributes.Add(Attr("exception.message", ExMessage));
        attributeForm.Attributes.Add(Attr("exception.stacktrace", ExStack));
        LandSpan("acme", "api", "v1", attributeForm);
        Assert.Equal(1, (await evaluator.DrainAsync()).Admitted);

        await using (var q = _store.QuerySession())
        {
            var same = await q.Query<Issue>().SingleAsync();
            Assert.Equal(issue.Id, same.Id);
            Assert.Equal(2, same.Count);
            var fingerprints = (await q.Query<IngestedSpan>().ToListAsync()).Select(sp => sp.Fingerprint).Distinct();
            Assert.Equal([issue.Fingerprint], fingerprints);
        }
    }

    /// <summary>
    /// TOBS-114: a framework that fails a span with error.type and no exception event (a Blazor Server circuit's
    /// event span) lands in the same Issue as that exception's log record, as the OTel .NET log exporter writes it
    /// (the short Type.Name, with the full name at the head of the stack trace). A generic exception, whose error.type
    /// is the closed FullName with assembly-qualified arguments, groups by its open generic name on both. An
    /// error.type that is not an exception type (an HTTP status code) keeps the span's own name-and-status Issue.
    /// </summary>
    [Fact]
    public async Task A_span_failed_with_error_type_joins_the_issue_of_its_exceptions_log()
    {
        await SeedProjectAsync("acme");
        var ex = Thrown(new GenericFailure<string>());
        var open = typeof(GenericFailure<>).FullName!;

        var span = ErrorSpan(start: 1000);
        span.Name = "Event onclick";
        span.Attributes.Add(Attr("error.type", ex.GetType().FullName!));
        LandSpan("acme", "web", "v1", span);
        LandExceptionLog("acme", "web", ex.GetType().Name, ex.Message, ex.ToString());

        var status = ErrorSpan(start: 3000);
        status.Name = "GET /cart";
        status.Attributes.Add(Attr("error.type", "500"));
        LandSpan("acme", "web", "v1", status);

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(3, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var service = await q.Query<Service>().SingleAsync();
        var issues = await q.Query<Issue>().ToListAsync();
        Assert.Equal(2, issues.Count);

        var typed = issues.Single(i => i.ErrorType is not null);
        Assert.Equal((open, open, 2L), (typed.ErrorType, typed.Title, typed.Count));
        Assert.Equal(IssueFingerprint.Compute(service.Id, open), typed.Fingerprint);
        Assert.Equal(typed.Fingerprint, (await q.Query<IngestedSpan>().SingleAsync(sp => sp.StartUnixNano == 1000)).Fingerprint);
        Assert.Equal(typed.Fingerprint, (await q.Query<IngestedLog>().SingleAsync()).Fingerprint);

        var byStatus = issues.Single(i => i.ErrorType is null);
        Assert.Equal(("GET /cart", 1L), (byStatus.Title, byStatus.Count));
        Assert.Equal(IssueFingerprint.Compute(service.Id, $"GET /cart|{ExMessage}"), byStatus.Fingerprint);
    }

    private static Exception Thrown(Exception ex)
    {
        try { throw ex; }
        catch (Exception caught) { return caught; }
    }

    private sealed class GenericFailure<T> : Exception;

    /// <summary>TOBS-91: exception.* attributes already on the span win over an exception event, so existing senders
    /// see no change: the Issue and the stored span are exactly what the attributes alone would give.</summary>
    [Fact]
    public async Task Span_exception_attributes_win_over_an_exception_event()
    {
        await SeedProjectAsync("acme");
        var both = ErrorSpan(start: 1000);
        both.Attributes.Add(Attr("exception.type", "AttributeError"));
        both.Attributes.Add(Attr("exception.message", "from the attribute"));
        both.Events.Add(ExceptionEvent("EventError", "from the event", "at Event()"));
        LandSpan("acme", "api", "v1", both);

        var attributesOnly = ErrorSpan(start: 2000);
        attributesOnly.Attributes.Add(Attr("exception.type", "AttributeError"));
        attributesOnly.Attributes.Add(Attr("exception.message", "from the attribute"));
        LandSpan("acme", "api", "v1", attributesOnly);

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(2, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.Equal("AttributeError", issue.ErrorType);
        Assert.Equal(2, issue.Count);

        var first = await q.Query<IngestedSpan>().SingleAsync(sp => sp.StartUnixNano == 1000);
        Assert.Equal(issue.Fingerprint, first.Fingerprint);
        Assert.Equal("AttributeError", first.Attributes["exception.type"]);
        Assert.Equal("from the attribute", first.Attributes["exception.message"]);
        Assert.False(first.Attributes.ContainsKey("exception.stacktrace"));
    }

    [Fact]
    public async Task Resolved_issue_regresses_in_a_later_version()
    {
        await SeedProjectAsync("acme");
        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        LandErrorTrace("acme", "api", "v1", "Boom");
        await evaluator.DrainAsync();

        // A human resolves it in v1 (sequence 1).
        await using (var s = _store.LightweightSession())
        {
            var issue = await s.Query<Issue>().SingleAsync();
            issue.Status = IssueStatus.Resolved;
            issue.ResolvedInVersionSequence = issue.FirstSeenVersionSequence;
            s.Store(issue);
            await s.SaveChangesAsync();
        }

        // It recurs in v2 (sequence 2) -> regressed.
        LandErrorTrace("acme", "api", "v2", "Boom");
        await evaluator.DrainAsync();

        await using var q = _store.QuerySession();
        var regressed = await q.Query<Issue>().SingleAsync();
        Assert.Equal(IssueStatus.Regressed, regressed.Status);
        Assert.Contains(2L, regressed.AffectedVersionSequences);
    }

    /// <summary>
    /// Delegates to the real sink, but the first time it is handed an Issue the projection read from the store, runs
    /// <paramref name="interleave"/> before writing: a human status change landing between the evaluator's read of
    /// the Issue and its write, which is exactly the race TOBS-73 is about.
    /// </summary>
    private sealed class InterleavingSink(IEventSink inner, Func<Task> interleave) : IEventSink
    {
        private bool _interleaved;

        public bool WritesTelemetryTier => inner.WritesTelemetryTier;

        public int Writes { get; private set; }

        public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            Writes++;
            if (!_interleaved && batch.IssueVersions is { Count: > 0 })
            {
                _interleaved = true;
                await interleave();
            }
            await inner.WriteAsync(batch, ct);
        }
    }

    [Theory]
    [InlineData(IssueStatus.Resolved)]
    [InlineData(IssueStatus.Ignored)]
    public async Task A_status_change_racing_an_ingest_pass_keeps_both(IssueStatus status)
    {
        await SeedProjectAsync("acme");
        var reader = new FileSpoolRawBucketReader(_spoolDir);
        LandErrorTrace("acme", "api", "v1", "Boom");
        await new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance).DrainAsync();
        var issueId = await SingleIssueIdAsync();
        var project = await ProjectIdAsync("acme");

        // The next pass reads the Issue, then a human resolves or mutes it, then the pass writes.
        var issues = new MartenIssueStore(_store);
        var sink = new InterleavingSink(new MartenEventSink(_store), async () =>
            Assert.True(await issues.SetStatusAsync(project, issueId, status)));
        LandErrorTrace("acme", "api", "v1", "Boom");
        var stats = await new IngestEvaluator(_store, reader, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();

        Assert.Equal(1, stats.Admitted);
        // The stale write was refused and the event re-projected on top of the status change.
        Assert.Equal(2, sink.Writes);
        await using var q = _store.QuerySession();
        var issue = await q.LoadAsync<Issue>(issueId);
        Assert.Equal(status, issue!.Status);
        Assert.Equal(2, issue.Count);
        Assert.Equal(status == IssueStatus.Resolved ? 1L : null, issue.ResolvedInVersionSequence);
        // The refused attempt wrote nothing: one span per event, not one per attempt.
        Assert.Equal(2, await q.Query<IngestedSpan>().CountAsync());
        // Every read path agrees, through the same store the API serves.
        Assert.Equal(issueId, Assert.Single(await issues.ListAsync(project, status)).Id);
        Assert.Empty(await issues.ListAsync(project, IssueStatus.Unresolved));
    }

    [Fact]
    public async Task A_resolve_racing_a_recurrence_in_a_later_version_still_regresses()
    {
        await SeedProjectAsync("acme");
        var reader = new FileSpoolRawBucketReader(_spoolDir);
        LandErrorTrace("acme", "api", "v1", "Boom");
        await new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance).DrainAsync();
        var issueId = await SingleIssueIdAsync();
        var project = await ProjectIdAsync("acme");

        // The v2 pass reads the still-unresolved Issue, a human resolves it in v1, then the pass writes. Re-projected
        // on top of the resolve, the v2 recurrence is a regression, and alerts as one.
        var issues = new MartenIssueStore(_store);
        var sink = new InterleavingSink(new MartenEventSink(_store), async () =>
            Assert.True(await issues.SetStatusAsync(project, issueId, IssueStatus.Resolved, resolvedInVersionSequence: 1)));
        LandErrorTrace("acme", "api", "v2", "Boom");
        await new IngestEvaluator(_store, reader, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();

        await using var q = _store.QuerySession();
        var issue = await q.LoadAsync<Issue>(issueId);
        Assert.Equal(IssueStatus.Regressed, issue!.Status);
        Assert.Equal(1L, issue.ResolvedInVersionSequence);
        Assert.Equal(2, issue.Count);
        // v2 was first seen on the refused attempt; the re-projection reused the sequence it took then (TOBS-136).
        Assert.Equal(2, (await q.Query<ServiceVersion>().SingleAsync(v => v.VersionString == "v2")).Sequence);
        Assert.Equal(
            [Tamp.Observer.Alerting.AlertKind.NewIssue, Tamp.Observer.Alerting.AlertKind.RegressedIssue],
            (await OutboxAlertsAsync()).Select(a => a.Kind));
    }

    [Fact]
    public async Task Status_changes_and_ingest_passes_racing_on_one_issue_all_land()
    {
        await SeedProjectAsync("acme");
        var reader = new FileSpoolRawBucketReader(_spoolDir);
        LandErrorTrace("acme", "api", "v1", "Boom");
        var evaluator = new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        await evaluator.DrainAsync();
        var issueId = await SingleIssueIdAsync();
        var project = await ProjectIdAsync("acme");

        const int passes = 40;
        for (var i = 0; i < passes; i++)
            LandErrorTrace("acme", "api", "v1", "Boom");

        // A person cycling the status while the evaluator drains passes over the same Issue, ending on Resolved.
        var issues = new MartenIssueStore(_store);
        IssueStatus[] cycle = [IssueStatus.Ignored, IssueStatus.Unresolved, IssueStatus.Resolved];
        var human = Task.Run(async () =>
        {
            for (var i = 0; i < 30; i++)
                Assert.True(await issues.SetStatusAsync(project, issueId, cycle[i % cycle.Length]));
        });
        var ingest = Task.Run(() => evaluator.DrainAsync());
        await Task.WhenAll(human, ingest);

        Assert.Equal(passes, (await ingest).Admitted);
        await using var q = _store.QuerySession();
        var issue = await q.LoadAsync<Issue>(issueId);
        Assert.Equal(passes + 1, issue!.Count);
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }

    /// <summary>TOBS-116: an event the evaluator can read but not delete is admitted exactly once however many drains
    /// pass over it, the fault is recorded for the Storage and health page, and both clear once the delete is
    /// permitted.</summary>
    [Fact]
    public async Task An_undeletable_spool_event_is_admitted_once_and_reported_until_deleted()
    {
        await SeedProjectAsync("acme");
        var denyDeletes = true;
        var reader = new FileSpoolRawBucketReader(_spoolDir, NullLogger.Instance, timeProvider: null, path =>
        {
            if (denyDeletes)
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            File.Delete(path);
        })
        {
            RetryInterval = TimeSpan.Zero, // retry on every drain
        };
        var evaluator = new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        LandErrorTrace("acme", "api", "v1", "Boom");
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        for (var pass = 0; pass < 3; pass++)
            Assert.Equal(new DrainStats(0, 0), await evaluator.DrainAsync());

        Assert.Equal(2, Directory.GetFiles(_spoolDir).Length); // still on disk, but consumed
        await using (var q = _store.QuerySession())
        {
            Assert.Equal(1, (await q.Query<Issue>().SingleAsync()).Count);
            Assert.Single(await q.Query<IngestedSpan>().ToListAsync());
            var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
            Assert.NotNull(status);
            Assert.Equal(1, status.HeldItems);
            Assert.NotNull(status.FaultSince);
            Assert.Contains("denied", status.LastError, StringComparison.Ordinal);
            Assert.False(status.AdmissionPaused);
        }

        denyDeletes = false;
        Assert.Equal(new DrainStats(0, 0), await evaluator.DrainAsync());

        Assert.Empty(Directory.GetFiles(_spoolDir));
        await using (var q = _store.QuerySession())
        {
            Assert.Equal(1, (await q.Query<Issue>().SingleAsync()).Count);
            var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
            Assert.NotNull(status);
            Assert.Equal(0, status.HeldItems);
            Assert.Null(status.LastError);
        }
    }

    /// <summary>TOBS-118: an unreadable spool file does not stop the drain, an orphan past the grace period is removed,
    /// and both are recorded for the Storage and health page; the unreadable event is admitted once it can be
    /// read.</summary>
    [Fact]
    public async Task An_unreadable_file_and_an_orphan_are_reported_and_the_rest_of_the_spool_drains()
    {
        await SeedProjectAsync("acme");
        LandErrorTrace("acme", "api", "v1", "Locked");
        var lockedEnvelope = Assert.Single(Directory.GetFiles(_spoolDir, "*.json"));
        LandErrorTrace("acme", "api", "v1", "Boom");
        var orphan = Path.Combine(_spoolDir, "0123.traces.otlp");
        File.WriteAllBytes(orphan, [1, 2, 3]);
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow - TimeSpan.FromHours(1));

        var locked = true;
        var reader = new FileSpoolRawBucketReader(_spoolDir, NullLogger.Instance, timeProvider: null, File.Delete,
            path => locked && path == lockedEnvelope ? throw new IOException("the file is locked") : File.ReadAllBytes(path));
        var evaluator = new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        Assert.False(File.Exists(orphan));
        Assert.Equal([lockedEnvelope], Directory.GetFiles(_spoolDir, "*.json"));
        await using (var q = _store.QuerySession())
        {
            var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
            Assert.NotNull(status);
            Assert.True(status.IsFaulted);
            Assert.Equal((1, 0, 0, 1L), (status.UnreadableItems, status.UndeletableOrphans, status.HeldItems, status.OrphansRemoved));
            Assert.NotNull(status.FaultSince);
            Assert.NotNull(status.LastOrphanRemovedAt);
            Assert.Contains("locked", status.LastError, StringComparison.Ordinal);
        }

        locked = false;
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        Assert.Empty(Directory.GetFiles(_spoolDir));
        await using (var q = _store.QuerySession())
        {
            var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
            Assert.NotNull(status);
            Assert.False(status.IsFaulted);
            Assert.Equal((0, 1L), (status.UnreadableItems, status.OrphansRemoved));
            Assert.Null(status.FaultSince);
            Assert.Null(status.LastError);
        }
    }

    /// <summary>TOBS-123: a malformed envelope and one naming a payload outside the spool are reported and never
    /// admitted, the payload outside is never touched, a spool directory that cannot be listed is reported without
    /// failing the drain, and the report clears once the spool lists again and the envelopes are gone.</summary>
    [Fact]
    public async Task Malformed_and_rejected_envelopes_and_an_unlistable_spool_are_reported_and_the_drain_keeps_running()
    {
        await SeedProjectAsync("acme");
        LandErrorTrace("acme", "api", "v1", "Boom");
        var malformed = Path.Combine(_spoolDir, "0001.traces.json");
        File.WriteAllText(malformed, "{ not json");
        var outside = _spoolDir + "-outside.otlp";
        File.WriteAllBytes(outside, [1, 2, 3]);
        var rejected = Path.Combine(_spoolDir, "0002.traces.json");
        File.WriteAllBytes(rejected, JsonSerializer.SerializeToUtf8Bytes(new RawEnvelope
        {
            ReceiptId = "0002",
            ReceivedAt = DateTimeOffset.UtcNow,
            Signal = "traces",
            PayloadFile = "../" + Path.GetFileName(outside),
        }));

        try
        {
            var unlistable = false;
            var reader = new FileSpoolRawBucketReader(_spoolDir, NullLogger.Instance, timeProvider: null, File.Delete,
                readFile: null,
                listFiles: dir => unlistable
                    ? throw new UnauthorizedAccessException($"Access to the path '{dir}' is denied.")
                    : new DirectoryInfo(dir).EnumerateFiles().ToList());
            var evaluator = new IngestEvaluator(_store, reader, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

            Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
            Assert.True(File.Exists(malformed));
            Assert.True(File.Exists(rejected));
            Assert.True(File.Exists(outside));
            await using (var q = _store.QuerySession())
            {
                var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
                Assert.NotNull(status);
                Assert.True(status.IsFaulted);
                Assert.Equal((1, 1, false), (status.MalformedItems, status.UnsafePayloadPaths, status.SpoolUnreadable));
                Assert.NotNull(status.FaultSince);
                Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
            }

            unlistable = true;
            Assert.Equal(new DrainStats(0, 0), await evaluator.DrainAsync()); // reported, not thrown
            await using (var q = _store.QuerySession())
            {
                var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
                Assert.NotNull(status);
                Assert.True(status.SpoolUnreadable);
                Assert.True(status.IsFaulted);
                Assert.Contains("denied", status.LastError, StringComparison.Ordinal);
            }

            // Listable again, and an operator removed the two envelopes: the report clears.
            unlistable = false;
            File.Delete(malformed);
            File.Delete(rejected);
            Assert.Equal(new DrainStats(0, 0), await evaluator.DrainAsync());
            await using (var q = _store.QuerySession())
            {
                var status = await q.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId);
                Assert.NotNull(status);
                Assert.False(status.IsFaulted);
                Assert.Equal((0, 0, false), (status.MalformedItems, status.UnsafePayloadPaths, status.SpoolUnreadable));
                Assert.Null(status.FaultSince);
                Assert.Null(status.LastError);
            }
            Assert.True(File.Exists(outside));
        }
        finally
        {
            File.Delete(outside);
        }
    }

    private async Task<Guid> SingleIssueIdAsync()
    {
        await using var q = _store.QuerySession();
        return (await q.Query<Issue>().SingleAsync()).Id;
    }

    private async Task<Guid> ProjectIdAsync(string key)
    {
        await using var q = _store.QuerySession();
        return (await q.Query<Project>().SingleAsync(p => p.Key == key)).Id;
    }

    private void LandErrorTrace(string projectKey, string service, string version, string exceptionType)
    {
        var resource = BuildResource(projectKey, service, version, "prod");
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /x",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 1100,
            Status = new Status { Code = Status.Types.StatusCode.Error, Message = "boom" },
        };
        span.Attributes.Add(new KeyValue { Key = ResourceKeys.ExceptionType, Value = new AnyValue { StringValue = exceptionType } });
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };
        Land("traces", data.ToByteArray());
    }

    private static Span ErrorSpan(ulong start) => new()
    {
        TraceId = ByteString.CopyFrom(new byte[16]),
        SpanId = ByteString.CopyFrom(new byte[8]),
        Name = "POST /checkout",
        Kind = Span.Types.SpanKind.Server,
        StartTimeUnixNano = start,
        EndTimeUnixNano = start + 100,
        Status = new Status { Code = Status.Types.StatusCode.Error, Message = ExMessage },
    };

    private static Span.Types.Event ExceptionEvent(string type, string message, string stack)
    {
        var e = new Span.Types.Event { Name = "exception", TimeUnixNano = 1050 };
        e.Attributes.Add(Attr("exception.type", type));
        e.Attributes.Add(Attr("exception.message", message));
        e.Attributes.Add(Attr("exception.stacktrace", stack));
        return e;
    }

    private void LandSpan(string projectKey, string service, string version, Span span)
    {
        var data = new TracesData
        {
            ResourceSpans =
            {
                new ResourceSpans
                {
                    Resource = BuildResource(projectKey, service, version, "prod"),
                    ScopeSpans = { new ScopeSpans { Spans = { span } } },
                },
            },
        };
        Land("traces", data.ToByteArray());
    }

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private void LandTraces(string? projectKey, string service, string version, string environment, string? instance = null)
    {
        var resource = BuildResource(projectKey, service, version, environment, instance);
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /checkout",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 1250,
            Status = new Status { Code = Status.Types.StatusCode.Ok },
        };
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };
        Land("traces", data.ToByteArray());
    }

    private void LandLogs(string projectKey, string service, string version, string environment, string body, string? instance = null)
    {
        var resource = BuildResource(projectKey, service, version, environment, instance);
        var record = new LogRecord
        {
            TimeUnixNano = 2000,
            SeverityNumber = SeverityNumber.Info,
            SeverityText = "INFO",
            Body = new AnyValue { StringValue = body },
        };
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };
        Land("logs", data.ToByteArray());
    }

    private void LandErrorLog(string projectKey, string service, string body, string? exceptionMessage)
    {
        var record = new LogRecord
        {
            TimeUnixNano = 2000,
            SeverityNumber = SeverityNumber.Error,
            SeverityText = "ERROR",
            Body = new AnyValue { StringValue = body },
        };
        record.Attributes.Add(Attr("client.kind", "script"));
        if (exceptionMessage is not null)
            record.Attributes.Add(Attr(ResourceKeys.ExceptionMessage, exceptionMessage));
        var data = new LogsData
        {
            ResourceLogs =
            {
                new ResourceLogs
                {
                    Resource = BuildResource(projectKey, service, "v1", "prod"),
                    ScopeLogs = { new ScopeLogs { LogRecords = { record } } },
                },
            },
        };
        Land("logs", data.ToByteArray());
    }

    private void LandExceptionLog(string projectKey, string service, string type, string message, string stack)
    {
        var record = new LogRecord
        {
            TimeUnixNano = 2000,
            SeverityNumber = SeverityNumber.Error,
            SeverityText = "Error",
            Body = new AnyValue { StringValue = "Unhandled exception in circuit 'abc123'." },
        };
        record.Attributes.Add(Attr(ResourceKeys.ExceptionType, type));
        record.Attributes.Add(Attr(ResourceKeys.ExceptionMessage, message));
        record.Attributes.Add(Attr(ResourceKeys.ExceptionStacktrace, stack));
        var data = new LogsData
        {
            ResourceLogs =
            {
                new ResourceLogs
                {
                    Resource = BuildResource(projectKey, service, "v1", "prod"),
                    ScopeLogs = { new ScopeLogs { LogRecords = { record } } },
                },
            },
        };
        Land("logs", data.ToByteArray());
    }

    private static Resource BuildResource(string? projectKey, string service, string version, string environment, string? instance = null)
    {
        var resource = new Resource();
        if (projectKey is not null)
            resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, version));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, environment));
        if (instance is not null)
            resource.Attributes.Add(Attr(ResourceKeys.ServiceInstanceId, instance));
        return resource;
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };

    private void Land(string signal, byte[] payload)
    {
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.{signal}.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);

        var env = new RawEnvelope
        {
            ReceiptId = id,
            ReceivedAt = DateTimeOffset.UtcNow,
            Source = "otlp",
            Signal = signal,
            Format = "otlp-proto",
            PayloadFile = payloadName,
            PayloadBytes = payload.Length,
        };
        // Envelope last, mirroring the exporter's completeness ordering.
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.{signal}.json"), JsonSerializer.SerializeToUtf8Bytes(env));
    }
}
