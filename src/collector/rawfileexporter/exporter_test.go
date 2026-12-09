package rawfileexporter

import (
	"context"
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/component/componenttest"
	"go.opentelemetry.io/collector/config/configoptional"
	"go.opentelemetry.io/collector/config/configretry"
	"go.opentelemetry.io/collector/confmap"
	"go.opentelemetry.io/collector/consumer/consumererror"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/exporter/exporterhelper"
	"go.opentelemetry.io/collector/pdata/pcommon"
	"go.opentelemetry.io/collector/pdata/plog"
	"go.opentelemetry.io/collector/pdata/pmetric"
	"go.opentelemetry.io/collector/pdata/ptrace"
)

func testSettings() exporter.Settings {
	return exporter.Settings{
		ID:                component.NewID(componentType),
		TelemetrySettings: componenttest.NewNopTelemetrySettings(),
		BuildInfo:         component.NewDefaultBuildInfo(),
	}
}

func testExporter(dir string) *rawExporter {
	return newRawExporter(&Config{Directory: dir, Source: "otlp"}, testSettings())
}

// oneSpan is a non-empty batch to send through the exporterhelper chain.
func oneSpan() ptrace.Traces {
	td := ptrace.NewTraces()
	td.ResourceSpans().AppendEmpty().ScopeSpans().AppendEmpty().Spans().AppendEmpty().SetName("GET /checkout")
	return td
}

// fastRetry retries quickly so a test sees several attempts without waiting on the production backoff.
func fastRetry(maxElapsed time.Duration) configretry.BackOffConfig {
	r := configretry.NewDefaultBackOffConfig()
	r.InitialInterval = 5 * time.Millisecond
	r.MaxInterval = 20 * time.Millisecond
	r.RandomizationFactor = 0
	r.MaxElapsedTime = maxElapsed
	return r
}

// recordingWriter records the receipt id of every file write attempted (the file name's first
// segment) and fails the writes fail() picks, otherwise writing for real.
type recordingWriter struct {
	mu   sync.Mutex
	ids  []string
	fail func(call int, path string) bool
}

func (w *recordingWriter) write(path string, data []byte) error {
	w.mu.Lock()
	call := len(w.ids)
	w.ids = append(w.ids, strings.SplitN(filepath.Base(path), ".", 2)[0])
	w.mu.Unlock()
	if w.fail(call, path) {
		return errors.New("disk briefly unavailable")
	}
	return writeFileSync(path, data)
}

func (w *recordingWriter) attempts() []string {
	w.mu.Lock()
	defer w.mu.Unlock()
	return append([]string(nil), w.ids...)
}

// startedTraces builds the traces exporter the factory would, around a recording writer, and starts it.
func startedTraces(t *testing.T, c *Config, w *recordingWriter) exporter.Traces {
	t.Helper()
	e := newRawExporter(c, testSettings())
	e.write = w.write
	exp, err := newTraces(context.Background(), testSettings(), c, e)
	if err != nil {
		t.Fatalf("newTraces: %v", err)
	}
	if err := exp.Start(context.Background(), componenttest.NewNopHost()); err != nil {
		t.Fatalf("start: %v", err)
	}
	t.Cleanup(func() { _ = exp.Shutdown(context.Background()) })
	return exp
}

// envelopes reads every envelope in the spool.
func envelopes(t *testing.T, dir string) []envelope {
	t.Helper()
	entries, err := os.ReadDir(dir)
	if err != nil {
		t.Fatalf("read spool: %v", err)
	}
	var out []envelope
	for _, en := range entries {
		if !strings.HasSuffix(en.Name(), ".json") {
			continue
		}
		b, err := os.ReadFile(filepath.Join(dir, en.Name()))
		if err != nil {
			t.Fatalf("read envelope: %v", err)
		}
		var env envelope
		if err := json.Unmarshal(b, &env); err != nil {
			t.Fatalf("envelope unmarshal: %v", err)
		}
		out = append(out, env)
	}
	return out
}

