package configtest

import (
	"context"
	"fmt"
	"slices"
	"testing"

	"github.com/open-telemetry/opentelemetry-collector-contrib/extension/bearertokenauthextension"
	"github.com/open-telemetry/opentelemetry-collector-contrib/extension/storage/filestorage"
	"github.com/open-telemetry/opentelemetry-collector-contrib/processor/k8sattributesprocessor"
	"github.com/open-telemetry/opentelemetry-collector-contrib/processor/resourceprocessor"
	"github.com/open-telemetry/opentelemetry-collector-contrib/receiver/filelogreceiver"
	"go.opentelemetry.io/collector/confmap"
	"go.opentelemetry.io/collector/confmap/provider/envprovider"
	"go.opentelemetry.io/collector/confmap/provider/fileprovider"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/exporter/debugexporter"
	"go.opentelemetry.io/collector/exporter/otlpexporter"
	"go.opentelemetry.io/collector/extension"
	"go.opentelemetry.io/collector/otelcol"
	"go.opentelemetry.io/collector/processor"
	"go.opentelemetry.io/collector/processor/batchprocessor"
	"go.opentelemetry.io/collector/receiver"
	"go.opentelemetry.io/collector/service/telemetry/otelconftelemetry"
)

const (
	logAgentConfig = "../config.logagent.yaml"
	logAgentAuth   = "../config.logagent.auth.yaml"
)

// The edge log-agent's own components, as the distribution builds them (otelcol-builder.yaml).
func logAgentFactories() (otelcol.Factories, error) {
	f := otelcol.Factories{Telemetry: otelconftelemetry.NewFactory()}
	var err error
	if f.Receivers, err = otelcol.MakeFactoryMap[receiver.Factory](filelogreceiver.NewFactory()); err != nil {
		return f, err
	}
	if f.Processors, err = otelcol.MakeFactoryMap[processor.Factory](
		k8sattributesprocessor.NewFactory(), resourceprocessor.NewFactory(), batchprocessor.NewFactory()); err != nil {
		return f, err
	}
	if f.Exporters, err = otelcol.MakeFactoryMap[exporter.Factory](
		otlpexporter.NewFactory(), debugexporter.NewFactory()); err != nil {
		return f, err
	}
	f.Extensions, err = otelcol.MakeFactoryMap[extension.Factory](
		filestorage.NewFactory(), bearertokenauthextension.NewFactory())
	return f, err
}

// The shipped log-agent config, alone and with the ingest-auth fragment, must validate with the agent's real
// components: a metadata name k8sattributes does not know, or a malformed operator, fails here rather than at
// rollout. Dry run only, so nothing reaches a Kubernetes API.
func TestLogAgentConfigValidates(t *testing.T) {
	t.Setenv(tokenEnv, "s3cr3t-current")
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	for name, uris := range map[string][]string{
		"config.logagent.yaml":           {"file:" + logAgentConfig},
		"config.logagent.yaml+auth.yaml": {"file:" + logAgentConfig, "file:" + logAgentAuth},
	} {
		t.Run(name, func(t *testing.T) {
			s := settings(uris...)
			s.Factories = logAgentFactories
			col, err := otelcol.NewCollector(s)
			if err != nil {
				t.Fatalf("new collector: %v", err)
			}
			if err := col.DryRun(context.Background()); err != nil {
				t.Fatalf("dry run: %v", err)
			}
		})
	}
}

// TOBS-184: records carry the node their pod runs on. k8sattributes reads it from the pod's spec.nodeName, so the
// agent's own host name (the agent pod's name on Kubernetes) never stands in for it.
func TestLogAgentRecordsCarryTheNodeName(t *testing.T) {
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	resolver, err := confmap.NewResolver(confmap.ResolverSettings{
		URIs:              []string{"file:" + logAgentConfig},
		ProviderFactories: []confmap.ProviderFactory{fileprovider.NewFactory(), envprovider.NewFactory()},
	})
	if err != nil {
		t.Fatalf("resolver: %v", err)
	}
	conf, err := resolver.Resolve(context.Background())
	if err != nil {
		t.Fatalf("resolve: %v", err)
	}

	sub, err := conf.Sub("processors::k8sattributes")
	if err != nil {
		t.Fatalf("k8sattributes section: %v", err)
	}
	cfg := k8sattributesprocessor.NewFactory().CreateDefaultConfig().(*k8sattributesprocessor.Config)
	if err := sub.Unmarshal(cfg); err != nil {
		t.Fatalf("unmarshal k8sattributes: %v", err)
	}
	if !slices.Contains(cfg.Extract.Metadata, "k8s.node.name") {
		t.Errorf("k8sattributes extracts %v, want k8s.node.name among them", cfg.Extract.Metadata)
	}

	// The processor that extracts it must be in the logs pipeline.
	if processors := pipelineNames(conf.Get("service::pipelines::logs::processors")); !slices.Contains(
		processors, "k8sattributes") {
		t.Errorf("logs pipeline processors = %v, want k8sattributes", processors)
	}
}

func pipelineNames(v any) []string {
	items, _ := v.([]any)
	names := make([]string, 0, len(items))
	for _, item := range items {
		names = append(names, fmt.Sprint(item))
	}
	return names
}
