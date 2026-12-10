// Package receiptwrap mints one receipt id per batch for the raw-landing exporters (TOBS-190), shared
// by rawfileexporter and valkeystreamexporter (TOBS-212) so the two cannot drift apart.
//
// The exporterhelper stages run queue -> retry -> timeout -> push, and the retry stage calls push
// again with the same request and the same context. So the id is minted by a thin wrapper in front
// of the whole exporterhelper chain and carried in the context: every attempt at one batch, and the
// in-memory queue between them, sees the same id. A batch that lands twice (an attempt that failed
// after its write took effect) therefore lands twice under one receipt id, and the evaluator's
// admission ledger (ADR 0004 section 8) admits it once.
//
// Two settings would drop the context value, and each exporter's Validate refuses both: a persistent
// queue (a restored request gets a fresh context) and queue-side batching (merged requests).
package receiptwrap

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

type receiptKey struct{}

// randRead is the entropy source, swapped only by tests to exercise the failure path.
var randRead = rand.Read

// With returns ctx carrying a freshly minted receipt id for one batch.
func With(ctx context.Context) (context.Context, error) {
	id, err := NewID()
	if err != nil {
		return ctx, err
	}
	return context.WithValue(ctx, receiptKey{}, id), nil
}

// From returns the batch's receipt id from ctx. A context without one (push called directly, not
// through the factory's exporter) gets a fresh id, which is the behaviour before TOBS-190.
func From(ctx context.Context) (string, error) {
	if id, ok := ctx.Value(receiptKey{}).(string); ok && id != "" {
		return id, nil
	}
	return NewID()
}

// NewID is a random 128-bit id as 32 hex characters.
func NewID() (string, error) {
	var b [16]byte
	if _, err := randRead(b[:]); err != nil {
		return "", err
	}
	return hex.EncodeToString(b[:]), nil
}

// Traces, Metrics and Logs put the receipt wrapper in front of an exporterhelper chain: each batch
// gets its receipt id and is handed on; everything else (start, shutdown, capabilities) is the
// chain's. prefix is the exporter's error prefix (for example "rawfile"), so a failure to mint an id
// reads as that exporter's error.
func Traces(prefix string, next exporter.Traces) exporter.Traces {
	return receiptTraces{Traces: next, prefix: prefix}
}

// Metrics is Traces for metrics.
func Metrics(prefix string, next exporter.Metrics) exporter.Metrics {
	return receiptMetrics{Metrics: next, prefix: prefix}
}

// Logs is Traces for logs.
func Logs(prefix string, next exporter.Logs) exporter.Logs {
	return receiptLogs{Logs: next, prefix: prefix}
}

func withPrefixed(ctx context.Context, prefix string) (context.Context, error) {
	ctx, err := With(ctx)
	if err != nil {
		return ctx, fmt.Errorf("%s: receipt id: %w", prefix, err)
	}
	return ctx, nil
}

type receiptTraces struct {
	exporter.Traces
	prefix string
}

func (r receiptTraces) ConsumeTraces(ctx context.Context, td ptrace.Traces) error {
	ctx, err := withPrefixed(ctx, r.prefix)
	if err != nil {
		return err
	}
	return r.Traces.ConsumeTraces(ctx, td)
}

type receiptMetrics struct {
	exporter.Metrics
	prefix string
}

func (r receiptMetrics) ConsumeMetrics(ctx context.Context, md pmetric.Metrics) error {
	ctx, err := withPrefixed(ctx, r.prefix)
	if err != nil {
		return err
	}
	return r.Metrics.ConsumeMetrics(ctx, md)
}

type receiptLogs struct {
	exporter.Logs
	prefix string
}

func (r receiptLogs) ConsumeLogs(ctx context.Context, ld plog.Logs) error {
	ctx, err := withPrefixed(ctx, r.prefix)
	if err != nil {
		return err
	}
	return r.Logs.ConsumeLogs(ctx, ld)
}