func TestLandWritesPayloadThenEnvelope(t *testing.T) {
	dir := t.TempDir()
	e := testExporter(dir)

	payload := []byte("opaque-otlp-bytes")
	if err := e.land(context.Background(), "traces", payload); err != nil {
		t.Fatalf("land: %v", err)
	}

	var otlpPath, envPath string
	entries, _ := os.ReadDir(dir)
	for _, en := range entries {
		switch {
		case strings.HasSuffix(en.Name(), ".traces.otlp"):
			otlpPath = filepath.Join(dir, en.Name())
		case strings.HasSuffix(en.Name(), ".traces.json"):
			envPath = filepath.Join(dir, en.Name())
		}
	}
	if otlpPath == "" || envPath == "" {
		t.Fatalf("expected payload + envelope files, got %v", entries)
	}

	gotPayload, _ := os.ReadFile(otlpPath)
	if string(gotPayload) != string(payload) {
		t.Fatalf("payload mismatch: %q", gotPayload)
	}

	var env envelope
	b, _ := os.ReadFile(envPath)
	if err := json.Unmarshal(b, &env); err != nil {
		t.Fatalf("envelope unmarshal: %v", err)
	}
	if env.Signal != "traces" || env.Source != "otlp" || env.Format != "otlp-proto" {
		t.Fatalf("unexpected envelope: %+v", env)
	}
	if env.PayloadBytes != len(payload) {
		t.Fatalf("payload_bytes = %d, want %d", env.PayloadBytes, len(payload))
	}
	if env.ReceiptID == "" || env.ReceivedAt == "" {
		t.Fatalf("missing receipt id or received-at: %+v", env)
	}
	if env.PayloadFile != filepath.Base(otlpPath) {
		t.Fatalf("payload_file = %q, want %q", env.PayloadFile, filepath.Base(otlpPath))
	}
}

func TestLandUsesTheReceiptIDInTheContext(t *testing.T) {
	dir := t.TempDir()
	ctx, err := withReceipt(context.Background())
	if err != nil {
		t.Fatalf("withReceipt: %v", err)
	}
	want, _ := receiptFrom(ctx)

	if err := testExporter(dir).land(ctx, "logs", []byte("x")); err != nil {
		t.Fatalf("land: %v", err)
	}
	envs := envelopes(t, dir)
	if len(envs) != 1 || envs[0].ReceiptID != want {
		t.Fatalf("envelopes = %+v, want one with receipt %q", envs, want)
	}
}

// TestRetriedBatchKeepsItsReceiptID is the TOBS-190 guarantee: a landing that fails and is retried by
// the exporterhelper retry stage (directly, and through the in-memory queue) writes every attempt
// under the one receipt id, so the spool ends with a single pair and nothing for the evaluator to admit
// twice.
func TestRetriedBatchKeepsItsReceiptID(t *testing.T) {
	waited := defaultQueueConfig()
	waited.Get().WaitForResult = true // ConsumeTraces reports the outcome

	for name, queue := range map[string]configoptional.Optional[exporterhelper.QueueBatchConfig]{
		"no queue":                 configoptional.None[exporterhelper.QueueBatchConfig](),
		"memory queue, waited":     waited,
		"default queue, async ack": defaultQueueConfig(), // ConsumeTraces acks at once; the retry runs behind it
	} {
		t.Run(name, func(t *testing.T) {
			dir := t.TempDir()
			c := &Config{
				TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
				QueueConfig:   queue,
				RetryConfig:   fastRetry(5 * time.Second),
				Directory:     dir,
				Source:        "otlp",
			}
			// Fail the first envelope write (the payload of that attempt already landed) and the next
			// payload write: two failed attempts, then one that succeeds.
			w := &recordingWriter{fail: func(call int, _ string) bool { return call == 1 || call == 2 }}
			exp := startedTraces(t, c, w)

			if err := exp.ConsumeTraces(context.Background(), oneSpan()); err != nil {
				t.Fatalf("ConsumeTraces after a transient failure: %v", err)
			}
			// The async case acks before landing: wait for the final envelope to be renamed into place.
			for deadline := time.Now().Add(5 * time.Second); time.Now().Before(deadline); time.Sleep(5 * time.Millisecond) {
				if done, _ := filepath.Glob(filepath.Join(dir, "*.json")); len(done) > 0 {
					break
				}
			}

			ids := w.attempts()
			if len(ids) != 5 {
				t.Fatalf("writes = %d (%v), want 5: payload+failed envelope, failed payload, payload+envelope", len(ids), ids)
			}
			for _, id := range ids {
				if id != ids[0] {
					t.Fatalf("attempts used different receipt ids %v; a retry must reuse the batch's id", ids)
				}
			}
			envs := envelopes(t, dir)
			if len(envs) != 1 || envs[0].ReceiptID != ids[0] {
				t.Fatalf("spool envelopes = %+v, want exactly one with receipt %q", envs, ids[0])
			}
			otlp, _ := filepath.Glob(filepath.Join(dir, "*.otlp"))
			if len(otlp) != 1 {
				t.Fatalf("spool payloads = %v, want exactly one (a retry overwrites, it does not add)", otlp)
			}
		})
	}
}

