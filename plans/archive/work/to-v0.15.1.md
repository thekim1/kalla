# Finished queue items up to v0.15.1


The finished items of `plans/work/items/`, moved here unchanged (but for the heading, as `### [x]`) when `v0.15.1` was
released (2026-12-23). History: it does not bind. An item is found by its ID (`K-13`); `plans/work/items/` holds only
open and waiting items.

### [x] K-55 The calendar fetched from the page every hour, with the last good copy and an alarm (#1690)

- **Do:** `plans/proposals/events-tool.md` §4 (tools design §8.6): the second `IEventSource`, for the page at
  `Events:SourceUrl` (default: the page of #1655).
  - A background service fetches at start and then every `Events:RefreshMinutes` (60, at least 15), with the jitter, the
    waits after a failure and `Retry-After`. A tool call only reads the copy and never starts a fetch.
  - The client: `https` only (plain `http` in Development, for the tests), no redirects, no cookies, 20 s in all, 2 MiB
    after decompression, `text/html` only, the User-Agent `UmeaKommunBot/1.0`. The options are validated at start.
  - A refused copy leaves the old one. A list that goes from coming events to none is taken only when the next fetch says
    the same.
  - The alarm: `rag.mcp.events.fetch{outcome}`, `rag.mcp.events.age`, a warning in the log that names what was missing
    (never the page's text), and *Degraded* on `/health/ready`, never *Unhealthy*.
  - The AppHost stays on the file. `docs/develop/local-development.md` says how to point it at the page by hand.
- **Paths:** `src/Kalla.Mcp.Evenemang/**`, `tests/Kalla.Mcp.Evenemang.Tests/**`, `docs/develop/local-development.md`,
  `changes/work-K-55-events-page-fetch.md`.
- **Done when:** tests against an in-process Kestrel site and a fake clock show: a good page; 404, 500, 429 with
  `Retry-After`, and a redirect that is not followed; a slow answer; a body over the cap, compressed too; the wrong
  content type; a changed format, where the old copy still answers and the metric, the log and the health say so; the
  first and the second empty list; stale, then the error, as the clock moves; a hundred calls during an outage with no
  extra request. No test leaves the machine. The changed test classes pass 10 repeats.
- **From K-54 (#1657):** `IEventSource.Current` returns the last good copy or null and never fetches; the age limits are on
  `EventCatalogue`; `EventPageParser.Parse` takes UTF-8 bytes, so another charset is converted first; `EventPageResult.ErrorTypes`
  is logged (types only). Check on the captured facts of the proposal's §1 only: no test and no developer run fetches the
  page, but the one by hand that the docs describe.
- **Waits on:** nothing any more: K-54 is merged (#1657).
- **Read:** `plans/proposals/events-tool.md` §4, §5, §10; tools design §8.6; Decisions "Monitoring".

### [x] K-57 A link from a tool's result reaches the reader (#1691)

- **Do:** `plans/proposals/events-tool.md` §6, option A. Today the agent's prompt forbids links, and the output filter
  removes those to hosts outside `Chat:AllowedLinkHosts`.
  - The run remembers each `https` address that stands in a field named `url` in its tools' structured results. An
    address inside a text does not count.
  - The frame's line on links says that a link from a tool's `url` may be copied unchanged, and no other.
  - `AnswerTransducer` lets through exactly those addresses, as Markdown links or bare; every other rule is as today. The
    test panel does the same.
- **Paths:** `src/Kalla.Answering/Agent/**`, `src/Kalla.Answering/Chat/AnswerTransducer.cs`,
  `src/Kalla.Tools/**` (only if the structured result does not reach the run today),
  `src/Kalla.AdminApi/Assistants/AssistantTestEndpoints.cs`, the tests of each, `docs/tools.md`, `handbook/**`,
  `changes/work-K-57-tool-result-links.md`.
- **Done when:** tests show an address from this run's result kept; the same host with one character changed, an extra
  query or an address from an earlier turn removed; an address in a result's text removed; `javascript:` and `http:`
  removed; a link split over stream chunks. The RAG path's output is unchanged. Shown in the test panel on the
  FakeGateway stack. The changed test classes pass 10 repeats.
- **Waits on:** nothing any more: K-54 is merged (#1657) and the design lines are written (tools design §6.2 and §6.8, chat
  design §9.4).
- **Read:** tools design §6.2, §6.8; chat design §9.4; `plans/proposals/events-tool.md` §6.
