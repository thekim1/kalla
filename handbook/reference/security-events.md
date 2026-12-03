---
title: Security events
kind: reference
policy: admin
topics: [security, operations]
also: [SIEM, audit, säkerhetshändelse, säkerhetshändelser, säkerhetslogg, logg]
since: 0.13.0
generated: true
sources: [src/Kalla.Infrastructure/Security/SecurityEvents.cs]
---

# Security events

The security events the services log for the organisation's SIEM, by id and name.

## What is a security event?

A security event is a log record the services write for the organisation's SIEM, under the logger category `Kalla.Security`, with a stable numeric id and name. The operations page [Security events](../../docs/security-events.md) says how to collect them, what each carries and which alerts to set up.

## 5001 rag.auth.failed

The security event 5001, `rag.auth.failed`, is logged at level Warning. It is written for: a refused credential; for the admin, one per refused sign-in (credential `oidc-signin`). Its log line reads “Authentication failed: {Reason} ({Credential}) on {Endpoint} from {SourceAddress}, key {KeyId} {KeyPrefix} of client {ClientId}, x{Count} from {FirstSeen} to {LastSeen}”, each word in braces an attribute of the record.

## 5002 rag.access.denied

The security event 5002, `rag.access.denied`, is logged at level Warning. It is written for: an access-policy denial on an explicit request, at most once a minute per subject, reason and resource. Its log line reads “Access denied: {Reason} for {Action} on {ResourceType} {ResourceId} by {SubjectKind} {SubjectId} (client {ClientId}, key {KeyId}, config {ConfigVersion}) from {SourceAddress}, x{Count}”, each word in braces an attribute of the record.

## 5003 rag.residency.refused

The security event 5003, `rag.residency.refused`, is logged at level Warning. Its log line reads “Gateway answer discarded: residency {Observed} above the ceiling {Ceiling} on {Endpoint} (gateway request {GatewayRequestId})”, each word in braces an attribute of the record.

## 5004 rag.config.stale_refused

The security event 5004, `rag.config.stale_refused`, is logged at level Warning. Its log line reads “Security-relevant decisions refused: config not confirmed since {LastConfirmedAt} (cached version {CachedVersion}) on {Service}, x{Count}”, each word in braces an attribute of the record.

## 5005 rag.ceiling.refused

The security event 5005, `rag.ceiling.refused`, is logged at level Warning. It is written for: a ceiling denial, instead of 5002, with the levels. Its log line reads “Ceiling refused: {ResourceType} {ResourceId} at {ResourceLevel} above client ceiling {ClientCeiling} for {Action} by {SubjectKind} {SubjectId} (client {ClientId}, key {KeyId}, config {ConfigVersion}) from {SourceAddress}, reason {Reason}, x{Count}”, each word in braces an attribute of the record.

## 5006 rag.auth.throttled

The security event 5006, `rag.auth.throttled`, is logged at level Warning. It is written for: an address crossed `Api:AuthFailuresPerMinute`, once per address per window. Its log line reads “Address {SourceAddress} throttled on {Endpoint} after {Count} refused credentials in a minute”, each word in braces an attribute of the record.

## 5009 rag.mcp.client_refused

The security event 5009, `rag.mcp.client_refused`, is logged at level Warning. It is written for: a delegated token on `/mcp` from an `azp` that is not an enabled `mcp-client` in `config."Clients"`, at most once a minute per client id with the refusals it stands for. Its log line reads “MCP client refused: {ClientId} is not an enabled mcp-client (subject {SubjectId}) from {SourceAddress}, x{Count}”, each word in braces an attribute of the record.

## 5011 rag.gateway.delegation_missing

The security event 5011, `rag.gateway.delegation_missing`, is logged at level Warning. It is written for: a `2xx` or `304` answer to a call made as an assigned key lacks the `x-fors-on-behalf-of` echo of the key id sent, or echoes another; the call was aborted before use. Its log line reads “Gateway call {Step} aborted: no echo of the gateway key {GatewayKeyId} (assistant {AssistantId}, collection {CollectionId}, gateway request {GatewayRequestId})”, each word in braces an attribute of the record.

