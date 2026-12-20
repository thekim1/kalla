---
id: K-42
status: done
order: 760
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-18)"
---

# K-42 `search_handbook` puts the open tab's file first (#1551) (#1623)

- **Do:** admin §18.2 and §19.3 (user, 2026-12-18): with a page context whose tab has a handbook file, the admin
  assistant's `search_handbook` puts that file's sections first. Today `HandbookSearch` ranks by the query alone, and
  the tab only orders the files the frame names. In the run against real models (to-verify row 194), the first search
  returned the tab's file in 17 of 18 tab turns but ranked it first in only 9.
  - **The reorder:** when the turn has a tab file (`HandbookPages.TabFile`, which `AdminAgentLoop` already computes for
    the frame), the tool searches for `HandbookSearch.MaxLimit` sections, whatever `limit` it was given. It then moves
    the sections whose `page` is the tab's file to the front, keeping the order of each group, and cuts the list to
    `limit`. The retrieval core caps one document at `MaxChunksPerDocument` sections (3 by default), so at most that
    many come to the front. With no tab file (no page context, no tab, a tab the bundle lists no file for, or the search
    off), it searches for `limit` as today.
  - **What stays the same:** one search and one embedding call per tool call, so the cost and its count against the
    turn don't change. `found` and `missed` don't change either: the coverage comes from the candidate lists before the
    cut, not from the number returned (`CoverageEvaluator`), and a search with no hits stays `missed`. The search is
    counted once in `HandbookSearchCounts`. The links (`tool_read`) and `routes[]` follow the new order.
  - **Help's search box is unchanged** (`POST /api/handbook/search`): it has no page context, and `HandbookSearch`
    keeps the query as its only input. The reorder is a pure public static function, `HandbookSearch.TabFirst(hits,
    tabFile, limit)`, that the tool calls after `SearchAsync`. It is not in `SearchAsync` or the retrieval core.
    `HandbookSearchContent`'s doc comment no longer says "in rank order".
  - **The plumbing:** `AdminToolCall` has no page context, and the tab file is a local of the loop's run method. It
    travels on `TurnState` to `AdminAgentLoop.CallAsync`, which passes it through `AdminToolRegistry.CallAsync` as an
    optional value on `AdminToolCall`. No other tool reads it, and the browser still sends only `route` and `tab`
    (§18.2).
  - **The frame's sentence stays** ("search for the open tab's subject first and prefer its file's sections"), and so do
    the tool's description and schema: `limit` still means the most sections returned.
- **Paths:** `src/Kalla.AdminApi/AdminAssistant/AdminTools.Handbook.cs`, `AdminToolRegistry.cs` and
  `AdminAgentLoop.cs`; `src/Kalla.AdminApi/Handbook/HandbookSearch.cs`;
  `tests/Kalla.AdminApi.Tests/AdminAssistantTests.Handbook.cs`, `AdminAssistantTests.HelpSearch.cs` and
  `HandbookSearchUnitTests.cs`.
- **Done when:** the unit tests show the reorder: the tab's sections first in their rank order, then the rest in
  theirs, the list cut to `limit`, and the input unchanged when no section is the tab's file or there is no tab file.
  The turn tests on the FakeGateway show these cases:
  - with a tab whose file ranks below `limit` among `MaxLimit` hits, `search_handbook` returns that file's sections
    first, and its `tool_read` links in that order (for example `limit: 1` with the tab's section ranked second);
  - with no page context, a page without a tab, or a tab with no file, it returns the query's order for `limit`;
  - the search is counted once and its cost is that of one search;
  - Help's search box keeps the query's order: its request has no page input, and its tests pass unchanged.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing. K-41 sends a tab on more pages (the default tab), which gives this reorder more turns to act
  on; neither waits on the other.
- **Read:** #1551 and its comment of 2026-12-16; admin §18.2 and §19.3;
  `plans/work/results/k-25-194-tab-file-names-weak-search.md`; K-25's pull request (#1541).
