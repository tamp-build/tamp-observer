// Package rawfileexporter is tamp-observer's thin raw-landing exporter (ADR 0004): it lands
// opaque OTLP bytes plus a minimal envelope into a spool directory and acks. It is the first
// concrete implementation of the "thin exporter that lands the raw payload durably and acks"
// from ADR 0003; the Postgres-pending and Valkey-stream raw-bucket tiers (ADR 0004 section 2)
// are other landing targets added later behind the same shape.
package rawfileexporter

import (
	"context"

	"github.com/tamp-build/tamp-observer/collector/receiptwrap"
	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/consumer"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/exporter/exporterhelper"
)

// componentType is the config key / component id for this exporter.
var componentType = component.MustNewType("rawfile")

// stability: this is a development-grade spike component.
const stability = component.StabilityLevelDevelopment

// NewFactory builds the rawfile exporter factory for all three signals.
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
	return newTraces(ctx, set, c, newRawExporter(c, set))
}

func createMetrics(ctx context.Context, set exporter.Settings, cfg component.Config) (exporter.Metrics, error) {
	c := cfg.(*Config)
	return newMetrics(ctx, set, c, newRawExporter(c, set))
}

func createLogs(ctx context.Context, set exporter.Settings, cfg component.Config) (exporter.Logs, error) {
	c := cfg.(*Config)
	return newLogs(ctx, set, c, newRawExporter(c, set))
}

// newTraces, newMetrics and newLogs build the exporterhelper chain (queue -> retry -> timeout -> push)
// around e and put the receipt wrapper in front of it, so the receipt id is minted once per batch,
// ahead of the queue and the retry stage (receiptwrap, shared with the other raw-landing exporter).
func newTraces(ctx context.Context, set exporter.Settings, c *Config, e *rawExporter) (exporter.Traces, error) {
	exp, err := exporterhelper.NewTraces(ctx, set, c, e.pushTraces, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Traces("rawfile", exp), nil
}

func newMetrics(ctx context.Context, set exporter.Settings, c *Config, e *rawExporter) (exporter.Metrics, error) {
	exp, err := exporterhelper.NewMetrics(ctx, set, c, e.pushMetrics, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Metrics("rawfile", exp), nil
}

func newLogs(ctx context.Context, set exporter.Settings, c *Config, e *rawExporter) (exporter.Logs, error) {
	exp, err := exporterhelper.NewLogs(ctx, set, c, e.pushLogs, helperOptions(c, e)...)
	if err != nil {
		return nil, err
	}
	return receiptwrap.Logs("rawfile", exp), nil
}

func helperOptions(c *Config, e *rawExporter) []exporterhelper.Option {
	return []exporterhelper.Option{
		exporterhelper.WithCapabilities(consumer.Capabilities{MutatesData: false}),
		exporterhelper.WithTimeout(c.TimeoutConfig),
		exporterhelper.WithRetry(c.RetryConfig),
		exporterhelper.WithQueue(c.QueueConfig),
		exporterhelper.WithStart(e.start),
	}
}
