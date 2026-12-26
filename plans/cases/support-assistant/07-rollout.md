# Rollout

The order of work from decisions to go-live, then what comes later. Steps name their owner and point to the file
with the detail. The quality gate is the platform's own: a hand-graded gold set (Decisions "Weakness review 2").

## 0. Decisions and inputs (before any setup)

| # | Input | Who |
|---|---|---|
| 0.1 | Answers to the open questions: **done** ([`README.md`](README.md), "Decisions (user, 2026-11-06)") | user |
| 0.2 | DPIA (G1) covers pasted tickets sent to an EU-hosted model and the app's own chat store | user with the data protection officer |
| 0.3 | Gaps built before the pilot: **done**. SA-1 and SA-2 (#433), SA-3 (#434), SA-4 (#431), SA-6 (#430) and SA-7 (#432) are on `main` ([`06-gaps.md`](06-gaps.md)) | main session |
| 0.4 | Named people: knowledge-base editor (contact), department admin, the frontend team's contact, 3–5 reviewers from support | user, support organisation |
| 0.5 | An inventory of the sources: intranet sections, file folders, Markdown repositories, file types (legacy Office?) | support organisation |
| 0.6 | Condense model: **`gpt-6-luna`** (user, 2026-11-06) with the decided budgets, `Chat:LongQuestionCondenseTimeout` 3 s and `Chat:FollowUpTimeout` 2 s; a faster model within `Eu`, not a longer timeout, if it misses them (user, 2026-11-23; [`01-gateway-setup.md`](01-gateway-setup.md) §1) | done |
| 0.7 | DoIT's assigned gateway key for the knowledge base and the assistant, its models and its PII policy `Allow` (user, 2026-11-23; [`01-gateway-setup.md`](01-gateway-setup.md) §2, §4) | DoIT, gateway operator |

## 0b. Proof of concept on the local stack (suggestion, main session, 2026-11-08)

The case end to end on the main session's local stack (current `main`, against a gateway), before the test host and
the DPIA exist. It shows whether the documents parse well, whether the answers solve tickets and whether related
documents and follow-ups help, and it gives the frontend team real answers to build against. **Anonymised or invented
tickets only**: real ticket text waits for G1 (0.2).

| # | Step | Needs |
|---|---|---|
| P1 | Local stack against the interim gateway (`docs/develop/local-development.md`; `--Seed:Enabled=false`) | ready |
| P2 | The documents: the Word, PDF and Markdown files copied to the machine; intranet pages saved as PDF or HTML and uploaded, since the intranet needs a sign-in (user, 2026-12-22; [`02-knowledge-base.md`](02-knowledge-base.md) §2) | the source inventory (0.5) |
| P3 | DoIT knowledge base `support` (`internal`, a DoIT gateway key that reaches the models, V39): upload source, crawl source if reachable; preview, first sync, run reports, personal-data report ([`02-knowledge-base.md`](02-knowledge-base.md) §5) | main session |
| P4 | Assistant `support`: the instructions of [`04-assistant.md`](04-assistant.md) §3, `generalKnowledge` `fallback`, a not-found text with the real escalation links; condense model per [`01-gateway-setup.md`](01-gateway-setup.md) §1 (local stack) | main session |
| P5 | About twenty anonymised tickets in the test panel, then through `POST /v1/chat/completions` with `"kalla": {"related_documents": 5, "follow_ups": 3}` on an `integration` client and key ([`05-frontend-integration.md`](05-frontend-integration.md) §2, §8) | tickets from support, anonymised |
| P6 | Generated evaluation set and a first retrieval report (processing §13, §14) | – |
| P7 | Show it: the admin test panel and Open WebUI work today; a throwaway demo page (answer, citation links, related documents, follow-up chips, outcome) is optional and is not the frontend team's app | the user's choice |
| P8 | Findings back into this plan: instruction text, noise selectors or a site profile, articles the misses point to, the condense model | main session |

Not in the proof of concept: real tickets (G1), staff use (the test host, §1), the gold-set gate (§4, §7).

## 1. Platform readiness

| # | Step | Detail |
|---|---|---|
| 1.1 | Källa `v0.9.2` (or later) and Fors `v0.12.2` deployed as one Portainer stack, test host first; the release bundle's smoke test passed in the release run | [`../../../docs/portainer.md`](../../../docs/portainer.md); the Compose quick start only for local trials |
| 1.2 | Gateway models (optional reranker: this deployment's `Cohere-rerank-v5-fast` under the Foundry provider), the credential keys, DoIT's assigned key with PII policy `Allow` | [`01-gateway-setup.md`](01-gateway-setup.md) |
| 1.3 | `KALLA_CRAWL_ALLOW` for the intranet ranges (the stack variable; `--set KALLA_CRAWL_ALLOW=…` with Compose); robots.txt allowance if needed | [`02-knowledge-base.md`](02-knowledge-base.md) §2 |
| 1.4 | Department and admins in Keycloak realm `fors`; organisation sync | [`02-knowledge-base.md`](02-knowledge-base.md) §5 |
| 1.5 | `Settings.Chat.allowedLinkHosts` includes the intranet host | [`04-assistant.md`](04-assistant.md) §6 |
| 1.6 | `Settings.Chat.condenseModel` set (0.6); the `Chat:` budgets left at their defaults | [`04-assistant.md`](04-assistant.md) §2 |
| 1.7 | `Settings.TrustedProxies` = the reverse proxy's addresses, so key allow-lists and the download limit see the client | [`05-frontend-integration.md`](05-frontend-integration.md) §2 |
| 1.8 | Politeness profile for the intranet host if the defaults do not fit (rate, connections, crawl window, robots with a reason) | [`02-knowledge-base.md`](02-knowledge-base.md) §2 |

## 2. Knowledge base

| # | Step | Detail |
|---|---|---|
| 2.1 | Collection with DoIT's gateway key; the crawl source with preview and first sync once the server can read the pages (SA-8, or a page set the owner opens) | [`02-knowledge-base.md`](02-knowledge-base.md) §2, §5 |
| 2.2 | Upload source with the Word, PDF and Markdown files (or the publish-and-crawl route for Markdown) | [`02-knowledge-base.md`](02-knowledge-base.md) §3–§4 |
| 2.3 | Check the run reports, failures by reason, personal-data report, extracted text of a sample | admin §5.4 steps 5–6 |
| 2.4 | Daily schedule; noise selectors so unchanged pages stay unchanged | [`03-updates.md`](03-updates.md) §2 |
| 2.5 | Generated evaluation set and first retrieval report | processing §13, §14 |
| 2.6 | Publish the knowledge base | knowledge §4.5 |

## 3. Assistant

| # | Step | Detail |
|---|---|---|
| 3.1 | Draft with DoIT's gateway key, the ticket-solving instructions, `generalKnowledge` `fallback`, not-found texts with escalation links | [`04-assistant.md`](04-assistant.md) |
| 3.2 | Try twenty real (anonymised) tickets in the test panel; adjust instructions; save the useful ones as the assistant's test questions | admin §4.9, §7.4 |
| 3.3 | Publish | admin §5.4 step 11 |

## 4. Gold set and evaluation

The gold set is written from **real tickets, rewritten without personal data** (the gold set is stored in the
platform; Decisions "Gold set drafted by the main session, reviewed by DoIT" shows the process used for umea.se):

| Part | Size (Decisions "Gold set drafted by the main session, reviewed by DoIT") | For this case |
|---|---|---|
| Answerable | about 120–150 | common ticket types with the article that solves them |
| Unanswerable and near-miss | 30–50 | tickets the knowledge base does not cover, and look-alikes (wrong system, wrong version) |
| Temporal | ≥ 10 | questions whose answer changed (a new VPN client, a moved service desk) |

| # | Step | Detail |
|---|---|---|
| 4.1 | Enter the questions with their expected documents as the `human` layer of the collection's evaluation set | `POST /api/collections/{id}/evaluation/questions` (`src/Kalla.AdminApi/Collections/EvaluationEndpoints.cs`); admin §7.1; processing §13.4 |
| 4.2 | Run retrieval evaluation; compare hybrid with rerank (`hybrid-rerank-gateway` with the Foundry `Cohere-rerank-v5-fast` alias, `hybrid-rerank` with the chat-model reranker) if a rerank model is set | processing §14; `scripts/evaluation/rerank.sh` ([`../../../scripts/evaluation/README.md`](../../../scripts/evaluation/README.md)) |
| 4.3 | Set the not-found thresholds from answerable and unanswerable questions | Decisions "Weakness review 2"; knowledge §7 |
| 4.4 | Generate answers for the gold set and have the support reviewers grade them | the go-live gate below |
| 4.5 | Confirm `generalKnowledge` (`fallback`, or `supplement` if general answers mislead) and decide rerank (on only with a gold-set gain) from 4.2–4.4. **Decide rerank under serving conditions**: two assistant versions (rerank off, rerank on) graded with `scripts/grading/` through the chat API at their real budgets, not from 4.2's recall@10 alone (the retrieval evaluation allows 30 s per rerank call, the chat path does not) | [`04-assistant.md`](04-assistant.md) §4–§5 |

Test questions per assistant and their graded test runs are built (B-57, #956; admin §7.4): the assistant's *Quality*
tab runs them on the draft or the published version. The nightly answer run over the knowledge base's evaluation set
is queued (B-58; chat §18.8). Both are advisory: the hand grading is the go-live gate.

## 5. Frontend integration

| # | Step | Who | Detail |
|---|---|---|---|
| 5.1 | The frontend team builds against a local Källa with the FakeGateway | frontend team | [`05-frontend-integration.md`](05-frontend-integration.md) §8 |
| 5.2 | Client, key (with `requestsPerMinute` and `allowedIpRanges`), audience, proxy routes, `Knowledge:PublicBaseUrl` on the test host | Källa admins, operator | [`05-frontend-integration.md`](05-frontend-integration.md) §2, §9 |
| 5.3 | Contract check: a cited answer with related documents and follow-ups (stream and JSON), a not-found, an uploaded-file download, a crawled-page link, a feedback rating, a long ticket, a call from outside the allow-list | both teams | [`05-frontend-integration.md`](05-frontend-integration.md) §9 step 7 |

## 6. Pilot

- **Who:** 5–10 support staff, 2–4 weeks, on real tickets, alongside their normal routine.
- **What they do:** paste the ticket, use the answer and its sources, rate every answer (thumbs up or down with a
  reason; [`05-frontend-integration.md`](05-frontend-integration.md) §3.6).
- **What the editors do weekly:** read the feedback page (admin §8.1) and the not-found and general-answer counts
  (`AssistantDailyTotals`; `rag.chat.requests{outcome}`), write or fix the articles the misses point to, add the
  misses as gold-set questions. Three queued reports make this routine direct: the *Content gaps* card, the documents
  that not-found and general answers came nearest to (F7, B-62; admin §8.7); the documents most often cited in
  downvoted answers (F6, B-66; admin §8.8); and the cost per outcome on the assistant's *Cost* card (F10, B-61; admin
  §8.6).
- **What the operators watch:** run failures and deletion proposals waiting for a decision (connectors §13.5),
  gateway budget and errors ([`../../../docs/runbook.md`](../../../docs/runbook.md) "Daily checks").

## 7. Go-live checklist

- [ ] Go-live gate met on the support gold set, hand-graded: correct ≥ 80 %, citation precision ≥ 90 %, false
      not-found ≤ 10 %, off-topic not-found ≥ 80 % (Decisions "Weakness review 2").
- [ ] DPIA (G1) signed for pasted tickets and the app's store; the app shows the same warning against confidential
      input that Open WebUI shows (Decisions "DPIA and the pilot client": banner).
- [ ] DoIT's key's PII policy reviewed from the gateway's *PII incidents* after the first weeks (README decision 4).
- [ ] The app key's `RequestsPerMinute` set and recorded; its `AllowedIpRanges` and `Settings.TrustedProxies` set, and
      a call from another address refused with 403 `address_not_allowed`.
- [ ] Key expiry and rotation owner named; key stored only in the app's secret store.
- [ ] Daily crawl runs complete; no deletion proposal left waiting.
- [ ] Escalation links in the not-found text work from the app.
- [ ] Runbook entry for the app: who to call when kalla-api answers 5xx, and how to revoke the key.
- [ ] The platform's own go-live items (backups, restore drill, R1) done for the deployment
      ([`../../roadmap.md`](../../roadmap.md)).

## 8. Later

| Step | What it needs | Reference |
|---|---|---|
| **Ticket-system integration, read**: the app or the assistant fetches a ticket by number instead of a paste | either the app does it (no Källa change: it reads the ticket and sends the text), or a read-only tool on the P2 tool hub that the assistant calls | tools design; roadmap "P2: Tools and skills" |
| **Ticket-system integration, write back**: a drafted reply or a resolution note into the ticket | write tools with confirmation are P3; until then the app writes back what the user approved, outside Källa | roadmap "Later: P3" |
| Similar solved tickets as a source | a collection of anonymised, resolved tickets (export to files, or a connector); personal data in tickets needs its own DPIA decision | processing §9 |
| Per-user identity, department audiences | SA-5 | identity §7 |
| Intranet in SharePoint | the P2 SharePoint connector | connectors §14 |
| On-prem models; `sensitive` support content | on-prem hardware (M2) | Decisions "M2 and test hosting" |
| Stored conversations for review | A1 (records management) | Decisions "Weakness review 4"; [`../../postponed-decisions.md`](../../postponed-decisions.md) |
