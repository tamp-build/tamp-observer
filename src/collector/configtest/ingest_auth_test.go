// Package configtest runs the collector's shipped config files through a real in-process collector built from the
// same components as the distribution (otelcol-builder.yaml). It is where the config-level behaviour that no single
// component test can see is pinned down: today, OTLP ingest auth (ADR 0020).
package configtest

import (
	"bytes"
	"context"
	"fmt"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/open-telemetry/opentelemetry-collector-contrib/extension/bearertokenauthextension"
	"github.com/tamp-build/tamp-observer/collector/rawfileexporter"
	"github.com/tamp-build/tamp-observer/collector/valkeystreamexporter"
	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/confmap"
	"go.opentelemetry.io/collector/confmap/provider/envprovider"
	"go.opentelemetry.io/collector/confmap/provider/fileprovider"
	"go.opentelemetry.io/collector/confmap/provider/yamlprovider"
	"go.opentelemetry.io/collector/exporter"
	"go.opentelemetry.io/collector/extension"
	"go.opentelemetry.io/collector/otelcol"
	"go.opentelemetry.io/collector/pdata/ptrace"
	"go.opentelemetry.io/collector/pdata/ptrace/ptraceotlp"
	"go.opentelemetry.io/collector/processor"
	"go.opentelemetry.io/collector/processor/batchprocessor"
	"go.opentelemetry.io/collector/receiver"
	"go.opentelemetry.io/collector/receiver/otlpreceiver"
	"go.opentelemetry.io/collector/service/telemetry/otelconftelemetry"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"
)

const (
	floorConfig  = "../config.docker.yaml"
	valkeyConfig = "../config.docker.valkey.yaml"
	authOff      = "../config.ingest-auth.yaml"
	authBearer   = "../config.ingest-auth.bearer.yaml"

	tokenEnv    = "OBSERVER_OTLP_TOKEN"
	previousEnv = "OBSERVER_OTLP_TOKEN_PREVIOUS"
)

func factories() (otelcol.Factories, error) {
	f := otelcol.Factories{Telemetry: otelconftelemetry.NewFactory()}
	var err error
	if f.Receivers, err = otelcol.MakeFactoryMap[receiver.Factory](otlpreceiver.NewFactory()); err != nil {
		return f, err
	}
	if f.Processors, err = otelcol.MakeFactoryMap[processor.Factory](batchprocessor.NewFactory()); err != nil {
		return f, err
	}
	if f.Exporters, err = otelcol.MakeFactoryMap[exporter.Factory](
		rawfileexporter.NewFactory(), valkeystreamexporter.NewFactory()); err != nil {
		return f, err
	}
	f.Extensions, err = otelcol.MakeFactoryMap[extension.Factory](bearertokenauthextension.NewFactory())
	return f, err
}

func settings(uris ...string) otelcol.CollectorSettings {
	return otelcol.CollectorSettings{
		BuildInfo:               component.NewDefaultBuildInfo(),
		Factories:               factories,
		DisableGracefulShutdown: true,
		SkipSettingGRPCLogger:   true,
		ConfigProviderSettings: otelcol.ConfigProviderSettings{
			ResolverSettings: confmap.ResolverSettings{
				URIs: uris,
				ProviderFactories: []confmap.ProviderFactory{
					fileprovider.NewFactory(), envprovider.NewFactory(), yamlprovider.NewFactory(),
				},
			},
		},
	}
}

func freePort(t *testing.T) int {
	t.Helper()
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("free port: %v", err)
	}
	defer l.Close()
	return l.Addr().(*net.TCPAddr).Port
}

// gateway is a running collector built from a shipped gateway config plus an ingest-auth fragment. Only the bits
// a test host cannot use as shipped are overridden: listen addresses, the spool path, and self-telemetry.
type gateway struct {
	grpcAddr string
	httpURL  string
	spool    string
	col      *otelcol.Collector
	done     chan error
}

func startGateway(t *testing.T, fragment string) *gateway {
	t.Helper()
	g := &gateway{spool: t.TempDir(), done: make(chan error, 1)}
	grpcPort, httpPort := freePort(t), freePort(t)
	g.grpcAddr = fmt.Sprintf("127.0.0.1:%d", grpcPort)
	g.httpURL = fmt.Sprintf("http://127.0.0.1:%d", httpPort)

	col, err := otelcol.NewCollector(settings(
		"file:"+floorConfig,
		"file:"+fragment,
		"yaml:receivers::otlp::protocols::grpc::endpoint: "+g.grpcAddr,
		fmt.Sprintf("yaml:receivers::otlp::protocols::http::endpoint: 127.0.0.1:%d", httpPort),
		"yaml:exporters::rawfile::directory: "+filepath.ToSlash(g.spool),
		"yaml:service::telemetry::metrics::level: none",
		"yaml:service::telemetry::logs::level: warn",
	))
	if err != nil {
		t.Fatalf("new collector: %v", err)
	}
	g.col = col
	go func() { g.done <- col.Run(context.Background()) }()

	deadline := time.Now().Add(15 * time.Second)
	for col.GetState() != otelcol.StateRunning {
		select {
		case err := <-g.done:
			t.Fatalf("collector exited during startup: %v", err)
		default:
		}
		if time.Now().After(deadline) {
			t.Fatalf("collector did not reach Running (state %v)", col.GetState())
		}
		time.Sleep(20 * time.Millisecond)
	}
	return g
}

