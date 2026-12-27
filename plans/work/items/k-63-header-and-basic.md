---
id: K-63
status: ready
order: 816
waits-on: [K-61, K-62]
area: connectors
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-63 The first credentials: a header and HTTP Basic (#1658)

- **Do:** the proposal's *Choice 4*, *The crawl itself* and *Architecture*, phase 1b's first half: `ISourceSignIn` with
  *server address*, *header* and *basic*; the table `SourceCredentials`, wrapped by the master key `rag-source-credentials`
  (bootstrap, Kubernetes, escrow, backup and restore); write-only in the UI, replaced with a test before the old one is
  dropped, deleted with the source; security events. Sent only to exact approved hosts over https and added as the request
  leaves; every redirect hop is checked. The fixed exclusions of links that change something, and no `POST` from rendered
  pages. An upgrade path for the new key.
- **Paths:** as K-62, with `src/Kalla.AdminApi/**`, `contracts/sources/v1/**`, `src/admin-ui/src/**`, `deploy/**`, `docs/**`.
- **Done when:** tests that search logs, spans, job rows, audit rows, exports, previews, tool results and error texts for
  the secret; a redirect to a sub-domain, another host and http gets no credential, HTTP and rendered; rotation, deletion
  and a restore without the key; a security review of its own before the merge. The browser tests locally. 10 repeats.
- **Before it, since a signed-in page can name the account:** a deleted closed source's parse outputs (#1724, point 1) and stage
  outputs whose commit never came (#1735). Both are done (#1734, #1736).
- **Waits on:** K-61 and K-62.
- **Read:** the proposal; data-model §7 (keys); Decisions "Key service"; `docs/security-events.md`.
