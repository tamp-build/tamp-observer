package valkeystreamexporter

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"time"

	"github.com/redis/go-redis/v9"
	"github.com/tamp-build/tamp-observer/collector/receiptwrap"
	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/consumer/consumererror"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/pdata/plog"
	"go.opentelemetry.io/collector/pdata/pmetric"
	"go.opentelemetry.io/collector/pdata/ptrace"
	"go.uber.org/zap"
)

// Stream field names shared with the .NET reader (ValkeyStream.cs).
const (
	envelopeField = "envelope"
	payloadField  = "payload"
)

// valkeyExporter XADDs each OTLP batch (canonical re-serialized bytes, see ADR 0003 section 4) plus a
// JSON envelope into a Valkey Stream. Returning nil acks the batch; an error goes to the exporterhelper
// retry stage, which lands the batch again under the same receipt id (retry_on_failure, TOBS-190).
type valkeyExporter struct {
	cfg      *Config
	logger   *zap.Logger
	tracesM  ptrace.Marshaler
	metricsM pmetric.Marshaler
	logsM    plog.Marshaler
	client   *redis.Client
	// add appends one entry to the stream; addToStream outside tests.
	add func(ctx context.Context, values map[string]any) error
}

func newExporter(cfg *Config, set exporter.Settings) *valkeyExporter {
	e := &valkeyExporter{
		cfg:      cfg,
		logger:   set.Logger,
		tracesM:  &ptrace.ProtoMarshaler{},
		metricsM: &pmetric.ProtoMarshaler{},
		logsM:    &plog.ProtoMarshaler{},
	}
	e.add = e.addToStream
	return e
}

func (e *valkeyExporter) start(ctx context.Context, _ component.Host) error {
	e.client = redis.NewClient(&redis.Options{Addr: e.cfg.Addr})
	if err := e.client.Ping(ctx).Err(); err != nil {
		return fmt.Errorf("valkeystream: ping %q: %w", e.cfg.Addr, err)
	}
	e.logger.Info("valkeystream exporter landing to stream",
		zap.String("addr", e.cfg.Addr), zap.String("stream", e.cfg.StreamKey))
	return nil
}

func (e *valkeyExporter) shutdown(_ context.Context) error {
	if e.client != nil {
		return e.client.Close()
	}
	return nil
}

func (e *valkeyExporter) pushTraces(ctx context.Context, td ptrace.Traces) error {
	payload, err := e.tracesM.MarshalTraces(td)
	if err != nil {
		// Permanent: serializing the same batch again fails the same way, so it is not retried.
		return consumererror.NewPermanent(fmt.Errorf("valkeystream: marshal traces: %w", err))
	}
	return e.land(ctx, "traces", payload)
}

func (e *valkeyExporter) pushMetrics(ctx context.Context, md pmetric.Metrics) error {
	payload, err := e.metricsM.MarshalMetrics(md)
	if err != nil {
		// Permanent: serializing the same batch again fails the same way, so it is not retried.
		return consumererror.NewPermanent(fmt.Errorf("valkeystream: marshal metrics: %w", err))
	}
	return e.land(ctx, "metrics", payload)
}

func (e *valkeyExporter) pushLogs(ctx context.Context, ld plog.Logs) error {
	payload, err := e.logsM.MarshalLogs(ld)
	if err != nil {
		// Permanent: serializing the same batch again fails the same way, so it is not retried.
		return consumererror.NewPermanent(fmt.Errorf("valkeystream: marshal logs: %w", err))
	}
	return e.land(ctx, "logs", payload)
}

// envelope mirrors the .NET RawEnvelope JSON (ADR 0003). payload_file is unused on the stream tier.
type envelope struct {
	ReceiptID    string `json:"receipt_id"`
	ReceivedAt   string `json:"received_at"`
	Source       string `json:"source"`
	Signal       string `json:"signal"`
	Format       string `json:"format"`
	PayloadFile  string `json:"payload_file"`
	PayloadBytes int    `json:"payload_bytes"`
}

// land XADDs one batch under the batch's receipt id from ctx (receiptwrap): every retry of the batch
// carries the same id, so a batch that lands twice (an attempt whose XADD took effect but whose reply
// never arrived) is admitted once by the evaluator's ledger (ADR 0004 section 8).
func (e *valkeyExporter) land(ctx context.Context, signal string, payload []byte) error {
	id, err := receiptwrap.From(ctx)
	if err != nil {
		return fmt.Errorf("valkeystream: receipt id: %w", err)
	}
	env := envelope{
		ReceiptID:    id,
		ReceivedAt:   time.Now().UTC().Format(time.RFC3339Nano),
		Source:       e.cfg.Source,
		Signal:       signal,
		Format:       "otlp-proto",
		PayloadBytes: len(payload),
	}
	envJSON, err := json.Marshal(env)
	if err != nil {
		return consumererror.NewPermanent(fmt.Errorf("valkeystream: marshal envelope: %w", err))
	}

	err = e.add(ctx, map[string]any{
		envelopeField: string(envJSON),
		payloadField:  payload,
	})
	switch {
	case err == nil:
		return nil
	case isTimeout(err):
		// The command may have reached Valkey and been applied with only the reply lost, so this is not
		// a known failure. Say so: the retry lands it under the same receipt id either way.
		return fmt.Errorf("valkeystream: XADD outcome unknown for receipt %s (timed out; the entry may have landed, "+
			"and a retry reuses the receipt id so it is admitted once): %w", id, err)
	default:
		return fmt.Errorf("valkeystream: XADD failed for receipt %s: %w", id, err)
	}
}

func (e *valkeyExporter) addToStream(ctx context.Context, values map[string]any) error {
	return e.client.XAdd(ctx, &redis.XAddArgs{Stream: e.cfg.StreamKey, Values: values}).Err()
}

// isTimeout reports whether err is a deadline (the attempt's timeout) or a network timeout, the cases
// in which the XADD may or may not have been applied.
func isTimeout(err error) bool {
	if errors.Is(err, context.DeadlineExceeded) {
		return true
	}
	var ne net.Error
	return errors.As(err, &ne) && ne.Timeout()
}