func TestPermanentLandingFailureGivesUpWithinTheBound(t *testing.T) {
	dir := t.TempDir()
	bound := 300 * time.Millisecond
	c := &Config{
		TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
		RetryConfig:   fastRetry(bound),
		Directory:     dir,
	}
	w := &recordingWriter{fail: func(int, string) bool { return true }}
	exp := startedTraces(t, c, w)

	start := time.Now()
	err := exp.ConsumeTraces(context.Background(), oneSpan())
	elapsed := time.Since(start)

	if err == nil {
		t.Fatal("a landing that never succeeds was acked")
	}
	if elapsed > bound+2*time.Second {
		t.Fatalf("gave up after %v, want within the %v bound (plus slack)", elapsed, bound)
	}
	ids := w.attempts()
	if len(ids) < 2 {
		t.Fatalf("attempts = %d, want the landing retried before giving up", len(ids))
	}
	for _, id := range ids {
		if id != ids[0] {
			t.Fatalf("attempts used different receipt ids %v", ids)
		}
	}
	if envs := envelopes(t, dir); len(envs) != 0 {
		t.Fatalf("a failed landing left envelopes %+v", envs)
	}
}

func TestEachBatchGetsItsOwnReceiptID(t *testing.T) {
	dir := t.TempDir()
	c := &Config{TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(), RetryConfig: fastRetry(time.Second), Directory: dir}
	exp := startedTraces(t, c, &recordingWriter{fail: func(int, string) bool { return false }})

	for i := 0; i < 3; i++ {
		if err := exp.ConsumeTraces(context.Background(), oneSpan()); err != nil {
			t.Fatalf("ConsumeTraces: %v", err)
		}
	}
	seen := map[string]bool{}
	for _, env := range envelopes(t, dir) {
		seen[env.ReceiptID] = true
	}
	if len(seen) != 3 {
		t.Fatalf("3 batches landed under %d distinct receipt ids, want 3", len(seen))
	}
}

// failingMarshaler stands in for all three signal marshalers and always fails.
type failingMarshaler struct{}

var errMarshal = errors.New("marshal failed")

func (failingMarshaler) MarshalTraces(ptrace.Traces) ([]byte, error)    { return nil, errMarshal }
func (failingMarshaler) MarshalMetrics(pmetric.Metrics) ([]byte, error) { return nil, errMarshal }
func (failingMarshaler) MarshalLogs(plog.Logs) ([]byte, error)          { return nil, errMarshal }

