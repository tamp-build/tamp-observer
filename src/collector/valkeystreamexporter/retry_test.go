package valkeystreamexporter

import (
	"context"
	"encoding/json"
	"errors"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
	"go.opentelemetry.io/collector/component/componenttest"
	"go.opentelemetry.io/collector/config/configoptional"
	"go.opentelemetry.io/collector/config/configretry"
	"go.opentelemetry.io/collector/confmap"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/exporter/exporterhelper"
	"go.opentelemetry.io/collector/pdata/ptrace"
)

// Retry and receipt-id tests (TOBS-190): the exporterhelper retry stage lands a failed batch again, and
// every attempt at one batch carries the receipt id minted for it in front of the queue and retry.

func oneSpan() ptrace.Traces {
	td := ptrace.NewTraces()
	td.ResourceSpans().AppendEmpty().ScopeSpans().AppendEmpty().Spans().AppendEmpty().SetName("GET /checkout")
	return td
}

func fastRetry(maxElapsed time.Duration) configretry.BackOffConfig {
	r := configretry.NewDefaultBackOffConfig()
	r.InitialInterval = 5 * time.Millisecond
	r.MaxInterval = 20 * time.Millisecond
	r.RandomizationFactor = 0
	r.MaxElapsedTime = maxElapsed
	return r
}

// flakyStream sits in front of the real XADD. outcome(call) decides each attempt: land it and
// succeed, land it and report a timeout (the reply was lost), or fail without landing.
type flakyStream struct {
	mu      sync.Mutex
	ids     []string
	real    func(context.Context, map[string]any) error
	outcome func(call int) attemptOutcome
}

type attemptOutcome int

const (
	landed attemptOutcome = iota
	landedButTimedOut
	failed
)

func (f *flakyStream) add(ctx context.Context, values map[string]any) error {
	var env envelope
	if err := json.Unmarshal([]byte(values[envelopeField].(string)), &env); err != nil {
		return err
	}
	f.mu.Lock()
	call := len(f.ids)
	f.ids = append(f.ids, env.ReceiptID)
	f.mu.Unlock()

	switch f.outcome(call) {
	case landedButTimedOut:
		if err := f.real(ctx, values); err != nil {
			return err
		}
		return context.DeadlineExceeded
	case failed:
		return errors.New("connection refused")
	default:
		return f.real(ctx, values)
	}
}

func (f *flakyStream) attempts() []string {
	f.mu.Lock()
	defer f.mu.Unlock()
	return append([]string(nil), f.ids...)
}

