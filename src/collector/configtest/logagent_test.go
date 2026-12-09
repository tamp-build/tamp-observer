package configtest

import (
	"context"
	"fmt"
	"os"
	"slices"
	"strings"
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
	// The DaemonSet passes the agent's node from the downward API (spec.nodeName) under this name.
	nodeNameEnv = "K8S_NODE_NAME"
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
	t.Setenv(nodeNameEnv, "node-a")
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

// TOBS-196: each agent watches only the pods on its own node. k8sattributes takes the node from K8S_NODE_NAME and
// puts it on its pod watch as a spec.nodeName field selector, so an agent no longer lists every pod in the cluster.
func TestLogAgentWatchesOnlyItsOwnNode(t *testing.T) {
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	cfg := logAgentK8sAttributes(t)
	if cfg.Filter.NodeFromEnvVar != nodeNameEnv {
		t.Errorf("k8sattributes filter.node_from_env_var = %q, want %q", cfg.Filter.NodeFromEnvVar, nodeNameEnv)
	}
	// A fixed node name would pin every agent to one node: the filter must come from the agent's environment.
	if cfg.Filter.Node != "" {
		t.Errorf("k8sattributes filter.node = %q, want it empty so the node comes from %s", cfg.Filter.Node, nodeNameEnv)
	}
}

// Without K8S_NODE_NAME the agent must refuse to start rather than quietly fall back to watching the whole cluster,
// and the refusal must name the missing variable so the operator knows what to set.
func TestLogAgentRefusesToStartWithoutItsNodeName(t *testing.T) {
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	t.Setenv(nodeNameEnv, "")
	if err := os.Unsetenv(nodeNameEnv); err != nil {
		t.Fatalf("unset %s: %v", nodeNameEnv, err)
	}
	s := settings("file:" + logAgentConfig)
	s.Factories = logAgentFactories
	col, err := otelcol.NewCollector(s)
	if err != nil {
		t.Fatalf("new collector: %v", err)
	}
	err = col.DryRun(context.Background())
	if err == nil {
		t.Fatalf("dry run accepted the log-agent config with %s unset", nodeNameEnv)
	}
	if !strings.Contains(err.Error(), nodeNameEnv) {
		t.Errorf("dry run error does not name %s: %v", nodeNameEnv, err)
	}
}

// The log agent's k8sattributes section, resolved as the collector would and decoded into the processor's own config.
func logAgentK8sAttributes(t *testing.T) *k8sattributesprocessor.Config {
	t.Helper()
	conf := resolveLogAgent(t)
	sub, err := conf.Sub("processors::k8sattributes")
	if err != nil {
		t.Fatalf("k8sattributes section: %v", err)
	}
	cfg := k8sattributesprocessor.NewFactory().CreateDefaultConfig().(*k8sattributesprocessor.Config)
	if err := sub.Unmarshal(cfg); err != nil {
		t.Fatalf("unmarshal k8sattributes: %v", err)
	}
	return cfg
}

func resolveLogAgent(t *testing.T) *confmap.Conf {
	t.Helper()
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
	return conf
}

// TOBS-184: records carry the node their pod runs on. k8sattributes reads it from the pod's spec.nodeName, so the
// agent's own host name (the agent pod's name on Kubernetes) never stands in for it.
func TestLogAgentRecordsCarryTheNodeName(t *testing.T) {
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	conf := resolveLogAgent(t)
	cfg := logAgentK8sAttributes(t)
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
