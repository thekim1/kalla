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
With something still to choose from:
- [`admin-assistant/`](proposals/admin-assistant/README.md): a chat assistant in the admin UI; phase 1 (read-only) is
  adopted (Decisions "Admin assistant", admin §18), writes through it (phases 2 and 3) are the user's to decide.
- [`support-chatbot-features.md`](proposals/support-chatbot-features.md): ten candidates for a support chatbot; F3,
  F4 and F8 are built, F10 and F7 (2026-11-21) and F6 (2026-11-22) are picked and queued, the rest is the user's pick.
- [`architecture-plans.md`](proposals/architecture-plans.md): knowledge, assistants and models (2026-11-02); the roadmap
  names the items still open.
- [`upload-quality-review.md`](proposals/upload-quality-review.md): how well uploaded files are handled, the gaps U1–U7
  and a proposed order.
- [`assistant-keys-and-budgets-options.md`](proposals/assistant-keys-and-budgets-options.md): options paper; its
  outbound question is decided (#580: an assigned gateway key per assistant), the inbound one stays open.
- [`test-suite-reduction.md`](proposals/test-suite-reduction.md): ten refactors for fewer, simpler tests (duplicates,
  backward-compatibility guards, shared fixtures and fakes), one PR each (2026-11-30).
- [`mcp-use-cases.md`](proposals/mcp-use-cases.md): what `/mcp` and the tool hub can be used for, seven use cases
  with their set-up and what each needs first; which to pilot is the user's pick (2026-12-03).
- [`opendata-umea-mcp.md`](proposals/opendata-umea-mcp.md): Umeå's open data portal through a read-only MCP server of
  Källa's own, not the records in RAG; the trifecta rating, egress and quota are the user's to settle (2026-12-03).

Adopted, being built (their rules are in the decisions and designs each names):
- [`health-page.md`](proposals/health-page.md): *Platform → Health*, every deployed part with its state and version for
  platform admins, each service reporting into `ServiceInstances` (#1366; user, 2026-12-04; item K-1).
- [`items-instead-of-streams.md`](proposals/items-instead-of-streams.md): one queue of vertical items, protected paths
  and branch prefixes by kind in place of streams a and b (Decisions "Work is divided by item", 2026-12-04); the
  ownership check follows in a code pull request.
- [`big-item-prs.md`](proposals/big-item-prs.md): a big item as one draft primary PR with parts that target its
  branch, full CI once (Decisions "Work is divided by item", 2026-12-04); until its workflow changes are in, one draft
  PR with one commit per part.
- [`admin-ui-ux-pass.md`](proposals/admin-ui-ux-pass.md): a UX pass over every admin page with mockups; eleven
  layout rules and UX1 A, UX2–UX6 C (Decisions "Admin API and UI", admin §5.12, 2026-11-23; B-74 to B-81).
- [`code-quality-top7.md`](proposals/code-quality-top7.md): seven DRY and best-practice fixes in the admin UI,
  the admin API, the gateway clients and the test kit, one pull request each (user, 2026-11-23).
- [`topics-editor.md`](proposals/topics-editor.md): topics picked from the sections found on the Topics tab, a form
  and a match preview (Decisions "Topics editor", 2026-11-22; A-42, B-64, B-65).

Built, kept as the record of why (their rules are in the decisions and designs each names):
- [`deploy-configuration.md`](proposals/deploy-configuration.md): the deployment's variables moved into settings,
  automatic setup and the gateway (M-17, `v0.6.0`).
- [`admin-ui-review.md`](proposals/admin-ui-review.md): a browser review of the admin UI; Home, lists, audit log and
  the assistant page (M-19, `v0.6.0`).
- [`setup-wizard.md`](proposals/setup-wizard.md): the first-run wizard for sign-in (M-20, `v0.7.0`).
- [`deploy-simplification.md`](proposals/deploy-simplification.md): one bootstrap and one service file, upgrades in
  one step, Open WebUI optional (M-22, `v0.8.0`).

**Cases:** [`cases/support-assistant/`](cases/support-assistant/README.md), the plan for the test chatbot on DoIT's
support documents (the roadmap's steps T0 to T6).

Registers, kept current:
- [`postponed-decisions.md`](postponed-decisions.md): decisions put off on purpose, with stopgap, deadline and owner.
- [`to-verify.md`](to-verify.md): the open package, behaviour and estimate checks; closed rows, with their results, are
  in [`archive/to-verify-closed.md`](archive/to-verify-closed.md) under the same numbers. New results are
  files in [`work/results/`](work/results/README.md), one per result.
- [`architecture.md`](architecture.md): diagrams (system overview, chat request, ingestion, tool call).
- [`gold-set/`](gold-set/README.md): the draft gold set for the go-live gate.

**History** is in [`archive/`](archive/): the finished phase plans (`p0/`, `p1/`, `p1b/`), the cross-cutting passes
(`passes/`, folded into the designs on 2026-11-01; each ends with a ledger of where its rules went), the first-level
area plans (`area-plans/`, overtaken by the designs), the designs' process sections (`design-history/`: summaries,
milestones, questions, deferred lists; a moved section keeps its heading with a pointer, so its citations resolve), the
finished queue items (`work/`), the prompt for the gateway session of release 1 (`gateway-changes/`) and older
proposals and reviews. Nothing there binds, except the
performance pass's capacity model as named in the roadmap.

Plain-language overview for stakeholders: [`../docs/stakeholder-report.html`](../docs/stakeholder-report.html).

The roadmap as a picture (stages, order of work, who is waited on): [`roadmap.html`](roadmap.html), drawn from the roadmap and the queues; open it in a browser.