func startedTraces(t *testing.T, c *Config, f *flakyStream) exporter.Traces {
	t.Helper()
	e := newExporter(c, testSettings())
	f.real = e.addToStream
	e.add = f.add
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

func streamReceipts(t *testing.T, srv *miniredis.Miniredis) []string {
	t.Helper()
	if !srv.Exists(testStream) {
		return nil
	}
	entries, err := srv.Stream(testStream)
	if err != nil {
		t.Fatalf("read stream: %v", err)
	}
	var ids []string
	for _, en := range entries {
		for i := 0; i+1 < len(en.Values); i += 2 {
			if en.Values[i] == envelopeField {
				var env envelope
				if err := json.Unmarshal([]byte(en.Values[i+1]), &env); err != nil {
					t.Fatalf("envelope unmarshal: %v", err)
				}
				ids = append(ids, env.ReceiptID)
			}
		}
	}
	return ids
}

// TestRetriedBatchKeepsItsReceiptID: the first attempt's XADD lands but its reply is lost (a timeout),
// the second fails outright, the third lands. Every attempt carries one receipt id, so the two stream
// entries the batch left are the same receipt and the evaluator's ledger admits it once.
func TestRetriedBatchKeepsItsReceiptID(t *testing.T) {
	queued := defaultQueueConfig()
	queued.Get().WaitForResult = true // so ConsumeTraces reports the outcome

	for name, queue := range map[string]configoptional.Optional[exporterhelper.QueueBatchConfig]{
		"no queue":     configoptional.None[exporterhelper.QueueBatchConfig](),
		"memory queue": queued,
	} {
		t.Run(name, func(t *testing.T) {
			srv := miniredis.RunT(t)
			c := &Config{
				TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
				QueueConfig:   queue,
				RetryConfig:   fastRetry(5 * time.Second),
				Addr:          srv.Addr(),
				StreamKey:     testStream,
				Source:        "otlp",
			}
			f := &flakyStream{outcome: func(call int) attemptOutcome {
				return [...]attemptOutcome{landedButTimedOut, failed, landed}[min(call, 2)]
			}}
			exp := startedTraces(t, c, f)

			if err := exp.ConsumeTraces(context.Background(), oneSpan()); err != nil {
				t.Fatalf("ConsumeTraces after transient failures: %v", err)
			}

			ids := f.attempts()
			if len(ids) != 3 {
				t.Fatalf("attempts = %d (%v), want 3", len(ids), ids)
			}
			for _, id := range ids {
				if id != ids[0] {
					t.Fatalf("attempts used different receipt ids %v; a retry must reuse the batch's id", ids)
				}
			}
			landedIDs := streamReceipts(t, srv)
			if len(landedIDs) != 2 || landedIDs[0] != ids[0] || landedIDs[1] != ids[0] {
				t.Fatalf("stream receipts = %v, want the batch's receipt %q twice (the lost-reply landing and the retry)",
					landedIDs, ids[0])
			}
		})
	}
}

func TestPermanentLandingFailureGivesUpWithinTheBound(t *testing.T) {
	srv := miniredis.RunT(t)
	bound := 300 * time.Millisecond
	c := &Config{
		TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
		RetryConfig:   fastRetry(bound),
		Addr:          srv.Addr(),
		StreamKey:     testStream,
	}
	f := &flakyStream{outcome: func(int) attemptOutcome { return failed }}
	exp := startedTraces(t, c, f)

	start := time.Now()
	err := exp.ConsumeTraces(context.Background(), oneSpan())
	elapsed := time.Since(start)

	if err == nil {
		t.Fatal("a landing that never succeeds was acked")
	}
	if elapsed > bound+2*time.Second {
		t.Fatalf("gave up after %v, want within the %v bound (plus slack)", elapsed, bound)
	}
	ids := f.attempts()
	if len(ids) < 2 {
		t.Fatalf("attempts = %d, want the landing retried before giving up", len(ids))
	}
	for _, id := range ids {
		if id != ids[0] {
			t.Fatalf("attempts used different receipt ids %v", ids)
		}
	}
	if got := streamReceipts(t, srv); len(got) != 0 {
		t.Fatalf("a failed landing left stream entries %v", got)
	}
}

func TestEachConsumedBatchGetsItsOwnReceiptID(t *testing.T) {
	srv := miniredis.RunT(t)
	c := &Config{
		TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
		RetryConfig:   fastRetry(time.Second),
		Addr:          srv.Addr(),
		StreamKey:     testStream,
	}
	exp := startedTraces(t, c, &flakyStream{outcome: func(int) attemptOutcome { return landed }})
	for i := 0; i < 3; i++ {
		if err := exp.ConsumeTraces(context.Background(), oneSpan()); err != nil {
			t.Fatalf("ConsumeTraces: %v", err)
		}
	}
	seen := map[string]bool{}
	for _, id := range streamReceipts(t, srv) {
		seen[id] = true
	}
	if len(seen) != 3 {
		t.Fatalf("3 batches landed under %d distinct receipt ids, want 3", len(seen))
	}
}

// TestTimeoutSaysTheOutcomeIsUnknown: a timed-out XADD may have been applied, so its error must not
// claim the landing failed.
func TestTimeoutSaysTheOutcomeIsUnknown(t *testing.T) {
	e, _ := startedExporter(t)
	ctx := context.Background()

	e.add = func(context.Context, map[string]any) error { return context.DeadlineExceeded }
	err := e.land(ctx, "traces", []byte("x"))
	if err == nil || !strings.Contains(err.Error(), "outcome unknown") || strings.Contains(err.Error(), "failed") {
		t.Fatalf("timeout error = %v, want it to say the outcome is unknown, not failed", err)
	}
	if !errors.Is(err, context.DeadlineExceeded) {
		t.Fatalf("timeout error %v does not wrap the cause", err)
	}

	e.add = func(context.Context, map[string]any) error { return errors.New("connection refused") }
	if err := e.land(ctx, "traces", []byte("x")); err == nil || !strings.Contains(err.Error(), "XADD failed") {
		t.Fatalf("refused error = %v, want it reported as failed", err)
	}
}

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