// stop shuts the collector down (flushing the batch processor into the spool) and returns everything it landed.
func (g *gateway) stop(t *testing.T) []byte {
	t.Helper()
	g.col.Shutdown()
	select {
	case err := <-g.done:
		if err != nil {
			t.Fatalf("collector run: %v", err)
		}
	case <-time.After(15 * time.Second):
		t.Fatal("collector did not shut down")
	}
	var landed []byte
	entries, err := os.ReadDir(g.spool)
	if err != nil {
		t.Fatalf("read spool: %v", err)
	}
	for _, e := range entries {
		b, err := os.ReadFile(filepath.Join(g.spool, e.Name()))
		if err != nil {
			t.Fatalf("read spool file: %v", err)
		}
		landed = append(landed, b...)
	}
	return landed
}

// traces is a one-span request whose span name is the marker the spool is searched for.
func traces(marker string) ptraceotlp.ExportRequest {
	td := ptrace.NewTraces()
	rs := td.ResourceSpans().AppendEmpty()
	rs.Resource().Attributes().PutStr("tamp.project.key", "configtest")
	span := rs.ScopeSpans().AppendEmpty().Spans().AppendEmpty()
	span.SetName(marker)
	span.SetTraceID([16]byte{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16})
	span.SetSpanID([8]byte{1, 2, 3, 4, 5, 6, 7, 8})
	return ptraceotlp.NewExportRequestFromTraces(td)
}

// sendGRPC exports one span over OTLP/gRPC with the given authorization metadata ("" sends none).
func sendGRPC(t *testing.T, addr, authorization, marker string) codes.Code {
	t.Helper()
	conn, err := grpc.NewClient(addr, grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatalf("grpc client: %v", err)
	}
	defer conn.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	if authorization != "" {
		ctx = metadata.AppendToOutgoingContext(ctx, "authorization", authorization)
	}
	_, err = ptraceotlp.NewGRPCClient(conn).Export(ctx, traces(marker))
	return status.Code(err)
}

// sendHTTP exports one span over OTLP/HTTP (protobuf) with the given Authorization header ("" sends none).
func sendHTTP(t *testing.T, baseURL, authorization, marker string) int {
	t.Helper()
	body, err := traces(marker).MarshalProto()
	if err != nil {
		t.Fatalf("marshal: %v", err)
	}
	req, err := http.NewRequest(http.MethodPost, baseURL+"/v1/traces", bytes.NewReader(body))
	if err != nil {
		t.Fatalf("request: %v", err)
	}
	req.Header.Set("Content-Type", "application/x-protobuf")
	if authorization != "" {
		req.Header.Set("Authorization", authorization)
	}
	res, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatalf("http send: %v", err)
	}
	defer res.Body.Close()
	return res.StatusCode
}

type attempt struct {
	name          string
	authorization string
	admitted      bool
}

// check sends every attempt over both front doors, asserts the per-request outcome, then asserts that exactly the
// admitted ones reached the spool and none of the rejected ones did.
func check(t *testing.T, fragment string, attempts []attempt) {
	t.Helper()
	g := startGateway(t, fragment)
	for _, a := range attempts {
		wantCode, wantStatus := codes.OK, http.StatusOK
		if !a.admitted {
			wantCode, wantStatus = codes.Unauthenticated, http.StatusUnauthorized
		}
		if got := sendGRPC(t, g.grpcAddr, a.authorization, "grpc-"+a.name); got != wantCode {
			t.Errorf("gRPC %s: got %v, want %v", a.name, got, wantCode)
		}
		if got := sendHTTP(t, g.httpURL, a.authorization, "http-"+a.name); got != wantStatus {
			t.Errorf("HTTP %s: got %d, want %d", a.name, got, wantStatus)
		}
	}
	landed := g.stop(t)
	for _, a := range attempts {
		for _, door := range []string{"grpc-", "http-"} {
			marker := door + a.name
			if got := bytes.Contains(landed, []byte(marker)); got != a.admitted {
				t.Errorf("spool contains %q = %v, want %v", marker, got, a.admitted)
			}
		}
	}
}

func TestNoTokenConfiguredAdmitsAsBefore(t *testing.T) {
	check(t, authOff, []attempt{
		{name: "no-header", admitted: true},
		{name: "any-bearer", authorization: "Bearer whatever", admitted: true},
	})
}

