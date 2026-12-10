// Package valkeystreamexporter lands raw OTLP into a Valkey Stream (XADD) as the raw-bucket high tier
// (ADR 0004 section 2). It is the write-side counterpart of the .NET ValkeyRawBucketReader; both agree
// on the stream field layout (envelope + payload). Entities and admission are the evaluator's job; this
// exporter stays dumb (ADR 0003/0004).
package valkeystreamexporter

import (
	"context"

	"github.com/tamp-build/tamp-observer/collector/receiptwrap"
	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/consumer"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/exporter/exporterhelper"
)

var componentType = component.MustNewType("valkeystream")

const stability = component.StabilityLevelDevelopment

// NewFactory builds the valkeystream exporter factory for all three signals.
func NewFactory() exporter.Factory {
	return exporter.NewFactory(
		componentType,
		createDefaultConfig,
		exporter.WithTraces(createTraces, stability),
		exporter.WithMetrics(createMetrics, stability),
		exporter.WithLogs(createLogs, stability),
	)
}

func createTraces(ctx context.Context, set exporter.Settings, cfg component.Config) (exporter.Traces, error) {
	c := cfg.(*Config)
	return newTraces(ctx, set, c, newExporter(c, set))
}

func createMetrics(ctx context.Context, set exporter.Settings, cfg component.Config) (exporter.Metrics, error) {
	c := cfg.(*Config)
	return newMetrics(ctx, set, c, newExporter(c, set))
}

func createLogs(ctx context.Context, set exporter.Settings, cfg component.Config) (exporter.Logs, error) {
	c := cfg.(*Config)
	return newLogs(ctx, set, c, newExporter(c, set))
}

// newTraces, newMetrics and newLogs build the exporterhelper chain (queue -> retry -> timeout -> push)
// around e and put the receipt wrapper in front of it, so the receipt id is minted once per batch,
// ahead of the queue and the retry stage (receiptwrap, shared with the other raw-landing exporter).
func newTraces(ctx context.Context, set exporter.Settings, c *Config, e *valkeyExporter) (exporter.Traces, error) {
	exp, err := exporterhelper.NewTraces(ctx, set, c, e.pushTraces, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Traces("valkeystream", exp), nil
}

func newMetrics(ctx context.Context, set exporter.Settings, c *Config, e *valkeyExporter) (exporter.Metrics, error) {
	exp, err := exporterhelper.NewMetrics(ctx, set, c, e.pushMetrics, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Metrics("valkeystream", exp), nil
}

func newLogs(ctx context.Context, set exporter.Settings, c *Config, e *valkeyExporter) (exporter.Logs, error) {
	exp, err := exporterhelper.NewLogs(ctx, set, c, e.pushLogs, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Logs("valkeystream", exp), nil
}

func helperOptions(c *Config, e *valkeyExporter) []exporterhelper.Option {
	return []exporterhelper.Option{
		exporterhelper.WithCapabilities(consumer.Capabilities{MutatesData: false}),
		exporterhelper.WithTimeout(c.TimeoutConfig),
		exporterhelper.WithRetry(c.RetryConfig),
		exporterhelper.WithQueue(c.QueueConfig),
		exporterhelper.WithStart(e.start),
		exporterhelper.WithShutdown(e.shutdown),
	}
}
