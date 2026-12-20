---
title: Platform settings
kind: reference
policy: admin
topics: [settings, platform]
also: [configuration, inställningar, konfiguration, plattformsinställningar, standardvärde, gräns]
since: 0.13.0
generated: true
sources: [src/admin-ui/src/platform/settingsPage.ts, src/admin-ui/src/platform/SettingsSectionForm.vue, src/admin-ui/src/utils/labels.ts, src/Kalla.AdminApi/Settings/SettingsEndpoints.cs, src/Kalla.AdminApi/AdminAssistant/AdminAssistantSettings.cs, src/Kalla.Domain/Entities/CollectionEntities.cs]
---

# Platform settings

The sections and fields of Settings, with their limits and defaults where the code states them.

## Network settings

The *Network* section of *Settings* is for platform administrators. The reverse proxies in front of the admin whose forwarded client address is trusted. Its fields: Trusted proxies.

## Network: Trusted proxies

*Trusted proxies* (`trustedProxies`) is a field of the *Network* section of *Settings*. The addresses or networks (such as 10.0.0.0/8) of the reverse proxies in front of the admin, one per line, at most 100. Only a request through one of them has its forwarded client address believed, and the audit log records that address. Allowed: at most 100 entries. Default: empty.

## Retention settings

The *Retention* section of *Settings* is for platform administrators. How long the audit log, deleted files and quarantined files are kept. Its fields: Audit log kept (days); Deleted files kept (days); Quarantined files kept (days).

## Retention: Audit log kept (days)

*Audit log kept (days)* (`auditRetentionDays`) is a field of the *Retention* section of *Settings*. How long audit log entries are to be kept, 90 to 3,650 days. Empty: for ever. Saved but not applied yet: the audit log is not cleaned up today. Allowed: from 90 to 3,650. Default: 730.

## Retention: Deleted files kept (days)

*Deleted files kept (days)* (`blobPurgeDelayDays`) is a field of the *Retention* section of *Settings*. How long a deleted file is kept before it is purged, 1 to 3,650 days. Keep it as long as the database backups are kept, so a restored backup still finds its files. Allowed: from 1 to 3,650. Default: 35.

## Retention: Quarantined files kept (days)

*Quarantined files kept (days)* (`quarantineRetentionDays`) is a field of the *Retention* section of *Settings*. How long a file held back by the malware scan is to be kept, 1 to 3,650 days. Saved but not applied yet: such a file is kept 30 days. Allowed: from 1 to 3,650. Default: 30.

## Deletion guard settings

The *Deletion guard* section of *Settings* is for platform administrators. When a crawl that would remove many documents waits for a person to decide. Its fields: Share of the documents (%); Fewest documents; Most documents.

## Deletion guard: Share of the documents (%)

*Share of the documents (%)* (`percent`) is a field of the *Deletion guard* section of *Settings*. A run waits for a person when more than this share of a source’s documents would be removed, and at least the fewest documents below. From 1 to 100. Allowed: from 1 to 100. Default: 20.

## Deletion guard: Fewest documents

*Fewest documents* (`minCount`) is a field of the *Deletion guard* section of *Settings*. Fewer removed documents than this never make a run wait for the share above. Allowed: at least 1. Default: 5.

## Deletion guard: Most documents

*Most documents* (`maxCount`) is a field of the *Deletion guard* section of *Settings*. A run that would remove more documents than this always waits, whatever the share. Not below the fewest. Allowed: at least 1. Default: 500.

## Website fetching settings

The *Website fetching* section of *Settings* is for platform administrators. How hard each website may be fetched, and the other fetching settings. It has a form of its own, which the handbook page of *Settings* describes.

## Evaluation settings

The *Evaluation* section of *Settings* is for platform administrators. The models and limits of test questions and their grading. Its fields: Model for test questions; Judge model; Most generated test questions per knowledge base; Nightly answer evaluation.

## Evaluation: Model for test questions

*Model for test questions* (`evaluationModel`) is a field of the *Evaluation* section of *Settings*. The language model that writes the test questions from a knowledge base’s documents. It must run on the organisation’s own servers or in the EU. Empty: no test questions are generated. Allowed: at most 200 characters.

## Evaluation: Judge model

*Judge model* (`evaluationJudgeModel`) is a field of the *Evaluation* section of *Settings*. The language model that grades the test questions and the nightly answers. Empty: the model for test questions. Allowed: at most 200 characters.

## Evaluation: Most generated test questions per knowledge base

*Most generated test questions per knowledge base* (`evaluationMaxQuestions`) is a field of the *Evaluation* section of *Settings*. The most test questions generated for one knowledge base, 1 to 10,000. Questions people add do not count. Allowed: from 1 to 10,000. Default: 100.

