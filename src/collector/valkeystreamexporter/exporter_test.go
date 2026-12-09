package valkeystreamexporter

import (
	"context"
	"encoding/json"
	"errors"
	"strings"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/component/componenttest"
	"go.opentelemetry.io/collector/consumer/consumererror"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/pdata/plog"
	"go.opentelemetry.io/collector/pdata/pmetric"
	"go.opentelemetry.io/collector/pdata/ptrace"
	"go.uber.org/zap"
)

// The exporter is tested against miniredis, an in-process server speaking the Redis protocol (XADD,
// XRANGE, PING), so the assertions are about the stream entries the .NET reader will actually see,
// with no container or network dependency.

const testStream = "test.raw"

func startedExporter(t *testing.T) (*valkeyExporter, *miniredis.Miniredis) {
	t.Helper()
	srv := miniredis.RunT(t)
	e := newExporter(&Config{Addr: srv.Addr(), StreamKey: testStream, Source: "otlp"}, testSettings())
	if err := e.start(context.Background(), componenttest.NewNopHost()); err != nil {
		t.Fatalf("start: %v", err)
	}
	t.Cleanup(func() { _ = e.shutdown(context.Background()) })
	return e, srv
}

func testSettings() exporter.Settings {
	return exporter.Settings{
		ID:                component.NewID(componentType),
		TelemetrySettings: componenttest.NewNopTelemetrySettings(),
		BuildInfo:         component.NewDefaultBuildInfo(),
	}
}

// onlyEntry reads the stream and requires exactly one entry, returning its envelope and payload.
func onlyEntry(t *testing.T, srv *miniredis.Miniredis) (envelope, []byte) {
	t.Helper()
	entries, err := srv.Stream(testStream)
	if err != nil {
		t.Fatalf("read stream: %v", err)
	}
	if len(entries) != 1 {
		t.Fatalf("stream has %d entries, want 1", len(entries))
	}
	fields := map[string]string{}
	vals := entries[0].Values
	for i := 0; i+1 < len(vals); i += 2 {
		fields[vals[i]] = vals[i+1]
	}
	var env envelope
	if err := json.Unmarshal([]byte(fields[envelopeField]), &env); err != nil {
		t.Fatalf("envelope unmarshal: %v (fields %v)", err, fields)
	}
	return env, []byte(fields[payloadField])
}

func TestPushTracesLandsEnvelopeAndCanonicalPayload(t *testing.T) {
	e, srv := startedExporter(t)

	td := ptrace.NewTraces()
	span := td.ResourceSpans().AppendEmpty().ScopeSpans().AppendEmpty().Spans().AppendEmpty()
	span.SetName("GET /checkout")

	if err := e.pushTraces(context.Background(), td); err != nil {
		t.Fatalf("pushTraces: %v", err)
	}

	env, payload := onlyEntry(t, srv)
	if env.Signal != "traces" || env.Source != "otlp" || env.Format != "otlp-proto" {
		t.Fatalf("unexpected envelope: %+v", env)
	}
	if env.PayloadBytes != len(payload) {
		t.Fatalf("payload_bytes = %d, want %d", env.PayloadBytes, len(payload))
	}
	if len(env.ReceiptID) != 32 {
		t.Fatalf("receipt id %q is not 32 hex chars", env.ReceiptID)
	}
	if _, err := time.Parse(time.RFC3339Nano, env.ReceivedAt); err != nil {
		t.Fatalf("received_at %q is not RFC3339: %v", env.ReceivedAt, err)
	}
	// The stream tier carries the bytes inline; payload_file only applies to the file tier.
	if env.PayloadFile != "" {
		t.Fatalf("payload_file = %q, want empty on the stream tier", env.PayloadFile)
	}

	// The payload must be the OTLP protobuf the reader decodes, not some other serialization.
	got, err := (&ptrace.ProtoUnmarshaler{}).UnmarshalTraces(payload)
	if err != nil {
		t.Fatalf("payload is not OTLP traces protobuf: %v", err)
	}
	if name := got.ResourceSpans().At(0).ScopeSpans().At(0).Spans().At(0).Name(); name != "GET /checkout" {
		t.Fatalf("span name round-tripped as %q", name)
	}
}

func TestPushMetricsLandsMetricsSignal(t *testing.T) {
	e, srv := startedExporter(t)

	md := pmetric.NewMetrics()
	md.ResourceMetrics().AppendEmpty().ScopeMetrics().AppendEmpty().Metrics().AppendEmpty().SetName("queue.depth")

	if err := e.pushMetrics(context.Background(), md); err != nil {
		t.Fatalf("pushMetrics: %v", err)
	}

	env, payload := onlyEntry(t, srv)
	if env.Signal != "metrics" {
		t.Fatalf("signal = %q, want metrics", env.Signal)
	}
	got, err := (&pmetric.ProtoUnmarshaler{}).UnmarshalMetrics(payload)
	if err != nil {
		t.Fatalf("payload is not OTLP metrics protobuf: %v", err)
	}
	if got.MetricCount() != 1 {
		t.Fatalf("metric count = %d, want 1", got.MetricCount())
	}
}

