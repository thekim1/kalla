---
id: K-59
status: done
order: 801
waits-on: []
area: connectors
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-59 A site that starts to need a sign-in loses no content (#1660) (#1673)

- **Do:** the proposal's phase 0 (`plans/proposals/signed-in-sources.md`, *What the code does today* and *Knowing that it is
  signed out*), for every source, open ones too. No new setting and no credential.
  - **One detector** of a sign-in page for every fetched HTML answer, HTTP and rendered: a password field on a page with
    little other text, or a redirect (HTTP, HTML, script) that ends on one. A page whose content is there, with a sign-in
    box in its header, is not one. The outcome is `failed` `http.sign_in_page`: nothing is stored, and the good content stays.
  - **A wall never deletes.** A known document whose page answered with a sign-in page, or with a temporary redirect out of
    the scope, is not a `not-seen` candidate, nor are the pages below a start page that did so (connectors §3.2). Such a
    failure counts towards `persistent-failure` only as 401 and 403 do today.
  - **A URL list** follows a redirect to another host only when the answer there is not a sign-in page. Find out whether a
    listed address that redirects inside its site to an unlisted page is stored and then removed in every run; if so, open
    an issue.
  - **The preflight and the source preview** say *sign-in page found* and name the host, and don't report the page as readable.
  - **A robots.txt answered with HTML** is no rule file: treated as an unreachable one (connectors §5.1), not as "no rules".
  - **The renderer's requests:** headers and bodies that belong to a host are dropped at a change of host.
  - Texts in `labels.ts` and `messages.ts`; the runbook and the handbook's source page say what the failure means.
- **Paths:** `src/Kalla.Worker.Connectors/Connectors/**`, `src/Kalla.Worker.Engine/Engine/CrawlSourceRunner.cs`,
  `src/Kalla.Worker.Engine/Engine/SyncJobHandler.cs`, `src/Kalla.Worker.Evaluation/Preview/**`, `src/Kalla.Pipelines/**` (the
  outcome codes), `src/admin-ui/src/**` (texts, the preflight's result), `handbook/**`, `docs/runbook.md`, the tests of each.
- **Done when:** each row of the proposal's table has a test that fails before the change: a page that turns into a sign-in
  form, by 200, by a redirect inside the scope and by one to another host, keeps its text and is not deleted, in a crawl, a
  URL list and a rendered source; a small source (under 5 documents) whose start page gets a wall loses nothing; robots.txt
  as HTML; a cross-host redirect in the renderer without the first host's headers. Pages that are not sign-in pages pass:
  one with a sign-in box in the header, an article about signing in, a short page with a search form. The corpus of saved
  umea.se pages gives no false hit. The changed test classes pass 10 repeats. For the admin UI's texts the browser tests run
  locally.
- **Waits on:** nothing.
- **Read:** #1660; the proposal; connectors §3.2, §5.1, §5.3, §8.3, §13; `PageSignals.cs`, `CrawlSourceRunner.cs`.