## 5012 rag.tool.definition_changed

The security event 5012, `rag.tool.definition_changed`, is logged at level Warning. It is written for: a tool server listed a definition that is neither the pinned one nor an approved pre-registration, dropped a pinned tool, added one, or changed its instructions; once per (tool, observed hash). Hashes are hex; never a description or schema. Its log line reads “Tool definition {Kind}: {ToolName} ({ToolId}) on tool server {ToolServerId}, pinned {PinnedHash}, observed {ObservedHash}”, each word in braces an attribute of the record.

## 5013 rag.tool.upstream_refused

The security event 5013, `rag.tool.upstream_refused`, is logged at level Warning. It is written for: a tool server refused our credential, or the token could not be obtained; once a minute per (server, reason) with the count. Never the token or the credential. Its log line reads “Tool server {ToolServerId} refused: {Reason} (status {Status}), x{Count}”, each word in braces an attribute of the record.

## 5014 rag.content.tag_neutralised

The security event 5014, `rag.content.tag_neutralised`, is logged at level Information. It is written for: reserved tags were neutralised in untrusted text before a model read it (`SourceKind` such as `tool_result`; `ResourceId` the caller's id of what carried it). Never the text. Its log line reads “Reserved tags neutralised in {SourceKind} {ResourceId}, x{Count}”, each word in braces an attribute of the record.

## 5015 rag.tool.result_refused

The security event 5015, `rag.tool.result_refused`, is logged at level Warning. It is written for: a tool result refused (`too_large`, `level_refused`, `protocol_error`). Never the result. Its log line reads “Tool result refused: {Reason} from tool {ToolId} on tool server {ToolServerId} ({ResultBytes} bytes, result level {ResultLevel}, effective level {EffectiveLevel})”, each word in braces an attribute of the record.

## 5101 rag.egress.blocked

The security event 5101, `rag.egress.blocked`, is logged at level Warning. It is written for: a fetch refused by the egress guard, at most once a minute per (source, reason) with the count. hostHash is the hex HMAC of the host name under `Security:CrawlKeyPepper`; host is set only for `public` sources. Its log line reads “Egress blocked: {Reason} ({AddressClass}) for {Purpose} of source {SourceId} run {RunId} ({Classification}) host {HostHash} {Host}, x{Count}”, each word in braces an attribute of the record.

## 5102 rag.malware.detected

The security event 5102, `rag.malware.detected`, is logged at level Warning. It is written for: clamAV found malware in a fetched or uploaded file; the file is quarantined. Its log line reads “Malware detected: {Signature} in {Sha256} ({Origin}) of source {SourceId} run {RunId} document {DocumentId} ({Classification})”, each word in braces an attribute of the record.

## 5105 rag.pipeline.refused

The security event 5105, `rag.pipeline.refused`, is logged at level Warning. It is written for: a published pipeline version failed validation and was not run; one per refused version. Its log line reads “Pipeline refused: version {PipelineVersionId} of pipeline {PipelineId} failed validation: {Reason}”, each word in braces an attribute of the record.

## 5106 rag.malware.scan_off

The security event 5106, `rag.malware.scan_off`, is logged at level Warning. It is written for: the worker started with `ClamAv:Mode = off`: files are stored without a malware scan. Once at every start. Its log line reads “Malware scan is off (ClamAv:Mode = off): files are stored without a scan”, each word in braces an attribute of the record.

## 6001 rag.admin.change

The security event 6001, `rag.admin.change`, is logged at level Information. It is written for: every audit entry the admin writes. Its log line reads “Admin {Actor}: {Action} {EntityType} {EntityId}”, each word in braces an attribute of the record.

## 6002 rag.admin.signin

The security event 6002, `rag.admin.signin`, is logged at level Information. Its log line reads “Admin {Actor} signed in from {SourceAddress} with roles {Roles}, departments {Departments}; session {SessionId}”, each word in braces an attribute of the record.

## 6003 rag.admin.signout

The security event 6003, `rag.admin.signout`, is logged at level Information. Its log line reads “Admin {Actor} signed out from {SourceAddress}; session {SessionId}”, each word in braces an attribute of the record.

## 6005 rag.admin.session.extended

The security event 6005, `rag.admin.session.extended`, is logged at level Information. Its log line reads “Admin {Actor} extended session {SessionId} until {ExpiresAt} from {SourceAddress}”, each word in braces an attribute of the record.

## 6006 rag.admin.access.denied

The security event 6006, `rag.admin.access.denied`, is logged at level Warning. It is written for: a 403 for a signed-in user, at most once a minute per user with the count since the last. Its log line reads “Admin {Actor} was refused {Method} {Path} x{Count} from {SourceAddress} (roles {Roles})”, each word in braces an attribute of the record.

## 6007 rag.admin.data.read

The security event 6007, `rag.admin.data.read`, is logged at level Information. It is written for: a read of a sensitive list (audit log, keys, feedback, access log, conversation views). Its log line reads “Admin {Actor} read {Path}{Query} from {SourceAddress}”, each word in braces an attribute of the record.

## 6008 rag.admin.setup.opened

The security event 6008, `rag.admin.setup.opened`, is logged at level Warning. It is written for: setup mode opened: `first_run` or `reopen`. Never the setup code. Its log line reads “Setup mode opened ({Kind}) until {EndsAt}”, each word in braces an attribute of the record.

## 6009 rag.admin.setup.code_refused

The security event 6009, `rag.admin.setup.code_refused`, is logged at level Warning. It is written for: wrong setup codes, sampled: at most one event per 10 seconds per instance, `Count` the wrong codes since the last one. Its log line reads “Setup code refused from {SourceAddress}: {Count} wrong codes since the last event”, each word in braces an attribute of the record.

## 6010 rag.admin.setup.session

The security event 6010, `rag.admin.setup.session`, is logged at level Warning. It is written for: a setup session started for a correct setup code. Its log line reads “Setup session {SessionId} started from {SourceAddress} until {ExpiresAt}”, each word in braces an attribute of the record.

## 6011 rag.admin.setup.test

The security event 6011, `rag.admin.setup.test`, is logged at level Warning. It is written for: a setup test finished: `Target` `kalla-admin` (a test sign-in, with the tested person's subject) or `open-webui` (a back-channel test, no person); `Result` `passed` or `failed` with its reason. Callbacks with an unknown test are sampled like 6009, `Count` the number since the last event (1 otherwise). Its log line reads “Setup test of {Target} {Result} ({Reason}) for {Subject} as platform admin {PlatformAdmin}; setup session {SessionId} from {SourceAddress}, x{Count}”, each word in braces an attribute of the record.

## 6012 rag.admin.setup.completed

The security event 6012, `rag.admin.setup.completed`, is logged at level Warning. It is written for: setup completed: the sign-in values the tested person signed in with are saved and setup is closed. Its log line reads “Setup completed by {Actor} in setup session {SessionId} from {SourceAddress}”, each word in braces an attribute of the record.

## 6013 rag.admin.setup.openwebui_saved

The security event 6013, `rag.admin.setup.openwebui_saved`, is logged at level Warning. It is written for: open WebUI's sign-in values saved in setup mode, setup still open; `Actor` is the person of the session's passed kalla-admin test, `ClientVerified` whether the test confirmed the client's credentials. Never a value. Its log line reads “Open WebUI's sign-in values saved by {Actor} in setup session {SessionId} from {SourceAddress}; client verified {ClientVerified}”, each word in braces an attribute of the record.