func TestPushLogsLandsLogsSignal(t *testing.T) {
	e, srv := startedExporter(t)

	ld := plog.NewLogs()
	ld.ResourceLogs().AppendEmpty().ScopeLogs().AppendEmpty().LogRecords().AppendEmpty().Body().SetStr("hello")

	if err := e.pushLogs(context.Background(), ld); err != nil {
		t.Fatalf("pushLogs: %v", err)
	}

	env, payload := onlyEntry(t, srv)
	if env.Signal != "logs" {
		t.Fatalf("signal = %q, want logs", env.Signal)
	}
	got, err := (&plog.ProtoUnmarshaler{}).UnmarshalLogs(payload)
	if err != nil {
		t.Fatalf("payload is not OTLP logs protobuf: %v", err)
	}
	if body := got.ResourceLogs().At(0).ScopeLogs().At(0).LogRecords().At(0).Body().Str(); body != "hello" {
		t.Fatalf("log body round-tripped as %q", body)
	}
}

func TestEachBatchGetsItsOwnEntryAndReceipt(t *testing.T) {
	e, srv := startedExporter(t)

	for i := 0; i < 3; i++ {
		if err := e.pushLogs(context.Background(), plog.NewLogs()); err != nil {
			t.Fatalf("pushLogs: %v", err)
		}
	}

	entries, err := srv.Stream(testStream)
	if err != nil {
		t.Fatalf("read stream: %v", err)
	}
	if len(entries) != 3 {
		t.Fatalf("stream has %d entries, want 3", len(entries))
	}
	seen := map[string]bool{}
	for _, en := range entries {
		for i := 0; i+1 < len(en.Values); i += 2 {
			if en.Values[i] != envelopeField {
				continue
			}
			var env envelope
			if err := json.Unmarshal([]byte(en.Values[i+1]), &env); err != nil {
				t.Fatalf("envelope unmarshal: %v", err)
			}
			if seen[env.ReceiptID] {
				t.Fatalf("duplicate receipt id %q across batches", env.ReceiptID)
			}
			seen[env.ReceiptID] = true
		}
	}
	if len(seen) != 3 {
		t.Fatalf("found %d envelopes, want 3", len(seen))
	}
}

func TestLandFailureIsReturnedSoTheQueueRetries(t *testing.T) {
	e, srv := startedExporter(t)
	srv.Close()

	// Returning nil would ack a batch that never landed; the error is what makes the exporterhelper
	// retry stage resend it.
	if err := e.pushTraces(context.Background(), ptrace.NewTraces()); err == nil {
		t.Fatal("pushTraces against a closed server returned nil, which would ack a lost batch")
	}
}

// failingMarshaler stands in for all three signal marshalers and always fails.
type failingMarshaler struct{}

var errMarshal = errors.New("marshal failed")

func (failingMarshaler) MarshalTraces(ptrace.Traces) ([]byte, error)    { return nil, errMarshal }
func (failingMarshaler) MarshalMetrics(pmetric.Metrics) ([]byte, error) { return nil, errMarshal }
func (failingMarshaler) MarshalLogs(plog.Logs) ([]byte, error)          { return nil, errMarshal }

func TestMarshalFailureIsReturnedAndNothingLands(t *testing.T) {
	e, srv := startedExporter(t)
	e.tracesM, e.metricsM, e.logsM = failingMarshaler{}, failingMarshaler{}, failingMarshaler{}
	ctx := context.Background()

	for name, push := range map[string]func() error{
		"traces":  func() error { return e.pushTraces(ctx, ptrace.NewTraces()) },
		"metrics": func() error { return e.pushMetrics(ctx, pmetric.NewMetrics()) },
		"logs":    func() error { return e.pushLogs(ctx, plog.NewLogs()) },
	} {
		if err := push(); !errors.Is(err, errMarshal) || !consumererror.IsPermanent(err) {
			t.Fatalf("%s: err = %v, want the marshal error marked permanent (retrying cannot fix it)", name, err)
		}
	}
	if srv.Exists(testStream) {
		t.Fatal("a batch that failed to serialize still produced a stream entry")
	}
}

func TestStartFailsWhenValkeyIsUnreachable(t *testing.T) {
	srv := miniredis.RunT(t)
	addr := srv.Addr()
	srv.Close()

	e := newExporter(&Config{Addr: addr, StreamKey: testStream}, testSettings())
	t.Cleanup(func() { _ = e.shutdown(context.Background()) })

	err := e.start(context.Background(), componenttest.NewNopHost())
	if err == nil {
		t.Fatal("start succeeded against an unreachable server")
	}
	if !strings.Contains(err.Error(), addr) {
		t.Fatalf("start error %q does not name the address", err)
	}
}

