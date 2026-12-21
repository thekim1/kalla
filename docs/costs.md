# Costs

How to read what Källa's model calls cost beside the gateway's own figures, why the two differ, and what to do when a
gateway key or budget stops the calls.

**For:** department and platform admins who follow costs, and the operator or gateway admin who reconciles them.
**Before you start:** the *Costs* page (department and platform admins) or an object's *Cost* card, and the gateway's
usage for the same keys (the gateway's admin UI, or its export). On a Compose host, `dc` below stands for
`docker compose --env-file /etc/kalla/.env`.

Two terms first. A **gateway key** is a key of the gateway integration *Kalla* that an assistant or knowledge base runs
on; it belongs to a department, with the department's budgets. The **read-back** is kalla-admin reading the gateway's
own usage and budgets for such a key from the gateway's Integration API, so the admin UI can show them beside
Källa's figures ([production setup](production-setup.md#cost-and-budget-read-back) sets it up).

Contents: *Reading the platform's cost beside the gateway's* (where the figures come from, the gateway's figures beside
the platform's, why the totals differ, matching per step and per run, a rising estimated share, a worked example) ·
*Gateway keys, budgets and the read-back* (when a key or budget fails, the read-back's reasons).

## Reading the platform's cost beside the gateway's

Källa meters its own model calls so editors can see what each assistant and knowledge base costs, per step and
client. That is reporting only: **the gateway's usage report is the record for internal charging**, and the two never
agree to the cent. This section says where Källa's figures come from and names every reason they differ from the
gateway's for the same key and day.

### Where the figures come from

Every model call that gets a `2xx` answer, and every streamed answer that breaks off, adds one call to a daily row, per
Europe/Stockholm day:

| Table | What it counts | Day |
|---|---|---|
| `chat."AssistantDailyUsage"` | every call of a chat turn, per assistant, client and step: `chat-answer`, `condense`, `condense-long`, `follow-ups`, `query-embed` (cache misses only), `rerank`, `escalation`; the test panel's calls, the assistant tests (`assistant-test`, `assistant-test-judge`) and the nightly answer run (`eval-answer-chat`, `eval-answer`) under the client `admin-console` | the turn's start |
| `content."CollectionDailyUsage"` | the worker's calls per knowledge base and step: `embed` (indexing, re-embedding, preview), `eval-generate`, `eval-judge`, `eval-dedup`, and the retrieval evaluation's `query-embed` and `rerank` | the call's answer |

Each row holds calls, input tokens (cached ones included, as the gateway counts them), cached input tokens, output
tokens, and the cost in two parts that are never mixed:

- **From the AI gateway** (`CostUsd`): the gateway's own figure, from the `x-fors-cost-usd` header on a complete answer,
  or from the stream comment `: fors-cost-usd=<usd>` the gateway writes before `data: [DONE]` (kalla-api asks for it
  with `x-fors-stream-cost: 1` and never passes it on).
- **Estimated** (`EstimatedCostUsd`, `EstimatedCalls`): a call that came back without a gateway cost, priced from the
  model list's mirrored prices: (input − cached) × input price + cached × cached price (the input price when that is
  empty) + output × output price, per million tokens, rounded to 8 decimals. A model without prices is estimated at 0.

A call answered with an error status adds nothing (the gateway charges no failed request). A `2xx` answer whose body
can't be used (rerank output that doesn't parse, a condense that fails its check) still counts, since it was charged.

Where to read them (each view shows the gateway part and the estimate apart):

- **Assistant → Usage → Cost**: the last 30 days, 90 days or 12 months, per day or month, by step and by client
  (*Test panel* is `admin-console`). Anyone who can read the assistant sees it.
- **Knowledge base → Overview → Cost**: the last 30 days, split into *Indexing* (`embed`) and *Evaluation* (the other
  steps). Only the owning department sees it; a department the knowledge base is shared with does not.
- **Costs** (department and platform admins): any period by day (at most 400 days) or month (at most 36 months), per
  department, assistant or knowledge base and step, highest cost first. **Export** in the page's header downloads the
  CSV with the page's filters, *By day* or *By month*; over 400 days only *By month* is offered, and over 36 months
  neither.

The CSV is one row per period, department, object, step and client, `;`-separated, UTF-8 with a BOM, costs with a
decimal comma as the gateway's own export:

```text
period;department;kind;object;step;client;calls;input_tokens;cached_input_tokens;output_tokens;cost_usd;estimated_cost_usd;estimated_calls
2026-11-12;Stadsbyggnad;assistant;Bygglov;chat-answer;Open WebUI pilot;409;1840500;612000;163600;1,8301;0,0105;3
```

`client` is empty for knowledge bases, a month period is `yyyy-MM`, and a deleted object shows as `<id> (deleted)`. A
row's department is the object's department when the call was made, so a moved object's earlier cost stays where it
was. The CSV names objects, not gateway keys: note which key each assistant and knowledge base runs as (its page shows
the key) before comparing with the gateway's export, which is per key.

Before a cost is spent, a processing change's *Publication* page shows an **Estimated cost** under its plan: the
embedding tokens the reprocessing sends, priced at the input price the model list mirrors for each knowledge base's
embedding model (per million tokens). Reading pages runs on-prem and adds nothing. When one of those models has no price
in the model list, the page says that the model's price is unknown instead of showing an amount. It is a forecast, never
counted in the figures above; the reprocessing's real cost lands in the knowledge base's *Cost* card as *Indexing*.

### The gateway's figures beside the platform's

When kalla-admin's gateway context names the Integration API (`integration_api_url`, the gateway's
`FORS_INTEGRATION_API_URL`) and its credential key has the scope `usage.read`, the Cost card of an object **with a
gateway key** reads that key's usage from the gateway's Integration API (`/integration/v1/usage?groupBy=step&keyId=…`)
for the same period:

- a **Gateway** column in the *By step* table: the gateway's cost for the key per `x-fors-step`;
- a line "The AI gateway counted … in … requests for the key." The requests include failed and cancelled ones, so
  compare Källa's calls with the gateway's successful requests, not with this figure;
- the note that the gateway's figures are the key's: if other assistants or knowledge bases share the key, their calls
  are in the gateway's column too (the note shows only when more than one assistant or knowledge base holds the key);
- the key's budgets (*Budgets in the AI gateway*) at the top of the assistant page and in the knowledge base's state
  card.

The gateway's rows are Europe/Stockholm days too, cached 5 minutes per key and period. A gateway row without a step
(another system using the key, or months older than the gateway's kept records, which have only monthly totals) is in
the line's total but in no step row. Källa never overwrites its own figures with the gateway's.

Without the read-back (the setting unset, the scope missing, the gateway refusing or rate-limiting), the card shows
**See the key's usage in the AI gateway** instead, a link to the gateway's usage page. The reason shows under
*Models*, in the *AI gateway* card's row *Cost and budgets from the AI gateway* (off, on, or
the last refusal with its time), and is logged:

```bash
dc logs --since 1h kalla-admin | grep "Integration API"
```

It logs, for example, "refused or failed (HTTP 403, scope_missing); no read-back this time".

A platform admin also sees it in `integration.lastError` of `GET /api/gateway/status`; the admin UI's *AI gateway* card
on *Models* shows it too.

### Why the totals differ

Compare the same key, the same day and Källa's gateway part plus its estimate. The differences, in the order they
usually matter:

1. **Calls Källa never sees answered.** kalla-api retries a `502`/`504` once, and a connection failure once; the gateway
   has already tried its fallbacks before it answers `502`/`504`. The failed attempts are requests in the gateway
   (usually at no cost, since no provider answered) and nothing in Källa; a fallback inside the gateway is one
   request there, with its fallback count. A non-streamed call that Källa gives up on (a condense or follow-up
   timeout) records nothing in Källa, but the gateway accounts for what it had used. A worker job attempt that
   fails is counted in `CollectionDailyUsage`, but a crash between the job queue's write and the usage write, or a lost
   lease, loses that attempt's usage: an undercount, never a double count. These make the gateway's figure the higher.
