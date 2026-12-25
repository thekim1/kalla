---
id: K-62
status: done
order: 815
waits-on: [K-60, K-69]
area: worker
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-62 A closed source has its own frontier and raw content (#1658) (#1723)

- **Do:** the proposal's *The crawl itself*, "A partition per closed source": frontier, claims, fetch jobs, links and raw
  content keyed by source, so that a page fetched for a closed source never serves another one, or the reverse. Site
  profiles stay per level and host; a learning for a closed source samples only within it, and its sample addresses are
  shown only to those who may see the source. Turning a source closed fetches everything again into its partition, by K-69's path.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Worker.Connectors/**`, `src/Kalla.Worker.Engine/**`, tests.
- **Done when:** tests with one address in a closed and an open source at the same level, in both orders, at the same time
  and after a restart: two requests, two raw objects, no shared row; deletion, purge and the orphan passes work per
  partition; the releaser's query cost is measured as K-28 did. 10 repeats.
- **Waits on:** K-60 and K-69.
- **Read:** the proposal, *What the code does today* (sharing), *The crawl itself*; connectors §6; K-28's result.
