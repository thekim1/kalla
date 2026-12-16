---
id: K-25
status: done
order: 550
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-12)"
---

# K-25 The admin assistant knows the page's tab, names the UI as it is written, and says when a search was weak (#1314) (#1541)

- **Do:** three findings of the run against real models (to-verify #194; #1314 points 1, 2 and 4), now in front of users
  since the handbook search is on by default:
  - **The tab:** the page context sends the page's tab (`?tab=…`) with the route
    (`src/admin-ui/src/composables/useAssistantContext.ts` sends `route.path` only), and the frame lists the tab's
    handbook file first, so the first search goes to the right page. Only the `tab` query is sent, never another query
    value.
  - **Names as written:** one frame line: buttons, tabs, fields and roles are named exactly as the UI shows them, in
    English, also in a Swedish answer.
  - **A weak search is said:** the `search_handbook` result already tells the model when a search missed (`Found` is
    false on no hit or low coverage); a frame rule tells it to say it is not sure then, which is what is missing. Points
    3 and 5 of the issue (built routes, link labels) get no change of their own.
- **Paths:** `src/admin-ui/src/composables/useAssistantContext.ts` and its spec, `src/Kalla.AdminApi/AdminAssistant/**`
  (the frame, the page context's contract), `src/Kalla.AdminApi/Handbook/**` (`HandbookPages`: the tab's file),
  `contracts/admin/v1/` where the page context is described, `tests/Kalla.AdminApi.Tests/**`, `tests/e2e/**`,
  `handbook/**` and `docs/admin-assistant.md` where they describe the page context. The design is admin §18.2 (the page
  context's `tab`) and §19.3, changed with this item's design pull request; the two frame lines are the implementer's
  wording, listed in the pull request.
- **Done when:** tests show the tab in the page context and the tab's file first in the frame, no other query value
  sent, an unknown tab ignored, and the frame's two new lines; the browser tests' assistant specs run locally and pass;
  the questions of to-verify #194 run again on both models (the main handbook, *The admin assistant against a real
  model*): the first search on `?tab=topics` and `?tab=quality` hits the tab's file, no Swedish answer translates a UI
  name, and an answer after a weak search says so; the result recorded as `plans/work/results/k-25-194-<slug>.md`.
  Closes #1314.
- **Waits on:** nothing. The run against real models needs a gateway key for them (this machine has the interim
  gateway's; elsewhere the main session runs it on the item's branch).
- **Read:** #1314; admin §18.2, §18.5, §18.9, §19.3; the main handbook, *The admin assistant against a real model*.
