---
id: K-52
status: done
order: 782
waits-on: []
area: deploy
wave: "User decisions (user, 2026-12-21)"
---

# K-52 pgvector 1.0.0, and the deployment updates the extension itself (#1626) (#1642)

- **Do:** take pgvector 1.0.0 (released 2026-12-08) in place of 0.8.7, on Postgres 17 as today, with an upgrade path that
  needs no SQL by hand (Decisions "Postgres hosting"; repo-and-deployment §5.2).
  - **The pins, together:** `images/postgres/Dockerfile` (`1.0.0-pg17-trixie` by digest, and its comment),
    `PostgresTag` in the AppHost, `TestPostgres.cs` in the TestKit, `expected_vector` in `deploy/postgres/test.sh`, and
    `SchemaTests` (its name no longer holds the version). Check that the image's Postgres minor is not older than today's.
  - **The extension's update.** `kalla-roles`, the superuser one-shot that runs before every `kalla-migrate` in the
    Compose form and the Portainer stack, also runs `ALTER EXTENSION vector UPDATE` in `ragdb`, from a file that
    kalla-bootstrap writes as it does the role rename's. It changes nothing when the version is current. A failure
    stops the update before the migrations. `rolling-update.sh` and the Kubernetes `deploy.sh` keep their own step.
  - **1.0's changes, checked against ours** (its upgrade notes): iterative HNSW scans on by default (the three service
    roles set `hnsw.iterative_scan` themselves; the migrator and the superuser get the new default), index scans no
    longer used without `LIMIT`, and the statement `VectorApproximate`, which has no distance filter. Read the source of
    1.0.0 for whether the HNSW index's on-disk format or version changed.
  - **Docs:** the upgrade guide's *Extensions* paragraph and `docs/portainer.md` say what happens by itself; the change's
    `.upgrade.md` says that the database image is new, so the database restarts (a short outage), and whether an index
    rebuild is needed.
- **Paths:** `images/postgres/**`, `deploy/postgres/**`, `deploy/compose.rag.yaml`, `deploy/portainer/**`,
  `deploy/upgrade/**`, `deploy/rolling-update.sh`, `deploy/kubernetes/**`, `src/Kalla.AppHost/Program.cs`,
  `tests/Kalla.TestKit/TestPostgres.cs`, `tests/Kalla.IntegrationTests/**`, `tests/Kalla.Benchmarks/**`, `docs/**`.
- **Done when:**
  - **An upgrade is shown** on a database made by the released `kalla/postgres` image (0.8.7) with the migrated schema
    and the partial HNSW `halfvec` index over at least 50,000 vectors: on the new image, through `kalla-roles` itself,
    `extversion` goes from 0.8.7 to 1.0.0, a second run changes nothing, and the index still serves the search without a
    rebuild, or the upgrade note says that a rebuild is needed and how long it took.
  - **Search is no worse:** on that data, recall@10 against the exact search and the p95 latency of `VectorApproximate`,
    with and without a collection filter, before and after, in the pull request, as the api's role. A loss of recall
    beyond the runs' spread, or p95 more than 20 % slower, goes to the user before the merge.
  - `deploy/postgres/test.sh` passes, the backend suite passes on the new image, and the Portainer stack's file is
    regenerated.
  - A backup made on 0.8.7 restores into a stack on the new image (`pg_restore` of `ragdb`), or the restore's existing
    refusal of another release is shown to cover it.
- **Waits on:** nothing.
- **Read:** #1626; pgvector's changelog and its README's *Upgrade Notes*; repo-and-deployment §5.2, §7.3, §7.4; data-model
  §1, §3.2; knowledge design §6.4. The `uv` image in #1626 comes again in a Dependabot pull request of its own.
