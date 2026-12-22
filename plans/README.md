# Plans

Källa's plans in three layers. Read them in this order:

1. **Decisions** — [`decisions.md`](decisions.md): one entry per topic, every entry binds, and they win over
   everything below.
2. **Roadmap** — [`roadmap.md`](roadmap.md): the one place for the plan ahead: what is done, the critical path to
   go-live, what P2 and P3 hold, and what waits on people.
3. **Work** — [`work/items/`](work/items/README.md): one queue of items, one file each (Decisions "Work is divided by
   item"). Each item says what to do, where, its done-when, what it waits on and which design sections to read. Start
   prompt: [`work/prompts/item.md`](work/prompts/item.md).

The **design documents** are the specification the code follows. Open the one for your area when an item points to it;
nobody needs to read them end to end.

| Area | Design | What it covers |
|---|---|---|
| Platform | [`platform/data-model.md`](platform/data-model.md), [`platform/repo-and-deployment.md`](platform/repo-and-deployment.md) | Schemas, grants, retention; repo layout, images, Compose, CI, backups |
| Identity | [`identity/design.md`](identity/design.md) | Keycloak and later Entra ID, clients and keys, access decisions |
| Ingestion | [`ingestion-worker/design-engine.md`](ingestion-worker/design-engine.md), [`design-connectors.md`](ingestion-worker/design-connectors.md), [`design-processing.md`](ingestion-worker/design-processing.md) | Jobs, publish and rollback; crawler, URL lists, uploads; parsing, chunking, embedding, evaluation |
| Parser | [`parser/design.md`](parser/design.md) | The Python/Docling service: formats, OCR, limits |
| Knowledge | [`knowledge-api/design.md`](knowledge-api/design.md) | Hybrid retrieval, citations, the not-found gate, topics |
| Chat | [`chat-api/design.md`](chat-api/design.md) | OpenAI-compatible chat, frames, condense, feedback, history |
| Admin | [`admin/design.md`](admin/design.md) | The admin API, validation rules (V-numbers), every admin page |
| Tools (P2) | [`tools/design.md`](tools/design.md) | Skills, the tool hub, MCP |
| Gateway changes | [`gateway-changes/design.md`](gateway-changes/design.md), ADR drafts archived in [`archive/gateway-changes/adr-drafts.md`](archive/gateway-changes/adr-drafts.md) | Residency ceiling, member groups, and what Källa relies on from the gateway's integrations (credential and assigned keys, acting as a key) |
| Cost attribution | [`platform/cost-attribution.md`](platform/cost-attribution.md) | Who pays for each model call: each assistant and knowledge base on its own assigned gateway key, the gateway's cost as the record, Källa's split per step |

**Proposals** (not binding until adopted in `decisions.md`), in [`proposals/`](proposals/), each with a status line.
Proposals that are built move to [`archive/proposals/`](archive/proposals/) as the record of why.
With something still to choose from:
- [`support-chatbot-features.md`](proposals/support-chatbot-features.md): ten candidates for a support chatbot; F3,
  F4, F6, F7, F8 and F10 are built, F1, F2, F5 and F9 are the user's pick.
- [`architecture-plans.md`](proposals/architecture-plans.md): knowledge, assistants and models (2026-11-02); the roadmap
  names the items still open.
- [`upload-quality-review.md`](proposals/upload-quality-review.md): how well uploaded files are handled, the gaps U1–U7
  and a proposed order.
- [`assistant-keys-and-budgets-options.md`](proposals/assistant-keys-and-budgets-options.md): options paper; its
  outbound question is decided (#580: an assigned gateway key per assistant), the inbound one stays open.
- [`pii-review.md`](proposals/pii-review.md): reviewing personal-data findings; decided 2026-11-21 and 2026-12-13,
  step 1 (*Clear*, B-63) built, steps 2–4 are items K-33 to K-35.
- [`monitoring-over-otlp.md`](proposals/monitoring-over-otlp.md),
  [`portainer-restore.md`](proposals/portainer-restore.md) and
  [`admin-pages-design-points.md`](proposals/admin-pages-design-points.md): decided 2026-12-13; items K-31, K-32 and
  lines in K-26.
- [`mcp-use-cases.md`](proposals/mcp-use-cases.md): what `/mcp` and the tool hub can be used for, seven use cases
  with their set-up and what each needs first; which to pilot is the user's pick (2026-12-03).
- [`opendata-umea-mcp.md`](proposals/opendata-umea-mcp.md): Umeå's open data portal through a read-only MCP server of
  Källa's own, not the records in RAG; the trifecta rating, egress and quota are the user's to settle (2026-12-03).
- [`signed-in-sources.md`](proposals/signed-in-sources.md): websites that need a sign-in (#1658, 2026-12-22): access
  rules for closed sources, a door for the robot before single sign-on, what is never automated, and today's
  weaknesses at a sign-in wall; seven questions to the user.

Adopted, being built (their rules are in the decisions and designs each names):
- [`events-tool.md`](proposals/events-tool.md): questions about the municipality's holiday events through a hosted tool
  server, `kalla-mcp-evenemang` (#1655; user, 2026-12-22; items K-54 to K-58), with an invented fixture and evaluation
  set in [`events-tool/`](proposals/events-tool/).
- [`health-page.md`](proposals/health-page.md): *Platform → Health*, every deployed part with its state and version for
  platform admins, each service reporting into `ServiceInstances` (#1366; user, 2026-12-04; item K-1).
- [`items-instead-of-streams.md`](proposals/items-instead-of-streams.md): one queue of vertical items, protected paths
  and branch prefixes by kind (Decisions "Work is divided by item", 2026-12-04); the ownership check and the area
  labels follow as items K-2 and K-6.
- [`big-item-prs.md`](proposals/big-item-prs.md): a big item as one draft primary PR with parts that target its
  branch, full CI once (Decisions "Work is divided by item", 2026-12-04); until its workflow changes are in (K-3), one
  draft PR with one commit per part.

Built, in [`archive/proposals/`](archive/proposals/) (their rules are in the decisions and designs each names):
[`docs-structure.md`](archive/proposals/docs-structure.md) (`docs/` by reader; K-7 to K-11, 2026-12-04),
[`admin-assistant/`](archive/proposals/admin-assistant/README.md) (admin §18, §19; `v0.13.0`, *Writes* shipped off),
[`mcp-simplification.md`](archive/proposals/mcp-simplification.md) (`v0.13.0`),
[`test-suite-reduction.md`](archive/proposals/test-suite-reduction.md) (all ten refactors),
[`code-quality-top7.md`](archive/proposals/code-quality-top7.md) (CQ-1 to CQ-7),
[`admin-ui-ux-pass.md`](archive/proposals/admin-ui-ux-pass.md) (`v0.11.0`),
[`topics-editor.md`](archive/proposals/topics-editor.md) (`v0.10.0` to `v0.12.0`),
[`deploy-simplification.md`](archive/proposals/deploy-simplification.md) (`v0.8.0`),
[`setup-wizard.md`](archive/proposals/setup-wizard.md) (`v0.7.0`),
[`admin-ui-review.md`](archive/proposals/admin-ui-review.md) and
[`deploy-configuration.md`](archive/proposals/deploy-configuration.md) (`v0.6.0`).

**Cases:** [`cases/support-assistant/`](cases/support-assistant/README.md), the plan for the test chatbot on DoIT's
support documents (the roadmap's steps T0 to T6). The work in this repository is backend features and the contract;
the frontend is another team's, in its own repository.

Registers, kept current:
- [`postponed-decisions.md`](postponed-decisions.md): decisions put off on purpose, with stopgap, deadline and owner.
- [`to-verify.md`](to-verify.md): the open package, behaviour and estimate checks; closed rows, with their results, are
  in [`archive/to-verify-closed.md`](archive/to-verify-closed.md) under the same numbers. New results are
  files in [`work/results/`](work/results/README.md), one per result.
- [`architecture.md`](architecture.md): diagrams of the platform as built (system overview, chat request, ingestion,
  tool call).
- [`gold-set/`](gold-set/README.md): the draft gold set for the go-live gate.

**History** is in [`archive/`](archive/): the finished phase plans (`p0/`, `p1/`, `p1b/`), the cross-cutting passes
(`passes/`, folded into the designs on 2026-11-01; each ends with a ledger of where its rules went), the first-level
area plans (`area-plans/`, overtaken by the designs), the designs' process sections (`design-history/`: summaries,
milestones, questions, deferred lists; a moved section keeps its heading with a pointer, so its citations resolve), the
finished queue items (`work/`), the finished P2 waves of the roadmap (`design-history/roadmap.md`), the prompt for the
gateway session of release 1 (`gateway-changes/`), the built proposals (`proposals/`) and older proposals and reviews.
Nothing there binds, except the performance pass's capacity model as named in the roadmap.

Plain-language overview for stakeholders: [`../docs/introduction.md`](../docs/introduction.md); the design report of
October 2026 is kept as history in [`archive/docs/stakeholder-report.html`](archive/docs/stakeholder-report.html).
