# Custom OTel Collector distribution (ADR 0003): ocb generates the distribution from our manifest, then we
# compile it static. Build context is the repo root so the local exporter modules referenced by the manifest's
# `replaces` (../rawfileexporter, ../valkeystreamexporter) are present next to the generated _dist.
FROM golang:1.26-bookworm AS build
WORKDIR /build
COPY src/collector/ ./
# Generate the distribution with ocb (pinned to the manifest's collector version), then build it.
RUN go run go.opentelemetry.io/collector/cmd/builder@v0.166.0 --config otelcol-builder.yaml
WORKDIR /build/_dist
RUN CGO_ENABLED=0 go build -trimpath -o /collector .

# The :nonroot tag rather than a USER line: distroless ships the variant with uid 65532 already set,
# which is the upstream-supported way to do this (docker:S6471). Static binary, nothing to write.
FROM gcr.io/distroless/static-debian12:nonroot AS final
COPY --from=build /collector /collector
# Both raw-bucket configs are baked in; the active one is chosen by the container command (the floor file-spool
# config by default, the Valkey config via the deploy/compose.valkey.yml overlay).
COPY src/collector/config.docker.yaml /etc/observer/collector.yaml
COPY src/collector/config.docker.valkey.yaml /etc/observer/collector.valkey.yaml
# OTLP ingest auth fragments (ADR 0020), merged after either gateway config by a second --config. The deployment
# picks one: ingest-auth.yaml adds nothing (no token, the floor); ingest-auth.bearer.yaml requires the bearer token
# read from OBSERVER_OTLP_TOKEN at runtime. No token is ever baked into the image.
COPY src/collector/config.ingest-auth.yaml /etc/observer/ingest-auth.yaml
COPY src/collector/config.ingest-auth.bearer.yaml /etc/observer/ingest-auth.bearer.yaml
# Edge log-agent role config (TOBS-41): same image, a second role selected by the DaemonSet's --config arg.
COPY src/collector/config.logagent.yaml /etc/observer/collector.logagent.yaml
COPY src/collector/config.logagent.auth.yaml /etc/observer/collector.logagent.auth.yaml
# OTLP gRPC and HTTP front doors (ADR 0009).
EXPOSE 4317 4318
ENTRYPOINT ["/collector"]
CMD ["--config", "/etc/observer/collector.yaml"]
