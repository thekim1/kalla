---
id: K-41
status: done
order: 750
waits-on: [K-25]
area: admin
wave: "Issue triage (user, 2026-12-15)"
---

# K-41 The admin assistant's page context sends the tab shown, the default one too (#1542) (#1620)

- **Do:** admin §18.2 (user, 2026-12-15): the page context's `tab` is the tab the page shows, not the address's `tab`
  query value. `useTabQuery` leaves a page's first tab out of the address, so today an assistant's *Build*, a knowledge
  base's *Overview* and a skill's *Draft* send no tab; two tabbed pages (`platform/ClientsView.vue`,
  `platform/PlatformResourceView.vue`) keep their tab without `useTabQuery`, and on `SkillView` the tab shown
  (`shown`, `:83`) is not always the query's.
  - `PageHeader` (`src/admin-ui/src/components/ui/PageHeader.vue`) registers its `helpTab`, which every tabbed page
    passes for *Help* (admin §19.4), the tab it shows but for the case below, with the page context, as
    `usePageObjectName` registers the object's name (`useAssistantContext.ts`): set while mounted, followed when it
    changes, cleared on unmount when it is still its own. *Help* and the assistant then name the same tab, defaults
    included, with no code in the pages.
  - A shared knowledge base's page (`CollectionView.vue`, the `shared` variant, `:374`) passes the address's tab, which
    may be one of the four it does not show (`?tab=content` shows *Overview*): it gets a `shown` as `SkillView` has
    (the tab when the variant has it, else `overview`), for `helpTab` and its tab panels, so *Help* and the assistant
    name the tab on screen.
  - The page context (K-25's `useAssistantContext`) sends the registered tab while the route is that page's, and the
    query value no longer. K-25's check of the value (`TAB`, a plain tab name) stays on what is sent.
  - The server side is unchanged: it orders the handbook files by the tab (§19.3) and ignores a value with no file.
- **Paths:** `src/admin-ui/src/components/ui/PageHeader.vue`, `src/admin-ui/src/composables/useAssistantContext.ts`
  and their specs; `src/admin-ui/src/views/CollectionView.vue` and its spec; `src/admin-ui/src/views/SkillView.spec.ts`.
- **Done when:** Vitest shows the context's `tab` on a page's first tab with no `tab` in the address, a change of tab
  followed, `SkillView`'s *Versions* sent when a non-owner's address says `draft`, a shared knowledge base's *Overview*
  sent (and its *Help* opening *Overview*) when the address says `content`, the tab dropped when the page is left, and a
  page without tabs sending none. In a browser on the FakeGateway stack, a question on an assistant's *Build* tab and on
  *Platform → Clients*' first tab names that tab's handbook file first (the frame's file order, admin §19.3). The
  changed specs pass 10 repeats.
- **Waits on:** K-25 (#1541), which adds the page context's `tab`.
- **Read:** #1542; admin §18.2 and §19.3; K-25's pull request.
