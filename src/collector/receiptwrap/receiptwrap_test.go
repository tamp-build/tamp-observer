package receiptwrap

import (
	"context"
	"errors"
	"strings"
	"testing"

	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/consumer"
	"go.opentelemetry.io/collector/pdata/plog"
	"go.opentelemetry.io/collector/pdata/pmetric"
	"go.opentelemetry.io/collector/pdata/ptrace"
)

// recorder is the exporterhelper chain stand-in: it records the receipt id each batch arrives with.
type recorder struct{ ids []string }

func (*recorder) Start(context.Context, component.Host) error { return nil }
func (*recorder) Shutdown(context.Context) error              { return nil }
func (*recorder) Capabilities() consumer.Capabilities         { return consumer.Capabilities{} }

func (r *recorder) record(ctx context.Context) error {
	id, ok := ctx.Value(receiptKey{}).(string)
	if !ok {
		return errors.New("batch reached the chain without a receipt id")
	}
	r.ids = append(r.ids, id)
	return nil
}

func (r *recorder) ConsumeTraces(ctx context.Context, _ ptrace.Traces) error    { return r.record(ctx) }
func (r *recorder) ConsumeMetrics(ctx context.Context, _ pmetric.Metrics) error { return r.record(ctx) }
func (r *recorder) ConsumeLogs(ctx context.Context, _ plog.Logs) error          { return r.record(ctx) }

func TestReceiptIDsAreUnique(t *testing.T) {
	seen := map[string]bool{}
	for i := 0; i < 100; i++ {
		id, err := NewID()
		if err != nil {
			t.Fatalf("NewID: %v", err)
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

func TestFromReturnsTheIDWithStored(t *testing.T) {
	ctx, err := With(context.Background())
	if err != nil {
		t.Fatalf("With: %v", err)
	}
	first, err := From(ctx)
	if err != nil {
		t.Fatalf("From: %v", err)
	}
	second, _ := From(ctx)
	if first != second || len(first) != 32 {
		t.Fatalf("From = %q then %q, want the one stored id twice", first, second)
	}
}

func TestFromWithoutAnIDMintsAFreshOne(t *testing.T) {
	a, err := From(context.Background())
	if err != nil {
		t.Fatalf("From: %v", err)
	}
	b, _ := From(context.Background())
	if len(a) != 32 || a == b {
		t.Fatalf("From on a bare context = %q then %q, want two fresh ids", a, b)
	}
}

func TestEachSignalGetsOneReceiptPerBatch(t *testing.T) {
	r := &recorder{}
	ctx := context.Background()
	if err := Traces("t", r).ConsumeTraces(ctx, ptrace.NewTraces()); err != nil {
		t.Fatalf("traces: %v", err)
	}
	if err := Metrics("t", r).ConsumeMetrics(ctx, pmetric.NewMetrics()); err != nil {
		t.Fatalf("metrics: %v", err)
	}
	if err := Logs("t", r).ConsumeLogs(ctx, plog.NewLogs()); err != nil {
		t.Fatalf("logs: %v", err)
	}
	if len(r.ids) != 3 {
		t.Fatalf("recorded %d batches, want 3", len(r.ids))
	}
	seen := map[string]bool{}
	for _, id := range r.ids {
		if len(id) != 32 || seen[id] {
			t.Fatalf("receipt ids %v: want three distinct 32-character ids", r.ids)
		}
		seen[id] = true
	}
}

// A failure to mint an id reads as the owning exporter's error, so each exporter keeps its own prefix.
func TestMintFailureCarriesTheExporterPrefix(t *testing.T) {
	boom := errors.New("no entropy")
	orig := randRead
	randRead = func([]byte) (int, error) { return 0, boom }
	t.Cleanup(func() { randRead = orig })

	r := &recorder{}
	ctx := context.Background()
	errs := map[string]error{
		"traces":  Traces("rawfile", r).ConsumeTraces(ctx, ptrace.NewTraces()),
		"metrics": Metrics("valkeystream", r).ConsumeMetrics(ctx, pmetric.NewMetrics()),
		"logs":    Logs("rawfile", r).ConsumeLogs(ctx, plog.NewLogs()),
	}
	want := map[string]string{
		"traces":  "rawfile: receipt id: ",
		"metrics": "valkeystream: receipt id: ",
		"logs":    "rawfile: receipt id: ",
	}
	for signal, err := range errs {
		if err == nil || !errors.Is(err, boom) || !strings.HasPrefix(err.Error(), want[signal]) {
			t.Fatalf("%s: err = %v, want %q wrapping the mint failure", signal, err, want[signal])
		}
	}
	if len(r.ids) != 0 {
		t.Fatalf("a batch with no receipt id reached the chain: %v", r.ids)
	}
	if _, err := From(ctx); !errors.Is(err, boom) {
		t.Fatalf("From on a bare context: err = %v, want the mint failure", err)
	}
}
