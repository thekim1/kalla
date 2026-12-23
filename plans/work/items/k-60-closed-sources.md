---
id: K-60
status: done
order: 813
waits-on: [K-59]
area: knowledge
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-60 Closed sources, for sites that everyone who works here can read (#1658) (#1707)

- **Do:** the proposal's *Choice 2* (with *As built first*) and the rows of its risk table that it names. A crawl or URL-list
  source can be marked **closed**, with the answer to *Who can read these pages today?* No credential yet: this serves a
  site that lets the server's address in.
  - **Three answers are shown, one is accepted:** *everyone who works here*. *Some departments or groups* and *it differs, or I
    don't know* are refused with the proposal's texts, in the API as in the page. K-68 adds the second.
  - Never `public`: a closed source is refused in a `public` knowledge base, and neither level can be lowered.
  - The mark can't be taken away. The knowledge base stays closed until every closed source in it is deleted and its
    documents are purged. An open source can be marked closed; its knowledge base is closed from then on.
  - MCP is off for a closed knowledge base until a platform admin turns it on: `/mcp` and the knowledge routes for token
    callers, checked at each request, so that audiences saved before the mark give nothing. Saving audiences is `Manage`
    today; the switch is a platform admin's, and audited.
  - Sharing works as for any `internal` knowledge base, with the proposal's *inform* lines on the sharing page and where an
    app without users of its own gets an assistant that links it.
  - The confirmations of the risk table that need no credential (everyone gets what the server can read; the site's owner
    has agreed, by whom and when), on one page, once, saved with who and when, and in the audit log. The mark takes `Manage`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Domain/**`, `src/Kalla.AdminApi/**`, `src/Kalla.Api/**` and
  `src/Kalla.Answering/**` (only where access is checked), `contracts/**`, `src/admin-ui/src/**`, `handbook/**`, `docs/**`, tests.
- **Done when:** a test for each rule and for each way around it (API, UI, admin assistant's tools, a copied or changed
  source, another knowledge base's level, a move to another department, `/mcp`, a snapshot from before the mark); the
  permission matrix; the pages in a browser and the browser tests locally. The changed test classes pass 10 repeats.
- **Waits on:** K-59.
- **Hand-off:** the rules' place in the design documents, for a design session, listed in the pull request.
- **Read:** the proposal, *Choice 2*, *Risks*; Decisions "Sources that need a sign-in", "Organisation"; identity design §8.