## Evaluation: Nightly answer evaluation

*Nightly answer evaluation* (`evaluationAnswerQuestions`) is a field of the *Evaluation* section of *Settings*. Each night every published assistant whose knowledge bases have test questions answers up to this many, and the judge model checks each answer: as many answers and judge calls, charged to the assistant’s gateway key. Switched off, no assistant gets a run. Allowed: from 0 to 100. Default: 100.

## Search settings

The *Search* section of *Settings* is for platform administrators. How knowledge bases are searched and the results ranked, unless an assistant or knowledge base says otherwise. Its fields: Results per search list; Most passages per document; Weight of the meaning search; Weight of the keyword search; Coverage: largest distance; Coverage: lowest keyword score; Context around a passage, in tokens; Context in an answer, in tokens; Rerank model (chat); Rerank model (gateway); Results to rerank; Coverage: lowest rerank score; Exact search up to, in passages; Exact search below this share of the index.

## Search: Results per search list

*Results per search list* (`candidates`) is a field of the *Search* section of *Settings*. How many results the meaning search and the keyword search each return before they are merged, 20–200. Empty: 100.

## Search: Most passages per document

*Most passages per document* (`maxChunksPerDocument`) is a field of the *Search* section of *Settings*. How many passages of one document a search result may hold, 1–10. Empty: 3.

## Search: Weight of the meaning search

*Weight of the meaning search* (`vectorWeight`) is a field of the *Search* section of *Settings*. How much the meaning search counts when the two lists are merged. Empty: 1.

## Search: Weight of the keyword search

*Weight of the keyword search* (`keywordWeight`) is a field of the *Search* section of *Settings*. How much the keyword search counts when the two lists are merged. Empty: 1.

## Search: Coverage: largest distance

*Coverage: largest distance* (`coverageMaxDistance`) is a field of the *Search* section of *Settings*. How far the closest passage may be for a knowledge base to count as covering the question, 0–2. Empty: 0.5.

## Search: Coverage: lowest keyword score

*Coverage: lowest keyword score* (`coverageMinKeywordScore`) is a field of the *Search* section of *Settings*. The keyword score a knowledge base needs to count as covering the question. Empty: not used until it is calibrated.

## Search: Context around a passage, in tokens

*Context around a passage, in tokens* (`expandMaxTokens`) is a field of the *Search* section of *Settings*. How much surrounding text one passage may grow to. Empty: 1,500.

## Search: Context in an answer, in tokens

*Context in an answer, in tokens* (`expandTotalMaxTokens`) is a field of the *Search* section of *Settings*. How much surrounding text all passages of one answer may add. Empty: 8,000.

## Search: Rerank model (chat)

*Rerank model (chat)* (`rerankModel`) is a field of the *Search* section of *Settings*.

## Search: Rerank model (gateway)

*Rerank model (gateway)* (`gatewayRerankModel`) is a field of the *Search* section of *Settings*.

## Search: Results to rerank

*Results to rerank* (`rerankCandidates`) is a field of the *Search* section of *Settings*. How many merged results the reranker scores, 1–50. Empty: 20.

## Search: Coverage: lowest rerank score

*Coverage: lowest rerank score* (`coverageMinRerankScore`) is a field of the *Search* section of *Settings*. When a search reranks, the rerank score that replaces the distance above. Empty: off.

## Search: Exact search up to, in passages

*Exact search up to, in passages* (`exactScanMaxChunks`) is a field of the *Search* section of *Settings*. A search over at most this many passages is exact instead of using the index. Empty: 10,000.

## Search: Exact search below this share of the index

*Exact search below this share of the index* (`minHnswSelectivity`) is a field of the *Search* section of *Settings*. A larger search is still exact when it covers less than this share of the index. Empty: 0.002 (0.2 %).

## Chat settings

The *Chat* section of *Settings* is for platform administrators. The model that condenses follow-up questions, the longest answer any assistant may give, and the other chat settings. Its fields: Condense model; Reasoning effort when condensing; Longest answer, all assistants; Messages per minute per user; Hosts answers may link to.

## Chat: Condense model

*Condense model* (`condenseModel`) is a field of the *Chat* section of *Settings*.

## Chat: Reasoning effort when condensing

*Reasoning effort when condensing* (`condenseReasoningEffort`) is a field of the *Chat* section of *Settings*. Sent as reasoning_effort when a follow-up question is rewritten, such as none for a reasoning model. Empty: not sent.

## Chat: Longest answer, all assistants