2. **Estimated calls.** An estimate uses the model list's prices, which may lag the gateway's, and Källa's own token
   counts. The CSV's `estimated_calls` and `estimated_cost_usd` say how much of a figure is estimated.
3. **Aborted streams and cancelled turns.** When a user leaves, or the idle (`Chat:StreamIdleTimeout`) or total
   (`Chat:MaxAnswerDuration`) timeout cuts an answer, the stream ends without usage or cost comment. Källa records the
   turn (the user's message, the partial answer, the day's `Cancelled` count in `AssistantDailyTotals`) and the answer
   call at its prompt estimate as input, no output, estimated. The gateway accounts the same request as
   `ClientCancelled` (499) with its own figures, so the two estimates differ and the gateway counts it as a request but
   not a successful one.
4. **Calls only the gateway counts.**
   - Query embeddings of Knowledge API callers without an assistant (integration keys, token callers, MCP). They run as
     the first searched knowledge base's key, so they show in that knowledge base's **Gateway** column under
     *Query embedding* with nothing beside them in Källa.
   - The admin's own calls outside the test panel: the retrieval test (on the knowledge base's key), and the embedding
     canary, embedding profile test and status checks (on kalla-admin's credential key).
   - The admin assistant's calls (steps `admin-assistant-1`, `admin-assistant-2`, …), on kalla-admin's credential key
     or the key assigned to it ([the admin assistant](admin-assistant.md#its-cost)). They belong to
     no assistant, so no Källa table counts them.
5. **The test panel.** Its calls run as the assistant's key and are counted under the client `admin-console`, so they
   show as *Test panel*, apart from real use. kalla-migrate creates that client (type `internal`, managed by the
   deployment) on every run; without it (kalla-migrate has not run) nothing is written and kalla-admin logs it:

   ```bash
   dc logs --since 24h kalla-admin | grep "Test panel usage"
   ```

   The line reads "Test panel usage of assistant <id> not written (<n> calls): no admin-console client row of kind
   internal" (*Test panel usage not written*, below).

6. **Days.** Källa's days are Europe/Stockholm days: a chat turn is dated when it starts, a worker call when it is
   answered. The gateway dates a usage record when the request ends. A turn that starts just before midnight can land
   on the next day in the gateway. Which day the gateway's views use (gateway v0.10.1):
   - the Integration API (the Cost card's **Gateway** column) and the Usage dashboard's day buckets: Europe/Stockholm;
   - the date range of the usage page, the request list and the gateway's CSV export: midnight in the browser's time
     zone, so read them on a computer set to Swedish time;
   - the usage summary grouped by *day*: grouped on the record's timestamp date, not on Stockholm days, so its day
     boundary can be an hour or two off. Don't use it to reconcile a day.
7. **Objects without a key.** Their calls run as the service's credential key (kalla-api's for chat, kalla-worker's for
   indexing, kalla-admin's for the test panel), so in the gateway they are part of that key's line together with every
   other object without a key. The Cost card has no **Gateway** column for them. The same holds for every object
   until the gateway's `features` contain `act-as-key` (*Gateway keys, budgets and the read-back*, below).
8. **Rounding.** The stream comment carries six decimals; sums over thousands of calls can differ in the fourth
   decimal.

An ingestion run's own cost (`Runs.CostUsd`) covers only the attempt that wrote each document, so it can be lower than
the knowledge base's `embed` row and the gateway's for the same day; reconcile with the daily row, not the run.

### Matching per step and per run

Every call carries `x-fors-step` (the step names above) and `x-fors-run-id`, which the gateway stores on its usage
record when its `features` contain `run-metadata`:

| Calls | `x-fors-run-id` |
|---|---|
| a chat turn's calls | the turn's message id: the answer's `chatcmpl-<id>` with the hyphens put back |
| an ingestion run's calls | the run's id (the address of its run page, `/runs/<id>`) |
| an evaluation run's calls | the evaluation run's id |
| set generation and preview | the job's id |
| an admin assistant question's calls | the question's turn id (and `x-fors-session` the conversation's id) |

- **Per step:** the Cost card's **Gateway** column is the gateway's sum per `x-fors-step` for the key and period; set it
  beside Källa's row of the same step.
- **Per run or turn:** in the gateway's usage page, filter the request list by the key and a time range around the run
  or turn, and open a request: its *Run* row shows the run id and step. At gateway v0.10.1 the request list has no
  filter or column for the run, so for a large run compare per step and day instead. The Integration API's `runId=`
  filter exists, but Källa's admin does not ask it.

### What a rising estimated share means

`rag.chat.cost` (USD) counts every chat call's cost by `step` and `source`: `gateway` or `estimate`. Normally almost all
of it is `gateway`; the estimate is the aborted streams. When the `estimate` share rises:

- by step `chat-answer` only, with more cancelled turns (`AssistantDailyTotals.Cancelled`): users leave or answers hit
  the idle or total timeout. Look at the model's speed in the gateway;
- on every step at once: the gateway stopped sending its cost. Check that the gateway is at a release with the stream
  cost and `x-fors-cost-usd`, and that nothing between kalla-api and the gateway strips the header;
- an estimated cost of 0 for calls that have tokens: the model has no prices in the model list (*Models*, filled by the
  model sync).

`rag.chat.tokens` counts the tokens by `direction` (`input`, `cached-input`, `output`) and `step`. For knowledge bases,
`rag.ingestion.cost` (USD) counts every worker call's cost by job `class` and `source` in the same way, and
`rag.embed.tokens` the input tokens of its embedding calls; every worker call has a gateway cost, so any `estimate`
there means the gateway stopped sending `x-fors-cost-usd`.

### A worked example

One day, 2026-11-12, of the department Stadsbyggnad: two assistants, *Bygglov* (key `bygg-chat`) and *Planfrågor* (key
`plan-chat`), and one sync of the knowledge base *Bygglov webb* (key `bygg-kb`). The operator downloads the Costs CSV
for that day, opens each object's Cost card, and in the gateway reads the usage per key for 2026-11-12 (Integration API
column or the usage page with the browser in Swedish time).

| Key | Källa (gateway part + estimate) | Gateway | Difference and why |
|---|---|---|---|
| `bygg-chat` | 1.9859 + 0.0105 = 1.9964 USD, 1,327 calls (3 estimated) | 2.0012 USD, 1,336 requests, 1,327 successful | +0.0026 the gateway's own figures for the 3 aborted answers (item 3); +0.0004 two follow-ups that timed out in kalla-api (item 1); +0.0018 a turn started at 23:59:58 on 11 November, whose calls the gateway dates the 12th (item 6). Requests: 4 retried `502`s, 3 cancelled answers, 2 cancelled follow-ups (items 1, 3) |
| `plan-chat` | 0.6120 + 0 = 0.6120 USD, 402 calls | 0.6330 USD, 407 successful | +0.0210 five test-panel calls not written; kalla-admin logged "Test panel usage of assistant … not written (5 calls)", there is no `admin-console` client row (item 5) |
| `bygg-kb` | `embed` 0.0820 + 0 USD, 530 calls | `embed` 0.0820 USD; *Query embedding* 0.0035 USD | `embed` agrees, the 530 calls include 12 documents' first attempts that failed and were retried (item 1; the run's own `Runs.CostUsd` is 0.0790). The 0.0035 are query embeddings of Knowledge API callers without an assistant and two retrieval tests (item 4) |

Every difference has a name, so the day is reconciled. A difference with no name, or one that grows from day to day on
the gateway part (not the estimate), is worth an issue: Källa may be missing a call it should count.

## Gateway keys, budgets and the read-back

Each service calls the gateway with its own **credential key** (the production setup's
[*Gateway credential keys*](production-setup.md#gateway-credential-keys)). When the gateway's `features` contain
`act-as-key`, the gateway lets a service call **as** another key of the integration: a call for an assistant or
knowledge base that has a gateway key of its own then carries the service's credential key and the object's key id
(`x-fors-on-behalf-of`), and the gateway charges it to that key's budget and limits. So two different keys can fail:

- **The object's key** belongs to a department. The gateway refuses it with `403 delegation_not_allowed`,
  `key_disabled`, `key_revoked` or `key_expired`, or with `402 budget_exceeded` when its own, its team's or its
  department's budget is used up. The department fixes it in the gateway; nothing is wrong with the deployment.
- **The service's credential key**: every gateway `401` is that key's own, whichever object the call was for. That is
  for the operators and the gateway admin.

kalla-admin's mirror of the gateway keys (`config."GatewayKeys"`) is refreshed every 5 minutes by the organisation sync,
or at once with *Fetch now* on the *Organisation* page; chat and the admin UI judge a key by it.

### When a key or budget fails

#### Security event 5011: no echo of the gateway key

- **Seen as:** security event 5011 `rag.gateway.delegation_missing` ("Gateway call … aborted: no echo of the gateway
  key …"); chat answers `502 upstream_error`; worker documents or evaluations fail with
  `gateway.delegation_not_applied`; `acted.outcome` of `GET /api/gateway/status` is `echo_missing`.
- **Meaning:** a gateway instance answered a call made as an object's key without echoing the key id. That is an
  **older gateway instance during the gateway's rolling update**: it ignores the header and would have charged the
  credential key, past the department's budget. Källa discards the answer before use (it fails closed) because
  `Gateway:RequireDelegationEcho` is `true`.
- **Fix:** nothing to change here: the events stop once every gateway instance runs the new release. If they go on,
  ask the gateway team (an instance left on an old version, or a proxy that drops the `x-fors-on-behalf-of` response
  header). **Keep `Gateway:RequireDelegationEcho` at `true`**; `false` lets such answers through, charged to the
  platform's owner team. Afterwards, run the failed documents or evaluations again (a new run of the source, or the
  evaluation).

#### Chat says the assistant is unavailable

- **Seen as:** chat users get "The assistant is unavailable: its gateway key is disabled." (`503
  assistant_unavailable`; also *has expired*, *has been revoked*, *the team or department of its gateway key is
  inactive*, *is not known to the platform*, *the gateway does not let this platform use its key*, *cannot be used
  now*); the test panel answers the same as `test_assistant_unavailable`; the assistant's page shows *Unavailable*
  with the reason.
- **Meaning:** the assistant's gateway key is disabled, revoked or expired, its owner is inactive, it is no longer
  assigned to the integration *Kalla* (`delegation_not_allowed`, or `missing` once the sync has dropped it), or it
  shares no residency with the service's credential key (*Unavailable*: "allows no residency in common"). Chat refuses
  from the mirror before any model call, and the gateway's own `403` gives the same answer.
- **Fix:** the department fixes it in the gateway: its key's managers re-enable the key, or a department admin chooses
  another active key of the department on the assistant and publishes. A revoked or expired key cannot come back. Then
  wait for the next sync or use *Fetch now*.

#### Chat answers `402 budget_exceeded`

- **Seen as:** chat users get `402 budget_exceeded` with the gateway's message (it names the key's, the team's or the
  department's budget); with the read-back, the assistant's page shows *Unavailable*: "The key's budget is used up"
  (or the team's, the department's).
- **Meaning:** a budget in the gateway is used up.
- **Fix:** the department raises the budget in the gateway, or waits for its next period. Budgets are never set in
  Källa.

#### Worker jobs wait with `gateway.budget_exhausted` or `gateway.key_unavailable`

- **Seen as:** jobs in `content."Jobs"` with `State` `queued`, `LastError` the reason and `AvailableAt` the next full
  hour; the knowledge base's page shows *Unavailable*.
- **Meaning:** the knowledge base's key is refused: `gateway.budget_exhausted` for a `402` (a budget used up),
  `gateway.key_unavailable` for a `403 delegation_not_allowed`, `key_disabled`, `key_revoked` or `key_expired`. Each
  try counts as an attempt; after the job's last attempt the document fails with the same reason.
- **Fix:** as the two cases above: the department fixes the key or the budget in the gateway, and the jobs continue
  at the next full hour. For documents that failed meanwhile, start a new run of the source. To see what waits:

  ```bash
  dc exec -T kalla-postgres psql -U postgres -d ragdb -c "SELECT \"Class\", \"LastError\", count(*),
    min(\"AvailableAt\") FROM content.\"Jobs\" WHERE \"State\" = 'queued' AND \"LastError\" LIKE 'gateway.%'
    GROUP BY 1, 2"
  ```

#### A gateway `401` in a service's log

- **Seen as:** a gateway `401` in any service's log, for any call, the read-back included.
- **Meaning:** the service's own credential key failed: wrong, expired, revoked, the rotation's grace period over, or
  the request came from an address outside the key's address list. Never the object's key, and never shown on an
  assistant or knowledge base.
- **Fix:** ask the gateway admin, then rotate as the production setup's *Gateway credential keys*, *Rotate one key*
  says ([secrets and certificates](secrets-and-certificates.md#gateway-credential-keys)).

#### Test panel usage not written

- **Seen as:** kalla-admin warns "Test panel usage of assistant … not written (… calls): no admin-console client row of
  kind internal".
- **Meaning:** the client registry has no `internal` client managed by the deployment (`admin-console`), so test-panel
  cost is not recorded (the panel still answers).
- **Fix:** kalla-migrate creates it on every run (the production setup's *6. The admin test panel's client*): check
  that `kalla-migrate` completed (`dc logs kalla-migrate`: "The admin test panel's client admin-console: …"), and run
  it again. Turns made before it are not recovered.

### The read-back's reasons

When the gateway names its Integration API (`integration_api_url`), kalla-admin reads the gateway's cost and budgets per
key from it (the production setup's *Cost and budget read-back*). *Models* shows it in the *AI gateway* card; the
status behind it (`GET /api/organisation/sync`, and `GET /api/gateway/status`) carries `integration`: `configured`,
and `lastError` with `reason`, `status` and `at` when the last read gave nothing. kalla-admin also logs "The gateway's
Integration API refused or failed (HTTP …, reason); no read-back this time". The *Cost* cards then show Källa's figures
only, and a used-up budget shows no badge (the gateway still refuses the calls).

| `configured` / `reason` | Meaning | Fix |
|---|---|---|
| `configured: false` | The gateway's context names no Integration API (`integration_api_url` null: the gateway's `FORS_INTEGRATION_API_URL` is unset, or the gateway is older than v0.10.2), or kalla-admin has not read its context yet | The gateway admin sets `FORS_INTEGRATION_API_URL` as the production setup says, if the read-back is wanted; kalla-admin picks it up within 5 minutes |
| `scope_missing` (403) | kalla-admin's credential key lacks the scope `usage.read` | The gateway admin adds `usage.read` to that key; the next read picks it up (only answers are cached), no restart needed |
| `rate_limited` (429) | More than the gateway's 60 reads a minute for the key (its `Admin:IntegrationRequestsPerMinute`) | Passes by itself; answers are cached 5 minutes per key. If it persists, ask the gateway team about the limit |
| `unauthorized` (401) | kalla-admin's credential key itself failed, as in *A gateway `401` in a service's log*; also when the Admin API sees the request from an address outside the key's address list | Check the key with the gateway admin, and that its address list holds the address the Admin API sees |
| `not_found` (404) | The key is not one of the integration *Kalla*'s keys | It was moved out of the integration in the gateway; the next organisation sync drops it from the mirror |
| `unavailable` (no status) | No answer: wrong URL, DNS, the host firewall (`llm` reaches the address only with `--allow llm=HOST:PORT` in a drop-in of `rag-firewall.service`, [network and ports](network-and-ports.md#34-operating-the-host-firewall)), a network firewall, a certificate kalla-admin does not trust, or a timeout | Check the gateway's `FORS_INTEGRATION_API_URL`, the firewall's `--allow` and `sudo systemctl start rag-firewall.service`, and `KALLA_TRUST_DIR` for the Admin API's CA |
| `failed` | Any other answer (a `5xx`, a `400`) | kalla-admin's log has the status; ask the gateway team |
