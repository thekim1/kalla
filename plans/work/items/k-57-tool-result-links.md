---
id: K-57
status: waiting
order: 808
waits-on: [K-54, "its lines in tools design §6 and chat design §9.4"]
area: chat
wave: "Events tool (user, 2026-12-22)"
---

# K-57 A link from a tool's result reaches the reader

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
- **Waits on:** K-54, and the design lines, which a design session writes when it sets this item to `ready`.
- **Read:** tools design §6.2, §6.8; chat design §9.4; `plans/proposals/events-tool.md` §6.
