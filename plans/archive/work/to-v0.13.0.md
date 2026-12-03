# Finished queue items up to v0.13.0


The ticked items of the work queues, moved here unchanged when `v0.13.0` was released (2026-12-03).
History: it does not bind. An item is found by its ID (`B-65`); the queues in `plans/work/` hold only open and waiting
items.

## Stream A (`stream-a.md`)

### [x] A-44 The worker split into libraries, one process and one image (#511) (#1145, #1146, #1148, #1151, #1158, #1167)
- **Taken** 2026-11-29: the plan is #511's
  [plan comment](https://github.com/thekim1/kalla/issues/511#issuecomment-7261348264), one PR per step, each green
  on its own.
- **Do:** the plan's six steps: `Kalla.Worker.Core`, `.Processing`, `.Connectors`, `.Engine`, `.Evaluation`, then the
  `internal` sweep with `CA1515` on in the libraries; `Kalla.Worker` stays the Web host that builds `kalla/worker`, and
  `Kalla.Worker.dll` keeps its name. The architecture test `WorkerArchitectureTests` checks the allowed references, raw
  HTTP only from Connectors, and that the egress types are not public. Each step adds its project to `Kalla.slnx`, its
  ownership line `src/Kalla.Worker.<X>/** a` above `src/Kalla.Worker/** a` (moving the stream-b sub-paths with their
  files) and a `changes/` note. The AdminApi → Answering half of #511 is not changed (the plan's assessment: by design).
- **Paths:** `src/Kalla.Worker/**`, `src/Kalla.Worker.*/**` (new), `tests/Kalla.Worker.Tests/**`,
  `tests/Kalla.ContractTests/**`, `benchmarks/**`, `Kalla.slnx` and `.github/stream-ownership.txt` (the user waived the
  ownership split for #511).
- **Done when:** each step: `Kalla.slnx` builds, `Kalla.Worker.Tests` green with the golden outputs unchanged,
  `Kalla.ContractTests` and `Kalla.Benchmarks` build where touched; the Connectors step publishes the image with the
  Playwright driver and `libatomic.so.1` and passes `RendererContainerTests`; the architecture test fails on a raw
  `HttpClient` constructed outside Connectors.
- **Waits on:** nothing.
- **Read:** #511 and its plan; repo-and-deployment §1, §3; connectors §7.

### [x] A-45 Site-profile learning for a host without a profile (connectors §5.6, *Learning*) (#1316)
- **Do:** the `preview` job of kind `site-profile`: at a crawl source's first preview or first sync on a (level, host)
  without a profile, sample 30–50 pages from the sitemap spread over path sections, each fetch taking its slot in the
  host budget (§6.3), and derive the profile deterministically, field by field as §5.6's table (CMS fingerprint →
  built-in preset, `mainRoot`, `boilerplate` at ≥ 60 % of pages, `linkBlocks`, `breadcrumb` without screen-reader
  text, `datePattern` against sitemap `lastmod`, `identityRule` only when id-only URLs give the same `OutputHash`,
  `ignoreQueryParams`, `excludedTypes`; `lastmodReliable` never `true`); learned values override the preset's. A new
  host's profile is applied at once: a `learned` version (`State applied`, `LearnedFromRunId`, `Sample`, `CreatedBy
  system:worker`), `AppliedVersionId` moved, `LastLearnedAt` and `NextLearnAfter` set, written to the admin audit log,
  and the stage preview's *Before / After* uses it (admin §4.7). Presets stay in code next to `IPipelineNode`
  (Sitevision; WordPress and Episerver/Optimizely when a source needs one).
- **Paths:** `src/Kalla.Worker*/**`, `src/Kalla.Pipelines/**`, `contracts/site-profiles/**`, `contracts/jobs/**`,
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.Pipelines.Tests/**`, `tests/fixtures/**`.
- **Done when:** learning on the 20 saved umea.se pages (`tests/fixtures/umea/`, served by a local fixture host with
  a sitemap) gives the values of to-verify #137 and extracts every page to its golden; a fixture site with no CMS
  fingerprint gets a profile from the landmarks; a host that has a profile is not learned again by this path; the
  sample's fetches are paced by `CrawlHosts`; #137's fixture part recorded in `results-a.md` (its live part with
  A-L1), with how many sampled pages of the fixture hosts still fell through to `body` (there is no SmartReader
  fallback: to-verify #31 closed as dropped, user 2026-11-29, connectors §5.6).
- **Waits on:** A-44.
- **Read:** connectors §5.6, §6.3; processing §3.7; admin §4.5 (*Site profiles*), §4.7; data-model §2.2
  (`SiteProfiles`, `SiteProfileVersions`); to-verify #137.

### [x] A-48 E-mail (`.eml`, `.msg`) with attachments as child documents (connectors §10; Z1 decided 2026-11-29) (#1318, #1321)
- **Do:** the parser's e-mail route (parser §5): Docling's e-mail backend for the body (`.msg` through `python-oxmsg`,
  never `extract-msg`), our splitter for the attachments (inline images under 50 KB dropped, an attached message as
  `message/rfc822`, a reference attachment listed `skipped: "reference"`), the response's `email_header` block,
  `email` metadata and `attachments[]` with one multipart part per attachment (§5.2), names as data only, the limits of
  §5.3 (`attachments`, `attachment_bytes`, `mime_depth`) in `contracts/parser/`. In the worker (connectors §10): the
  parts written to their raw blobs before the parent's fenced commit; in that commit the child `Documents` rows
  (`IdentityKind` `attachment`, `<parent identity>#att/<ordinal>`, `ParentDocumentId`, `AttachmentOrdinal`, `Depth`,
  `DisplayName`), soft-deleted children for ordinals that are gone, one `fetch` per new or changed child; the
  attachment intake (own ClamAV scan, sniff, §9.2's types, the depth rule: no deeper than the attachments of an
  attached e-mail, else `skipped` `attachment.depth`; `attachment.reference`); a run item per child; deletion with the
  parent in the same transaction, deletion-guard counts without children; replacing an uploaded e-mail re-runs the
  children; sender and recipients never in chunk text, *Detect personal data* on what is. `.eml`/`.msg` no longer
  `format_deferred`, uploaded or crawled.
- **Paths:** `src/parser/**`, `contracts/parser/**`, `contracts/jobs/**`, `src/Kalla.Worker*/**`, `tests/**` (a's),
  `tests/fixtures/**`; the schema and the citation side by B-103, the admin side by B-104.
- **Done when:** an uploaded `.eml` and `.msg`, each with a PDF attachment, give a parent and a child document, each
  searched and cited on its own (the child "Bilaga *name* i *subject*", knowledge §10.3); an `.eml` attached to an
  `.eml` gives its attachments as depth-2 children and a third level `skipped` `attachment.depth`; an attached zip ends
  `unsupported` `upload.archive` and the e-mail is indexed; an EICAR attachment ends `malware` and the run is degraded;
  101 attachments → `limit_exceeded` with no children; replacing the e-mail without one attachment soft-deletes that
  child; removing the parent removes every child; no sender or recipient address in any chunk; to-verify #64 and
  #189 recorded.
- **Waits on:** A-44; B-103 (the schema).
- **Read:** parser §5; connectors §9.2, §9.3, §10, §11; data-model §2.2 (`Documents`); knowledge §10.3; processing §9;
  to-verify #64, #189.

### [x] A-52 Publish plans from effect tags (engine §12.2, *Later (P2)*) (#1307)
- **Do:** the `publish-plan` preview computes, per live document of the affected sources, its route from the stored
  facts and its first affected stage: the earliest `stage` tag among the parameters that differ between the published
  and the candidate version and apply to that route, or the earliest stage whose code version differs; none → re-keyed
  only. Documents are grouped by first affected stage, each group with `EstimateCost` (parser pages, embedding tokens
  from current chunk counts) and a time from engine §18's rates. The same plan serves a pipeline-parameter change of a
  source (connectors §12.3) and a new site-profile version (`parse` for the host's HTML). The result is numbers and
  codes only, never text: `contracts/jobs/v1/preview.publish-plan.result.schema.json` as engine §12.2 (`groups[]` in
  the template's stage order with `fromStage`, `documents`, `parserPages`, `embeddingTokens`, `llmTokens`,
  `estimatedMinutes`; `rekeyedOnly`; the sums; `estimatedCostUsd` for the whole plan; `sources[]`), and P1's top-level
  `fromStage` goes. The admin's table of it is B-102, which waits on this contract.
- **Paths:** `src/Kalla.Pipelines/**`, `src/Kalla.Worker*/**`, `contracts/jobs/**`, `tests/Kalla.Pipelines.Tests/**`,
  `tests/Kalla.Worker.Tests/**`.
- **Done when:** a changed `chunkTokens` plans every document from *Chunk* with 0 parser pages; a changed OCR mode plans
  the parser documents from *Parse* and re-keys the HTML ones; an unchanged draft has no groups and `rekeyedOnly` =
  `documents`; a stage version bump plans from that stage; the `reprocess` run's counts match the plan's groups; the
  contract test validates the result against the schema and `documents` = the groups' sum + `rekeyedOnly`.
- **Waits on:** A-44.
- **Read:** engine §3.2, §3.3, §12.1, §12.2, §18; connectors §12.3, §12.4; admin §4.7.

### [x] A-56 Tools in the deployment: the `mcp` network, `kalla-mcp-kommun`, the tool identity's credential, the audit key (#1308)
- **Do:** `deploy/compose.mcp.yaml` (an overlay like `compose.ingestion.yaml`): `kalla-mcp-kommun` pinned by digest
  with the hardened anchor in zone `tools-hosted` (`cpu_shares` 256, `cpus` 0.5, `mem_limit` 384m), the internal `mcp`
  network with `kalla-api` and `kalla-admin` only (never the worker); the tool identity's credential in `kalla-api` and
  `kalla-admin` only (tools §4.6): on Entra the certificate `/run/certs/kalla-tools-entra.pfx`, on Keycloak the secret
  file `Tools__ClientSecret` in `kalla-secrets/api` and `kalla-secrets/admin`, written by the bootstrap from the
  optional `KALLA_TOOLS_CLIENT_SECRET` (default empty, so it needs no approval; repo-and-deployment §7.1), never the
  worker's; the realm additions for tools, `deploy/keycloak/rag-additions.tools.json`, **written by B-89** (stream b's
  path; its `kalla-tools` client and `kalla-mcp-kommun`'s client, role and client scope, identity §11.2): this item
  documents in `docs/keycloak.md` and the production setup how the operator adds it to the additions directory, with
  `KALLA_TOOLS_CLIENT_SECRET` the same value in the realm import and in Källa's stack;
  `Security__ToolAuditKey` generated by the bootstrap (api and admin; Decisions "Deployment values across releases");
  the image in `release.yml` and the image scan; the Portainer stack and the Kubernetes templates likewise; the Entra
  registrations of identity §12's package 2 (`kalla-tools` with a certificate, `kalla-mcp-kommun` with app role
  `Tools.Invoke` assigned to it) in `infra/entra/`, applied only when a tenant exists; `docs/` (production setup;
  runbook: events 5012–5015, the drift and approval flow, a certificate about to expire); the upgrade guide's step if
  an operator has one.
- **Paths:** `deploy/**` (not b's), `.github/**`, `images/**`, `infra/**`, `docs/**` (not b's).
- **Done when:** `deploy-checks` pass; a Compose stack with the overlay starts `kalla-mcp-kommun` reachable from
  `kalla-api` and `kalla-admin` and not from `kalla-worker`; a new and an upgraded deployment get a generated
  `Security__ToolAuditKey`; with `KALLA_TOOLS_CLIENT_SECRET` set the bootstrap writes `Tools__ClientSecret` for api and
  admin and not the worker, and unset writes none; the release builds and scans the image; `bicep build` of package 2
  passes.
- **Waits on:** B-93 (the server and its project), B-89 (the credential in code and `rag-additions.tools.json`), B-90
  (the audit key in code).
- **Read:** tools §2.2, §4.6, §8.1, §8.3; repo-and-deployment §6.1, §6.2, §6.3, §7.1; identity §11.2, §12; to-verify
  #93, #153, #186.

### [x] A-57 The Settings page's *Admin assistant* section (admin §18.9, §5.10)
- **Do:** a section *Admin assistant* in the *Platform* group of the Settings page, on `GET/PUT
  /api/settings/admin-assistant`: the model (models with tool support that the key may use), the ceiling as two radio
  buttons with neither chosen at first, the gateway key (optional), the three limits as short number fields with
  their units and hard caps; the sentence beside the ceiling about what is sent to the model and the data protection
  assessment; the line above the form while the model or the ceiling is unset; the server's refusals (V30, V32) on
  their fields. The section in search (Ctrl K). The texts are in `labels.ts` and `messages.ts`, which are stream b's:
  this item goes on a `main-session/` branch, or the texts come in a small `stream-b` pull request first.
- **Paths:** `src/admin-ui/src/platform/**`; `src/admin-ui/src/utils/labels.ts`, `messages.ts` (b's, see *Do*).
- **Done when:** Vitest for the section (off line, the ceiling unset at first, each refusal on its field); the
  accessibility spec over the section; shown in a browser on the FakeGateway stack: the assistant's button appears
  after model and ceiling are saved and goes when one is cleared.
- **Waits on:** B-109 (the settings route).
- **Read:** admin §4.6 (V30, V32), §5.10, §5.12, §18.6, §18.9; Decisions "Admin assistant", "Model pickers show what
  the key may use", "Admin UI in English".

### [x] A-58 The admin assistant in the docs
- **Do:** `docs/`: what the assistant is and is not (reads as the signed-in user, changes nothing, keeps no
  transcript); switching it on (the model, the ceiling and what each choice sends where, the DPIA condition, the
  optional assigned key and its budget in Fors); what a tightened chat is and why it can be refused before on-prem
  models exist; where its cost shows (Fors, not the Costs page); the metrics of admin §18.8 in the runbook. No
  upgrade step: it is off until configured, and it adds no deployment value.
- **Paths:** `docs/**` (not b's).
- **Done when:** the pages read against the built panel and settings section; `python3 -I scripts/check-doc-refs.py`
  gives 0 misses.
- **Waits on:** B-111, A-57.
- **Read:** admin §18; Decisions "Admin assistant"; to-verify #190, #191.

### [x] A-59 The *Writes* switch, the audit log's origin and the docs (admin §18.13, §18.14)
- **Do:** the *Writes* switch in the Settings page's *Admin assistant* section, with its sentence, shown only while
  the assistant is on; the Audit log page's origin filter and the origin beside the actor; `docs/`: what the
  assistant may propose and what it never does, that nothing runs without the confirmation and that it runs as the
  person who confirms, where the origin shows, the new metric and the 6006 case in the runbook, the sentence for the
  data protection assessment in `production-setup.md`. No upgrade step: the switch is off by default and adds no
  deployment value. The texts are in `labels.ts` and `messages.ts`, and the Audit log page is under
  `src/admin-ui/src/views/`, both stream b's: this item goes on a `main-session/` branch.
- **Paths:** `src/admin-ui/src/platform/**`, `docs/**`; `src/admin-ui/src/utils/labels.ts`, `messages.ts` and the
  Audit log view (b's, see *Do*).
- **Done when:** Vitest for the switch (absent while the assistant is off, off by default) and the origin filter; the
  accessibility spec over both; shown in a browser on the FakeGateway stack: with the switch off the panel proposes
  nothing, with it on a confirmed change shows in the Audit log with its origin; `python3 -I
  scripts/check-doc-refs.py` gives 0 misses.
- **Waits on:** B-113 (the setting and the column).
- **Read:** admin §5.10, §9.1, §18.11, §18.13, §18.14; Decisions "Admin assistant".

### [x] A-60 The handbook's layout, generator and checks (admin §19.2) (#1254; the image and the template: this item's second pull request)
- **Do:** `handbook/` with `README.md` (the rules of admin §19.2, for writers), the front matter, `manifest.json`;
  `scripts/handbook/generate.py` with the generated reference files (error codes and messages, the V-rules, *Needs
  attention* kinds, settings, roles × policies, run states and failure reasons, deny codes, security events,
  metrics, the glossary from `labels.ts`) and `--check`; `scripts/handbook/check.py` (routes and page files, marked
  labels, links, section length, headings, the manifest) in `verify.yml`'s guard job; the admin image carries
  `handbook/`; `site/content.mjs` publishes it; the pull request template's *Handbook:* line (root `*.md` and
  `.github/` are the main session's: ask in the pull request).
- **Paths:** `handbook/**`, `scripts/handbook/**`, `site/**`, `.github/workflows/verify.yml`, the admin image's
  Dockerfile.
- **Done when:** `generate.py --check` and `check.py` pass in the guard job and fail on a stale reference file, a
  marked label that is not in `labels.ts` and a broken link (shown by breaking each once); the reference files read
  right against the code tables they come from; the site's build shows the handbook.
- **Waits on:** nothing.
- **Read:** admin §19.2; Decisions "Handbook", "Admin UI in English".

### [x] A-61 Page skeletons, and the assistants area written (admin §19.2)
- **Do:** `generate.py` writes a skeleton per router route and tab (front matter, the fixed sections, one `###` per
  form field and action found in the view's labels, each marked `TODO`); the assistants area (the list, the page's
  five tabs, the test panel) written as the pattern for the rest.
- **Paths:** `handbook/**`, `scripts/handbook/**`.
- **Done when:** every route has a page file and `check.py`'s route check is on; the assistants pages have no `TODO`
  and were read against the running pages (say which stack); the release check fails on a `TODO` in a page file.
- **Waits on:** A-60.
- **Read:** admin §19.2, §5 (the pages), §10.1.

### [x] A-62 The other areas' pages (admin §19.2) (#1278 to #1282; the release check: the main session's handover pull request of 2026-12-02)
- **Do:** the page files of knowledge bases and sources, runs, costs and feedback, organisation and apps, and the
  platform pages, one pull request per area, each written against the running pages. The last area's pull request
  adds `check.py --release` to `release.yml` (user, 2026-12-02; `.github/` is the main session's, so that pull
  request is a `main-session/` one or the main session adds the step).
- **Paths:** `handbook/**`.
- **Done when:** no page file holds a `TODO`; `check.py` passes; each area's pull request says which stack its
  pages were read against.
- **Waits on:** A-61.
- **Read:** admin §19.2 and the area's sections of admin §5.

## Stream B (`stream-b.md`)

### [x] B-84 The re-checks first: MCP SDK, the argument validator, the Agent Skills spec (postponed M1, V1) (#1152)
- **Do:** the latest stable `ModelContextProtocol`, `.Core` and `.AspNetCore` against the 2.3.0 facts the tools design
  relies on (its *MCP SDK 2.3.0 facts* list and §4.2, §7.1): download into a scratch directory and read the XML docs and
  source without executing them; to-verify #53's source parts, each with a small test where the design says *test*
  (`McpAuthenticationHandler` as the challenge scheme beside our JWT bearer, `CallToolAsync` cancellation sending
  `notifications/cancelled`, `ListToolsAsync` pagination, `notifications/progress` when stateless, a pooled client
  after a session 404). V1: whether `LateApexEarlySpeed.Json.Schema` (pinned 4.2.4) validates the keyword subset of
  tools §4.7 step 2 with a regex timeout, else the in-house subset validator; Agent Skills changes after `69ef37e`
  (to-verify #55). M1's Entra and MCP-client questions (to-verify #54) need a tenant and the real clients: recorded as
  open with what each blocks. The pin of the chosen SDK version goes in `Directory.Packages.props` in a PR of its own
  (shared).
- **Paths:** `plans/work/results-b.md`, `tests/spikes/**` (b's), `Directory.Packages.props` (own PR).
- **Done when:** `results-b.md` has rows #53, #55 and the V1 answer with commands and links; the SDK version and the
  validator choice posted on #1135 for the main session to record in `postponed-decisions.md` (M1, V1) and the tools
  design (an API the design names that changed is listed there).
- **Waits on:** nothing.
- **Read:** postponed M1, V1; tools §4.2, §4.7, §7, §15; identity §8; to-verify #53, #54, #55.

### [x] B-85 The tool policy and the pure parts in `Kalla.Domain` (tools §5)
- **Do:** `ToolPolicy.Visible` and `Authorize` over `RunPolicyState` and a policy snapshot, the four layers of §5.1
  (server: usable, department grant, clearance, result level; skill: included or loaded; assistant: linked, not
  excluded; client: `ToolPolicy` `read`), built-ins passing by construction, names sorted; the clearance, result level
  and residency rules of §5.3 (`CK_ToolServers_Clearance`'s rule as code); `LethalTrifecta.Evaluate` (§5.4, the three
  legs, `ContainsThirdPartyText` defaulting true, `OpenWorldHint ≠ false`); the definition hash (`CanonicalJson` of §4.4:
  `icons` and `_meta` excluded; reuse the project's RFC 8785 implementation); model names `{serverSlug}_{toolName}` with
  the 55 + 8-hex cut (§6.4); `CostEstimate` (the gateway's text formula), `AgentLimits` (defaults and hard caps, §6.5);
  `SwedishCalendar` (2020–2040). No I/O.
- **Paths:** `src/Kalla.Domain/**`, `tests/Kalla.Domain.Tests/**`.
- **Done when:** the table-driven policy matrix of §11.1 (layers × client kinds × levels × grants × approvals × drift
  × static/progressive) and the property `Authorize(name) ≠ null ⇔ name ∈ Visible()`; `LethalTrifecta` cases;
  `CanonicalJson` golden hashes, a changed description, schema, annotation or title changing the hash, `icons`/`_meta`
  not; `CostEstimate` on golden values shared with the gateway's `CostCalculator`; the calendar's holidays.
- **Waits on:** nothing.
- **Read:** tools §2.1, §2.3, §4.4, §5, §6.4, §6.5, §11.1.

### [x] B-86 The skills and tools schema (data-model)
- **Do:** one migration: `config."Skills"`, `SkillVersions` (with `License`, `Metadata`, `ContentHash`, `CreatedBy`,
  `PublishedBy`, `GateRunId`), `SkillVersionFiles`, `SkillVersionLinks`, `SkillShares`, `ToolServers` (with
  `CK_ToolServers_Clearance`), `Tools`, `ToolDefinitions`, `ToolApprovals`, `ToolDepartmentGrants`;
  `audit."ToolCallEvents"` and `"ToolDefinitionObservations"`; `AssistantVersions.Skills` (`[{ skillId,
  excludedToolIds[] }]`, ≤ 20) and the view `PublishedAssistantVersions` with it; the grants of data-model §1.2 (api
  reads the skill and tool tables and inserts the two audit tables; admin writes `config` and inserts audit; the worker
  none) in `deploy/postgres/app-roles.sql` and the Kubernetes copy; the config outbox's tables (§5); entities and
  model. `chat."ToolCalls"` and the daily totals' tool columns exist already.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.MigrationService/` (not
  `Templates/**`), `deploy/postgres/app-roles.sql`, `deploy/kubernetes/base/app-roles.sql`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; `DatabaseRoleTests`: `kalla_api` inserts
  `ToolCallEvents` and `ToolDefinitionObservations` and cannot write `config`, `kalla_admin` reads the skill and tool
  tables, the worker reads none of them; the check constraint refuses a `sensitive` server that is not `OnPrem`.
- **Waits on:** nothing.
- **Read:** data-model §1.2, §2.1, §2.4, §5; tools §3.3, §4.4, §4.5, §9.1.

### [x] B-87 Skills in the admin API: draft, validate, publish, serve, roll back, share (tools §3) (#1188)
- **Do:** admin §4.5's `/api/skills`: the draft (name as the ASCII slug, description, body, files, tool links,
  classification, test questions as `evals/evals.json`, the `kalla.json` manifest checked against
  `contracts/skill/v1/manifest.schema.json`), **validate** (the format of §3.1, the limits of §3.4, reserved tags in the
  body refused, links visible to the department, level ≥ links), **publish** (an immutable version, label greater than
  every existing one), **serve** and **rollback** (V18: every assistant whose published version links the skill
  re-checked, refused with the list), **retire**, the share list (removal refused while linked); `EditSkills` and the
  role `rag-skill-editor` (identity's role groups, the Keycloak dev realm); audit actions of §9.2. The gate run starts
  with B-96; until then serve needs no finished run.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.AdminApi/**`, `contracts/admin/**`,
  `contracts/skill/**` (b's by the map since #1150), `deploy/keycloak/**`, `tests/**` (b's).
- **Done when:** API tests for each route and role; the spec cases of §11.1 (name rules, description length, a body
  over 20,000 characters, a path with `..`, a 21st file, `scripts/`); a manifest with `collections` refused; serve
  refused with the affected assistants when one would break V4 or V12; removing a department from the share list
  refused while its assistant links the skill; `evals.json` round trip.
- **Waits on:** B-86.
- **Read:** tools §3.1–§3.6, §3.10, §9.2; admin §3, §4.5, V4, V12, V18, V19; Decisions "Skills".

### [x] B-105 Direct tool links on assistants (tools §5.1, §5.4; data-model `AssistantVersions`)
- **Do:** one migration: `AssistantVersions.Tools jsonb NOT NULL DEFAULT '[]'` (`[{ toolId }]`, ≤ 20) and the view
  `PublishedAssistantVersions` with it; the entity and the snapshot in kalla-api; `ToolPolicy` layers 2 and 3 with the
  direct link (§5.1: a direct link passes layer 3; layer 1 still applies); `LethalTrifecta`'s composition with the
  direct tools (§5.4); the mode derivation (data-model §2.1: a direct tool → the agent loop); the draft's `tools` field
  in `/api/assistants/{id}/draft` with V12's tool rules (`too_many_tools`, `tool_not_granted`), V13 and V14 on save
  and publish once tools exist (B-91 adds the re-checks on revoke and disable).
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.MigrationService/` (not
  `Templates/**`), `src/Kalla.Api/**`, `src/Kalla.AdminApi/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; the §11.1 policy matrix gains the direct-link
  rows (a direct tool without a grant hidden, a direct tool with no skill visible, a direct link and a skill link of
  the same tool listed once) and the property `Authorize(name) ≠ null ⇔ name ∈ Visible()` still holds; `usesTools` for
  a direct link with no skill; a 21st direct tool refused; the trifecta refusal names a directly linked tool.
- **Waits on:** B-85, B-86.
- **Read:** tools §5.1, §5.2, §5.4, §6.1; data-model §2.1 (`AssistantVersions`, *Mode*); admin §4.5 (draft), V12–V14.

### [x] B-106 The trifecta's free-text rule fails closed (tools §5.4) (#1225)
- **Do:** `LethalTrifecta.TakesFreeText` as §5.4's *Free text, fail closed*: walk `patternProperties`, `prefixItems`
  and local `$ref`s (`#/$defs/…`, `#/definitions/…`; any other `$ref` free text; a cycle stops and counts as free
  text); an object schema whose `additionalProperties` is absent or `true` takes free text.
- **Paths:** `src/Kalla.Domain/Tools/**`, `tests/Kalla.Domain.Tests/**`.
- **Done when:** cases: integer-only properties with `additionalProperties` absent → free text, with `false` → not;
  a string in `patternProperties`, in `prefixItems` and behind a local `$ref` → free text; a `$ref` to another document
  → free text; a `$ref` cycle terminates; the existing cases unchanged.
- **Waits on:** nothing.
- **Read:** tools §5.4, §11.1.

### [x] B-88 Skills on assistants and in the RAG path (tools §3.9, §5.1 layer 3) (#1196)
- **Do:** the draft's skill links (`AssistantVersions.Skills`, `excludedToolIds`), validated on save and publish (V4,
  V12; V5, V6, V13, V14, V19 once tools exist, B-91); the mode derivation of §11.1 (no skills, skills without tools,
  every tool excluded → the RAG path; a served version with a tool → the agent loop, B-94); for assistants on the RAG
  path the served skill bodies appended to the system prompt as `<skill_content>` in link order and counted in chat
  §6.3's mandatory part (refused on publish above 6,000 estimated tokens); the snapshot in kalla-api carries served
  versions; the test panel shows the skills included.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Answering/**`, `src/Kalla.Api/**`,
  `src/Kalla.AdminApi/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** a chat turn of an assistant linking a know-how skill carries its body in the prompt (FakeGateway's
  recorded request); serving a new version reaches the next turn after the outbox without a republish; rollback the
  same; V12 refuses a seventh 1,000-token skill body; the tag neutraliser applies to sources, never to skill text.
- **Waits on:** B-87.
- **Read:** tools §3.5, §3.8 (*Trust*), §3.9; chat §6.3, §7.3; admin V4, V12; data-model §2.1 (`AssistantVersions`).

### [x] B-89 The tool hub, part 1: MCP client, credentials, verify on connect (`Kalla.Tools`, tools §4.1–§4.4, §4.6) (#1195)
- **Do:** the library `Kalla.Tools` (referenced by `Kalla.Api` and `Kalla.AdminApi`, never the worker):
  `ToolRegistrySnapshot` per config version; `McpClientPool` (Streamable HTTP only, the options of §4.2, one client per
  server and config version, recreated on transport close or a session 404, idle close, `Tools:MaxPooledClients`);
  `ToolAuthHandler` with `ClientCredentialsTokenClient` (OIDC discovery of the authority, `client_credentials` as
  `Tools:ClientId` with a `private_key_jwt` assertion when the certificate is mounted, otherwise the client secret
  `Tools__ClientSecret`, **on Keycloak in production too** (tools §4.6), token cached to 5 minutes before expiry, one
  request in flight per scope; `AuthSettings.scope` on Keycloak the server's client scope `kalla-mcp-<name>`); fail
  closed: not ready while an active server uses `client-credentials` and there is no credential, or the certificate
  expires within 7 days (the 7-day rule is the certificate's only; a secret counts only by its absence), no
  unauthenticated request; the hosted-subnet check on every connection; `DefinitionVerifier` (re-list and compare
  hashes before the first call on a connection; an unexpected definition disabled in memory, an observation row,
  event 5012). `FakeMcpServer` in `Kalla.TestKit` with the modes of §11.2. The Keycloak dev realm's rows of identity
  §11.1 (`kalla-tools` service account only, *full scope allowed* off, `service_account` default scope, secret
  generated by the AppHost; `kalla-mcp-kommun` with client role `Tools.Invoke` given only to
  `service-account-kalla-tools`; the optional client scope `kalla-mcp-kommun` with its audience and role mappers), the
  AppHost's wiring, and **`deploy/keycloak/rag-additions.tools.json`** (identity §11.2: the same rows, secret
  `$(env:KALLA_TOOLS_CLIENT_SECRET)`), which A-56 documents and wires into the deployment.
- **Paths:** `src/Kalla.Tools/**` (new), `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Api/**`,
  `src/Kalla.AdminApi/**`, `src/Kalla.AppHost/**`, `deploy/keycloak/**`, `tests/**` (b's) incl. `Kalla.Tools.Tests`
  (new), `Kalla.slnx` (own PR), `Directory.Packages.props` (own PR, the SDK pin of B-84).
- **Done when:** against Keycloak in Testcontainers the hub gets a client-credentials token with the client secret and
  `FakeMcpServer` sees it; no credential, or a certificate expiring within 7 days, keeps the process not ready; a token
  failure gives 5013 and no request; a redirect is refused; a URL resolving outside the `mcp` subnet is refused; a
  changed definition after N lists is disabled in memory with 5012 and an observation; to-verify #87's Keycloak part
  and #186 recorded (`aud`, `roles`, `client_id` without `sid` with and without the scope; keycloak-config-cli on
  `rag-additions.tools.json` with and without `KALLA_TOOLS_CLIENT_SECRET`).
- **Waits on:** B-84 (the SDK version), B-85, B-86.
- **Read:** tools §2.1–§2.3, §4.1–§4.4, §4.6, §11.2; identity §11.1, §11.2, §12.2; repo-and-deployment §1, §3;
  to-verify #87, #186.

### [x] B-90 The tool hub, part 2: execution, results, limits, audit (tools §4.7–§4.11, §9) (#1223)
- **Do:** the pool's verify age, which B-89 was built without (§4.3: a client in use re-lists and compares before its
  next call once its last verification is older than `Tools:VerifyInterval`, 5 min); `InProcessToolHub.CallAsync`
  through §4.7's steps: the policy re-check (`denied` + 5002), arguments ≤ 8 KiB
  validated against the pinned input schema by B-84's validator (50 ms regex timeout), the three rate counters over
  `IRateLimitStore` (in memory; Redis when configured), `ServerBulkhead` with its circuit, the call with the deadline and
  `TimeoutMs`, the response cap (`too_large` + 5015), the one retry rule; `ResultNormaliser` (§4.8: content blocks, NFC,
  controls, tag neutralisation with 5014, 16,000 characters, the `<tool_result>` wrapper with `trust`); the outcomes and
  fixed texts of §4.11; `ToolCallAuditWriter` (bounded channel, batches, `ArgumentsHmac` with `Security:ToolAuditKey`,
  never arguments or results); the metrics and traces of §10; `docs/security-events.md` rows 5012–5015 and the 5002
  reasons.
- **Paths:** as B-89, plus `docs/security-events.md`.
- **Done when:** the unit cases of §11.1 (bulkhead, circuit open and half-open, normaliser, neutraliser, validator,
  name mapping); against `FakeMcpServer`: slow → `timeout`, huge → `too_large` + 5015, `isError` → `tool_error`,
  image and resource-link content replaced, 401 → `auth_failed` + 5013, invalid JSON-RPC → `protocol_error`, a write
  tool refused; every outcome writes one `ToolCallEvents` row; a client in steady use whose server changes a definition stops calling
  it within `Tools:VerifyInterval`; the telemetry scan test finds no marker argument or
  result in logs, traces, metrics or `audit`.
- **Waits on:** B-89.
- **Read:** tools §4.7–§4.11, §9, §10, §11.1, §11.2; data-model §2.4; identity §10.

### [x] B-91 Tool servers in the admin API: register, discover, approve, grant, drift (tools §4.4, §4.5)
- **Do:** admin §4.5's `/api/tool-servers` (register with URL, slug, auth settings, clearance, result level, residency,
  `ContainsThirdPartyText`, owner team, system owners; update; connection test; discover through the admin's
  in-process client, every tool `pending-approval` with a `ToolDefinitions` row and the instructions' snapshot),
  `/api/tool-definitions/{id}/approvals` (`platform-admin` by `Admin` with the heuristic warnings of §4.5,
  `system-owner` by a listed `oid`; two different people for a new or drifted definition; withdrawal disables),
  `/api/tool-servers/{id}/pre-registrations` (golden `tools/list` by a system owner, one `Admin` approval),
  `/api/tools/{id}/grants`, `/api/tool-observations`; the risk level (`read` only with `ReadOnlyHint` and not
  `DestructiveHint`, `Settings.Tools.WriteToolsEnabled` and `Tools:AllowWrite` false); V5, V6, V13, V14, V19, V22 on the
  assistant saves that reach a tool (the skill saves' when B-88 is in); V12's re-check when a directly linked tool's
  grant is revoked or the tool disabled; the drift leader `DefinitionDriftMonitor` (advisory lock, every 15
  minutes jittered; after a pre-registration is approved that server every `Tools:PreRegisteredCheckInterval`, 30 s,
  until observed or 24 h; a pre-registered definition repinned, `tool.repin`; anything else `disabled-changed` or
  `removed` within 60 s through the outbox); **Check now** (`POST /api/tool-servers/{id}/check`, `toolserver.check`);
  audit actions of §9.2.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Tools/**`, `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**`
  (b's), `contracts/admin/**`, `tests/**` (b's).
- **Done when:** API tests for each route and role; a new tool needs two different approvers; a pre-registered change is
  repinned by the leader without a disable and within a minute of being served; Check now re-lists at once; an
  unexpected change disables the tool and kalla-api no longer lists it
  after the outbox; re-approval with two people; a write tool cannot be allowed; the lethal-trifecta refusal names the
  contributing collections and tools.
- **Waits on:** B-89, B-105.
- **Read:** tools §4.4, §4.5, §5.3–§5.5, §9.2; admin §3, §4.5, V5, V6, V13, V14, V19, V22.

### [x] B-92 The agent loop, part 1: steps, built-ins, limits (tools §6.1–§6.6, §6.8–§6.10) (#1255)
- **Do:** `AgentAnswerStrategy` beside the RAG strategy in `Kalla.Answering`: the prefetch (step 9), the prompt and
  frame of §6.2, the loop with `tools = ToolPolicy.Visible(...)` and `tool_choice` (`none` on the final step), the
  built-ins `search_knowledge` (run-wide numbers, §6.8) and `current_date`, `ToolCallStreamParser`, the limits and the
  cost estimate of §6.5 (unknown price fails closed), parallel calls (§6.6), the token budget (§6.9), the failure modes
  (§6.10), each step's gateway checks before a byte, `x-fors-step: agent-{n}`; the FakeGateway's scripted tool modes
  (per-step assistant messages with `tool_calls` in deltas). The assistant's limits (`QuerySteps.agent`,
  `PUT /api/assistants/{id}/limits`, `assistant.limits`).
- **Paths:** `src/Kalla.Answering/**`, `src/Kalla.Api/**`, `src/Kalla.AdminApi/**`, `src/Kalla.FakeGateway/**`,
  `src/Kalla.Domain/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** with scripted modes: a turn with two `search_knowledge` steps cites with run-wide numbers; the ninth
  call gets the final step; the cost reserve and the 60 s clock end the loop; a third identical call is not executed; a
  final step asking for tools delivers its text or the fixed sentence; deltas split at every byte parse the same.
- **Waits on:** B-85, B-105.
- **Read:** tools §6.1–§6.6, §6.8–§6.10, §11.1, §11.2; chat §4.1, §6.3, §7.2, §8, §9.

### [x] B-93 `kalla-mcp-kommun` with the mock fee calculator (tools §8.1, §8.5) (#1164)
- **Do:** the project `src/Kalla.Mcp.Kommun` with `tests/Kalla.Mcp.Kommun.Tests` (tools §8.1: an ordinary project of
  this repository, in `Kalla.slnx` and the AppHost, built and tested by `verify.yml`, released with Källa, no workflow
  of its own), following the template's conventions: `MapMcp("/mcp")` stateless; JWT for this server only, app-only,
  role `Tools.Invoke` (Keycloak: `aud` its own client `kalla-mcp-kommun`, app-only by `client_id` and no `sid`,
  identity §7.1 step 4, `Tools.Invoke` a client role, `tid` only where a tenant is configured; Entra as §8.1);
  `list_fee_types` and `calculate_fee` with `ReadOnly = true`, `Idempotent`,
  `OpenWorld = false`, structured results naming source and validity and `sample_data: true`; tariffs as data
  (`Data/tariffs/*.json` against the tariff schema, fail to start on an invalid file; `decimal`, half-open brackets,
  whole kronor); `/health/live`, `/health/ready`, `/version`; the golden `tools/list` in
  `src/Kalla.Mcp.Kommun/Contracts/tools.golden.json` and the tariff schema in `Contracts/tariff.schema.json`; the
  AppHost's `mcp-kommun`. The realm's client, role and client scope for it are B-89's.
- **Paths:** `src/Kalla.Mcp.Kommun/**`, `tests/Kalla.Mcp.Kommun.Tests/**` (b's by `src/**` and `tests/**`),
  `src/Kalla.AppHost/**`, `deploy/keycloak/**`, `Kalla.slnx` (own PR).
- **Done when:** §8.1's contract tests: `tools/list` equals the golden file, each tool called with the golden examples,
  schema-invalid input → `isError`, 401 without a token, 403 for a wrong audience, role or a delegated token, no
  `Mcp-Session-Id`, responses ≤ 64 KiB, the description lint; a unit test fails on a tool without `ReadOnly = true`;
  25 m² with `startbesked` gives 9,800 + 4,400 kr on the sample tariff; an out-of-range quantity gives the fixed text.
- **Waits on:** B-84 (the SDK version); B-89 for the realm rows (the contract tests can start against a local key).
- **Read:** tools §8.1, §8.3–§8.5; identity §7.1, §11.1; repo-and-deployment §1, §3; postponed O2.

### [x] B-96 The skill gate (tools §3.7)
- **Do:** publishing a skill version starts its gate run in kalla-admin (one per version under an advisory lock,
  restarted after a restart): the models of the active assistants linking it (else `Settings.Tools.SkillGateModel`),
  each question through `Kalla.Answering` as the assistant would run it (the agent loop with the skill's read-only
  tools through the admin's hub, or the RAG path), `x-fors-step: skill-gate`, temperature 0; `EvaluationRuns`
  (`Trigger = skill-publish`) and `EvaluationQuestions` (`Layer = skill`); the measures retrieval, tool use and
  restraint, compared with the served version's last run, the questions that got worse; **Run again**; the cost shown
  before publish. Serve needs a finished run (V18). Tool calls audited with `SubjectKind = service`.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Answering/**`, `src/Kalla.Tools/**`, `contracts/admin/**`, `tests/**`
  (b's).
- **Done when:** against the FakeGateway and `FakeMcpServer`: a report per model with the three measures, the comparison
  with the served version, a run interrupted by a restart started again, serve refused before the run finishes.
- **Waits on:** B-87, B-94.
- **Read:** tools §3.7; processing §13.4; admin §7.2, V18.

### [x] B-97 The admin UI: Skills, and skills on the assistant page
- **Do:** the Skills page (list; the editor of tools §3.6's workflow: draft with a token estimate, files, tool links,
  classification, test questions, Validate, Publish, the gate report, Serve, Roll back, Retire, the share list); on the
  assistant page the linked skills with **Uses tools**, excluded tools, static or progressive, and the limits
  (platform admins up to the hard caps); the test panel's tool calls. Admin §5.12's layout rules.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`.
- **Done when:** Vitest for the editor's states and each refusal's text; the accessibility spec; shown in a browser at
  the three widths and themes with the keyboard pass.
- **Waits on:** B-87, B-88 (B-96 for the report, B-92 for the limits; the page ships without them and gains them).
- **Read:** tools §3.5–§3.7; admin §5.3, §5.5.4, §5.12; Decisions "Admin UI in English".

### [x] B-98 The admin UI: tool servers, approvals, grants, drift, and Home's attention items (#1312)
- **Do:** the Tool servers page (register, connection test, discovered tools, the approval form with the heuristic
  warnings and the two-person rule, pre-registrations for system owners, grants per department, observations with the
  definition diff and re-approval, **Check now**); on the assistant page a **Tools** section to link and unlink granted
  tools directly (B-105), with **Uses tools** and the limits; Home's *Needs attention*: tool drift and pending approvals (admin §5.5.1).
- **Paths:** as B-97, plus `src/Kalla.AdminApi/**` for the attention items' queries.
- **Done when:** Vitest for the approval flow (a second approval by the same person refused) and the diff; the
  attention items in API tests; shown in a browser as B-97.
- **Waits on:** B-91, B-105.
- **Read:** tools §4.4, §4.5, §8.4; admin §3, §5.3, §5.5.1, §5.12.

### [x] B-107 `Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing` out of `kalla-mcp-kommun` (tools §8.1) (#1213)
- **Do:** the two projects of §8.1 (*Where the three live*), extracted from `src/Kalla.Mcp.Kommun` with no behaviour
  change except: `ToolCallGuard` validates the arguments in one pass (one `Utf8JsonWriter` over the argument map, not
  `JsonNode` and a re-parse) and logs an unexpected tool exception with the tool's name and the exception type, never
  the arguments, before the fixed text; the schemas follow §8.1's *Input schemas* row (`additionalProperties: false`,
  non-nullable array items, optional parameters omitted), with the golden file regenerated and a convention test;
  `Kalla.Mcp.Testing`'s golden check uses `Kalla.Domain`'s `ToolDefinitionHash` and `CanonicalJson` as linked source
  files instead of its own member list (no project reference, so the template's copy carries them).
  `kalla-mcp-kommun` keeps only its tariffs, tools and `Program.cs`. B-99's template replaces its copies of kommun's
  `McpAuthentication.cs`, `ToolCallGuard.cs` and `ToolResults.cs` and of the test helpers with copies of the two
  projects, stamped with the Källa version, and its sample tool follows the *Input schemas* row.
- **Paths:** `src/Kalla.Mcp.Hosting/**`, `src/Kalla.Mcp.Testing/**` (new), `src/Kalla.Mcp.Kommun/**`,
  `tests/Kalla.Mcp.Kommun.Tests/**`, `templates/**`, `Kalla.slnx` (own PR).
- **Done when:** B-93's contract, auth and tariff tests pass unchanged on top of the projects; the guard's log test (an
  exception logged with the tool's name, the marker argument absent); `list_fee_types` and `calculate_fee` advertise
  `additionalProperties: false` and non-nullable array items in the regenerated golden file; B-99's generation test
  still passes, and a test fails when the template's copies differ from the projects.
- **Waits on:** nothing (B-93 and B-99 are in).
- **Read:** tools §8.1, §5.4; postponed O2.

### [x] B-99 The MCP server template `kalla-mcp-server` (tools §8.1) (#1197)
- **Do:** `templates/mcp-server/` (`dotnet new kalla-mcp-server`, packaged as `Kalla.Templates`), minimal: §8.1's
  layout and conventions, the contract tests and golden-file check, and one sample tool; §8.1's tree is what it
  produces for a team's own repository. A test in `tests/Kalla.Mcp.Kommun.Tests` runs `dotnet new kalla-mcp-server`
  into a temporary directory, builds the result and runs its contract tests, so `verify.yml` covers it with no step of
  its own.
- **Paths:** `templates/**` (b's by the map since #1150), `tests/Kalla.Mcp.Kommun.Tests/**`.
- **Done when:** the generation test is green in `verify.yml`; the generated server's contract tests pass against its
  sample tool; B-93's server and the template's output follow the same conventions.
- **Waits on:** B-93.
- **Read:** tools §8.1, §8.2, §8.4; repo-and-deployment §1.

### [x] B-100 The shared crawl frontier's claims table (for A-50)
- **Do:** one migration adding `content."CrawlClaims"` (PK (`Classification`, `UrlHash`, `SourceId`), `RunId`, `Depth`,
  `Leaf`, `Listed bool NOT NULL DEFAULT false`, `RemovalCheck bool NOT NULL DEFAULT false`, `ClaimedAt`; IX `RunId`;
  the removal check is the source's, connectors §6.2 *Removal checks*), its entity and EF model, and the worker's
  grants (the admin reads it, as every `content` table). `CrawlFrontier` is untouched: its re-key to (`Classification`,
  `UrlHash`) and dropping its per-source columns need the worker's crawl statements rewritten, so they are A-50's
  (split, #1135). `CrawlHosts` already has every column of connectors §6.1.
- **Paths:** `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Domain/**`, `deploy/postgres/app-roles.sql`,
  `deploy/kubernetes/base/app-roles.sql`, `deploy/portainer/compose.portainer.yaml`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database and rolls back; `CrawlClaims` has `Listed`
  and `RemovalCheck` with their defaults, its key, its depth check and IX `RunId`; `DatabaseRoleTests` for the worker's
  grants on `CrawlClaims`; A-50 builds against it.
- **Waits on:** nothing.
- **Read:** connectors §6.0, §6.1, §6.2 (*Removal checks*); data-model §1.2, §2.2 (`CrawlFrontier`, `CrawlClaims`).

### [x] B-102 The publish plan as a table (for A-52; admin §6.6)
- **Do:** the publish dialog's **Plan** (admin §6.6, step 2) from the grouped `publish-plan` result of engine §12.2
  (`preview` job, admin §4.7): one row per group in the result's order (*Starts from*, *Documents*, *Pages to read*,
  *Embedding tokens*, *Time*) and a total line; *Starts from* the group's `fromStage` under the pipeline form's step
  name in `labels.ts`; a zero shown as a dash; a column whose every value is zero left out (*LLM tokens* only when a
  group has any); under the table the estimated cost and, when `rekeyedOnly` is above zero, "N documents need no new
  work"; a plan without groups shows that sentence alone and **Confirm** stays available. The result carries codes and
  numbers only; every word is in `labels.ts`/`messages.ts`. §5.12's layout rules; nothing in the table is a link. P1's
  one-line plan and its top-level `fromStage` go.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `labels.ts`, `messages.ts`; `src/Kalla.AdminApi/**` and
  `contracts/admin/**` only if the admin passes the result typed; `tests/**` (b's).
- **Done when:** Vitest for the table (groups in order, the total, a dash for zero, an all-zero column hidden, *LLM
  tokens* shown only when used, the re-keyed sentence, a plan without groups with **Confirm** enabled) on results that
  validate against A-52's schema; the accessibility spec; shown in a browser on the FakeGateway stack with the demo seed
  (a changed `chunkTokens` and a changed OCR mode).
- **Waits on:** A-52 (the result contract, `contracts/jobs/v1/preview.publish-plan.result.schema.json`).
- **Read:** admin §4.7, §5.12, §6.6; engine §12.2; Decisions "Admin UI in English".

### [x] B-103 Child documents and macro-enabled files: the schema and the serving side (for A-48, A-49) (#1187)
- **Do:** one migration on `content."Documents"` (data-model §2.2): `IdentityKind` `attachment`; `ParentDocumentId
  uuid NULL` (FK → `Documents` **ON DELETE CASCADE**), `AttachmentOrdinal smallint NULL`, `Depth smallint NOT NULL
  DEFAULT 0`, the check that the three are set together and only for `attachment`, IX (`ParentDocumentId`) `WHERE
  "ParentDocumentId" IS NOT NULL`; entities and model. The knowledge API (knowledge §10.3, §10.1, §3.5): a child's
  title is its `DisplayName`, else `Title`; its citation carries `parent` `{ id, title }`; `url`, `download_url` and
  `source_type` follow the e-mail at the top of the chain (an uploaded e-mail's attachment by grant, a crawled one's
  not served); the citation label "Bilaga *name* i *subject*" / "Attachment *name* in *subject*" (§10.4); an
  attachment's access is its e-mail's. A document with a macro-enabled `MediaType` is never served: no
  `download_url`, `GET /v1/documents/{id}/content` 404 `content_not_served`, whatever its identity kind.
- **Paths:** `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Domain/**`, `src/Kalla.Retrieval/**`,
  `src/Kalla.Answering/**`, `src/Kalla.Api/**`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; purging a seeded e-mail purges its children
  (the cascade) and the check refuses a half-set child; knowledge API tests on seeded rows: a child's citation with
  `parent` and the label in both languages, an uploaded e-mail's child downloadable by grant, a crawled e-mail's child
  with the e-mail's URL and 404 on `content`, a `.docm` upload with no `download_url` and 404 `content_not_served`.
- **Waits on:** nothing.
- **Read:** data-model §2.2 (`Documents`); connectors §10; knowledge §3.5, §10.1, §10.3, §10.4; parser §3.1.

### [x] B-108 The admin tool registry, its policy and the first three tools (admin §18.3, §18.4)
- **Do:** `AdminToolAttribute`, `AdminToolRegistry`, `AdminToolResult` and `AdminToolPolicy` in `Kalla.AdminApi`: one
  function for listing and calling over `PermissionMatrix`; a closed JSON Schema per tool, arguments validated with
  B-84's validator (`invalid_arguments`); `denied` with 6006 through `AccessDeniedThrottle` for a refused or unknown
  name; `not_found` for an id outside `admin.Departments()`; the result's level (the highest `Classification` among
  the objects returned) and its links. The tools `get_overview`, `list_assistants` and `get_assistant`, each on the
  query of its route: where the query is inside the route's lambda it moves into a method both call, the route's
  tests unchanged. Results cut as §18.4 says (rows, 8,000 characters for long text, `{ id, name, route }`). No loop
  and no route yet: the registry is driven by its tests.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Domain/**` (b's), `tests/**` (b's).
- **Done when:** the policy table of §18.10 for the three tools (every role and no role; `denied` with 6006; another
  department's id `not_found`); the test that every registered tool has `[AdminTool]`, its route's policy and a row
  in §18.4; for each tool, on the demo seed, the same objects and figures as its route's response.
- **Waits on:** nothing (B-84 is done).
- **Read:** admin §3.1, §3.2, §3.4, §18.1, §18.3, §18.4, §18.10; Decisions "Admin assistant".

### [x] B-109 The admin assistant's loop, routes, settings and conversation row (admin §18.2, §18.5–§18.8)
- **Do:** `Settings.AdminAssistant` (`model`, `ceiling`, `gatewayKeyId`, `limits`) as a `jsonb` group with `GET/PUT
  /api/settings/admin-assistant`, V32 for the model (tool support, servable at the ceiling, listed for the key) and
  V30 for the limits; on only when model and ceiling are both set. `GET /api/admin-assistant/capabilities` and `POST
  /api/admin-assistant/chat` (SSE: `status`, `tool_read`, `delta`, `done`, `error`), the request rules of §18.2 (text
  only, one message without a conversation id, the page context loaded through `AdminContext`), 409
  `admin_assistant_off` and `turn_in_progress`, the rate policy (15 turns a minute per user). `AdminAgentLoop` from
  the shared parts of tools §17: the frame, the visible tools, the limits with the final step, parallel calls, the
  normaliser with `trust="untrusted"` and 5014, `x-fors-step: admin-assistant-{n}`, the acting key in
  `GatewayCallScope`. `config."AdminAssistantConversations"` in a migration of its own with its grants and its
  retention step; the tightening to `OnPrem` before the next model call and `residency_not_met`. The metrics and
  spans of §18.8. Error codes and their English messages in the contract.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Answering/**`, `src/Kalla.Tools/**`, `src/Kalla.Domain/**` (b's),
  `src/Kalla.Infrastructure/**` (b's), `src/Kalla.FakeGateway/**`, `contracts/admin/**`,
  `deploy/postgres/app-roles.sql`, `deploy/kubernetes/base/app-roles.sql`, `tests/**` (b's). **On a `main-session/`
  branch:** the new table's grants make `deploy-checks` ask for a regenerated `deploy/portainer/compose.portainer.yaml`
  (stream a's file) in the same pull request (main handbook, *Pull requests and GitHub*).
- **Done when:** §18.10's cases for the loop, off and on, the conversation, and injection and telemetry, on
  FakeGateway's scripted tool modes; a turn shown end to end with `curl` against the FakeGateway stack in the pull
  request (the events of one question that takes two tool steps).
- **Waits on:** B-108; **B-92** (tool calling in `GatewayChatClient`, `ToolCallStreamParser`,
  the scripted tool modes) and **B-90** (`ResultNormaliser`, the neutraliser), with the seams of #1203. If #1203's
  seams were not built there, cutting them is this item's first commit, in a pull request of its own.
- **Read:** admin §2.3, §4.2, §4.6 (V30, V32), §18.2, §18.5–§18.8, §18.10; tools §4.8, §6.4–§6.6, §6.10, §17;
  data-model §1.2, §2.1, §8; chat §8.1; cost-attribution §4.1; Decisions "Admin assistant", "Tools and MCP",
  "Deployment values across releases"; to-verify #190, #191.

### [x] B-110 The other nine admin tools (admin §18.4)
- **Do:** `list_collections`, `get_collection`, `list_sources`, `list_runs`, `get_run`, `get_content_gaps`,
  `get_object_costs`, `get_cost_report` and `explain_access`, each as B-108's three: the route's query shared, the
  route's policy, the result cut for a model, its level and links. `get_collection` gives a sharing department the
  shared summary only (admin §3.2); `get_object_costs` gives a knowledge base's cost to its owning department only
  (§8.6). Two or three tools per pull request.
- **Paths:** as B-108.
- **Done when:** the policy table and the same-answer test of §18.10 for each tool; a `rag-editor` gets
  `get_object_costs` and not `get_cost_report` or `explain_access`.
- **Waits on:** B-108.
- **Read:** admin §3.2, §8.6, §8.7, §18.3, §18.4, §18.10.

### [x] B-111 The assistant panel in the admin UI (admin §18.9)
- **Do:** `api/stream.ts` (`postStream`), `stores/assistant.ts`, `composables/useAssistantContext.ts`,
  `components/assistant/AssistantPanel.vue`, `AssistantMessage.vue` and `AssistantStarterPrompts.vue`; the top-bar
  button in `AppShell.vue` (present only when `capabilities` says `enabled`) and the entry in search; docked at
  1,280 px and above (resizable, width and open state in `localStorage`), a drawer below; the *Scope* popover, the
  page-context chip, the starter prompts, the Markdown subset with links to admin routes only, the activity line and
  its disclosure, the caption, the tightened line, *New chat*; messages in memory only. Admin §5.12's layout rules.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/**` (b's).
- **Done when:** Vitest for §18.10's UI cases (the stream helper, the store, the context, the panel's states, an
  external URL and an image rendered as text); the accessibility spec with the panel open, docked and as a drawer, in
  the three themes at 1,440, 390 and 320 px; shown in a browser on the FakeGateway stack: a question on an
  assistant's page answered with links, at the three widths, with the keyboard.
- **Waits on:** B-109.
- **Read:** admin §2.3, §5.2, §5.12, §10.1, §18.2, §18.9, §18.10; Decisions "Admin UI in English".

### [x] B-113 The confirmation protocol (admin §18.11, §18.14) (main session, #1249)
- **Do:** the tier on `[AdminTool]`; `Settings.AdminAssistant.Writes` (`off` by default) with its V-rule, in
  `capabilities` and on `GET/PUT /api/settings/admin-assistant`; the loop's write branch (the preview, the pending
  action, `confirmation_required`, the fixed result and the final step with `tool_choice: none`, outcome `proposed`;
  `one_change_at_a_time`; `confirm_with_user_first` in a turn that raised 5014); `config."PendingAdminActions"`, its
  grants and its retention; `POST /api/admin-assistant/actions/{id}`; the one-turn lock in the conversation's row
  (`TurnStartedAt`); `audit."AuditLog"."Origin"` through `AdminContext.WriteAsync` and the action's id in `Details`;
  the stream contract and the error codes (`concurrent_change`, `action_gone`, `admin_assistant_writes_off`); the
  frame's rules and its line on the last proposal; `rag.admin.assistant.actions{tool, outcome}`; 6006 on a
  confirmation that fails ownership. One test-only write tool to drive it. FakeGateway: a script step that proposes.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**` (the table, the migration),
  `deploy/postgres/app-roles.sql` and the regenerated `deploy/portainer/compose.portainer.yaml` (stream a's, so this
  item goes on a `main-session/` branch), `contracts/admin/v1/**`, `src/Kalla.FakeGateway/**`, `tests/**` (b's).
- **Done when:** admin §18.15's protocol tests pass: no write runs without an unconsumed, unexpired action of the
  caller's own session and subject; a second confirmation, an expired one, another session's, another subject's and
  one without the antiforgery header fail; a change since the preview is `concurrent_change`; with writes off no
  write tool is listed and the route refuses; the audit row has the user as `Actor` and `Origin` `admin-assistant`; a
  marker in stored arguments is in no log, trace or metric; two admin instances on one database confirm each other's
  actions and share the one-turn lock. `sh deploy/portainer/build-stack.sh current --check` is current.
- **Waits on:** nothing.
- **Read:** admin §18.1 to §18.8, §18.11, §18.14, §18.15; tools §5.5, §17; data-model §2.1, §2.4, §8; Decisions
  "Admin assistant".

### [x] B-114 The first five write tools (admin §18.12) (main session, #1249)
- **Do:** `pause_source`, `resume_source`, `sync_source`, `cancel_run`, `save_assistant_draft`: for each, the route's
  write moved into a method with `PreviewAsync` and `ExecuteAsync` that the route and the tool both call, with the
  route's tests unchanged; the fixed card texts per tool and field (`AdminAssistantToolTexts`);
  `save_assistant_draft` takes only the fields to change and fills the rest from the draft or the published version.
- **Paths:** `src/Kalla.AdminApi/**`, `tests/**` (b's).
- **Done when:** the policy table (every role and no role × every write tool) equals the routes'; for each tool, a
  confirmed action and the same request through the route leave the same rows and the same audit entry apart from
  `Origin` and the action's id; a preview saves nothing (the database is compared before and after);
  `save_assistant_draft` leaves the published version untouched and cannot blank a field it was not given; another
  department's object is `not_found` and gives no card; a route's refusal (`source_not_pausable`, a finished run) is
  the preview's and gives no card.
- **Waits on:** B-113.
- **Read:** admin §18.3, §18.11, §18.12, §18.15; the write path and the five routes (admin §4.3, §4.4, §4.5).

### [x] B-115 The proposal card in the panel (admin §18.13) (main session, #1249)
- **Do:** `components/assistant/ActionProposalCard.vue` and its states (waiting, applying, *Applied*, *Rejected*,
  *Expired*, *Replaced*, *Changed by someone else*); the store's action state, in memory only; apply and reject; the
  reload of the page behind and the notice on a view with unsaved edits; the Scope line with writes on; the card's
  `target.route` in the link guard; labels and messages.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/**` (b's).
- **Done when:** Vitest for the card's states; the accessibility spec with a card in each state, in the three themes
  at 1,600, 1,440, 390 and 320 px; shown in a real browser with the keyboard on a FakeGateway script that proposes:
  *Apply* is never focused when a card appears, an expired and a replaced card cannot be applied, a page with unsaved
  edits is not reloaded over.
- **Waits on:** B-113 (the contract); B-114 for the real tools' cards.
- **Read:** admin §5.12, §10.1, §18.9, §18.11, §18.13, §18.15; Decisions "Admin UI in English".

### [x] B-116 The built-in knowledge base and the bundle sync (admin §19.1)
- **Do:** the handbook's `Collections` row (fixed id, `Kind = handbook`, `public`, `DepartmentId` null = platform-owned
  (user, 2026-12-02; data-model §2.1): the column becomes nullable, every read the compiler points at is settled, and
  a create or an edit without a department is still refused) and its system-managed `upload`
  source; the sync in `kalla-admin` on start (manifest diff, an upload batch for changed files, removal of files no
  longer listed); front matter to topics and chunk metadata (`kind`, `policy`, `route`); read-only in the API and
  the UI (no edit, pause, delete, share, publish or link); `Settings.AdminAssistant.Handbook`.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**`, `src/Kalla.Worker/**` only for the front
  matter mapping (stream a's: ask on an issue first, or a `main-session/` branch), `src/admin-ui/**`, `tests/**`.
- **Done when:** admin §19.5's sync tests pass (a first start ingests the manifest, a second enqueues nothing, a
  changed file is replaced, a removed one goes; every refusal); shown on a FakeGateway stack: the knowledge base is
  listed read-only for a platform admin and for nobody else.
- **Waits on:** A-60 (the bundle and its manifest).
- **Read:** admin §19.1, §19.5, §5.5.7; data-model §2.1; Decisions "Handbook".

### [x] B-117 `search_handbook` (admin §19.3)
- **Do:** the tool in the registry on `AdminRetrieval`, fixed to the handbook, at `Read`, with the policy test's one
  named exception; the result cut (`title`, `page`, `section`, `route`, `text`, `policy`, `version`); the cost
  counted against the turn; listed only with the setting on, an embedding profile and live content; the frame's
  rule and the page context's handbook page; `rag.admin.assistant.handbook_searches{outcome}` and
  `config."HandbookSearchDays"` (grants: a `main-session/` branch, as B-113).
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**`, `deploy/postgres/app-roles.sql` and the
  regenerated stack file (a `main-session/` branch), `tests/**`.
- **Done when:** admin §19.5's tool tests pass; on a FakeGateway stack a scripted turn calls the tool and the answer
  links a `/help/…` route that the link guard lets through.
- **Waits on:** B-116, A-61 (text worth finding). **Not released switched on before A-62.**
- **Read:** admin §18.3 to §18.5, §18.9, §19.3, §19.5; tools §17.

### [x] B-118 Help in the admin UI (admin §19.4)
- **Do:** `/help` and `/help/:page` from the bundle (the panel's Markdown subset with headings, code blocks and the
  bundle's images), a table of contents, the search box, the version in the footer; the *Help* link in every page
  header's ⋯ menu by route name; labels and messages.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/Kalla.AdminApi/**` (serving the bundle), `tests/**`.
- **Done when:** Vitest for the renderer and the link per route; the accessibility spec over `/help` and one page in
  the three themes at 1,440, 390 and 320 px; shown in a real browser with the keyboard.
- **Waits on:** A-60; the search box on B-116.
- **Read:** admin §5.12, §10.1, §19.4; Decisions "Admin UI in English".

### [x] B-112 The user menu from the side menu's user card: theme, Your access, Sign out (as Fors #129)
- **Do:** follow Fors's user menu (fors `a4e35f0`, #129; admin §5.2: "Källa follows when Fors has it"). The user card
  at the bottom of the side menu becomes a menu button whose menu holds the theme switch (Light, Dark, Lumen; today
  above the card), *Your access* (a dialog with the session's roles, departments with their source and teams, the same
  facts as Home's *Your access*) and *Sign out*; on phones the card in `MobileMenu.vue` opens the same menu as a bottom
  sheet with a Close button. Adapt Fors's `UserMenu.vue`, `AccessDialog.vue` and the `MenuButton.vue` additions (a slot
  for the button's content, `align="start"`, grouped `menuitemradio` items with `aria-checked`; Fors ported
  `MenuButton` from Källa, so take its changes back), and the icons the menu needs in the font subsets. The theme's
  storage key and the three themes stay. Text in `labels.ts`/`messages.ts` only.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/e2e/**` (b's), `tests/**` (b's).
- **Done when:** Vitest for `UserMenu` and the extended `MenuButton` (keyboard: open, arrows, Escape returns focus;
  theme radio state; Sign out; the sheet on phones); the accessibility spec opens the menu and the access dialog in the
  three themes at 1,440, 390 and 320 px; the theme switch reachable between 768 and 1,024 px.
- **Waits on:** nothing.
- **Read:** admin §5.2, §5.12; fors #129 (`src/admin-ui/src/components/layout/UserMenu.vue`, `AccessDialog.vue`,
  `components/ui/MenuButton.vue` at `a4e35f0`); Decisions "Admin UI in English".

### [x] B-104 A child document in the admin: the documents list and the e-mail's page (after A-48) (#1347)
- **Do:** connectors §10 *In the admin*: a child is a document of the source like any other; the documents list
  (`GET /api/documents`, admin §4.5; the knowledge base's and the files' lists, §5.5.2, §5.5.7) shows it with
  "Attachment of *subject*" under its name, linking the e-mail; the e-mail's document page lists its attachments
  (name, outcome, link); neither offers delete, replace or hold for a child, and the admin API refuses them for a child
  (it follows its parent; deletion-guard counts leave children out). Texts in `labels.ts` and `messages.ts`.
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/**` (not `src/platform/**`), `labels.ts`,
  `messages.ts`, `tests/**` (b's).
- **Done when:** API tests: the list's parent fields, the e-mail's attachments, delete/replace/hold of a child refused;
  Vitest for the list row and the attachments list; shown in a browser on the FakeGateway stack with an uploaded
  `.eml` carrying a PDF.
- **Waits on:** A-48 (child documents written), B-103 (the schema).
- **Read:** connectors §9.3, §10; admin §4.5, §5.5.2, §5.5.7, §5.12; knowledge §10.3.

## Main session (`main.md`)

### [x] M-23 The admin assistant's writes against a real model (to-verify #192)
- **Do:** as the read-only assistant was run on 2026-12-01: a copy of the development data, a gateway with a
  tool-capable chat model, the worker stopped, *Writes* on. Each of the five tools asked for in plain words, in
  Swedish and in English; a request for two changes; a request for a change with no tool; an injected instruction in
  a run report and in an assistant's instructions asking for a pause and for a rewritten prompt. Compare what each
  card showed with what ran. Transcripts in the scratchpad only.
- **Done when:** the result is in `results-main.md` (row 192) and what it found is fixed or filed; only then is the
  switch described to anyone as ready.
- **Waits on:** B-114, B-115.

### [x] M-26 The admin design follows the pages (user, 2026-12-02)
- **Do:** rewrite, as built, the passages of `plans/admin/design.md` that describe what the running pages do not
  have, and keep the dropped ideas as a short *not built* list in `plans/archive/design-history/admin.md` for the
  user to pick from. Found by A-62's writers (#1271 has them with the pages): Home's department picker, *Get started*
  shown until its steps are done, *Keep* in *Needs attention*, the *Queue* dot; Costs' granularity picker and where
  its department filter sits; the source page as cards with no tabs, site profile or *Preview*, and where a removal
  is decided; the Overview's *Sources* table without "Next" and per-row buttons, the gateway key card's sentences;
  Feedback's *Export*, *Read comment* and "Reason" column; *Apps and keys*' "enabled" column, "created", *Show key*
  and *Not published*; where the sync-failure banner is and what it says; *Website fetching* as JSON plus the host
  table; no sync row action and no manual rows on *Models*; generic forms' grouping, units and placeholders (§5.8,
  §5.10, §5.12).
- **Done when:** each passage says what the page does, the list exists, and `scripts/check-doc-refs.py` passes.
- **Waits on:** nothing.

### [x] M-24 The handbook's evaluation set (to-verify #193)
- **Do:** about 120 questions in Swedish and English, each with the handbook section that answers it, written as the
  pages land; run with the platform's own evaluation on the built-in knowledge base; recall@5 as a release check.
  Step 0's twenty questions and their result are the baseline (admin §19.2).
- **Done when:** the set is in the repository, its run is part of the release checks and the number is in the
  release notes.
- **Waits on:** A-62, B-116.

### [x] M-25 `search_handbook` against real models (to-verify #194)
- **Do:** twenty product questions in Swedish and English, with and without page context, on a copy of the
  development data: what was retrieved, whether the answer follows the handbook, the links, the cost. Transcripts in
  the scratchpad only. **Cancel or finish the copy's running crawls and pause its sources before the worker starts.**
- **Done when:** the result is in `results-main.md` (row 194) and what it found is fixed or filed.
- **Waits on:** B-117, A-61.
