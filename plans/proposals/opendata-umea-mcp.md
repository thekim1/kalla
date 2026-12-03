# Umeå's open data (opendata.umea.se) through an MCP server

> **Status:** **proposal, not decided** (main session, 2026-12-03, at the user's request; researched by an agent and
> spot-checked by the main session: the catalogue's 334 datasets, the 1,000-call daily quota and the population data
> ending in 2022, by API calls; the design citations in `tools/design.md`). Nothing here binds. It recommends a
> read-only MCP server of Källa's own, `kalla-mcp-opendata`, used through the tool hub, and **not** the records in RAG.
> Choices for the user are listed in §4.
> **Scope:** whether opendata.umea.se suits an MCP server that lets a chatbot ask about any of its datasets, how such a
> server would fit Källa's tool hub (tools design §4, §5.4, §8), and whether Källa's RAG should hold any of it.

Marks: **[V]** checked by fetching the live page or API on 2026-12-03; **[D]** from vendor documentation, not tested;
**[A]** an assumption or a judgement.

## Summary


1. opendata.umea.se is an **Opendatasoft portal**. The vendor now trades as **Huwise**. It has **334 datasets**, and
   all of them are tabular records that the **Explore API v2.1** can query. That API has SQL-like filtering and
   aggregation (ODSQL), needs no key, and allows **1,000 anonymous calls a day** [V].
2. The data is numbers and records, not prose. Embedding the records in Källa's RAG would give answers that sound
   right but contain invented or partial numbers. **Don't put the records in RAG.**
3. **Recommendation: build one hosted MCP server, `kalla-mcp-opendata`, with four or five read-only tools.** The tools
   find datasets, describe a dataset, query or aggregate records, and get the latest value. The server does the
   arithmetic and returns exact numbers together with the query it ran and the dataset's own link.
4. The server finds datasets with **its own index of the catalogue** (334 entries, refreshed daily), not with the
   portal's weak full-text search. Optionally, the dataset descriptions can also go into Källa's RAG as a
   "what data exists" collection. Numbers come only from the live tool.
5. Before this works, Källa needs an **egress allowance** to opendata.umea.se, a cache and quota guard on the server
   (1,000 calls a day per IP), and a decision about how the lethal-trifecta check rates the tool. The vendor's own MCP
   server (Huwise MCP) exists, but it is a paid add-on run in the vendor's cloud and cannot sit on Källa's internal
   network, so it is rejected as the main path. Rough effort: about 2 to 3 developer-weeks.

---

## 1. The portal

### Platform [V]

- `https://opendata.umea.se/` redirects to `/pages/startsida/`. The HTML is the Opendatasoft front end (`ods-*`
  widgets, `ODS-API`). The footer links to huwise.com. Static assets are on
  `aws-ec2-eu-central-1-opendatasoft-staticfileset/opendataumea`, so the portal is hosted by the vendor in AWS
  eu-central-1 [V; that the data itself sits in the EU is an assumption, A].
- Response headers: `Server: openresty`, `access-control-allow-origin: *`, and
  `x-ratelimit-limit: 1000`, `x-ratelimit-remaining`, `x-ratelimit-reset: 2026-12-04 00:00:00+00:00`. So the limit is
  **1,000 calls a day per anonymous caller** and resets at midnight UTC [V]. The counter falls by one per call.
  Opendatasoft says the quotas are set per portal and are higher with an API key, but the keyed quota for this portal
  is not verified [D/A].
- The portal's settings show `"enable_explore_data_with_ai": false`, so the vendor's AI features are off here [V].
- The terms of use (`/terms/terms-and-conditions/`) say the data may be used under each dataset's licence, with no
  guarantee of updates, uninterrupted access or accuracy [V].

### APIs [V unless marked]

The OpenAPI document is at `https://opendata.umea.se/api/explore/v2.1/swagger.json`: title "Explore API", version
v2.1, GET only, JSON. Its paths [V]:

