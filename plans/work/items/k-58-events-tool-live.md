---
id: K-58
status: waiting
order: 812
waits-on: [K-56, K-57, "a tool-capable model through the gateway", "the user: the test assistant and the system owner"]
area: live
wave: "Events tool (user, 2026-12-22)"
---

# K-58 Live: the events tool with a real model and the real calendar

- **Do:** to-verify row 199. No code changes; what is wrong becomes an issue.
  - **On the fixture**, with the clock set as each row says: the 15 questions of `questions.json` to a test assistant at
    `public` with the tool linked, through the gateway. For each: the arguments the model chose, the events in the
    answer, anything invented, the link, the cost and the time. Run on a local AppHost with `Events:Now`. The built-in
    `current_date` still gives the real day: a question that fails only because the model used it is counted apart.
  - **On the live calendar**, with the profile on in the user's deployment: the first fetch, a day of fetches in the
    metrics, and five questions checked by a person against the page. If the calendar is empty then, the `empty` answer is
    the check, and the five questions wait for the next holiday (the calendar of today ends 2027-01-10).
- **Paths:** `plans/work/results/k-58-199-*.md`. The live events are named only by date and number, never copied.
- **Done when:** the result is recorded: the right events in at least 13 of 15 and no invented event, price or date in
  any; below that, an issue with the failing questions, and the tool goes to no public assistant.
- **Waits on:** K-56 and K-57; from the user, the system owner's name (someone at Fritidsförvaltningen; a colleague in the
  team will do for the test). It is a test assistant at `public` (user, 2026-12-22). The line in the DPIA (G1) is written
  before the public uses the tool.
- **Read:** `plans/proposals/events-tool.md` §9, §10 and *Questions for the user*; `docs/tools.md`.
