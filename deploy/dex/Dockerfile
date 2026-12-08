# Bundled dev OIDC provider image (ADR 0013): the stock Dex with our dev config baked in, so there is no
# host bind mount (more robust on Docker Desktop and fully self-contained). Build context is the repo root.
FROM dexidp/dex:v2.46.1@sha256:65b72ca0f4b0bf6d4ada84ec21da8851782563404ac7b8f926923d27ceced9ab
COPY deploy/dex/config.yaml /etc/dex/config.yaml
# Dex 2.45 made ContinueOnConnectorFailure the default: a connector that fails to initialise is skipped and
# Dex serves anyway. With GitHub as the only connector that is a running login page nobody can log in through,
# so keep the pre-2.45 behaviour and fail at startup instead.
ENV DEX_CONTINUE_ON_CONNECTOR_FAILURE=false
# Stated rather than inherited (docker:S6471). Upstream dex already runs as 1001; making it explicit
# means a future base-image change cannot silently promote this to root.
USER 1001
ENTRYPOINT ["dex", "serve", "/etc/dex/config.yaml"]