| Endpoint | Use |
|---|---|
| `/catalog/datasets` | catalogue search, with ODSQL `where`, `select`, `order_by`, `limit`, `offset`, `refine` |
| `/catalog/facets` | facet counts (theme, licence, publisher, keyword, features) |
| `/catalog/exports/{json,csv,rdf,ttl,dcat…}` | the whole catalogue in one call (the JSON is 5 MB with every field's schema) |
| `/catalog/datasets/{id}` | one dataset's metadata and field schema |
| `/catalog/datasets/{id}/records` | records, with ODSQL filter, aggregation, `group_by`, geo functions |
| `/catalog/datasets/{id}/facets` | distinct values of a field, with counts |
| `/catalog/datasets/{id}/exports/{format}` | the full dataset, with no row limit |
| `/catalog/datasets/{id}/attachments`, `/records/{record_id}` | attachments, one record |

- **Older APIs:** `/api/v2/catalog/datasets` (v2.0) and `/api/records/1.0/search/` (v1) still return 200 [V]. Use only
  v2.1.
- **Export formats** for a dataset, from `/catalog/datasets/badplatser/exports`: csv, json, jsonl, parquet, xlsx,
  geojson, shp, kml, gpx, fgb, ov2, rdfxml, jsonld, turtle, n3 [V].
- **Hard limits on `/records`:** `limit` at most 100. Asking for 101 gives `InvalidRESTParameterError … -1 <= limit <=
  100`. `offset + limit` at most 10,000. Asking for offset 10000 gives `… <= 10000 is expected` [V]. The exports
  endpoint has no row limit, according to the swagger description [D].
- **Authentication:** none is needed for reading. Every call in this paper was anonymous [V].

Example calls made for this paper, with the answers shortened:

```
GET /api/explore/v2.1/catalog/datasets?limit=2
→ {"total_count": 334, "results":[{"fields":[{"name":"konstnar","label_sv":"Konstnär","label_en":"Artist",
   "type":"text","description_sv":"Konstverkets upphovsman",…}

GET /catalog/datasets/befolkning-nyckelkodsomrade-2-siffrigt/records?limit=3
→ {"total_count":3080,"results":[{"ar":"2009","delomrade":"Berghem","alder":"75+ år","value":288},…]}

GET …/befolkning-nyckelkodsomrade-2-siffrigt/records?select=ar,sum(value) as antal&group_by=ar&order_by=ar desc&limit=3
→ [{"ar":"2022-01-01T00:00:00+00:00","antal":132235},{"ar":"2021-…","antal":130997},{"ar":"2020-…","antal":130224}]

GET …/luftkvalitetsmaetningar-vaestra-esplanaden-fr-o-m-2025/records?order_by=period desc&limit=2
→ {"total_count":15636,"results":[{"period":"2026-12-03T16:00:00+00:00","no2_ug":11.44,"pm10":0.0,"temp":0.0,…},…]}

GET …/badplatser/records?where=within_distance(geo_point_2d, geom'POINT(20.26 63.825)', 3km)&select=namn
→ {"total_count":1,"results":[{"namn":"Bölesholmarna bad",…}]}

GET /catalog/datasets?where=search("befolkning")&select=dataset_id   → total_count 40 (includes "markmodell", "bygglov-beslut")
GET /catalog/datasets?where="cykel"&select=dataset_id                → 2 (vandringsleder, gop_cyckelvag)
```

### Content [V, from `/catalog/exports/json` and `/catalog/facets`]

- **334 datasets.** None is federated from another portal.
- **Publishers:**
  - **Umeå Energi:** 205 datasets. Almost all are "Energiförbrukning i Geografiska området NNNNNN (…)", one per
    key-code area, with the same schema in each: `forbrukningstyp, nyckelkod, varde, enhet, period, tidpunkt,
    detaljniva`.
  - **Umeå kommun:** 122.
  - **Vakin:** 6.
- **Themes:**

  | Theme | Datasets |
  |---|---|
  | Energi | 205 |
  | Befolkning och samhälle | 38 |
  | Miljö | 34 |
  | Myndighet och offentlig sektor | 19 |
  | Vetenskap och teknik | 17 |
  | Utbildning, kultur och sport | 16 |
  | Ekonomi och finans | 14 |
  | Regioner och städer | 13 |
  | Transport | 12 |
  | Others | small numbers |

- **Licences:**
  - CC0: 120 datasets.
  - CC BY-NC 4.0: 2.
  - CC BY-NC-ND 4.0: 2.
  - CC BY 4.0: 1.
  - CC BY 3.0: 1.
  - **No licence set:** 208, which is nearly all of Umeå Energi's datasets and 5 of the municipality's. Answers that
    draw on those datasets cannot state a licence.
- **Kinds:**
  - **All are tabular records.** Each has a typed field schema (text, int, double, date, datetime, geo_point_2d,
    geo_shape) with Swedish names, and Swedish and English labels and descriptions.
  - **Feature flags:** `timeserie` 274, `geo` 45, `custom_view` 211, `image` 1.
  - **Geo data:** about 45 datasets, such as bathing places, playgrounds, trees (31,658), cycle paths, zoning plans,
    districts (`stadsdelar-i-umea`, `stadsdelsomraden-i-umea`), key-code areas and protected areas.
  - **Time series:** energy use, hourly air quality, Microsoft 365 usage statistics, airport statistics, labour market
    (BAS), the Kolada mirror.
  - **Plain lists:** supplier invoices for 2017 to 2026, about 300,000 to 384,000 rows a year, of 5.35 million records
    in total. The rest are mostly small (10 to 3,000 rows).
  - **Documents:** none to speak of. There are no attachments. "Ortofoto" and "Kartor" hold rows of links to TIF files.
- **Freshness** (`data_processed`):
  - **Umeå kommun:** 55 of 122 were processed in the last 30 days, 10 in the last year, and 57 are older (some date
    from 2019 or 2020).
  - **Umeå Energi:** 116 of 205 are older than a year.
  - **Update frequency:** only 23 datasets declare one, for example HOURLY for air quality and MONTHLY for invoices
    2026 and charging points.
  - **Air quality:** the latest row is today at 16:00 UTC, so it is genuinely live.
  - **Processing date is not data date.** "Befolkning Nyckelkodsområde" was processed in 2024-01, but its latest year
    is **2022**. A filter on 2023 returns `total_count: 0`.

### Data-quality traps a tool must handle [V]

- **Empty datasets:** 2 have 0 records (Kolada mirrors). An empty result must read as "no data", never as zero.
- **Zeros that may mean missing:** 2,742 of 15,636 air-quality hours have `pm10 = 0`, and the latest rows show
  `temp = 0.0, hum = 0.0, pres = 0.0`. These are probably missing readings stored as 0 [A, but the zeros are V].
  Averages over these columns would be wrong.
- **Aggregate quirk:** an aggregate with no `group_by` repeats the same aggregate row up to `limit` times.
  `select=count(*)` on `badplatser` returned ten rows of `{"n":33}`. A query must pass `limit=1`, or the server must
  de-duplicate.
- **Date field quirk:** a `date` field (`ar`) shows as `"2009"` in records but as `2022-01-01T00:00:00+00:00` when
  grouped. `where=year(ar)=2023` and `where=ar=date'2023'` both silently returned 0 rows. Group-by aliases also fail
  ("Unknown field: y", and "Alias declared several times"). ODSQL is easy to get subtly wrong, and errors come back as
  400 responses with ODSQL messages.
- **Weak catalogue search:** `search("befolkning")` matched 40 of 334 datasets, many of them unrelated (it seems to
  match theme text). A plain keyword `"cykel"` found only 2 datasets.
- **Third-party and personal-looking text:** "Resultat stadsdelsdialog 2019" holds citizens' free-text comments with
  age group, gender and coordinates. The invoice datasets name suppliers. This matters for Källa's
  `ContainsThirdPartyText` flag (section 2.4).
- **Many near-identical datasets:** the 205 energy datasets differ only in the area code. The same goes for invoices
  split by year and the "Exempel …" test datasets. Discovery has to group them.

### Existing MCP servers and connectors

- **Vendor:** the Huwise (formerly Opendatasoft) MCP server at `https://mcp.huwise.com/mcp`. Its user guide is
  https://userguide.huwise.com/en/articles/5071874; the old opendatasoft.com URL redirects there [D].
  - **Tools:** `analyze_catalog` (ODSQL over the catalogue), `search_assets` (semantic search), `get_asset`,
    `search_asset_records` [D].
  - **Authentication:** an `X-Domain` header (the portal) and an `X-Apikey` header [D].
  - **Availability:** "not automatically included" in plans; you have to contact support [D].
  - It is a vendor-hosted SaaS endpoint. A plain GET to it returned HTTP 405 [V], so it is live.
  - Källa's hub only calls **hosted servers on its internal `mcp` network**, so it could not call this endpoint
    without a design change [V, plans/tools/design.md §8.3 and table line 418].
- **Community:** third-party servers exist; their code was not checked [D/A]:
  - "opendatasoft-mcp-server" by Mark Friese on mcp.so (Python, wraps Explore v2.1).
  - `odmcp` on PyPI.
  - bacoco's opendata-mcp.
  - The Pipeworx gateway (claims 3,000+ ODS portals).

  None of them is a good fit as is: they are not .NET, not in Källa's template, are of unknown provenance, and are not
  pinned. They are useful as references for tool shapes.
- **Other connectors:** the portal publishes DCAT (`/catalog/exports/dcat…`) [V]. That is presumably how Sveriges
  dataportal harvests it [A].

## 2. MCP server design: `kalla-mcp-opendata`

**Fit.** It is a good fit. The API is public, GET-only, typed, and has aggregation built in, so a read-only wrapper is
natural. The hard part is not the HTTP calls. It is making a model ask the right question of the right dataset and
never invent a number.

### 2.1 Tools (all `ReadOnly = true, Destructive = false, Idempotent = true`)

**1. `search_datasets(query: string, theme?: enum(12 themes), publisher?: enum, limit?: 1..10 = 5)`**

- Searches a **local index** of the catalogue: titles, descriptions, keywords and field labels in Swedish and English,
  with HTML stripped. It uses BM25 plus Swedish decompounding, or embeddings through Fors (section 2.3).
- Returns for each hit:
  - `dataset_id`, title, a one-line description, publisher, theme;
  - `records_count`, `data_processed`, and the **data period** (min and max of the time field, computed at indexing);
  - the licence, or "ingen licens angiven" when none is set;
  - the portal URL `https://opendata.umea.se/explore/dataset/{id}/`.
- **Collapses families:** the 205 "Energiförbrukning i … NNNNNN" datasets show as one hit with an `area` argument.
  Invoices show as one hit per year range.

**2. `describe_dataset(dataset_id: string)`**

- Returns the field list (name, type, Swedish label, unit when known) and the first 3 sample rows.
- For each text field with up to about 50 distinct values, it lists them, from `/facets`.
- For each numeric or date field, it gives min and max.
- It also gives the licence, update frequency, data period and URL.
- This is the schema-discovery step. The model must call it before `query_records` (stated in the tool description,
  and enforced in a skill).

**3. `query_records(dataset_id, filters?: [{field, op: enum(eq,ne,lt,lte,gt,gte,in,contains,between), value}], group_by?: [field], aggregate?: [{fn: enum(count,sum,avg,min,max), field?}], period?: {from?: date, to?: date}, order_by?: {field, dir: enum}, limit?: 1..50 = 20)`**

- **Structured arguments, not raw ODSQL.** The server:
  - checks each field name against the cached schema;
  - writes the ODSQL itself, with the date handling done correctly (`date'YYYY-MM-DD'` ranges, not `year()`);
  - quotes the values;
  - adds `limit=1` for aggregates without `group_by`.
- **Returns:**
  - the rows as a compact table;
  - `total_count` and `truncated: true/false`;
  - the **exact ODSQL request URL** it ran, so a person can check it;
  - the dataset URL, licence and data period.
- **Empty results** return `no_rows: true` with the dataset's real data period ("data finns 2009–2022"). The model
  then cannot report 0.

**4. `get_latest(dataset_id, fields?: [field], group_by?: field)`**

- Orders by the dataset's main time field, descending, and returns the newest row (or the newest row per group).
- It names the timestamp and warns if the newest data is older than the declared update frequency allows.

**5. Optional: `find_area(name_or_point)`**

- Maps "Ålidhem", "Teg" or a coordinate to a key-code area, a district or a district area, using the cached geo
  datasets (`stadsdelar-i-umea`, `stadsdelsomraden-i-umea`, `geografiska-omraden`, `nyckelkodsomraden_2siffer`).
- "Per district" questions need this, because the statistics use key codes and the user uses names.
- Geometries never go back to the model. The tool returns names, codes and centroids only.

**Left out:** raw ODSQL passthrough, full exports, geometry output and free URL arguments.

### 2.2 Limits

- **Result size:** at most 50 rows and 100 groups per call, and comfortably below the hub's 16,000-character cap
  (`Tools:MaxResultChars`, design §4.8 and line 542). The server keeps each result to about 12,000 characters and says
  `truncated` itself, so the hub's blunt cut never applies.
- **Large datasets:** questions about the invoices (380,000 rows) work through aggregates. Listing rows works only for
  narrow filters (the API stops at 10,000 by offset anyway).
- **Quota:** the server tracks `x-ratelimit-remaining`.
  - It refuses with a clear "kvoten slut" message below a reserve, instead of failing mid-loop.
  - It asks Umeå kommun, which owns the portal, for an **API key with a raised quota** [A: the quota is configurable].
- **Per call:** 10-second timeout, one retry on 5xx, no retry on 4xx. The hub's own rate limits and circuit breaker
  stay on top.

### 2.3 How the numbers stay exact

- **The server does all arithmetic.** It runs ODSQL aggregates on the portal. The model only quotes the numbers.
- **Every number travels with its provenance:** dataset, filter, data period and request URL. The skill's instructions
  require the answer to state the source dataset and period.
- **Known missing-value encodings are flagged per dataset**, from a small server-side table. Example: the air
  quality's `pm10`, `temp`, `hum` and `pres` equal to 0. Aggregates over those fields exclude the zeros, and the
  result says so.
- **Test questions:** the skill gate's test questions cover the empty-year case (population 2023 → "data finns till
  2022"), one aggregate per district, and one "latest value".
- **Citations:** Källa does not cite tool results ("Tool results are not citable", design §6.8). The source link must
  be in the answer text, which the skill tells the model to include. A source event for tool results would be a
  separate Källa change [A].

### 2.4 Fit with Källa's tool hub

- **Template and hosting:** start from `dotnet new kalla-mcp-server` (Streamable HTTP `/mcp`, JWT with
  `Tools.Invoke`, golden `tools/list` tests, read-only test). It runs as a container in `deploy/compose.mcp.yaml` on
  the `mcp` network.
- **Approval:** the two-person approval, department grants and definition-hash pinning work unchanged.
  - Keep tool descriptions under 1,024 characters and free of instruction-like wording (design §4.5 heuristics).
  - **Don't put the dataset list into enums.** The catalogue changes, the definition hash would drift, and the tools
    would switch off.
- **Egress (a deployment change):** add an `mcp-opendata-egress` network with a `DOCKER-USER` rule that allows only
  opendata.umea.se on 443 (design §8.3, the `llm` pattern). Today a hosted server reaches only its sign-in provider and
  telemetry.
  - Open question: the portal sits behind a vendor CDN or AWS, so its IP addresses may change. A rule based only on IP
    may need a small forward proxy with a host allowlist [A].
  - This needs its own deployment variable with a default, under the rules for deployment values across releases.
- **Caching:** Källa's hub caches no results (design §4.10), because a cache shared across users would be a channel
  between users. **The server can cache**: the data is public and the same for every caller.
  - Catalogue and schemas: refreshed daily, about 5 MB.
  - Facet values and geo lookups: 24 hours.
  - Record queries: keyed by the generated ODSQL, for 15 minutes, or shorter when the dataset is HOURLY.
  - This is what keeps the server within 1,000 calls a day.
- **Lethal-trifecta check (design §5.4): the real constraint.** `search_datasets` takes free text, and the server
  reaches an outside host.
  - **If the tool declares `OpenWorldHint ≠ false`**, legs (b) and (c) are both true. Any assistant at level
    `internal` or above (leg a) that links it would then be **refused**.
  - **Option 1:** link the tool only to public-level assistants, such as a citizen open-data assistant. Simplest.
  - **Option 2:** declare `OpenWorld = false`, arguing that the server reaches one fixed public endpoint chosen by
    Källa. The platform admin then judges `ContainsThirdPartyText`. It is really true here: citizens' comments in
    stadsdelsdialog, supplier names. Keep it true, or exclude those datasets from the server.
  - **Note on free text:** free text in `search_datasets` stays inside the server, because its index is local. In
    `query_records`, the value strings do leave for the vendor's logs. That is the remaining exfiltration path to
    weigh in Option 2.
- **Residency:** the data is public. The chat model still runs through Fors under the assistant's residency ceiling.
  Embeddings for the catalogue index, if used, also go through Fors, and the descriptions are public, so the Eu or
  OnPrem ceiling is easy to meet.

### 2.5 Effort (rough) [A]

| Work | Effort |
|---|---|
| Server from the template, with ODSQL builder, schema cache and quota guard | 5–7 days |
| Local catalogue index and family grouping | 2–3 days |
| `find_area` and geo lookup | 2 days |
| Contract and golden tests, recorded API fixtures, skill with test questions | 3 days |
| Deploy: egress network, Entra/Keycloak registration, upgrade-guide entry | 2 days |

**Total: about 2.5 to 3.5 developer-weeks.** A minimal version with `search_datasets`, `describe_dataset` and
`query_records`, without geo, takes about 1.5 weeks.

## 3. RAG, tool, or both

| Option | Verdict | Why |
|---|---|---|
| **A. Records in RAG** (crawl the portal or the exports, chunk the rows, embed them) | **Rejected** | Passages give samples, not totals. "How many per district" needs a sum over thousands of rows, and top-k retrieval returns about 10 chunks. The model would add up what it sees, or invent the rest. 5.35 million records, mostly numbers, are a poor fit for embeddings. Freshness is lost too: the hourly air data would be as old as the last crawl. Källa has no tabular handling [given]. |
| **B. Raw ODSQL passthrough tool** (one `odsql_query(dataset, where, select, group_by)`) | Rejected | The quirks above (dates, aliases, repeated aggregate rows) make the model's ODSQL fail silently, for example 0 rows for 2023. It is also the most free text, which makes the trifecta check worse. |
| **C. Vendor's Huwise MCP** | Rejected as the main path; worth asking about | It is a paid add-on and SaaS outside the `mcp` network, which Källa's hub does not call. It needs an API key, and its tool definitions are under the vendor's control, so the hash would drift with vendor releases. Its semantic `search_assets` is attractive. If Umeå's plan already includes it, use it as a benchmark. |
| **D. Own structured MCP server, with local catalogue index** | **Recommended** | It gives exact numbers, live freshness, controlled limits, Swedish handling of fields and areas, and fits the template and approval flow. |
| **E. D plus a RAG collection of dataset descriptions** | Recommended **only if** a mixed assistant needs it | One document per dataset (or per family): title, description, field labels, data period, licence, URL. About 130 documents after grouping. A general assistant could then discover datasets through the existing `search_knowledge` and citations, and call the tool for numbers. But D's `search_datasets` already covers discovery, so E adds a second copy that can go stale. Do it only when a non-open-data assistant needs to know that open data exists. |

**Recommendation:** go with **D**, a dedicated read-only MCP server, used through a skill ("Öppna data Umeå") whose
instructions require this sequence: search, then describe, then query, then cite the dataset and period.

**What belongs in Källa's RAG:**

- At most the **metadata** (option E).
- Optionally the portal's few editorial pages (`/pages/omportalen/`) through the existing crawler, as a normal web
  source.
- **Never the records.**

## 4. Risks and open questions

1. **Quota:** 1,000 calls a day per IP. Do Källa's servers share an outbound IP with other services that use the
   portal? Ask the portal team, who are in the same municipality, for an API key and its quota.
2. **Trifecta rating:** settle Option 1 or Option 2 (section 2.4) with the platform owners before building. It decides
   who can use the tool.
3. **Egress by host name:** opendata.umea.se is behind the vendor's infrastructure. Check whether its addresses are
   stable enough for an IP rule.
4. **Datasets without a licence:** 208 have none, mostly Umeå Energi's. Should the server include them, and what should
   an answer say?
5. **Sensitive-looking data:** the citizen comments (stadsdelsdialog 2019) and the invoices are public but invite
   misuse, for example "which companies did department X pay". Decide per dataset whether to exclude any.
6. **Quality of the data itself:** zeros as missing values, stale datasets that look current, "Exempel"/test
   datasets. An exclusion and annotation table on the server mitigates this, but it needs an owner.
7. **No citations for tool results** in Källa today. The provenance lives in the answer text only.
8. **Vendor API changes:** v2.1 is current. v1 and v2.0 still answer, and the headers expose
   `ODS-Explore-API-Deprecation`. Contract tests against recorded responses, plus a weekly live smoke check, catch
   breakage.
9. **Not verified:** the keyed quota, whether the Huwise MCP is in Umeå's plan, the code of the community servers, and
   whether the data is stored in the EU.

### Sources

- Portal and API (all fetched 2026-12-03):
  - https://opendata.umea.se/
  - https://opendata.umea.se/api/explore/v2.1/swagger.json
  - https://opendata.umea.se/api/explore/v2.1/catalog/datasets
  - https://opendata.umea.se/api/explore/v2.1/catalog/facets?facet=license
  - https://opendata.umea.se/api/explore/v2.1/catalog/exports/json
  - https://opendata.umea.se/terms/terms-and-conditions/
- Huwise MCP:
  - https://userguide.huwise.com/en/articles/5071874 (redirected from userguide.opendatasoft.com)
  - https://mcp.huwise.com/mcp
- Community servers:
  - https://mcp.so/server/opendatasoft-mcp-server/Mark-Friese
  - https://pypi.org/project/odmcp
  - https://lobehub.com/pl/mcp/bacoco-bacos-mcp
- Källa: `plans/tools/design.md` §4.8, §4.10, §5.4, §6.8, §8.3; `plans/proposals/mcp-use-cases.md`.
