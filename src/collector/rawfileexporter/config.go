package rawfileexporter

import (
	"errors"
	"time"

	"go.opentelemetry.io/collector/component"
	"go.opentelemetry.io/collector/config/configoptional"
	"go.opentelemetry.io/collector/config/configretry"
	"go.opentelemetry.io/collector/exporter/exporterhelper"
)

// Config controls where raw OTLP batches are landed.
//
// The exporter is deliberately dumb (ADR 0003/0004): it writes opaque OTLP bytes plus a
// minimal envelope to a spool directory and acks. No project lookup, no validation, no
// entity resolution. The .NET evaluator consumes the spool.
//
// Timeout, retry and queue are the standard exporterhelper settings (TOBS-190), with bounded
// defaults: a transient landing failure is retried instead of dropped, and every attempt at one
// batch lands it under the same receipt id (see receiptwrap).
type Config struct {
	// TimeoutConfig is the per-attempt timeout (`timeout`, default 5s).
	TimeoutConfig exporterhelper.TimeoutConfig `mapstructure:",squash"`
	// QueueConfig is the in-memory sending queue (`sending_queue`). Persistent storage and queue-side
	// batching are refused by Validate: both would lose the batch's receipt id.
	QueueConfig configoptional.Optional[exporterhelper.QueueBatchConfig] `mapstructure:"sending_queue"`
	// RetryConfig is the backoff for a failed landing (`retry_on_failure`).
	RetryConfig configretry.BackOffConfig `mapstructure:"retry_on_failure"`

	// Directory is the spool path where payload + envelope files are written.
	Directory string `mapstructure:"directory"`
	// Source is recorded verbatim in each envelope (transport/front-door identity).
	Source string `mapstructure:"source"`
}

func createDefaultConfig() component.Config {
	return &Config{
		TimeoutConfig: exporterhelper.NewDefaultTimeoutConfig(),
		QueueConfig:   defaultQueueConfig(),
		RetryConfig:   defaultRetryConfig(),
		Directory:     "raw",
		Source:        "otlp",
	}
}

// defaultRetryConfig retries a failed landing for up to a minute (long enough to ride out a
// bucket restart), backing off from 1s to at most 10s between attempts, then gives up.
func defaultRetryConfig() configretry.BackOffConfig {
	c := configretry.NewDefaultBackOffConfig()
	c.InitialInterval = time.Second
	c.MaxInterval = 10 * time.Second
	c.MaxElapsedTime = time.Minute
	return c
}

// defaultQueueConfig is an in-memory queue of at most 100 batches with one consumer: batches still
// land one at a time and in order, as they did before the queue, while a batch being retried no
// longer stalls the batch processor in front of it. No queue-side batching (the batch processor
// already batches, and merging requests would merge their receipt ids).
func defaultQueueConfig() configoptional.Optional[exporterhelper.QueueBatchConfig] {
	q := exporterhelper.NewDefaultQueueConfig()
	q.NumConsumers = 1
	q.QueueSize = 100
	q.Batch = configoptional.None[exporterhelper.BatchConfig]()
	return configoptional.Some(q)
}

// errPersistentQueue and errQueueBatch are the two sending_queue settings that would break the
// one-receipt-id-per-batch rule: the id travels with the request in its context, which neither a
// request restored from storage nor a request merged from several keeps.
var (
	errPersistentQueue = errors.New("rawfile: sending_queue.storage is not supported: a request restored from storage " +
		"loses its receipt id, so a retry would land the batch again under a new one")
	errQueueBatch = errors.New("rawfile: sending_queue.batch is not supported: merged requests lose their receipt ids; " +
		"batch with the batch processor in front of the exporter instead")
)

// Validate implements component.ConfigValidator.
func (c *Config) Validate() error {
	if c.Directory == "" {
		return errors.New("rawfile: directory must not be empty")
	}
	if c.QueueConfig.HasValue() {
		if c.QueueConfig.Get().StorageID.HasValue() {
			return errPersistentQueue
		}
		if c.QueueConfig.Get().Batch.HasValue() {
			return errQueueBatch
		}
	}
	return nil
}
