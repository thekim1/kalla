# Architecture diagrams

Mermaid views of Källa **as built at v0.16.0**. They summarise; [`decisions.md`](decisions.md) and the design
documents bind, and where a diagram differs from them, they win and the diagram is a bug to report. Sources: services,
networks and profiles [`platform/repo-and-deployment.md`](platform/repo-and-deployment.md) §3, §6 and
[`../deploy/compose.rag.yaml`](../deploy/compose.rag.yaml); data ownership
[`platform/data-model.md`](platform/data-model.md); request paths [`chat-api/design.md`](chat-api/design.md) §4, §8
and [`knowledge-api/design.md`](knowledge-api/design.md) §6; ingestion
[`ingestion-worker/design-engine.md`](ingestion-worker/design-engine.md) and
[`ingestion-worker/design-connectors.md`](ingestion-worker/design-connectors.md); tools, `/mcp` and the agent loop
[`tools/design.md`](tools/design.md); the admin assistant and the handbook [`admin/design.md`](admin/design.md) §18,
§19; keys and the gateway [`gateway-changes/design.md`](gateway-changes/design.md) §5 and
[`identity/design.md`](identity/design.md) §4.7. What comes later is in [`roadmap.md`](roadmap.md).

## 1. System overview

One host runs every zone from one Compose file. The long-running containers are `kalla-postgres`, `kalla-api`,
`kalla-admin`, `kalla-worker` and `kalla-parser`; the profiles add `kalla-clamav` (`clamav`, the malware scan),
`kalla-renderer` (`render`, JavaScript pages), `kalla-openwebui` and its one-shot setup (`openwebui`), `kalla-proxy`
(`proxy`, the stack's own TLS proxy) and the hosted MCP servers `kalla-mcp-kommun` (`mcp`) and `kalla-mcp-evenemang`
(`mcp-evenemang`, a profile of its own, so a stack with `mcp` gets no new way out by an update). The one-shots
`kalla-bootstrap` (certificates, secrets, static configuration), `kalla-roles` and `kalla-migrate` run before the
services. Dashed boxes are later (P2 or P3, [`roadmap.md`](roadmap.md)); dashed edges are notifications
(`LISTEN/NOTIFY`) or later paths, as their labels say.

```mermaid
flowchart LR
    subgraph clients["Clients"]
        owui["Open WebUI<br/>(profile openwebui, one instance)"]
        browser["Admin browser"]
        apps["Apps and integrations<br/>(kalla-sk keys: Chat API, Knowledge API)"]
        mcpc["MCP clients<br/>(OAuth, scope Mcp.Use)"]
        widget["Public widget (later)"]
    end

    proxy["Reverse proxy, TLS<br/>(the operator's own, or kalla-proxy with profile proxy)"]

    subgraph data_plane["Data plane zone"]
        api["kalla-api, roles knowledge, chat, mcp<br/>Kalla.Retrieval + Kalla.Answering:<br/>RAG path and agent loop,<br/>in-process tool hub (Kalla.Tools), /mcp<br/>(optional b slot: compose.rolling.yaml)"]
    end

    subgraph control_plane["Control plane zone"]
        admin["kalla-admin<br/>BFF + admin UI (English), setup wizard<br/>config writer + outbox, test panel,<br/>test questions, nightly answer run,<br/>skills and skill gate, tool servers:<br/>discovery, approvals, drift (in-process hub)<br/>admin assistant (read tools, writes as cards, off)<br/>handbook sync and Help, Platform → Health"]
    end

    subgraph ingestion_zone["Ingestion zone (rag-ingestion.slice with compose.hardened.yaml)"]
        worker["kalla-worker (one container)<br/>connectors: crawl, upload, e-mail children<br/>fixed pipelines, site-profile learning,<br/>retrieval evaluator, index writer<br/>(no tools, not on network mcp)"]
        parser["kalla-parser<br/>PDF: pypdfium2, Docling, Tesseract<br/>Office, e-mail, images, gated NER"]
        renderer["kalla-renderer (profile render)<br/>Chromium, no route out"]
        clamav["kalla-clamav (profile clamav)"]
    end

    subgraph tools_zone["Tools-hosted zone"]
        mcpsrv["kalla-mcp-kommun (profile mcp)<br/>mock fee calculator, sample data"]
        eventsrv["kalla-mcp-evenemang (profile mcp-evenemang)<br/>search_events: the municipality's holiday calendar,<br/>the last good copy in memory"]
    end

    subgraph data_zone["Data zone"]
        pg[("Postgres: pgvector + pgBackRest<br/>config | content | chat | audit<br/>admin sessions, Data Protection keys")]
        blobs[("kalla-blobs volume, write-once<br/>internal: envelope-encrypted<br/>public: not encrypted")]
        redis[("Redis (later: P2, multi-host only)")]
    end

    backup[("Backup target<br/>Compose (compose.backup.yaml): pgBackRest WAL archive<br/>+ PITR, upload copy<br/>Portainer (backup-stack.sh): pg_dump, upload copy<br/>keys escrowed offline")]

    gateway["Fors, the LLM gateway<br/>(separate repo and database)<br/>credential key per service,<br/>acting as an assigned key,<br/>context, models, Integration API"]
    idp["Sign-in provider<br/>(Keycloak realm fors in the pilot)"]
    web["Municipal and external websites"]
    clamdb["database.clamav.net"]

    owui -- "OpenAI API, kalla-sk key + signed user JWT" --> proxy
    browser --> proxy
    apps --> proxy
    mcpc -- "MCP Streamable HTTP, bearer token" --> proxy
    widget -.-> proxy
    proxy --> api
    proxy --> admin

    api -- "chat, condense, query embeddings, rerank, agent steps<br/>credential key + x-fors-on-behalf-of: the assistant's key,<br/>explicit x-fors-max-residency" --> gateway
    admin -- "test panel, test questions, answer run, skill gate,<br/>admin assistant, context and /v1/models sync,<br/>cost read-back (Integration API)" --> gateway
    worker -- "embeddings, LLM stages as the knowledge base's key<br/>OnPrem or Eu ceiling, never External" --> gateway

    api -- "retrieval, chat writes,<br/>heartbeat every 30 s per slot" --> pg
    api -- "citation downloads (read-only)" --> blobs
    admin -- "config + outbox (serialised writes), jobs,<br/>heartbeat every 30 s, reads every heartbeat" --> pg
    admin -- "uploads, handbook bundle files" --> blobs
    worker -- "jobs, documents, chunk sets, heartbeat every 30 s<br/>(checks include parser, renderer, ClamAV)" --> pg
    worker --> blobs
    api -. "shared rate limits, L2 query-embedding cache" .-> redis

    pg -. "LISTEN/NOTIFY: config version" .-> api
    pg -. "LISTEN/NOTIFY: jobs" .-> worker
    pg -- "pgBackRest archive-push, backups (Compose);<br/>pg_dump (Portainer)" --> backup
    blobs -- "upload copy: within 15 min (Compose),<br/>at each backup (Portainer)" --> backup

    worker -- "network kalla-parser: parse, /v1/inspect, gated /v1/ner" --> parser
    worker -- "network kalla-render: browser sources,<br/>the worker fetches every request" --> renderer
    worker -- "network kalla-ingestion: scan files" --> clamav
    clamav -- "network kalla-mirror: freshclam" --> clamdb
    worker -- "network kalla-crawl: egress guard + firewall" --> web

    api -- "network mcp: tools/call (tool identity token)" --> mcpsrv
    admin -- "network mcp: discovery, connection test,<br/>drift polling, skill-gate calls" --> mcpsrv
    api -- "network mcp: tools/call (tool identity token)" --> eventsrv
    admin -- "network mcp: as for kalla-mcp-kommun" --> eventsrv

    api -- "feedback import" --> owui
    owui -- "sign-in settings at start" --> api
    owui -- "OIDC sign-in" --> idp
    admin -- "OIDC sign-in (BFF)" --> idp
    api -- "JWKS for /mcp tokens, tool identity token" --> idp
    admin -- "tool identity token" --> idp
    mcpsrv -- "mcp-kommun-egress: JWKS" --> idp
    eventsrv -- "mcp-evenemang-egress: JWKS" --> idp
    eventsrv -- "mcp-evenemang-egress: the calendar's page,<br/>at start and every hour, never for a tool call" --> web

    style redis stroke-dasharray: 5 5
    style widget stroke-dasharray: 5 5
```

The networks are `compose.rag.yaml`'s (repo-and-deployment §6.1): `kalla-edge` (inbound), `kalla-data` (internal), `llm`
(the gateway for api, admin and the worker, and the sign-in provider for api and admin), `mcp` (internal, fixed subnet,
api, admin and the hosted servers, never the worker), one `mcp-<name>-egress` per hosted server (`mcp-kommun-egress`,
`mcp-evenemang-egress`; with `compose.hardened.yaml` each has a fixed subnet that the host firewall holds to the
server's own destinations: the sign-in provider, the OTLP endpoint and, for the calendar's server, its page), and the
ingestion networks `kalla-ingestion`, `kalla-parser`, `kalla-render` (internal), `kalla-crawl` (the worker's default
route) and `kalla-mirror` (freshclam). The worker is one container whose code is split into five libraries
(`Kalla.Worker.Core`, `Processing`, `Connectors`, `Engine`, `Evaluation`; repo-and-deployment §3); `Worker:Classes` can
split its job classes across instances, which no deployment does yet. In process today: rate limits and the
query-embedding cache (`IRateLimitStore`, `ISharedCache`); admin sessions are in Postgres. The `x-fors-on-behalf-of`
header and its echo check apply once the service's gateway context lists `act-as-key`; an object without a key runs as
the service's credential key.

**Heartbeats.** `kalla-api` (each slot), `kalla-admin` and each worker instance upsert their own row of
`config."ServiceInstances"` at start and every 30 s with the results of their readiness checks; the worker's include
the parser, the renderer and ClamAV, which only it reaches. `kalla-admin` reads every row for *Platform → Health* and
Home's item (admin design §5.10; data-model §2.1); it polls no service across a network.

**Backups.** The Compose install archives WAL with pgBackRest and copies the uploads through the overlay
`compose.backup.yaml`. The Portainer stack has no pgBackRest: `deploy/backup-stack.sh`, run on the Docker host by the
operator's scheduler, dumps `ragdb` and the gateway's `gatewaydb` with `pg_dump` and copies the uploads into a host
directory, and `deploy/restore-stack.sh` restores them with the escrow set (repo-and-deployment §7.4).

**Later** (roadmap): the multi-host topology (P2: Redis, an S3-compatible object store in place of the `kalla-blobs`
volume, a Postgres standby, Compose per host role; repo-and-deployment §6.4), Entra ID with Källa's own registrations
(P2), SharePoint (P2), stored chat content (P2, waits on A1), and in P3 a separate `kalla-tools` service (with the
first OBO, external or write tool; tools design §2.2) and Entra OBO for user-delegated tools (identity §9).

## 2. Chat request (RAG assistant)

Every assistant that uses no tool takes this path (chat design §4.1): it serves the assistant's published version, and
retrieval searches only the knowledge bases that version links. Every model call of the turn runs as the assistant's
gateway key.

```mermaid
sequenceDiagram
    autonumber
    participant U as Client (Open WebUI or app)
    participant C as kalla-api chat role
    participant K as Kalla.Retrieval (knowledge role, in process)
    participant P as Postgres
    participant G as Fors gateway
    participant W as ConversationWriter

    U->>C: POST /v1/chat/completions (model = assistant, messages, kalla-sk key, user JWT or token)
    C->>C: authenticate, policy at the confirmed config version (grace window 90 s)
    C->>C: per-user rate limit (in process, IRateLimitStore)
    C->>C: effective level (history-keeping client: max of assistant level and client ceiling) and the assistant's key
    opt follow-up that is not self-contained, or a question over 2,000 characters
        C->>G: condense on Settings.Chat.CondenseModel (x-fors-step condense or condense-long, explicit ceiling)
        G-->>C: search query (1,200 ms, else the raw question; long: 3,000 ms, else its first 2,000 characters)
    end
    C->>K: RetrieveAsync over the published version's knowledge bases, top_k 10
    par keyword in parallel with the embedding
        K->>P: K: keyword candidates (decompounded lexemes)
    and
        K->>K: query-embedding cache (in process)
        K->>G: embed the query on a miss, as the assistant's key
    end
    K->>P: V: vector candidates (exact scan or HNSW, CollectionId filter)
    K->>K: RRF fusion, dedup, rerank when the assistant reranks, at most 3 per document, coverage
    K->>P: H+D: hydrate hits, sections, documents (one batch)
    K-->>C: results, citations, coverage
    alt coverage low
        C-->>U: generalKnowledge off or supplement: fixed not-found text and contact links, no model call
        C-->>U: generalKnowledge fallback or open: an answer without sources behind a fixed caveat
    else coverage ok or degraded, or a conversational message
        C->>G: stream answer (credential key, x-fors-on-behalf-of, x-fors-max-residency, x-fors-stream-cost 1)
        G-->>C: headers: x-fors-residency and the key echo (503 + Retry-After when targets are drained)
        C->>C: check status, residency and echo before the first byte
        G-->>C: SSE deltas, usage and cost
        C-->>U: filtered text, markers renumbered, citations (Open WebUI source events or url_citation)
    end
    C->>W: enqueue the turn (history mode none: metadata and ratings, no content)
    W->>P: one transaction per batch: messages, sources, cited ranks, daily totals
```

Clients other than Open WebUI may add the `kalla` extension for related documents, follow-up suggestions, escalation and
a stricter general-knowledge level (chat design §3.8). Stored chat content waits on A1 (Decisions "Chat history").

## 3. Ingestion and publishing

```mermaid
flowchart TD
    subgraph admin_side["Admin (kalla-admin)"]
        form["Source form + template parameters<br/>preflight, stage preview with site profile before/after"]
        approve["A website that isn't open to everyone:<br/>a platform admin approves it for 12 months,<br/>its hosts are reserved"]
        plan["Publish: plan from effect tags<br/>(documents grouped by first affected stage, shown as a table)"]
        decide{"Owner: keep or roll back<br/>(previous chunk sets kept 14 days)"}
        cfg[("config tables<br/>+ outbox, version bump")]
        hb["Handbook sync on start:<br/>changed bundle files as an upload batch"]
        answers["Test questions after publish,<br/>nightly answer run (judge model)"]
    end

    subgraph worker_side["Worker (kalla-worker): one fixed pipeline per source type"]
        sched["Scheduler / EnsureCurrent"]
        sync["sync job: listing, change detection,<br/>deletion guard (complete at ≥ 99 % of seeds),<br/>guarded reconcile"]
        learn["Site-profile learning (preview job site-profile):<br/>30–50 sitemap pages of a host without a profile,<br/>applied as a learned version (the source preview<br/>learns too, unsaved); a re-learning applies itself<br/>or proposes"]
        fetch["fetch job: final URL identity, content hash,<br/>renderer for browser sources, ClamAV for files<br/>(without the clamav profile: stored unscanned, marked)"]
        parse["parse: HTML, text, Markdown, CSV in the worker<br/>PDF, Office, e-mail and images to the parser<br/>e-mail attachments become child documents"]
        proc["clean by site profile, split by headings,<br/>chunk ~400 tokens"]
        pii["personal data: patterns<br/>+ gated name check (/v1/ner)"]
        embed["embed job: the embedding profile via the gateway,<br/>as the knowledge base's key"]
        index["index writer: new chunk set written not live,<br/>short swap per document"]
        evalj["eval job (advisory, retrieval only):<br/>recall@10 and MRR vs the previous run"]
    end

    jobs[("content.Jobs<br/>LISTEN/NOTIFY")]
    store[("Documents and chunk sets per source<br/>Chunks with scalar CollectionId")]
    report["Evaluation report<br/>beside the run"]
    parserp["kalla-parser<br/>/v1/inspect routes: pypdfium2 text layer,<br/>Docling layout, Tesseract OCR"]
    rend["kalla-renderer"]
    gw["Fors gateway"]

    form --> cfg
    form -- "marked as not open to everyone" --> approve
    approve -- "nothing is fetched before it" --> cfg
    cfg --> sched
    plan -- "confirm: reprocess sync per source" --> jobs
    hb --> jobs
    sched --> jobs
    jobs --> sync --> fetch --> parse --> proc --> pii --> embed --> index
    sync -. "first sync on a host without a profile" .-> learn
    learn -. "HTML stage parameters" .-> proc
    fetch -. "browser sources" .-> rend
    parse -. "PDF, Office, e-mail, images" .-> parserp
    pii -. "names, gated" .-> parserp
    embed --> gw
    answers -- "answers, faithfulness, citation precision" --> gw
    index --> store
    index -- "after publish, nightly" --> evalj
    evalj --> report
    report --> decide
    decide -. "roll back: the same swap back" .-> store
    store -- "live chunk sets of published knowledge bases" --> retrieval["Kalla.Retrieval in kalla-api"]
```

The handbook's knowledge base is built in, `public` and platform-owned; only the admin assistant's `search_handbook`
and Help's search read it (admin design §19.1). Crawling is built as in connectors design §6: sources that crawl the
same pages share one frontier, and one releaser in `kalla-worker` (each second one worker instance runs it) releases each host's
fetches at its rate, one `fetch` job per URL for every source's claim of it. Site-profile re-learning with proposals and
the adaptive embedding concurrency are built too (`v0.14.0`).

**A website that isn't open to everyone** (`v0.16.0`; engine design, *Source marked closed*) shares nothing: its part of
the frontier and its raw content are its own (data-model §9), and no other source fetches its hosts. When its approval
ends the crawl stops, and 90 days later its content is out of every answer until it is approved again. **A source's new
information class** reaches what it already has: every document is fetched or processed again at the new class, and the
old copy answers until the new one is ready (engine design, *A source's level changes*).

## 4. Tool call from an agent assistant

An assistant runs this loop when its published version links a tool directly or through a skill (tools design §6).
The tool hub runs in process in the chat role of `kalla-api` and in `kalla-admin` (discovery, the test panel, the skill
gate); never in the worker. Linked skills within `StaticSkillTokens` (4,000) are included in the prompt with their
tools visible from step 1; above it the assistant loads them with `load_skill`. `search_knowledge` is prefetched with
the user's question. The lethal-trifecta check refuses a composition on publish, not per call (tools design §5.4).

```mermaid
sequenceDiagram
    autonumber
    participant M as Agent loop (Kalla.Answering, chat role)
    participant G as Fors gateway
    participant H as Tool hub (Kalla.Tools, in process)
    participant I as Sign-in provider
    participant S as Hosted MCP server

    M->>M: prefetch search_knowledge with the question, sources numbered from 1
    M->>G: step n with tools = ToolPolicy.Visible (x-fors-step agent-n, explicit ceiling, the assistant's key)
    G-->>M: tool_calls (streamed deltas, text held back)
    M->>M: ToolPolicy.Authorize, limits (8 calls, 60 s, $0.05 by default)
    alt built-in tool (search_knowledge, load_skill, read_skill_file, current_date)
        M->>M: run in process
    else server tool
        M->>H: IToolHub.CallAsync (pinned definition id)
        H->>H: Authorize again, bulkhead and circuit per server, schema validation, rate limits
        H->>I: client-credentials token of the tool identity kalla-tools
        H->>S: tools/call over network mcp
        S-->>H: result
        H->>H: normalise, cap, label untrusted, audit row (HMAC of arguments)
        H-->>M: tool_result
    end
    M->>G: next step, or the final step with tool_choice none at a limit
    G-->>M: final answer, streamed through the answer filter and citations as on the RAG path
```

The admin assistant (admin design §18; tools design §17) runs a second loop, `AdminAgentLoop` in `kalla-admin`, built
from the same parts but without the hub, skills or citations: its tools are an in-process registry of thirteen reads on
the admin's own queries, run as the signed-in user under each route's policy, with `search_handbook` the thirteenth. A
write tool never runs in the loop: it ends the turn with a card, and the change runs only when the user confirms it.
The writes switch (`Settings.AdminAssistant.Writes`) ships off; the handbook search is on by default since `v0.14.0`.
