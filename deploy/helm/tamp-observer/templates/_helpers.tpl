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
imagePullSecrets for every pod spec the chart renders, the hook Job's included (TOBS-HELM). Takes the Kubernetes shape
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
