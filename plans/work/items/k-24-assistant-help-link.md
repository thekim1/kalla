---
id: K-24
status: ready
order: 540
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-12)"
---

# K-24 The admin assistant's answers may link to Help (#1403)

- **Do:** `/help` joins the list pages the link guard lets through (admin §18.9, changed with this item's design
  pull request; the user, 2026-12-12), so `[Help](/help)` in an answer is a link. The settings route
  (`/plattform/settings/admin-assistant`) stays plain text: only a platform admin can open it. A `/help/<page>` route
  is still a link only when a tool result gave it.
- **Paths:** `src/admin-ui/src/components/assistant/markdown.ts` (`LIST_PAGES`) and its spec.
- **Done when:** the spec shows `[Help](/help)` rendered as a link, `/help/<page>` without a tool result and the
  settings route rendered as text; Vitest, lint and the typecheck green; shown in a browser with the handbook search
  switched off (the frame's line then points to Help). Closes #1403.
- **Waits on:** nothing.
- **Read:** admin §18.9 (*The link guard*), §19.3; #1403.
