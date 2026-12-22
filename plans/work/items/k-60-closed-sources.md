---
id: K-60
status: waiting
order: 813
waits-on: [K-59]
area: knowledge
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-60 Closed sources: who can read them, and rules that follow the content (#1658)

- **Do:** the proposal's *Choice 2* and the rows of its risk table that it names. A crawl or URL-list source can be marked
  **closed**, with the answer to *Who can read these pages today?* (everyone who works here; some departments or groups;
  it differs or unknown). No credential yet: this serves a site that lets the server's address in.
  - Never `public`; the source's and the knowledge base's level can't be lowered; the knowledge base stays closed until the
    source is deleted and its documents are purged.
  - Readers bind sharing, assistant links and audiences, both when set and when something else changes later (a new
    audience, a wider share, an app without users of its own, a moved department). *Differs or unknown* is refused.
  - MCP is off for a closed knowledge base until a platform admin turns it on.
  - The confirmations and blocks with the proposal's texts, on one page, once, saved with who and when.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Domain/**`, `src/Kalla.AdminApi/**`, `src/Kalla.Api/**` and
  `src/Kalla.Answering/**` (only where access is checked), `contracts/**`, `src/admin-ui/src/**`, `handbook/**`, `docs/**`, tests.
- **Done when:** a test for each rule and for each way around it (API, UI, admin assistant's tools, copy, template, move,
  `/mcp`); the permission matrix; the pages in a browser and the browser tests locally; the design documents carry the rules.
  The changed test classes pass 10 repeats.
- **Waits on:** K-59.
- **Read:** the proposal, *Choice 2*, *Risks*; Decisions "Sources that need a sign-in", "Organisation"; identity design §8.
