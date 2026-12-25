# A tool for the holiday calendar (*Händer på lovet*)

> **Status:** the direction is the user's (2026-12-22, #1655): Källa handles these events, through a tool. The choices
> below are the design session's defaults; what the first item needs binds through [`../tools/design.md`](../tools/design.md)
> §8.6. The user has answered the questions at the end; the name of the system owner is still to come (K-58).
> **Items:** K-54 to K-58 ([`../work/items/`](../work/items/README.md)).

The question: how can an assistant answer *Vad händer idag?* or *Finns det något gratis för barn på lördag?* from
<https://www.skola.umea.se/skolor/ung-i-umea-kommun/sidor/hander-pa-lovet.html>?

**In short:** a second hosted tool server, `kalla-mcp-evenemang`, with one read-only tool, `search_events`. It fetches the
page once an hour, reads the JSON embedded in it, keeps the last good copy in memory and filters it by date, category,
price and words. It is off until an operator turns on its own Compose profile.

Marks: **[V]** seen in the captured page or in a response on 2026-12-22; **[C]** read in this repository's code or
designs; **[A]** an assumption.

## 1. The data source

### What was found

- **The page** holds all its data in a script: `angular.module("SchoolBreakListing").value("config",
  angular.fromJson({…}))`. The page is 174 kB, the JSON about 140 kB [V]. The page's script only filters that list in the
  browser; it calls no API [V]. So the municipality's web server puts the data in the page.
- **The events** come from *Allt om Västerbotten* (alltomvasterbotten.se). **Umeå kommun owns and runs that site**: its
  footer says "Allt om Västerbotten ägs av Umeå kommun", and its terms say it is "driftas av Umeå kommun" [V]. Organisers
  write the events; every event is approved by hand before it is published, and an edited one again [V, the help page].
- **There is no public feed for events.** `/wp-json/` lists only WordPress' own namespaces, with no route for events
  [V]. No page links to RSS or iCalendar [V]. An event page has no JSON-LD [V]. The start page's search (763 events) is
  HTML [V].
- **Terms for reuse:** none are stated. The terms are for organisers, who answer for the rights to their texts and
  images [V]. Both sites are the municipality's own, so this is a question inside the municipality, not a licence to buy.
- **robots.txt** allows the page [V]. The page has the meta tag `noindex, nofollow` [V], which is for search engines. It
  matters for a website source (§7), not for the tool.
- **The JSON looks like the output of a WordPress endpoint** (`image_thumb` as address, width and height), so an internal
  endpoint probably exists [A]. Only the web team can say; it is not to be guessed.

### What the data looks like [V]

| Fact | Consequence |
|---|---|
| 141 rows, 2026-12-22 to 2027-01-10, all in Umeå, all in the category *Skollov* | The tool answers about **holiday activities**, not everything that happens in Umeå. It must say so |
| 32 names, but **34** pairs of name and text | Group by name **and** text. One name has two texts: skating with a stick allowed, and not allowed |
| `from`, `to`: `2026-12-22 09:00:00`, local time; a separate `timeZone` of `+01:00` | Read as Europe/Stockholm. The offset is ignored: it would be wrong in summer |
| Each row has its own address, always `http://alltomvasterbotten.se/evenemang/…` | Written as `https`, which the site serves. Other hosts are dropped |
| `isFree` true or false; no price | Never state a price |
| No age field; ages stand in some texts ("årskurs 6–9", "3–6 år") | No age argument. The texts go to the model |
| No field for the place or the organiser; coordinates only | Often in the name or text. Else the event's page has it |
| Texts up to 427 characters, names up to 50 | Caps of 500 and 120 lose nothing today |
| No e-mail address, phone number or web address in the texts; one Instagram name | Later texts may have them: they are masked (§5) |
| Seven categories to filter on, *Skollov* not among them | They become the argument's closed list |
| No event runs over midnight today | The rule handles it anyway |

### Options

