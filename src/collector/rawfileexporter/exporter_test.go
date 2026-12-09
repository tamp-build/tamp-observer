package rawfileexporter

import (
	"context"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"go.opentelemetry.io/collector/pdata/pcommon"
	"go.opentelemetry.io/collector/pdata/plog"
)

func TestLandWritesPayloadThenEnvelope(t *testing.T) {
	dir := t.TempDir()
	e := &rawExporter{cfg: &Config{Directory: dir, Source: "otlp"}}

	payload := []byte("opaque-otlp-bytes")
	if err := e.land("traces", payload); err != nil {
		t.Fatalf("land: %v", err)
	}

	var otlpPath, envPath string
	entries, _ := os.ReadDir(dir)
	for _, en := range entries {
		switch {
		case strings.HasSuffix(en.Name(), ".traces.otlp"):
			otlpPath = filepath.Join(dir, en.Name())
		case strings.HasSuffix(en.Name(), ".traces.json"):
			envPath = filepath.Join(dir, en.Name())
		}
	}
	if otlpPath == "" || envPath == "" {
		t.Fatalf("expected payload + envelope files, got %v", entries)
	}

	gotPayload, _ := os.ReadFile(otlpPath)
	if string(gotPayload) != string(payload) {
		t.Fatalf("payload mismatch: %q", gotPayload)
	}

	var env envelope
	b, _ := os.ReadFile(envPath)
	if err := json.Unmarshal(b, &env); err != nil {
		t.Fatalf("envelope unmarshal: %v", err)
	}
	if env.Signal != "traces" || env.Source != "otlp" || env.Format != "otlp-proto" {
		t.Fatalf("unexpected envelope: %+v", env)
	}
	if env.PayloadBytes != len(payload) {
		t.Fatalf("payload_bytes = %d, want %d", env.PayloadBytes, len(payload))
	}
	if env.ReceiptID == "" || env.ReceivedAt == "" {
		t.Fatalf("missing receipt id or received-at: %+v", env)
	}
	if env.PayloadFile != filepath.Base(otlpPath) {
		t.Fatalf("payload_file = %q, want %q", env.PayloadFile, filepath.Base(otlpPath))
	}
}

func TestReceiptIDsAreUnique(t *testing.T) {
	seen := map[string]bool{}
	for i := 0; i < 100; i++ {
		id, err := receiptID()
		if err != nil {
			t.Fatalf("receiptID: %v", err)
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

func TestConfigValidate(t *testing.T) {
	if err := (&Config{Directory: "spool"}).Validate(); err != nil {
		t.Fatalf("valid config rejected: %v", err)
	}
	if err := (&Config{Directory: ""}).Validate(); err == nil {
		t.Fatal("empty directory should be rejected")
	}
}

func TestDefaultConfig(t *testing.T) {
	c, ok := createDefaultConfig().(*Config)
	if !ok {
		t.Fatal("createDefaultConfig did not return *Config")
	}
	if c.Directory == "" || c.Source == "" {
		t.Fatalf("default config has empty fields: %+v", c)
	}
}

// TOBS-LOGTIME: a log read from a file or a stream often carries only its observed time. The evaluator takes the
// record's time from it then, so the landed payload has to keep it (OTLP LogRecord field 11) exactly as received.
func TestPushLogsKeepsObservedTime(t *testing.T) {
	dir := t.TempDir()
	e := &rawExporter{cfg: &Config{Directory: dir, Source: "otlp"}, logsM: &plog.ProtoMarshaler{}}

	ld := plog.NewLogs()
	rec := ld.ResourceLogs().AppendEmpty().ScopeLogs().AppendEmpty().LogRecords().AppendEmpty()
	observed := pcommon.Timestamp(1_765_000_000_123_456_789)
	rec.SetObservedTimestamp(observed)
	rec.Body().SetStr("observed only")
	if err := e.pushLogs(context.Background(), ld); err != nil {
		t.Fatalf("pushLogs: %v", err)
	}

	matches, _ := filepath.Glob(filepath.Join(dir, "*.logs.otlp"))
	if len(matches) != 1 {
		t.Fatalf("expected one landed logs payload, got %v", matches)
	}
	payload, _ := os.ReadFile(matches[0])
	got, err := (&plog.ProtoUnmarshaler{}).UnmarshalLogs(payload)
	if err != nil {
		t.Fatalf("unmarshal landed payload: %v", err)
	}
	landed := got.ResourceLogs().At(0).ScopeLogs().At(0).LogRecords().At(0)
	if landed.ObservedTimestamp() != observed || landed.Timestamp() != 0 {
		t.Fatalf("landed times = (%d, %d), want (0, %d)", landed.Timestamp(), landed.ObservedTimestamp(), observed)
	}
}