func TestMarshalFailureIsPermanent(t *testing.T) {
	e := testExporter(t.TempDir())
	e.tracesM, e.metricsM, e.logsM = failingMarshaler{}, failingMarshaler{}, failingMarshaler{}
	ctx := context.Background()

	for name, push := range map[string]func() error{
		"traces":  func() error { return e.pushTraces(ctx, ptrace.NewTraces()) },
		"metrics": func() error { return e.pushMetrics(ctx, pmetric.NewMetrics()) },
		"logs":    func() error { return e.pushLogs(ctx, plog.NewLogs()) },
	} {
		err := push()
		if !errors.Is(err, errMarshal) || !consumererror.IsPermanent(err) {
			t.Fatalf("%s: err = %v, want the marshal error marked permanent (retrying cannot fix it)", name, err)
		}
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
	if err := (&Config{Directory: "spool"}).Validate(); err != nil {
		t.Fatalf("valid config rejected: %v", err)
	}
	if err := (&Config{Directory: ""}).Validate(); err == nil {
		t.Fatal("empty directory should be rejected")
	}
}

// unmarshalOverDefaults applies a YAML-shaped map over the default config, as the collector does.
func unmarshalOverDefaults(t *testing.T, raw map[string]any) *Config {
	t.Helper()
	c := createDefaultConfig().(*Config)
	if err := confmap.NewFromStringMap(raw).Unmarshal(c); err != nil {
		t.Fatalf("unmarshal: %v", err)
	}
	return c
}

func TestQueueSettingsThatWouldLoseTheReceiptIDAreRefused(t *testing.T) {
	storage := unmarshalOverDefaults(t, map[string]any{"sending_queue": map[string]any{"storage": "file_storage"}})
	if err := storage.Validate(); !errors.Is(err, errPersistentQueue) {
		t.Fatalf("persistent queue: err = %v, want errPersistentQueue", err)
	}
	batch := unmarshalOverDefaults(t, map[string]any{"sending_queue": map[string]any{"batch": map[string]any{"flush_timeout": "1s"}}})
	if err := batch.Validate(); !errors.Is(err, errQueueBatch) {
		t.Fatalf("queue batching: err = %v, want errQueueBatch", err)
	}
	tuned := unmarshalOverDefaults(t, map[string]any{
		"timeout":          "2s",
		"sending_queue":    map[string]any{"queue_size": 20, "num_consumers": 2},
		"retry_on_failure": map[string]any{"max_elapsed_time": "30s"},
	})
	if err := tuned.Validate(); err != nil {
		t.Fatalf("tuned in-memory queue and retry rejected: %v", err)
	}
	if tuned.TimeoutConfig.Timeout != 2*time.Second || tuned.QueueConfig.Get().QueueSize != 20 ||
		tuned.RetryConfig.MaxElapsedTime != 30*time.Second || !tuned.RetryConfig.Enabled {
		t.Fatalf("tuned settings not applied: %+v", tuned)
	}
	off := unmarshalOverDefaults(t, map[string]any{"sending_queue": map[string]any{"enabled": false}})
	if err := off.Validate(); err != nil || off.QueueConfig.HasValue() {
		t.Fatalf("disabling the queue: err = %v, queue still on = %v", err, off.QueueConfig.HasValue())
	}
}

func TestDefaultConfig(t *testing.T) {
	c, ok := createDefaultConfig().(*Config)
	if !ok {
		t.Fatal("createDefaultConfig did not return *Config")
	}
	if c.Directory == "" || c.Source == "" {
		t.Fatalf("default config has empty fields: %+v", c)
	}
	if err := c.Validate(); err != nil {
		t.Fatalf("default config does not validate: %v", err)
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

func TestFactoryBuildsAllThreeSignals(t *testing.T) {
	f := NewFactory()
	cfg := f.CreateDefaultConfig().(*Config)
	cfg.Directory = t.TempDir()
	ctx := context.Background()
	set := testSettings()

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
	if err := tr.ConsumeTraces(ctx, oneSpan()); err != nil {
		t.Fatalf("ConsumeTraces: %v", err)
	}
	md := pmetric.NewMetrics()
	md.ResourceMetrics().AppendEmpty().ScopeMetrics().AppendEmpty().Metrics().AppendEmpty().SetEmptyGauge().DataPoints().AppendEmpty()
	if err := me.ConsumeMetrics(ctx, md); err != nil {
		t.Fatalf("ConsumeMetrics: %v", err)
	}
	ld := plog.NewLogs()
	ld.ResourceLogs().AppendEmpty().ScopeLogs().AppendEmpty().LogRecords().AppendEmpty()
	if err := lo.ConsumeLogs(ctx, ld); err != nil {
		t.Fatalf("ConsumeLogs: %v", err)
	}
	// Shutdown drains the in-memory queue, so everything consumed has landed afterwards.
	for _, c := range []component.Component{tr, me, lo} {
		if err := c.Shutdown(ctx); err != nil {
			t.Fatalf("shutdown: %v", err)
		}
	}
	if envs := envelopes(t, cfg.Directory); len(envs) != 3 {
		t.Fatalf("landed %d envelopes, want one per signal", len(envs))
	}
}

// TOBS-175: a log read from a file or a stream often carries only its observed time. The evaluator takes the
// record's time from it then, so the landed payload has to keep it (OTLP LogRecord field 11) exactly as received.
func TestPushLogsKeepsObservedTime(t *testing.T) {
	dir := t.TempDir()
	e := testExporter(dir)

	ld := plog.NewLogs()
	rec := ld.ResourceLogs().AppendEmpty().ScopeLogs().AppendEmpty().LogRecords().AppendEmpty()
	observed := pcommon.Timestamp(1_765_000_000_123_456_789)
	rec.SetObservedTimestamp(observed)
	rec.Body().SetStr("observed only")
	ctx, err := withReceipt(context.Background())
	if err != nil {
		t.Fatalf("receipt: %v", err)
	}
	if err := e.pushLogs(ctx, ld); err != nil {
		t.Fatalf("pushLogs: %v", err)
	}

	matches, _ := filepath.Glob(filepath.Join(dir, "*.logs.otlp"))
	if len(matches) != 1 {
		t.Fatalf("expected one landed logs payload, got %v", matches)
	}
	payload, _ := os.ReadFile(matches[0])
	got, err := (&plog.ProtoUnmarshaler{}).UnmarshalLogs(payload)
	if err != nil {
		t.Fatalf("unmarshal landed payload: %v", err)
	}
	landed := got.ResourceLogs().At(0).ScopeLogs().At(0).LogRecords().At(0)
	if landed.ObservedTimestamp() != observed || landed.Timestamp() != 0 {
		t.Fatalf("landed times = (%d, %d), want (0, %d)", landed.Timestamp(), landed.ObservedTimestamp(), observed)
	}
}