| | Source | For | Against |
|---|---|---|---|
| **A** (recommended now) | The JSON in the skola.umea.se page | Exists, complete, one request for everything, typed fields | No contract: a redesign breaks it. Holiday events only |
| B | An official feed or endpoint, agreed with the web team | A contract; perhaps all 763 events | Not known to exist. Needs people |
| C | The event pages on alltomvasterbotten.se | Organiser and longer text | 141 requests for each refresh, HTML with no JSON-LD |
| D | The search on alltomvasterbotten.se's start page | All categories and municipalities | HTML to scrape, several pages; more fragile than A |

**A now, and ask for B.** The reader is behind one interface, so B replaces one class. *Can be decided later.*

## 2. Where it belongs

What exists [C]: a hosted server sits on the internal network `mcp`, and only the tool hub in kalla-api and kalla-admin
calls it. Its other network, `mcp-kommun-egress`, reaches the sign-in provider and the OTLP endpoint; the host firewall
holds it to those only with `--hardened`. Each tool needs two people's approval, is pinned by its definition's hash, and
is granted per department. The levels and `ContainsThirdPartyText` are set **per server**.

| | Option | Effort | Security | Freshness and failure |
|---|---|---|---|---|
| **A** (recommended) | **A server of its own**, `kalla-mcp-evenemang` | About one more item than B: image, certificate, network, sign-in client, Kubernetes component, docs, all copied from `kalla-mcp-kommun` | Third-party text and the way out are in one container with no other tools. `ContainsThirdPartyText` starts as true at registration, which is right. Off until its profile is on | Its own copy; a fault stops only this tool |
| B (runner-up) | A tool in `kalla-mcp-kommun` | Least | The whole server must be marked as carrying third-party text, the fee calculator too, and an existing registration (false) must be changed by hand: if someone forgets, organisers' text is labelled the municipality's. The container that will hold the address and contact tools gets a way out | A fault in the reader sits beside the other tools |
| C | The worker fetches into Postgres, a built-in tool reads | Most: job, table, migration, settings page, built-in tool | Uses the worker's guarded fetcher. But built-in tools pass without approval or grant, so it needs a new switch per assistant | Survives a restart |
| D | A website source only, no tool | None | – | Cannot answer by date: near-duplicate texts, dates without a year (#1655) |

**A**, because the trust label and the way out are per server. The cost over B is one item of known work and at most
384 MB of memory on the host. *Blocks the first item; settled here, in tools design §8.6.*

**Is the worker's fetcher reusable?** No. `EgressGuard` and `HttpFetcher` are internal to `Kalla.Worker.Connectors`, which
needs Postgres and the worker's core [C]. They also solve another problem: addresses that users type and pages that link
anywhere. Here there is **one address, from the deployment's configuration**. No argument reaches it, and a call never
starts a fetch. A small client without redirects is enough. It does not refuse private addresses, since the
municipality's own DNS may answer with one [A]; TLS checks the host's name.

## 3. The tool

`search_events` (for the model `evenemang_search_events` when the server's prefix is `evenemang`). Read-only, idempotent,
`OpenWorld = false`: it searches a copy the server already has.

**Description:** "Söker bland lovaktiviteterna i Umeå kommuns lovkalender: datum, veckodag, tid, kategori, om det är
gratis och länk. Använd när någon frågar vad som händer under ett skollov, till exempel idag, på lördag eller i helgen.
Kalendern gäller bara lovaktiviteter, inte alla evenemang i Umeå. Åldrar står i texten, inte i ett eget fält."

| Input | Type | Description for the model |
|---|---|---|
| `period` | `idag`, `imorgon`, `måndag` … `söndag`, `helgen`, `sju_dagar`, `alla` | "Vilka dagar som ska sökas. En veckodag är nästa sådan dag, idag inräknad. helgen är lördag och söndag denna vecka. alla är hela kalendern. Utelämna när from eller to anges; utan datum gäller sju_dagar." |
| `from`, `to` | `date` | "Första dagen, ÅÅÅÅ-MM-DD." and "Sista dagen, ÅÅÅÅ-MM-DD. Utelämna för en enda dag." |
| `category` | `Familj`, `Kultur & nöje`, `Musik`, `Sport & fritid`, `Teater`, `Utställningar`, `Övrigt` | "Bara aktiviteter i kategorin. Utelämna för alla." |
| `only_free` | boolean | "Sant för att bara få aktiviteter som är gratis." |
| `query` | string, 2–100 characters | "Ett eller två ord som ska finnas i namnet eller texten, till exempel skridskor. Utelämna ålder, dag och pris." |
| `limit` | 1–15, default 8 | "Högst så många aktiviteter." |

**The rules**

- **The server does the calendar**, so the model does no date arithmetic and `current_date` is not needed. *Helgen* on a
  Sunday is that Sunday. `from` alone is one day, and so is `to` alone. `period` together with `from` or `to`, or `to`
  before `from`, is an error with a short text.
- A row matches when its days overlap the range and it has not ended. At 15:30 the morning's events are gone from
  *idag*.
- `query`: lower case, Swedish letters kept, split into words. Every word must begin a word in the name, the text or a
  category. There is no stemming; a miss is handled by the answer for `no_match`.
- **Grouping:** rows with the same name, text, categories and `isFree` are one event with its occurrences in the range,
  in order. At most 14 occurrences, then `more_occurrences`. Its link is that of the first shown occurrence that has one. Events are in order
  of first occurrence, then name.
- **Size:** at most 12,000 characters, below the hub's cut at 16,000: the last events are left out and `more` is true.
  The text is written without escaping å, ä and ö. `ToolResults.Structured` escapes them today, at six characters each
  [C], so the server writes its own text block.

**Output** (structured, with the same JSON as text):

```json
{ "status": "ok",
  "now": { "date": "2026-12-22", "weekday": "tisdag", "time": "08:00" },
  "period": { "from": "2026-12-26", "to": "2026-12-26" },
  "total": 4, "shown": 4, "more": false,
  "events": [ { "title": "Prova på badminton", "text": "Kom och spela …",
      "categories": ["Familj", "Sport & fritid", "Övrigt"], "free": true,
      "occurrences": [ { "date": "2026-12-26", "weekday": "lördag", "start": "12:00", "end": "14:00" } ],
      "more_occurrences": 0, "url": "https://alltomvasterbotten.se/evenemang/…" } ],
  "other_titles": [],
  "calendar": { "scope": "Lovaktiviteter i Umeå kommun", "first_day": "2026-12-22", "last_day": "2027-01-10",
      "fetched_at": "2026-12-22T07:40:00+01:00", "stale": false,
      "source": { "title": "Händer på lovet", "url": "https://www.skola.umea.se/…/hander-pa-lovet.html" } },
  "note": "Vissa aktiviteter kräver anmälan; det står på aktivitetens sida." }
```

An occurrence that ends on another day also has `end_date`. One whose row has the same `from` and `to` has no known end: it
stays until its day is over, and `end` is left out.

| `status` | When | `note` |
|---|---|---|
| `ok` | At least one event | The sign-up line above |
| `no_match` | None in a range the calendar covers | "Inget i kalendern passar sökningen." `other_titles` has up to 10 names in the range without `query`, `category` and `only_free`. When only ended activities matched *idag*: "Dagens aktiviteter är slut." or, when others remain, "De av dagens aktiviteter som passar sökningen är slut." |
| `outside_data` | The whole range is after the last day or before today | "Kalendern sträcker sig till 10 januari 2027. Inget är publicerat för de dagarna ännu." or "Dagarna har passerat." |
| `empty` | The calendar was read and has no coming events | "Det finns inga kommande lovaktiviteter i kalendern just nu." |

- **Older than 6 hours:** the answer stays, `stale` is true, and the note begins "Kalendern hämtades senast 22 december
  kl. 07:40 och kan ha ändrats."
- **Never fetched, or older than 72 hours:** an error result, "Lovkalendern kan inte läsas just nu. Hänvisa till sidan
  Händer på lovet på skola.umea.se." Old times are worse than none.

*The contract blocks the first item; settled here. Adding a category or an argument later is a planned change.*

## 4. The fetch

| Point | Choice | When |
|---|---|---|
| Interval | At start, then every 60 minutes with up to 5 minutes' jitter; configurable, never under 15 | later |
| After a failure | Again after 5, 15 and 30 minutes, then hourly. A `Retry-After` is kept, up to 6 hours | later |
| Limits | 20 s in all, 2 MiB after decompression, `text/html` only, no redirects, no cookies | later |
| Identity | `KallaBot/1.0`, the crawler's default name. One GET of one page: about 24 a day | later |
| Conditional requests | None: the page sends no `ETag` or `Last-Modified` [V] | – |
| Where the last good copy is | In memory. A restart fetches again; if the site is down just then, the tool says that it cannot read the calendar. A volume or Postgres would outlive restarts at the price of state in a stateless server | later |

**Validation, all or nothing.** Find the marker once, read one JSON value after it, and check: `categories` is not empty;
`events` is a list; at least 95 % of the rows have a name, a readable `from` and `to` with `from` ≤ `to`, `isFree` and an
address on an allowed host. Bad rows under 5 % are left out and counted; a row whose only fault is its address's host counts, but is kept
without its link. Otherwise the copy is refused and the old one
stays. A list that goes from coming events to none is taken only when the next fetch says the same.

**The alarm.** Each outcome is counted in `rag.mcp.events.fetch{outcome}` (`ok`, `http`, `timeout`, `too_large`,
`format`, `emptied`), and `rag.mcp.events.age` is the copy's age. A refused format is logged as a warning with what was
missing, never the page's text. `/health/ready` says *Degraded* while the last fetch failed or the copy is stale. It never
says *Unhealthy*, so nothing restarts the server in a loop. The page *Platform → Health* shows whether the server
answers, not how old its data is; the operator's alarm is the metric or the log.

## 5. Text from outside

- **It is data.** `ContainsThirdPartyText` is true, so the hub wraps the result as `untrusted` and neutralises reserved
  tags [C]. The server also turns the text into plain text, drops control characters, and cuts at 500 and 120 characters.
- **Contact details:** the server masks e-mail addresses and phone numbers ("[kontaktuppgift, se länken]", or "[kontaktuppgift borttagen]" when the event has no link) and removes web
  addresses from names and texts. Names of performers are part of a public programme and stay.
- **Links** only as `https` and to the hosts in `Events:LinkHosts` (`alltomvasterbotten.se`). An event with another host
  is kept without a link.
- **The lethal-trifecta check** [C]: third-party text is true, but there is no way out, because the arguments never leave
  the server. So public and internal assistants can both use it. **This rests on the rule that no argument reaches a
  request and no call starts one**; a test holds it.
- **What can still go wrong:** an organiser can write misleading text that a person has approved. The assistant then
  repeats it, as the page would.

**Registration values:** receives up to `internal`, returns `public`, runs `OnPrem`, returns text written by others: yes.
For the public the assistant is at `public`, and the client's tool policy must be `read`; it is `none` by default for the
kinds `integration` and `entra-app` [C].

## 6. The link in the answer

Today the agent's prompt says "Skriv inga länkar … länkarna visas automatiskt". That holds for sources from
`search_knowledge`, but tool results are not citable, so **an event's link never reaches the reader** [C]. The output
filter also removes links to alltomvasterbotten.se, which is not in `Chat:AllowedLinkHosts` [C].

| | Option | Judgement |
|---|---|---|
| **A** (recommended) | The run remembers every `url` in its tools' structured results. The prompt allows copying such a link, and the filter lets through **exactly** those addresses | No invented link and no data in an address; no host list to maintain; helps every tool |
| B | Add the host to `Chat:AllowedLinkHosts` and change the prompt | Small, but any invented address on the host passes, for every assistant |
| C | Tool results become numbered sources | Best for the reader; the largest change (citations, storage, evaluation) |
| D | Nothing: the assistant's instructions name the calendar page | Free. Works until A is built, as `*.umea.se` is allowed |

**A**, as item K-57; D until then. Its lines in tools design §6.2 and §6.8 and chat design §9.4 are written when K-57 is
made ready. *Can be decided later.*

## 7. What stays with a website source

The page's general text: the public's free hours in the sports halls, Fritidsbanken, and how an organiser adds an event.
One `crawl` source with that page only. Two settings matter:

- **Fetch mode `http`, not `browser`.** The events are inside a script, so they stay out of the index. Rendered, they
  would become near-duplicate passages with cut texts and dates without a year, which are soon old.
- **`www.skola.umea.se` as a municipal host** (`Settings.Crawl.MunicipalHosts`; `*.umea.se` covers it). Otherwise the
  page's `noindex` makes the crawler skip it (connectors §5.2).

## 8. Deployment

| Form | What it takes (K-56) |
|---|---|
| Compose | The service under **its own profile `mcp-evenemang`**: a deployment with `mcp` gets no new way out by an upgrade. Networks `mcp` and `mcp-evenemang-egress` (172.30.9.0/24 with `--hardened`), whose firewall rule adds the host of `KALLA_EVENTS_URL` |
| Portainer | The same service by profile; the bootstrap issues its certificate and names what is missing |
| Kubernetes | The component `components/mcp-evenemang`: out on 443, in from kalla-api and kalla-admin |
| Sign-in | Keycloak: client, role and scope `kalla-mcp-evenemang` in the realm additions for tools. Entra: one more name in `tools.bicep` |
| New variables, all with defaults | `KALLA_MCP_EVENEMANG_IMAGE`, `KALLA_MCP_EVENEMANG_AUDIENCE`, `KALLA_EVENTS_URL` |

The firewall resolves names when it runs, every 15 minutes. If the site moves behind a CDN, fetches may fail between
runs, and the last good copy covers it.

## 9. Tests and evaluation

- **The repository is public**, so the real events are not copied into it: they are other people's texts. The fixture
  [`events-tool/events.json`](events-tool/events.json) is **invented** (63 rows, 17 events) with the page's own keys, the
  same dates and the same traps: one name with two texts, two times on one day, ages only in texts, a day with nothing.
- **No live request in CI.** The fetch is tested against a local test server.
- **The evaluation set** [`events-tool/questions.json`](events-tool/questions.json) has 15 Swedish questions. Each has the
  clock, the arguments a good call has, and the expected events, computed from the fixture by a script with §3's rules.
  Eight have a line for the person who judges the answer's text.
- **Two uses.** In CI (K-54) the arguments go to the tool and the events must be equal. With a real model (K-58) the
  questions go to an assistant. The targets: the right events in 13 of 15, and no invented event, price or date in any.

## 10. Risks

| Risk | What is done |
|---|---|
| The page is redesigned | Validation, last good copy, alarm. The tool stops after 72 hours. Ask the web team for notice |
| People ask about more than holidays | The description and `scope` say what it covers. All events needs source B |
| Between holidays the calendar may be empty | `empty` says so. What the page holds then is not known [A] |
| The model picks a wrong period | Closed list of periods; the evaluation set |
| A cancelled event is still shown for an hour | `fetched_at` in the result, the link to the event's page |

## Questions for the user (answered with the recommendations, 2026-12-22)

On question 1: the user's team works with the web team from time to time and raises the feed itself; no request is sent
from here (user, 2026-12-22).

| # | Question | Recommendation | Blocks |
|---|---|---|---|
| 1 | May we contact the municipality's web team (the page is published by Fritidsförvaltningen; the calendar's contact is kommunikation@umea.se) about an official feed, notice before changes, and whether all events could be included? | Yes: ask, and build on the page meanwhile | Nothing |
| 2 | Who is the tool's system owner, the second person who approves it? | Someone at Fritidsförvaltningen who works with the calendar; a colleague in the team for the test | K-58 |
| 3 | Data protection: are the masked texts of a public programme fine without a step of their own? | Yes, with one line in the DPIA (G1): public information, contact details masked, no store beside the copy in memory | Use by the public |
| 4 | Which assistant gets the tool first? | A test assistant at `public`; a public one after K-58's result | K-58 |

## Requests made for this plan

One page load and one browser visit before the session (#1655). In the session, one at a time, with curl's default
User-Agent: `https://alltomvasterbotten.se/` with the paths `/wp-json/`, one event page, `/villkor/`, `/hjalpcenter/` and
`/` (5), and `https://www.skola.umea.se/` with the page's own script `SchoolBreakListing/index.js` and `/robots.txt` (2).
