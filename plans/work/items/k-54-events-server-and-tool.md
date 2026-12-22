---
id: K-54
status: done
order: 802
waits-on: []
area: tools
wave: "Events tool (user, 2026-12-22)"
---

# K-54 The server `kalla-mcp-evenemang` and its tool `search_events`, on a fixture (#1657)

- **Do:** tools design §8.6 and the contract in `plans/proposals/events-tool.md` §3 and §5. A new project beside
  `src/Kalla.Mcp.Kommun`, by the same conventions (§8.1), which reads a file and makes no outbound request but the token
  check's.
  - **The reader:** `IEventSource` with one implementation, `Events:SourceFile`, refused outside Development. A parser
    takes a whole HTML page, finds the marker `angular.module("SchoolBreakListing").value("config", angular.fromJson(`
    and reads one JSON value after it (`Utf8JsonReader`, no regular expression over the JSON). It validates as the
    proposal's §4 says and returns either a catalogue or the reason it was refused. Times are Europe/Stockholm; the
    page's `timeZone` is ignored.
  - **The tool** as the contract has it: input, rules, grouping, statuses, notes, limits, masking and link hosts. "Now"
    comes from `TimeProvider`; `Events:Now` (refused outside Development) sets a start time for it, since the fixture ends
    2027-01-10 and K-58 needs each question's clock. The text block is written without escaping å, ä and ö and measured against 12,000
    characters after it is serialised (`ToolResults.Structured` escapes them, so it is not used).
  - **Copy, don't point:** `plans/proposals/events-tool/events.json` and `questions.json` go to the test project's
    `Fixtures/`, with `events-page.html`, a small page with the marker around that JSON, which is the file the source
    reads. The plan's files stay as they are.
  - **Locally:** the AppHost runs it as `mcp-evenemang` (7406, 5406) on `events-page.html` with `Events:Now` 2026-12-22 08:00, with the client, role and client
    scope `kalla-mcp-evenemang` in `dev/keycloak/fors-realm.json`, as `kalla-mcp-kommun` has them.
    `docs/develop/local-development.md` says so.
  - The golden `tools/list`, and the lines in `Kalla.slnx` (a small pull request of its own, `AGENTS.md`).
- **Paths:** `src/Kalla.Mcp.Evenemang/**`, `tests/Kalla.Mcp.Evenemang.Tests/**`, `src/Kalla.AppHost/**`,
  `dev/keycloak/fors-realm.json`, `Kalla.slnx`, `docs/develop/local-development.md`,
  `changes/work-K-54-events-server-and-tool.md`.
- **Done when:**
  - all 15 rows of `questions.json` pass: with the row's clock and arguments, the tool returns the expected status,
    range, number and events with their occurrences;
  - tests cover: every `period` on a weekday, a Saturday and a Sunday, and over New Year; an event over midnight; a
    summer date; `period` with `from`, and `to` before `from`; one name with two texts staying two events; more than 14
    occurrences; the 12,000 limit with `more`; `no_match` with `other_titles`; `outside_data` on both sides; `empty`;
    stale at 6 hours and the error at 72;
  - parser tests: no marker, two markers, cut JSON, no `categories`, 4 % and 6 % bad rows, a row on another host;
  - text tests: tags, control characters, an e-mail address, a phone number, a web address, and a text that gives the
    model orders, which comes out as plain data;
  - the contract, auth, golden, convention and description tests of `Kalla.Mcp.Testing` pass; a test shows that the
    process makes no request during a call;
  - on the AppHost with the FakeGateway: the server is registered, approved and granted, and a test-panel question that
    scripts a call to `evenemang_search_events` shows the result (screenshot in the pull request).

  The new test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** tools design §4.8, §5.4, §8.1, §8.5, §8.6; `plans/proposals/events-tool.md` §1, §3, §4 (*Validation*), §5, §9;
  `src/Kalla.Mcp.Kommun` and its tests.
