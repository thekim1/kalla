---
id: K-23
status: done
order: 530
waits-on: []
area: worker
wave: "Issue triage (user, 2026-12-12)"
---

# K-23 A URL list's given-up page is a failed item of its document (#1482) (#1497)

- **Do:** when a URL list's URL has its fetch fail for good, `UrlListSource.GiveUpAsync` ends the claim with a `failed`
  item but passes `document: null`: the item has no `DocumentId`, its `Identity` is the row's URL and the document's
  `ConsecutiveFailures` does not advance, unlike the list's own "attempts ran out" path in `DocumentIngest` (#1482, from
  the review of A-51). Look the document up (`documents.FindAsync(source.SourceId, IdentityKinds.Url, row.Url)`) and
  pass it, so the item links to its document and carries its canonical identity; call `FailedAsync` so the
  persistent-failure count advances as on the other path, unless the review shows a reason the two paths must differ
  (then say so in the pull request).
- **Paths:** `src/Kalla.Worker.Engine/**` (`UrlListSource`), `tests/Kalla.Worker.Tests/**`.
- **Done when:** a test gives a URL-list page up and finds the failed item with its `DocumentId`, the document's
  canonical identity and `ConsecutiveFailures` one higher; a URL with no document yet still ends as a failed item by its
  URL; the run counters and *retry failed* behave as before (their tests unchanged and green). The give-up paths the
  issue names as untested get their tests too: a depth-0 give-up (`SeedFailed`), the `RemovalCheck` exclusion, a give-up
  for a running run that has no pipeline version (a normal fetch of that run is still passed over), and
  `OrphanedAsync`'s rows and their order. The changed classes pass 10 repeats. Closes #1482.
- **Waits on:** nothing.
- **Read:** #1482; connectors §4 (URL lists) and §6.3; A-51's pull request #1470, part 6 (#1481).