func TestTokenConfiguredRejectsMissingOrWrongToken(t *testing.T) {
	t.Setenv(tokenEnv, "s3cr3t-current")
	check(t, authBearer, []attempt{
		{name: "no-header", admitted: false},
		{name: "wrong-token", authorization: "Bearer nope", admitted: false},
		{name: "wrong-scheme", authorization: "Basic s3cr3t-current", admitted: false},
		{name: "bare-token", authorization: "s3cr3t-current", admitted: false},
		{name: "empty-bearer", authorization: "Bearer ", admitted: false},
		{name: "right-token", authorization: "Bearer s3cr3t-current", admitted: true},
	})
}

func TestRolloverAcceptsCurrentAndPreviousToken(t *testing.T) {
	t.Setenv(tokenEnv, "s3cr3t-new")
	t.Setenv(previousEnv, "s3cr3t-old")
	check(t, authBearer, []attempt{
		{name: "new-token", authorization: "Bearer s3cr3t-new", admitted: true},
		{name: "old-token", authorization: "Bearer s3cr3t-old", admitted: true},
		{name: "other-token", authorization: "Bearer s3cr3t-older", admitted: false},
		{name: "empty-bearer", authorization: "Bearer ", admitted: false},
	})
}

// Every shipped gateway config must still validate with either ingest-auth fragment merged on top.
func TestEveryGatewayConfigValidatesWithEitherFragment(t *testing.T) {
	t.Setenv(tokenEnv, "s3cr3t-current")
	t.Setenv("OBSERVER_VALKEY_ADDR", "localhost:6379")
	for _, base := range []string{floorConfig, valkeyConfig} {
		for _, fragment := range []string{authOff, authBearer} {
			name := strings.TrimPrefix(base, "../") + "+" + strings.TrimPrefix(fragment, "../")
			t.Run(name, func(t *testing.T) {
				col, err := otelcol.NewCollector(settings("file:"+base, "file:"+fragment))
				if err != nil {
					t.Fatalf("new collector: %v", err)
				}
				if err := col.DryRun(context.Background()); err != nil {
					t.Fatalf("dry run: %v", err)
				}
			})
		}
	}
}

// The bearer fragment fails closed. An empty entry in the accepted-token list would admit the literal gRPC
// metadata value "Bearer " (verified while building this), so a set-but-empty token must stop the collector from
// starting at all rather than run with a guessable credential.
func TestBearerFragmentWithEmptyTokenDoesNotStart(t *testing.T) {
	for _, tc := range []struct {
		name        string
		current     string
		setPrevious bool
	}{
		{name: "current-empty", current: ""},
		{name: "previous-set-but-empty", current: "s3cr3t-current", setPrevious: true},
	} {
		t.Run(tc.name, func(t *testing.T) {
			t.Setenv(tokenEnv, tc.current)
			if tc.setPrevious {
				t.Setenv(previousEnv, "")
			}
			col, err := otelcol.NewCollector(settings("file:"+floorConfig, "file:"+authBearer))
			if err != nil {
				t.Fatalf("new collector: %v", err)
			}
			if err := col.DryRun(context.Background()); err == nil {
				t.Fatal("dry run accepted the bearer fragment with an empty token")
			}
		})
	}
}

// The edge log-agent is itself an OTLP sender to the gateway, so with ingest auth on its fragment must put the
// current token on the agent's exporter while leaving the rest of the agent config intact. Resolved with confmap
// alone: the agent's own components (filelog, k8sattributes) are not what is under test here.
func TestLogAgentFragmentSendsTheCurrentToken(t *testing.T) {
	t.Setenv(tokenEnv, "s3cr3t-current")
	t.Setenv(previousEnv, "s3cr3t-old")
	t.Setenv("OBSERVER_GATEWAY_OTLP", "gateway:4317")
	resolver, err := confmap.NewResolver(confmap.ResolverSettings{
		URIs:              []string{"file:../config.logagent.yaml", "file:../config.logagent.auth.yaml"},
		ProviderFactories: []confmap.ProviderFactory{fileprovider.NewFactory(), envprovider.NewFactory()},
	})
	if err != nil {
		t.Fatalf("resolver: %v", err)
	}
	conf, err := resolver.Resolve(context.Background())
	if err != nil {
		t.Fatalf("resolve: %v", err)
	}
	if got := fmt.Sprint(conf.Get("exporters::otlp::headers::authorization")); got != "Bearer s3cr3t-current" {
		t.Errorf("agent authorization header = %q, want the current token", got)
	}
	if got := fmt.Sprint(conf.Get("exporters::otlp::endpoint")); got != "gateway:4317" {
		t.Errorf("agent endpoint = %q, the fragment must not disturb the base config", got)
	}
}
