---
id: K-41
status: waiting
order: 750
waits-on: [K-25]
area: admin
wave: "Issue triage (user, 2026-12-15)"
---

# K-41 The admin assistant's page context sends the tab shown, the default one too (#1542)

- **Do:** admin §18.2 (user, 2026-12-15): the page context's `tab` is the tab the page shows, not the address's `tab`
  query value. `useTabQuery` (`src/admin-ui/src/composables/useTabQuery.ts`) leaves a page's first tab out of the
  address, so today an assistant's *Build*, a knowledge base's *Overview* and a skill's *Draft* send no tab.
  - `useTabQuery` registers the tab it returns with the page context, as `usePageObjectName` registers the object's
    name (`useAssistantContext.ts`): set while the page is mounted, cleared on unmount when it is still its own, and
    followed when the tab changes. Every page that keeps its tab with `useTabQuery` (today `AssistantView`,
    `CollectionView`, `SkillView`) then sends its tab, the default included, with no code of its own.
  - The page context (K-25's `useAssistantContext`) sends the registered tab while the route is that page's, and the
    query value no longer. K-25's check of the value (`TAB`, a plain tab name) stays on what is sent.
  - The server side is unchanged: it orders the handbook files by the tab (§19.3) and ignores a value with no file.
- **Paths:** `src/admin-ui/src/composables/useTabQuery.ts`, `src/admin-ui/src/composables/useAssistantContext.ts` and
  their specs; the three views only if a test needs it.
- **Done when:** Vitest shows the context's `tab` on a page's first tab with no `tab` in the address, a change of tab
  followed, the tab dropped when the page is left, and a page without tabs sending none. In a browser on the
  FakeGateway stack, a question on an assistant's *Build* tab names *Build*'s handbook file first (the frame's file
  order, admin §19.3). The changed specs pass 10 repeats.
- **Waits on:** K-25 (#1541), which adds the page context's `tab`.
- **Read:** #1542; admin §18.2 and §19.3; K-25's pull request.
