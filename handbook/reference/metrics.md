---
title: Metrics
kind: reference
policy: admin
topics: [monitoring, operations]
also: [OpenTelemetry, telemetry, mätvärden, mätvärde, övervakning]
since: 0.13.0
generated: true
sources: [src/**/*.cs]
---

# Metrics

The metrics the services export, with their kind, unit and description.

## Where do the metrics come from?

The services export their metrics with OpenTelemetry to the collector the deployment sets in `OTEL_EXPORTER_OTLP_ENDPOINT`. Every metric name starts with `rag.`; the tags a metric has, such as outcome or reason, are named in its description. The operations pages [Costs](../../docs/costs.md) and [The admin assistant](../../docs/admin-assistant.md) say what to look for in them.

## rag.admin.answer_runs

The metric `rag.admin.answer_runs` is a counter. The code gives it no description.

## rag.admin.assistant.actions

The metric `rag.admin.assistant.actions` is a counter. Admin assistant proposed changes by tool and outcome.

## rag.admin.assistant.cost_usd

The metric `rag.admin.assistant.cost_usd` is a counter, in US dollars. Admin assistant model cost (the gateway's, or estimated).

## rag.admin.assistant.handbook_searches

The metric `rag.admin.assistant.handbook_searches` is a counter. Admin assistant handbook searches by outcome (found or missed).

## rag.admin.assistant.step.duration

The metric `rag.admin.assistant.step.duration` is a histogram, in seconds. Admin assistant model steps.

## rag.admin.assistant.tokens

The metric `rag.admin.assistant.tokens` is a counter. Admin assistant tokens by kind.

## rag.admin.assistant.tool_calls

The metric `rag.admin.assistant.tool_calls` is a counter. Admin assistant tool calls by tool and outcome.

## rag.admin.assistant.turns

The metric `rag.admin.assistant.turns` is a counter. Admin assistant turns by outcome.

## rag.admin.assistant_tests

The metric `rag.admin.assistant_tests` is a counter. The code gives it no description.

## rag.admin.config_lock.wait

The metric `rag.admin.config_lock.wait` is a histogram, in seconds. Time an admin config write waited for the config version lock.

## rag.admin.sync

The metric `rag.admin.sync` is a counter. Organisation and model catalogue sync runs by kind and outcome.

## rag.admin.test_panel

The metric `rag.admin.test_panel` is a counter. The code gives it no description.

## rag.agent.builtin

The metric `rag.agent.builtin` is a counter. Agent calls of the built-in tools by tool and outcome.

## rag.agent.cost_unknown

The metric `rag.agent.cost_unknown` is a counter. Agent steps costed at the hard cap because the model's price is unknown.

## rag.agent.cost_usd

The metric `rag.agent.cost_usd` is a histogram, in US dollars. Estimated model cost per agent run.

## rag.agent.duration

The metric `rag.agent.duration` is a histogram, in milliseconds. Agent run time from receipt to the end of its last step.

## rag.agent.holdback_discarded

The metric `rag.agent.holdback_discarded` is a counter. Steps whose held text was never shown because a tool call followed.

## rag.agent.repeat_calls

The metric `rag.agent.repeat_calls` is a counter. Identical tool calls answered without running.

## rag.agent.runs

The metric `rag.agent.runs` is a counter. Agent runs by outcome, level and client kind.

## rag.agent.steps

The metric `rag.agent.steps` is a histogram. Model calls per agent run.

## rag.agent.tool_calls

The metric `rag.agent.tool_calls` is a histogram. Tool calls per agent run (built-ins included).

## rag.backup.age

The metric `rag.backup.age` is an observed gauge, in seconds. Since the end of the newest backup of any type, while the backup status is trusted.

## rag.backup.status_age

The metric `rag.backup.status_age` is an observed gauge, in seconds. Age of the backup status (backup.prom); from 600 on it is not trusted and the backup's ages are not emitted.

## rag.backup.wal_archive_age

The metric `rag.backup.wal_archive_age` is an observed gauge, in seconds. Since the newest archived WAL while unarchived WAL exists; not emitted while nothing was archived.

## rag.chat.condense

The metric `rag.chat.condense` is a counter. Condense calls and skips by kind and outcome.

## rag.chat.cost

The metric `rag.chat.cost` is a counter, in US dollars. Cost of the chat role's gateway calls by step and source (gateway or estimate).

## rag.chat.escalation

The metric `rag.chat.escalation` is a counter. Escalation hand-offs by reason and what became of the summary.

## rag.chat.feedback.import

The metric `rag.chat.feedback.import` is a counter. The code gives it no description.

## rag.chat.follow_ups

The metric `rag.chat.follow_ups` is a counter. Follow-up suggestion calls and skips by outcome.

## rag.chat.kalla

The metric `rag.chat.kalla` is a counter. Chat answers with the kalla extension by the members asked for.

## rag.chat.prompt.estimate_ratio

The metric `rag.chat.prompt.estimate_ratio` is a histogram. The prompt's estimated tokens (characters / 3 + 4 per message) over the prompt_tokens the gateway reported, per answer, by model.

## rag.chat.related_documents

The metric `rag.chat.related_documents` is a histogram. Related documents listed per answer that asked for them.

## rag.chat.requests

The metric `rag.chat.requests` is a counter. Chat turns by outcome.

## rag.chat.tokens

The metric `rag.chat.tokens` is a counter. Model tokens of the chat role's gateway calls by direction and step.

## rag.chat.writer.dropped

The metric `rag.chat.writer.dropped` is a counter. The code gives it no description.

## rag.chat.writer.written

The metric `rag.chat.writer.written` is a counter. The code gives it no description.

## rag.clamav.detections

The metric `rag.clamav.detections` is a counter. ClamAV findings by origin.

## rag.clamav.scan.duration

The metric `rag.clamav.scan.duration` is a histogram, in seconds. ClamAV INSTREAM scans by origin and result.

## rag.clamav.signature_age_hours

The metric `rag.clamav.signature_age_hours` is a gauge, in hours. Age of the daily signature database (zVERSION).

## rag.crawl.incomplete_runs

The metric `rag.crawl.incomplete_runs` is a gauge. Most consecutive incomplete traversals of any source; alert at Settings.Crawl.IncompleteRunsAlert (3).

## rag.crawl.releaser.duration

The metric `rag.crawl.releaser.duration` is a histogram, in seconds. Frontier releaser ticks; shard the releaser by host when p95 exceeds 0.5 s.

## rag.documents.downloads

The metric `rag.documents.downloads` is a counter. Document content downloads by outcome and credential kind.

## rag.egress.blocked

The metric `rag.egress.blocked` is a counter. Requests the egress guard refused, by reason and purpose.

## rag.embed.canary_similarity

The metric `rag.embed.canary_similarity` is a gauge. Cosine of the last embedding canary check per profile.

## rag.embed.concurrency_limit

The metric `rag.embed.concurrency_limit` is a gauge. The worker's current limit on concurrent embedding requests (adaptive, at most Worker:Concurrency:embed).

## rag.embed.tokens

The metric `rag.embed.tokens` is a counter. Input tokens of the worker's embedding calls the gateway answered.

## rag.evaluation.llm_tokens

The metric `rag.evaluation.llm_tokens` is a counter. The code gives it no description.

## rag.evaluation.recall_at_10

The metric `rag.evaluation.recall_at_10` is a gauge. recall@10 of the latest nightly run of a published collection.

## rag.evaluation.runs

The metric `rag.evaluation.runs` is a counter. Evaluation runs written, by kind.

## rag.ingestion.cost

The metric `rag.ingestion.cost` is a counter, in US dollars. Cost of the worker's model calls the gateway answered, by job class and source (gateway or estimate).

## rag.jobs.age

The metric `rag.jobs.age` is an observed gauge, in seconds. Longest wait of a ready job by class, since it became ready; 0 for a class with none.

## rag.jobs.dead

The metric `rag.jobs.dead` is a counter. Jobs dead-lettered (attempts used up or poison suspect).

## rag.jobs.duration

The metric `rag.jobs.duration` is a histogram, in seconds. Job run time by class and outcome.

## rag.jobs.lease_lost

The metric `rag.jobs.lease_lost` is a counter. Running jobs whose lease this instance lost.

## rag.jobs.queued

The metric `rag.jobs.queued` is an observed gauge. Jobs ready now by class (queued, available).

## rag.jobs.reclaimed

The metric `rag.jobs.reclaimed` is a counter. Jobs the reaper took back from an expired lease or a silent instance.

## rag.jobs.requeued

The metric `rag.jobs.requeued` is a counter. Jobs put back without using an attempt, by class and reason.

## rag.mcp.events.age

The metric `rag.mcp.events.age` is an observed gauge, in seconds. Age of the holiday calendar's copy; from 6 hours on answers say that it is old, from 72 on there are none. Not emitted before the first good fetch.

## rag.mcp.events.fetch

The metric `rag.mcp.events.fetch` is a counter. Fetches of the holiday calendar's page by outcome (ok, http, timeout, too_large, format, emptied).

## rag.mcp.requests

The metric `rag.mcp.requests` is a counter. MCP requests sent to tool servers by method and outcome.

## rag.partitions.default_rows

The metric `rag.partitions.default_rows` is a gauge. Run items left in RunItems_default after partition maintenance; above 0 means maintenance lagged.

## rag.reconcile.drift

The metric `rag.reconcile.drift` is a counter. Documents the nightly drift sweep re-enqueued; 0 when no work was lost.

## rag.retention.deleted

The metric `rag.retention.deleted` is a counter. Rows removed by retention, by table.

## rag.retrieval.exact_large

The metric `rag.retrieval.exact_large` is a counter. Searches over more than exactScanMaxChunks chunks run exactly because the scope is too selective for HNSW.

## rag.retrieval.hnsw_recall

The metric `rag.retrieval.hnsw_recall` is a gauge. recall@10 of an embedding profile's HNSW index against exact search, measured by the index-health check.

## rag.retrieval.keyword_statistics_unavailable

The metric `rag.retrieval.keyword_statistics_unavailable` is a counter. Failed reads of the keyword stop list's statistics; K runs with the previous list, or with every term when there is none.

## rag.retrieval.rerank_unavailable

The metric `rag.retrieval.rerank_unavailable` is a counter. Searches that asked for a rerank and kept the fused order (degraded rerank_unavailable), by reason: timeout, invalid_output, error.

## rag.retrieval.search_unavailable

The metric `rag.retrieval.search_unavailable` is a counter. Searches refused for want of a slot or a statement that timed out, by reason.

## rag.skills.mode

The metric `rag.skills.mode` is a counter. Runs with skills by inclusion mode.

## rag.tools.audit.dropped

The metric `rag.tools.audit.dropped` is a counter. Tool-call audit rows dropped.

## rag.tools.bulkhead.rejected

The metric `rag.tools.bulkhead.rejected` is a counter. Tool calls refused by a full bulkhead.

## rag.tools.call.duration

The metric `rag.tools.call.duration` is a histogram, in milliseconds. Tool hub call duration by outcome.

## rag.tools.calls

The metric `rag.tools.calls` is a counter. Tool hub calls by outcome and process.

## rag.tools.circuit.open

The metric `rag.tools.circuit.open` is a counter. Tool server circuits opened.

## rag.tools.drift

The metric `rag.tools.drift` is a counter. Tool definition observations by kind.

## rag.tools.rate_limited

The metric `rag.tools.rate_limited` is a counter. Tool calls refused by a rate limit, by scope.

## rag.tools.result.bytes

The metric `rag.tools.result.bytes` is a histogram, in bytes. Size of tool responses.

## rag.worker.render.duration

The metric `rag.worker.render.duration` is a histogram, in seconds. Page renders by outcome (ready, navigated, timeout, bad_selector, selector_not_found, unavailable).

## rag.worker.render.requests

The metric `rag.worker.render.requests` is a counter. Requests of rendered pages by answer (fetched, cached, blocked, refused, truncated, failed).

## rag.worker.render.slots

The metric `rag.worker.render.slots` is an up-down counter. Render slots in use (state in_use), and fetch jobs released without a free slot (state busy).
