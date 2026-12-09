package valkeystreamexporter

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"fmt"

	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/pdata/plog"
	"go.opentelemetry.io/collector/pdata/pmetric"
	"go.opentelemetry.io/collector/pdata/ptrace"
)

// One receipt id per batch, minted before the retry stage (TOBS-190).
//
// The exporterhelper stages run queue -> retry -> timeout -> push, and the retry stage calls push
// again with the same request and the same context. So the id is minted by a thin wrapper in front
// of the whole exporterhelper chain and carried in the context: every attempt at one batch, and the
// in-memory queue between them, sees the same id. A batch that lands twice (an attempt that failed
// after its write took effect) therefore lands twice under one receipt id, and the evaluator's
// admission ledger (ADR 0004 section 8) admits it once.
//
// Two settings would drop the context value, and Validate refuses both: a persistent queue
// (a restored request gets a fresh context) and queue-side batching (merged requests).

type receiptKey struct{}

// withReceipt returns ctx carrying a freshly minted receipt id for one batch.
func withReceipt(ctx context.Context) (context.Context, error) {
	id, err := newReceiptID()
	if err != nil {
		return ctx, fmt.Errorf("valkeystream: receipt id: %w", err)
	}
	return context.WithValue(ctx, receiptKey{}, id), nil
}

// receiptFrom returns the batch's receipt id from ctx. A context without one (push called directly,
// not through the factory's exporter) gets a fresh id, which is the behaviour before TOBS-190.
func receiptFrom(ctx context.Context) (string, error) {
	if id, ok := ctx.Value(receiptKey{}).(string); ok && id != "" {
		return id, nil
	}
	return newReceiptID()
}

// newReceiptID is a random 128-bit id as 32 hex characters.
func newReceiptID() (string, error) {
	var b [16]byte
	if _, err := rand.Read(b[:]); err != nil {
		return "", err
	}
	return hex.EncodeToString(b[:]), nil
}

// receiptTraces, receiptMetrics and receiptLogs mint the batch's receipt id and hand the batch on to
// the exporterhelper chain they wrap; everything else (start, shutdown, capabilities) is the chain's.
type receiptTraces struct{ exporter.Traces }

func (r receiptTraces) ConsumeTraces(ctx context.Context, td ptrace.Traces) error {
	ctx, err := withReceipt(ctx)
	if err != nil {
		return err
	}
	return r.Traces.ConsumeTraces(ctx, td)
}

type receiptMetrics struct{ exporter.Metrics }

func (r receiptMetrics) ConsumeMetrics(ctx context.Context, md pmetric.Metrics) error {
	ctx, err := withReceipt(ctx)
	if err != nil {
		return err
	}
	return r.Metrics.ConsumeMetrics(ctx, md)
}

type receiptLogs struct{ exporter.Logs }

func (r receiptLogs) ConsumeLogs(ctx context.Context, ld plog.Logs) error {
	ctx, err := withReceipt(ctx)
	if err != nil {
		return err
	}
	return r.Logs.ConsumeLogs(ctx, ld)
}