func TestShutdownWithoutStartIsANoop(t *testing.T) {
	e := newExporter(&Config{Addr: "localhost:0", StreamKey: testStream}, testSettings())
	if err := e.shutdown(context.Background()); err != nil {
		t.Fatalf("shutdown before start: %v", err)
	}
}

func TestShutdownClosesTheClient(t *testing.T) {
	e, _ := startedExporter(t)
	if err := e.shutdown(context.Background()); err != nil {
		t.Fatalf("shutdown: %v", err)
	}
	if err := e.client.Ping(context.Background()).Err(); err == nil {
		t.Fatal("client still usable after shutdown")
	}
}

func TestReceiptIDsAreUnique(t *testing.T) {
	seen := map[string]bool{}
	for i := 0; i < 100; i++ {
		id, err := newReceiptID()
		if err != nil {
			t.Fatalf("newReceiptID: %v", err)
		}
		if len(id) != 32 {
			t.Fatalf("receipt id length = %d, want 32", len(id))
		}
		if seen[id] {
			t.Fatalf("duplicate receipt id %q", id)
		}
		seen[id] = true
	}
}

func TestConfigValidate(t *testing.T) {
	if err := (&Config{Addr: "valkey:6379", StreamKey: "s"}).Validate(); err != nil {
		t.Fatalf("valid config rejected: %v", err)
	}
	if err := (&Config{Addr: "", StreamKey: "s"}).Validate(); err == nil {
		t.Fatal("empty addr should be rejected")
	}
	if err := (&Config{Addr: "valkey:6379", StreamKey: ""}).Validate(); err == nil {
		t.Fatal("empty stream_key should be rejected")
	}
}

func TestDefaultConfig(t *testing.T) {
	c, ok := createDefaultConfig().(*Config)
	if !ok {
		t.Fatal("createDefaultConfig did not return *Config")
	}
	if err := c.Validate(); err != nil {
		t.Fatalf("default config does not validate: %v", err)
	}
	// The default stream key is the contract with the evaluator's reader; changing it silently would
	// land data where nothing reads it.
	if c.StreamKey != "tamp.observer.raw" {
		t.Fatalf("default stream_key = %q", c.StreamKey)
	}
	if c.TimeoutConfig.Timeout != 5*time.Second {
		t.Fatalf("default timeout = %v, want 5s", c.TimeoutConfig.Timeout)
	}
	if !c.RetryConfig.Enabled || c.RetryConfig.MaxElapsedTime <= 0 || c.RetryConfig.MaxElapsedTime > 5*time.Minute {
		t.Fatalf("default retry must be on and bounded: %+v", c.RetryConfig)
	}
	if !c.QueueConfig.HasValue() || c.QueueConfig.Get().QueueSize <= 0 || c.QueueConfig.Get().NumConsumers != 1 {
		t.Fatalf("default queue must be on, bounded and single-consumer: %+v", c.QueueConfig)
	}
}

func TestFactoryBuildsAllThreeSignalsAgainstAWorkingServer(t *testing.T) {
	srv := miniredis.RunT(t)
	f := NewFactory()
	if f.Type() != componentType {
		t.Fatalf("factory type = %v, want %v", f.Type(), componentType)
	}
	cfg := f.CreateDefaultConfig().(*Config)
	cfg.Addr = srv.Addr()
	cfg.StreamKey = testStream

	ctx := context.Background()
	set := testSettings()
	set.Logger = zap.NewNop()

	tr, err := f.CreateTraces(ctx, set, cfg)
	if err != nil {
		t.Fatalf("CreateTraces: %v", err)
	}
	me, err := f.CreateMetrics(ctx, set, cfg)
	if err != nil {
		t.Fatalf("CreateMetrics: %v", err)
	}
	lo, err := f.CreateLogs(ctx, set, cfg)
	if err != nil {
		t.Fatalf("CreateLogs: %v", err)
	}

	for _, c := range []component.Component{tr, me, lo} {
		if err := c.Start(ctx, componenttest.NewNopHost()); err != nil {
			t.Fatalf("start: %v", err)
		}
	}
	if err := tr.ConsumeTraces(ctx, ptrace.NewTraces()); err != nil {
		t.Fatalf("ConsumeTraces: %v", err)
	}
	for _, c := range []component.Component{tr, me, lo} {
		if err := c.Shutdown(ctx); err != nil {
			t.Fatalf("shutdown: %v", err)
		}
	}

	entries, err := srv.Stream(testStream)
	if err != nil {
		t.Fatalf("read stream: %v", err)
	}
	if len(entries) != 1 {
		t.Fatalf("stream has %d entries after one ConsumeTraces, want 1", len(entries))
	}
}