*Longest answer, all assistants* (`maxAnswerTokens`) is a field of the *Chat* section of *Settings*. Caps every assistant’s answer length, overrides included; leave empty to use each model’s limit.

## Chat: Messages per minute per user

*Messages per minute per user* (`messagesPerMinutePerUser`) is a field of the *Chat* section of *Settings*. How many chat messages one person may send a minute. Empty: the deployment’s value (20 unless changed).

## Chat: Hosts answers may link to

*Hosts answers may link to* (`allowedLinkHosts`) is a field of the *Chat* section of *Settings*. The only hosts an answer may link to, such as umea.se or *.umea.se; other links are removed. Empty: the deployment’s list (umea.se and *.umea.se unless changed).

## Personal data settings

The *Personal data* section of *Settings* is for platform administrators. What counts as personal data in documents, and how sure the detection must be. It has a form of its own, which the handbook page of *Settings* describes. Each row of the table is one value the form saves, with its limits and default as the admin API states them.

| Saved as | Allowed | Default |
|---|---|---|
| `flagRules` | – | empty |
| `ownDomains` | at most 50 entries | empty |
| `nerMinScore` | from 0 to 1 | 0.8 |

## Processing settings

The *Processing* section of *Settings* is for platform administrators. When a run counts as degraded, how scheduled runs are spread, when sources are fetched by default, and the preview budget. Its fields: Failure share for degraded; Spread of scheduled runs (minutes); Preview budget (USD); Schedule for URL lists; Schedule for website crawls.

## Processing: Failure share for degraded

*Failure share for degraded* (`degradedFailureRatio`) is a field of the *Processing* section of *Settings*. A run counts as degraded when more than this share of its documents fail, 0 to 1 (0.05 is 5 %). Allowed: from 0 to 1. Default: 0.05.

## Processing: Spread of scheduled runs (minutes)

*Spread of scheduled runs (minutes)* (`scheduleJitterMinutes`) is a field of the *Processing* section of *Settings*. Scheduled runs start spread over this many minutes after their time, so they do not all start at once. 0 to 1,440. Allowed: from 0 to 1,440. Default: 90.

## Processing: Preview budget (USD)

*Preview budget (USD)* (`previewMaxUsd`) is a field of the *Processing* section of *Settings*. The most a preview is to cost, in US dollars, 0 to 1,000. Saved but not applied yet. Allowed: from 0 to 1,000. Default: 0.5.

## Processing: Schedule for URL lists

*Schedule for URL lists* (`defaultSchedules.url-list`) is a field of the *Processing* section of *Settings*. When a URL-list source without its own schedule is fetched, as a cron expression. Empty: 0 2 * * * (every night at 02:00).

## Processing: Schedule for website crawls

*Schedule for website crawls* (`defaultSchedules.crawl`) is a field of the *Processing* section of *Settings*. When a website source without its own schedule is crawled, as a cron expression. Empty: 0 1 * * 6 (Saturdays at 01:00).

## Role groups settings

The *Role groups* section of *Settings* is for platform administrators. Which sign-in groups give which role. A change applies at each user’s next sign-in. Its fields: Platform administrators; Department administrators; Pipeline editors; Reviewers; Editors; Read access; Skill editors.

## Role groups: Platform administrators

*Platform administrators* (`platformAdmin`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. A role in the sign-in token counts too, and the deployment’s break-glass group for platform administrators always applies. Allowed: at most 50 entries. Default: empty.

## Role groups: Department administrators

*Department administrators* (`departmentAdmin`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Role groups: Pipeline editors

*Pipeline editors* (`pipelineEditor`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Role groups: Reviewers

*Reviewers* (`reviewer`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Role groups: Editors

*Editors* (`editor`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Role groups: Read access

*Read access* (`viewer`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Role groups: Skill editors

*Skill editors* (`skillEditor`) is a field of the *Role groups* section of *Settings*. Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. Allowed: at most 50 entries. Default: empty.

## Admin assistant settings

The *Admin assistant* section of *Settings* is for platform administrators. The chat assistant in the top bar that answers questions about the platform as the signed-in user. It reads what that person may read and changes nothing, unless changes are switched on below: then it can propose them, and each runs only when the person confirms it. It has a form of its own, which the handbook page of *Settings* describes. Each row of the table is one value the form saves, with its limits and default as the admin API states them.

| Saved as | Allowed | Default |
|---|---|---|
| `model` | at most 200 characters | – |
| `limits.maxToolCalls` | from 1 to 20 | – |
| `limits.maxSeconds` | from 1 to 120 | – |
| `limits.maxCostUsd` | from 0 to 0.25 | – |
