# ADR 0019: CI source-map uploads authenticate as IdP machine identities, not stored upload tokens

* Status: Proposed
* Date: 2026-12-09
* Deciders: scott
* Tracking: TOBS-71

## Context and Problem Statement

Source-map upload (ADR 0017, TOBS-27) is `PUT /api/projects/{projectId}/versions/{versionId}/symbols`, gated to a
signed-in human Editor. Source maps are produced at build time, so the natural uploader is the release pipeline,
which has no human to log in. The pipeline needs a credential, and the question is who issues and holds it.

ADR 0013 fixes that authentication is always external and that tamp-observer holds no credentials. Admission is
an email allow-list, and capability RBAC is keyed off the admitted identity's role. A pipeline has no email, so
it can match neither as things stand.

## Decision Drivers

* **ADR 0013 holds as written.** No local credential store, not even a narrow one for uploads.
* **Least privilege for automation.** A pipeline credential leaks more easily than a human session; it must be
  able to do one thing, for named projects, and nothing else.
* **Fail closed.** Anything not explicitly mapped, and any endpoint not explicitly opted in, is refused.
* **Works from a laptop to an air-gapped enclave.** The same mechanism has to run against the bundled Dex on the
  single-box floor and against an in-enclave IdP (Keycloak, AD FS, Entra) at the top end.
* **Fit the existing auth stack.** One authority, one audience, one admission chokepoint; no parallel scheme.

## Decision

### 1. Pipelines authenticate as IdP machine identities

A release pipeline uses an OIDC **confidential client** registered in the same IdP and obtains a token with the
OAuth2 **client credentials** grant. The API validates it on the existing JwtBearer scheme: same authority,
same audience as a human login. The IdP issues, rotates and revokes the secret; tamp-observer stores nothing.

### 2. Authorization is an explicit, operator-configured client-id map, upload-only and project-scoped

Machine identities have no email, so the allow-list cannot authorize them. Instead the operator configures a map
from client id to the projects it may upload source maps to (`OBSERVER_SYMBOL_UPLOAD_CLIENTS`,
`clientId=projectKey[,projectKey...]` entries). This grants exactly one permission, source-map upload, and there
is no wildcard. The rules:

* A principal is a machine only if it carries **no email**. Its client id is the authorized party (`azp`, else
  `client_id`, else `appid`), never the audience. A token with an email is always a human and follows ADR 0013.
* The admission handler admits a machine only when its client id is mapped **and** the endpoint opted in with
  endpoint metadata. Only the source-map upload endpoint opts in, so a machine is refused (403) on every other
  `/api` route by the existing chokepoint.
* The upload endpoint then requires the route's project key to be in that client's list. An unknown project is
  403 for a machine, not 404, so a pipeline cannot probe for projects outside its scope. The existing check that
  the release belongs to the route's project still applies.
* Startup fails on a malformed map, a repeated client, an empty project list, a wildcard, or a mapping of the
  SPA's own client id (human logins are minted for that client, so mapping it would let any IdP user who drops
  the email claim act as a machine). Unset means no machine is admitted anywhere.
* Human Editor uploads are unchanged.

The map is deployment configuration rather than a stored document so that it sits beside the IdP trust settings
(authority, audience) that it depends on, and so a fresh install admits no machine until an operator says so.

### 3. Bundled Dex ships a dev-only CI client

The single-box floor's Dex gets a confidential dev client with a published dev secret, the `client_credentials`
grant enabled, and the SPA client listing it as a trusted peer so its tokens can carry the API audience
(`audience:server:client_id:tamp-observer`). The floor compose maps it to the demo project. Both are marked
dev-only like the existing dev user.

## Considered Options

### Project upload tokens stored hashed in tamp-observer (rejected)

The common pattern elsewhere: an Admin mints a per-project upload token in the UI, tamp-observer stores its hash,
and the pipeline presents it. It is simple to operate and needs no IdP work. Rejected because tamp-observer
would then hold credentials: issuance, hashing, rotation, revocation and their audit become ours to build and to
accredit, which is exactly the liability ADR 0013 refuses. It would also be a second authentication path beside
OIDC, which is the parallel auth stack this decision avoids.

### GitHub Actions OIDC as a second token issuer (possible follow-up, not built)

GitHub Actions can mint a short-lived OIDC token per job with no stored secret at all, which is attractive for
connected deployments. It is a different issuer from the configured authority, with its own claims (`repository`,
`ref`, `environment`) that would be the natural thing to map instead of a client id. Supporting it means a
second, separately configured JwtBearer issuer and a claim-based mapping. It does not serve air-gapped sites,
which cannot reach GitHub. Noted as a follow-up; nothing here precludes it, and the endpoint opt-in and fail-closed
rules would carry over unchanged.

## Consequences

### Positive

* ADR 0013 stands unamended: no credential is stored here, and the IdP stays the single place credentials live.
* A leaked pipeline secret can upload source maps to the listed projects and do nothing else; the IdP revokes it.
* Same mechanism on the bundled Dex and on an in-enclave IdP, so the floor exercises the production path.

### Negative / accepted costs

* **IdP setup per pipeline.** An operator registers a confidential client and makes its tokens carry the API
  audience. Accepted; the deployment guide documents it for Dex, Keycloak and Entra.
* **Mapping changes need an API restart.** The map is environment configuration. Accepted for now; moving it to
  an Admin-edited document behind the same rules is a later option.
* **Client-id claim conventions vary by IdP.** Covered by the `azp` / `client_id` / `appid` lookup; an IdP that
  uses none of these needs a claim mapper.

### Neutral / future-facing

* GitHub Actions OIDC as a second issuer (above).
* Audit of machine uploads joins human audit at the same chokepoint when audit lands (ADR 0013, section 3).
* If more machine permissions are ever needed, each is a new explicit opt-in, never a role.

## Links

* External authN, native RBAC, the admission chokepoint: ADR 0013 (TOBS-13).
* Symbolication and the upload endpoint: ADR 0017 (TOBS-18), TOBS-27.
* Deployment guide: `docs/deployment.md`, "CI source-map uploads (machine identity)".
