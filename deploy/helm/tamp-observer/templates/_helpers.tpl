{{/* Chart name / fullname / labels */}}
{{- define "tamp-observer.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "tamp-observer.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name (include "tamp-observer.name" .) | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}

{{- define "tamp-observer.labels" -}}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" | trunc 63 | trimSuffix "-" }}
app.kubernetes.io/name: {{ include "tamp-observer.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
{{- end -}}

{{/* Per-component selector labels: pass a dict {root, component} */}}
{{- define "tamp-observer.selectorLabels" -}}
app.kubernetes.io/name: {{ include "tamp-observer.name" .root }}
app.kubernetes.io/instance: {{ .root.Release.Name }}
app.kubernetes.io/component: {{ .component }}
{{- end -}}

{{/* Name of the Secret to read (existing or generated) */}}
{{- define "tamp-observer.secretName" -}}
{{- if .Values.secrets.existingSecret -}}
{{- .Values.secrets.existingSecret -}}
{{- else -}}
{{- printf "%s-secrets" (include "tamp-observer.fullname" .) -}}
{{- end -}}
{{- end -}}

{{/* Fully-qualified first-party image ref: pass a dict {root, repository, tag} */}}
{{- define "tamp-observer.image" -}}
{{- $reg := .root.Values.image.registry -}}
{{- $tag := .tag | default .root.Values.image.tag | default .root.Chart.AppVersion -}}
{{- printf "%s%s:%s" $reg .repository $tag -}}
{{- end -}}

{{/* Component service DNS names */}}
{{- define "tamp-observer.postgresHost" -}}{{ printf "%s-postgres" (include "tamp-observer.fullname" .) }}{{- end -}}
{{- define "tamp-observer.valkeyHost" -}}{{ printf "%s-valkey" (include "tamp-observer.fullname" .) }}{{- end -}}
{{- define "tamp-observer.collectorHost" -}}{{ printf "%s-collector" (include "tamp-observer.fullname" .) }}{{- end -}}

{{/* OTLP ingest auth (ADR 0020): the Secret holding the token(s), existing or chart-created */}}
{{- define "tamp-observer.ingestAuthSecretName" -}}
{{- .Values.collector.ingestAuth.existingSecret | default (printf "%s-ingest-auth" (include "tamp-observer.fullname" .)) -}}
{{- end -}}

{{/* OTLP ingest auth: the current token as OBSERVER_OTLP_TOKEN, for the collector and for in-cluster senders */}}
{{- define "tamp-observer.ingestAuthTokenEnv" -}}
- name: OBSERVER_OTLP_TOKEN
  valueFrom:
    secretKeyRef:
      name: {{ include "tamp-observer.ingestAuthSecretName" . }}
      key: {{ .Values.collector.ingestAuth.tokenKey }}
{{- end -}}

{{/*
Raw-bucket tier (ADR 0004, TOBS-115). On Kubernetes the raw bucket is Valkey and nothing else: the file spool is the
single-host floor, and here the collector and evaluator are separate pods with no volume in common. Every template
that needs the tier includes this one helper, so an unsupported tier fails the install with the reason instead.
valkey.enabled was removed (TOBS-122): it had one valid value, so a values file that still sets it false is refused
here with the change explained; true is what the chart does anyway and is ignored.
*/}}
{{- define "tamp-observer.rawBucket" -}}
{{- $tier := .Values.collector.rawBucket | toString -}}
{{- if eq $tier "file" -}}
{{- fail "collector.rawBucket=file is not supported by this chart: the file spool is the single-host (docker compose) raw bucket, and on Kubernetes the collector and evaluator are separate pods with no shared volume. Use collector.rawBucket=valkey (the default)." -}}
{{- else if ne $tier "valkey" -}}
{{- fail (printf "collector.rawBucket must be valkey (the only raw bucket this chart deploys), got %q." $tier) -}}
{{- else if and (hasKey .Values.valkey "enabled") (not .Values.valkey.enabled) -}}
{{- fail "valkey.enabled was removed from this chart: Valkey is the only raw bucket and is always deployed, and the chart has no external Valkey setting, so valkey.enabled=false would leave the collector and evaluator with no raw bucket. Delete valkey.enabled from your values." -}}
{{- end -}}
{{- $tier -}}
{{- end -}}

{{/*
imagePullSecrets for every pod spec the chart renders, the hook Job's included (TOBS-178). Takes the Kubernetes shape
(`- name: regcred`) or bare Secret names (`- regcred`). Renders nothing when the list is empty; each template
includes it under `with`, nindented to the pod spec.
*/}}
{{- define "tamp-observer.imagePullSecrets" -}}
{{- with .Values.imagePullSecrets -}}
imagePullSecrets:
{{- range . }}
{{- if kindIs "string" . }}
  - name: {{ . | quote }}
{{- else }}
  - name: {{ required "every imagePullSecrets entry needs a name" .name | quote }}
{{- end }}
{{- end }}
{{- end }}
{{- end -}}

{{/*
Storage tiers (ADR 0005/0006, TOBS-208). The evaluator writes spans and logs where evaluator.sink says, and the api reads
them where api.store says; the two are read in different pods, so the chart pairs them here, once, for every template.
  evaluator.sink=postgres    -> api.store postgres or duckdb (both read Postgres; DuckDB in-process). Empty: duckdb.
  evaluator.sink=clickhouse  -> api.store clickhouse (spans and logs are only in ClickHouse). Empty: clickhouse.
Any other pairing renders an api that cannot see new spans and logs, so it fails the render with the reason. Values
match case-insensitively, as the hosts read them (TOBS-137), and render in their canonical lower-case spelling. The
ClickHouse tier needs clickhouse.enabled (which puts OBSERVER_CLICKHOUSE on both pods) and, when the chart creates the
Secret, a connection string; without them both pods refuse to start.
*/}}
{{- define "tamp-observer.sink" -}}
{{- $sink := .Values.evaluator.sink | default "postgres" | toString | trim | lower -}}
{{- if not (has $sink (list "postgres" "clickhouse")) -}}
{{- fail (printf "evaluator.sink must be postgres or clickhouse, got %q." (toString .Values.evaluator.sink)) -}}
{{- end -}}
{{- if eq $sink "clickhouse" -}}
{{- include "tamp-observer.requireClickhouse" (dict "root" . "setting" "evaluator.sink=clickhouse") -}}
{{- end -}}
{{- $sink -}}
{{- end -}}

{{- define "tamp-observer.store" -}}
{{- $sink := include "tamp-observer.sink" . -}}
{{- $store := .Values.api.store | default "" | toString | trim | lower -}}
{{- if and $store (not (has $store (list "postgres" "duckdb" "clickhouse"))) -}}
{{- fail (printf "api.store must be empty (follow evaluator.sink), postgres, duckdb or clickhouse, got %q." (toString .Values.api.store)) -}}
{{- end -}}
{{- if not $store -}}
{{- $store = ternary "clickhouse" "duckdb" (eq $sink "clickhouse") -}}
{{- else if and (eq $sink "clickhouse") (ne $store "clickhouse") -}}
{{- fail (printf "api.store=%s does not match evaluator.sink=clickhouse: the evaluator writes spans and logs to ClickHouse only, and the api would read them from Postgres, so new spans and logs would never be shown. Set api.store=clickhouse, or leave api.store empty and the chart uses clickhouse." $store) -}}
{{- else if and (eq $sink "postgres") (eq $store "clickhouse") -}}
{{- fail "api.store=clickhouse does not match evaluator.sink=postgres: the evaluator writes spans and logs to Postgres, and the api would read them from ClickHouse, which receives nothing new. Set evaluator.sink=clickhouse for the ClickHouse tier, or api.store to postgres or duckdb (or leave it empty for duckdb)." -}}
{{- end -}}
{{- if eq $store "clickhouse" -}}
{{- include "tamp-observer.requireClickhouse" (dict "root" . "setting" "api.store=clickhouse") -}}
{{- end -}}
{{- $store -}}
{{- end -}}

{{/* The ClickHouse tier's connection: pass a dict {root, setting}. Renders nothing; fails when it is missing. */}}
{{- define "tamp-observer.requireClickhouse" -}}
{{- if not .root.Values.clickhouse.enabled -}}
{{- fail (printf "%s needs clickhouse.enabled=true: without it neither pod is given OBSERVER_CLICKHOUSE and both refuse to start. Set clickhouse.enabled=true with secrets.clickhouseConnectionString (or the observer-clickhouse key in secrets.existingSecret)." .setting) -}}
{{- else if and (not .root.Values.secrets.existingSecret) (not .root.Values.secrets.clickhouseConnectionString) -}}
{{- fail (printf "%s needs a ClickHouse connection string: set secrets.clickhouseConnectionString, or provide the observer-clickhouse key in secrets.existingSecret." .setting) -}}
{{- end -}}
{{- end -}}
