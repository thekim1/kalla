# Security events

The security events the services log for the municipality's SIEM: what each one means, what is never in them, and
which alerts are worth setting up.

**For:** the SIEM team and the security officer who sets up alerts, and the operator who answers them.
**Before you start:** an OpenTelemetry collector that can reach the SIEM
([optional components](optional-components.md#telemetry)).

The services log them under one logger category, **`Kalla.Security`**, with stable numeric ids and event names. The
source of truth for the code is `src/Kalla.Infrastructure/Security/SecurityEvents.cs`; a test fails when an event there
is missing from the table below.

## Getting them to the SIEM

Set `OTEL_EXPORTER_OTLP_ENDPOINT` on `kalla-api`, `kalla-worker` and `kalla-admin`. In an OpenTelemetry Collector, route
log records whose category is `Kalla.Security` to the SIEM:
[`deploy/otel/collector-siem.example.yaml`](../deploy/otel/collector-siem.example.yaml) does (syslog RFC 5424, with
Splunk, Elastic and Sentinel alternatives; copied from the gateway's). With Compose, set `KALLA_OTEL_ENDPOINT` in
`/etc/kalla/.env` (`init-deployment.sh --set KALLA_OTEL_ENDPOINT=…`); in a Portainer stack `KALLA_OTEL_ENDPOINT`, or the
gateway's `FORS_OTEL_ENDPOINT` alone; on Kubernetes `OTEL_EXPORTER_OTLP_ENDPOINT` in the overlay. The event id is the
record's `EventId`, the name its `EventName`, and each attribute below is a structured field.

## Rules

- **Ids and names are never changed or reused.** New events and new attributes are only added. Ranges:
  5001–5099 data-plane identity and access, 5101–5199 content and ingestion, 6001–6099 admin.
- **Never logged:** key material, tokens, JWTs, passwords, prompts, answers, document text, e-mail addresses, display
  names, group names.
- **Identifiers that may appear:** key id and its display prefix, client id, `SubjectId` (Entra `oid`, Open WebUI user
  id, key id or an anonymous HMAC), the admin's `oid` (`Actor`; `sub` where the identity provider has no `oid`, as
  Keycloak), session id (random, given at sign-in; never the cookie), and the source address.
- **Client-supplied text** (paths, query strings, user agents) is logged with control characters replaced by `?`, so it
  cannot start a forged log line. Logs are JSON outside development.
- **Source address:** the client's address. When the connection comes from a proxy listed in the admin's trusted
  proxies (Settings, *Network*), both kalla-api and the admin take the right-most untrusted `X-Forwarded-For` entry;
  otherwise it is the connection's address, so behind a reverse proxy that is not listed it is the proxy's.

## Events

Status: **emitted** means the services raise it today; **not emitted yet** means the id and name are kept for a
feature that is not built yet, so a SIEM rule can be written for it now.

| Id | Name | Level | Emitted by | When | Attributes | Status |
|---|---|---|---|---|---|---|
| 5001 | `rag.auth.failed` | Warning | api; admin | A refused credential (keys and tokens: once per bucket per flush). Admin: every refused sign-in, `Credential` = `oidc-signin` (`Reason` `callback_failed`: a callback that could not be completed, such as a forged, expired or replayed one, or one started before the sign-in values changed) | `Reason`, `Credential`, `Endpoint`, `SourceAddress` (for keys and tokens also `KeyId`, `KeyPrefix`, `ClientId`, `TeamId`, `DepartmentId`, `Count`, `FirstSeen`, `LastSeen`) | emitted |
| 5002 | `rag.access.denied` | Warning | api | An access-policy denial on an explicit request, at most once a minute per subject, reason and resource | `Reason`, `Action`, `ResourceType`, `ResourceId`, `SubjectKind`, `SubjectId`, `ClientId`, `KeyId`, `ConfigVersion`, `SourceAddress`, `Count` | emitted |
| 5003 | `rag.residency.refused` | Warning | api, worker | The gateway answered from a residency above the ceiling the call sent; the answer was discarded | `Ceiling`, `Observed`, `Endpoint`, `GatewayRequestId` | emitted |
| 5004 | `rag.config.stale_refused` | Warning | api, worker | Security-relevant decisions refused because the configuration was not confirmed within `Config:MaxUnconfirmedSeconds`; once a minute per instance | `Service`, `CachedVersion`, `LastConfirmedAt`, `Count` | emitted |
| 5005 | `rag.ceiling.refused` | Warning | api | A client asked for something above its classification ceiling | 5002's attributes + `ResourceLevel`, `ClientCeiling` | emitted |
| 5006 | `rag.auth.throttled` | Warning | api | An address crossed the refused-credential limit per minute | `SourceAddress`, `Endpoint`, `Count` | emitted |
| 5007 | – | – | – | Reserved (a later Graph member-group lookup) | – | reserved |
| 5008 | `rag.key.unexpected_use` | Warning | api | A key in its grace period used after its replacement was used: a leak signal | `KeyId`, `KeyPrefix`, `RotatedToKeyId`, `SourceAddress` | not emitted yet |
| 5009 | `rag.mcp.client_refused` | Warning | api | A delegated token on `/mcp` from an `azp` that is not an enabled MCP client, once a minute per client id | `ClientId`, `SubjectId`, `SourceAddress`, `Count` | emitted |
| 5010 | `rag.obo.refused` | Warning | tools | An on-behalf-of exchange failed | `Reason`, `ToolServerId`, `SubjectId`, `ClientId` | not emitted yet |
| 5011 | `rag.gateway.delegation_missing` | Warning | api, admin, worker | A `2xx` or `304` answer to a call made as an assigned gateway key lacks the `x-fors-on-behalf-of` echo of the key id sent, or echoes another, while `Gateway:RequireDelegationEcho` is on; the call was aborted before use | `Step`, `AssistantId` or `CollectionId`, `GatewayKeyId`, `GatewayRequestId` | emitted |
| 5012 | `rag.tool.definition_changed` | Warning | api, admin | A tool's definition changed, was removed or added since it was pinned, or the server's instructions changed (`Kind` `changed`, `removed`, `added`, `instructions-changed`); once per tool and observed hash, by the process whose connection saw it | `ToolServerId`, `ToolId`, `ToolName`, `Kind`, `PinnedHash`, `ObservedHash` | emitted |
| 5013 | `rag.tool.upstream_refused` | Warning | api, admin | A tool server refused our credential, or the hub could not get a token for it (`Reason` `unauthorized`, `forbidden`, `token_failed`, `credential_unavailable`, `tls`); once a minute per server and reason | `ToolServerId`, `Reason`, `Status`, `Count` | emitted |
| 5014 | `rag.content.tag_neutralised` | Information | api, admin | Reserved tags neutralised in a tool's result before a model reads it (`SourceKind` `tool_result`, the only value emitted). The tool hub emits it with the tool's id as `ResourceId`, once a minute per tool with `Count` the tags neutralised in that minute; the admin assistant's tools with `ResourceId` `admin-assistant/<tool>`, once per text | `SourceKind`, `ResourceId`, `Count` | emitted |
| 5015 | `rag.tool.result_refused` | Warning | api, admin | A tool result refused: `too_large` (the response passed the server's `MaxResponseBytes` and was aborted), `level_refused` (the server's result level is above the run's effective level; no request sent), `protocol_error` (malformed JSON-RPC or unexpected content); every refusal | `ToolServerId`, `ToolId`, `Reason`, `ResultBytes`, `ResultLevel`, `EffectiveLevel` | emitted |
| 5101 | `rag.egress.blocked` | Warning | worker | A fetch to a blocked or private address was refused; at most once a minute per (source, reason) | `Reason` (`private_address`, `embedded_address`, `scheme`, `port`, `userinfo`, `blocked_host`, `redirect_downgrade`), `AddressClass` (`loopback`, `rfc1918`, `link_local`, `cgnat`, `ula`, `multicast`, `reserved`), `Purpose`, `SourceId`, `RunId`, `Classification`, `HostHash` (HMAC of the host under `Security:CrawlKeyPepper`), `Host` (`public` sources only), `Count` | emitted |
| 5102 | `rag.malware.detected` | Warning | worker | ClamAV found malware in a fetched or uploaded file; the file is quarantined | `Signature`, `Sha256`, `Origin` (`upload`/`crawl`), `SourceId`, `RunId`, `DocumentId` (if any), `Classification` | emitted |
| 5103 | `rag.pii.flagged` | Warning | worker | A document became flagged for personal data | `DocumentId`, `ChunkSetId`, `Classification`, `Types`, `Counts` (numbers only), `SourceId`, `RunId`, `Reflag` | emitted |
| 5104 | `rag.parser.limit_exceeded` | Warning | worker | The parser refused a file for a size or bomb limit | `DocumentId`, `Limit` | not emitted yet |
| 5105 | `rag.pipeline.refused` | Warning | worker | A published pipeline version failed validation and was not run | `PipelineId`, `PipelineVersionId`, `Reason` | emitted |
| 5106 | `rag.malware.scan_off` | Warning | worker | The worker started with `ClamAv:Mode = off`: files are stored without a malware scan. Once at every start | – | emitted |
| 6001 | `rag.admin.change` | Information | admin | Every audit entry: a configuration change (`Action` `create`, `update`, `sync`, …), with the details in the audit log | `Actor`, `Action`, `EntityType`, `EntityId` | emitted |
| 6002 | `rag.admin.signin` | Information | admin | A sign-in (not an extension) | `Actor`, `SourceAddress`, `Roles`, `Departments`, `SessionId` | emitted |
| 6003 | `rag.admin.signout` | Information | admin | A sign-out | `Actor`, `SourceAddress`, `SessionId` | emitted |
| 6004 | `rag.conversation.access` | Information | admin | A comment reveal or conversation view, logged before decrypting | `Actor`, `RequestId`, `Event`, `Scope`, `ConversationId`, `Classification`, `AssistantId` | not emitted yet (when stored conversation content is allowed) |
| 6005 | `rag.admin.session.extended` | Information | admin | The person chose *Stay signed in* when the session was about to expire | `Actor`, `SessionId`, `ExpiresAt`, `SourceAddress` | emitted |
| 6006 | `rag.admin.access.denied` | Warning | admin | A 403 for a signed-in user; an admin assistant tool call the user may not make (`Method` `TOOL`, `Path` `admin-assistant/tools/<tool>`, `(unknown)` for a name that is no tool), also when a proposed change is applied after the user's role stopped allowing it; or a confirmation of a proposed change that belongs to another session or user (`Method` `POST`, `Path` `admin-assistant/actions`); at most once a minute per user, with the count since the last | `Actor`, `Method`, `Path`, `Count`, `SourceAddress`, `Roles` | emitted |
| 6007 | `rag.admin.data.read` | Information | admin | A read of a sensitive list: the audit log; keys, feedback, the access log and conversation views as they arrive | `Actor`, `Path`, `Query`, `SourceAddress` | emitted |
| 6008 | `rag.admin.setup.opened` | Warning | admin | Setup mode opened at kalla-admin's start: `Kind` `first_run` (never completed) or `reopen` (a new `Setup:Reopen` value). Never the setup code | `Kind`, `EndsAt` | emitted |
| 6009 | `rag.admin.setup.code_refused` | Warning | admin | Wrong setup codes, sampled: at most one event per 10 seconds per instance, with the number since the last event (the code checks are limited to 20 a minute per instance; a wrong code never voids the code) | `SourceAddress` (of the latest), `Count` | emitted |
| 6010 | `rag.admin.setup.session` | Warning | admin | A setup session started for a correct setup code | `SessionId` (`setup-` and a random id, never the cookie), `SourceAddress`, `ExpiresAt` | emitted |
| 6011 | `rag.admin.setup.test` | Warning | admin | A setup test finished: kalla-admin's test sign-in, or Open WebUI's back-channel test (no person signs in); or callbacks with an unknown, replayed or expired test (`Reason` `unknown_test`, sampled like 6009) | `Target` (`kalla-admin`, `open-webui`), `Result` (`passed`, `failed`), `Reason`, `Subject` (the tested person's `oid`, else `sub`; none for `open-webui`), `PlatformAdmin`, `SessionId`, `SourceAddress`, `Count` (1, or the sampled `unknown_test` callbacks since the last event) | emitted |
| 6012 | `rag.admin.setup.completed` | Warning | admin | Setup completed: the tested values are saved and setup is closed; the audit entry names the same person | `Actor` (the tested person), `SessionId`, `SourceAddress` | emitted |
| 6013 | `rag.admin.setup.openwebui_saved` | Warning | admin | Open WebUI's sign-in values saved in setup mode after their test (setup stays open); the audit entry names the same person | `Actor` (the person of the session's passed kalla-admin test), `SessionId`, `SourceAddress`, `ClientVerified` (whether the test confirmed the client's credentials) | emitted |

### `Reason` values

- **5001:** the gateway's `missing_key`, `invalid_key`, `key_revoked`, `key_expired`, `key_disabled`, `owner_inactive`,
  `address_not_allowed`, plus `origin_not_allowed`, `user_jwt_missing`, `user_jwt_invalid`, `user_jwt_expired`,
  `user_jwt_role`, `user_jwt_mismatch`, `token_invalid`, `token_expired`, `wrong_tenant`, `guest_refused`,
  `client_unknown`, `permission_missing`, `grant_invalid`, `grant_expired`. The admin emits `wrong_tenant` (a token from
  another Entra tenant) and `guest_refused` (a guest account). `client_not_allowed`: a valid key of another client than
  the deployment's own Open WebUI client asked kalla-api for Open WebUI's sign-in settings
  (`/internal/openwebui/sign-in`).
- **6011:** `passed`, or the step that failed: `browser_mismatch`, `secret_required`,
  `deployment_secret_without_authority`, `provider_error`, `token_refused`, `token_endpoint_unreachable`, `tls`,
  `insecure_endpoint`, `redirected`, `id_token_missing`, `id_token_invalid`, `nonce_mismatch`, `keys_unavailable`,
  `wrong_tenant`, `guest_refused`, `session_expired`, `unknown_test`. `open-webui`: `passed`, `client_refused` (the
  token endpoint answered `invalid_client` or 401), or, passed without confirming the client, `client_unverified`,
  `token_endpoint_unreachable`, `tls`, `redirected`, `insecure_endpoint`.
- **5002:**
  - the access check's deny codes, each explained in Help's *Deny codes* reference: `config_unconfirmed`,
    `client_unknown`, `client_disabled`, `client_not_allowed`, `credential_not_allowed`, `subject_not_allowed`,
    `permission_missing`, `not_found`, `key_scope`, `ceiling_exceeded`, `anonymous_not_allowed`,
    `client_stores_history`, `closed_collection`, `audience_mismatch`, `membership_unavailable`;
  - `conversation_not_owned`;
  - the tool hub's reasons for a refused call (`Action` `tool.call`, `ResourceType` `tool`, `ResourceId` the tool's
    id): `tool_not_allowed` (not in the run's tools: not linked, its skill not active, or not usable),
    `tool_grant_missing` (no grant for the assistant's department), `tool_clearance` (the server's clearance or result
    level below the run's level), `tool_unapproved` (the pinned definition lacks its approvals), `tool_drifted` (a
    definition other than the pinned one, or the tool held back after unexpected drift), `tool_write_disabled` (a tool
    that changes data: the hub calls none), `client_tool_policy` (the client's `ToolPolicy` is `none`).

Gateway counterparts: our 5001 with `wrong_tenant`/`guest_refused` is the gateway's 2008 (admin) or 3003 (Data API);
6001–6007 follow the gateway's 2001–2006.

## Alerts worth setting up

Each alert with the page that says what to do, where one does:

- any **5008** (a rotated-out key still in use after its replacement);
- **5005** from one client repeatedly (probing above its ceiling);
- any **5003** or **5011** from the chat role (5011: [costs](costs.md#security-event-5011-no-echo-of-the-gateway-key));
- any **5004** (configuration unconfirmed beyond the grace window);
- any **5102** (malware);
- any **5106** on a deployment that is meant to scan, since the malware scan was turned off
  ([optional components](optional-components.md#malware-scan));
- **5103** on a `public` reference with a personnummer;
- any **5001** `user_jwt_invalid` (Open WebUI secret mismatch or forgery);
- **5001** `wrong_tenant` or `guest_refused` repeatedly;
- several **6006** from one user (probing for rights); from the admin assistant:
  [the admin assistant](admin-assistant.md#security-events);
- any **6008** that no deployer asked for, and bursts of **6009** (someone guessing the setup code); any **6012** (the
  sign-in provider or client changed), and any **6013** (Open WebUI's provider or client changed): the runbook's
  [*Sign-in and the setup wizard*](runbook.md#sign-in-and-the-setup-wizard);
- **6002** from an address outside the municipal networks, or one `Actor` from two addresses at once;
- **6005** many times for one `SessionId` (a session kept alive unattended);
- **6007** of `/api/audit` outside office hours;
- an audit entry whose `SessionId` never had a **6002**;
- any **5012**, bursts of **5013**, any **5015** `level_refused`, and **5014** from one tool repeatedly
  ([tools](tools.md#when-something-fails)).
