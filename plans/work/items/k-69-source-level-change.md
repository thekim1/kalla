---
id: K-69
status: done
order: 811
waits-on: [K-60]
area: worker
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-69 A source's new level reaches the documents it has (#1708) (#1710)

- **Why:** a document keeps the level it was created with (`DocumentStore.UpdateSql`), so a source raised from `public` to `internal`
  goes on storing new text of its old pages as `public`, without encryption, and the purge leaves a raw copy behind.
- **Do:** engine design §15, *A source's level changes*, all six rules, for crawls, URL lists and uploads, raised and lowered.
  - The edit drawer says what the change does before it is saved: everything is fetched or processed again, and what that takes.
    The source's page shows how many documents are still at the old level.
  - Purges of raw content built from a document's level find what was written (`DocumentPurge`, and every other place that builds
    a blob key from a level).
  - Sources whose level was changed before this release are brought right by the same path, without anybody asking for it.
  - A source with documents at a lower level can be marked as not open to everyone once none is left; K-60's refusal then
    says that the pages are being fetched again, when they are.
- **Paths:** `src/Kalla.Worker.Engine/**`, `src/Kalla.Worker.Connectors/**`, `src/Kalla.AdminApi/Sources/**`,
  `src/Kalla.Infrastructure/**`, `src/admin-ui/src/**`, `contracts/**`, `handbook/**`, `docs/**`, tests.
- **Done when:**
  - an engine test per source type raises the level and then finds **no** row, chunk set or blob of the source at the old level
    after the sync and the sweeps, reading the store itself; the same lowered; answers work all the way through;
  - tests of a run and of each job class in progress at the change, a page gone from the site, an attachment, a page that two sources
    at one level share, a paused source, a held document, and a failed embedding halfway;
  - an upload stored before the change can still be read and downloaded after it;
  - the browser tests locally. The changed test classes pass 10 repeats.
- **Waits on:** K-60.
- **Read:** engine design §7.5, §8, §15; connectors design §12.3, §13; data-model §7, §8, §9.
