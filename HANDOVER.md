# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`). **Last
release `v0.14.1`** (2026-12-13, on Fors `v0.15.0`; `main` is on Fors `v0.15.1` since #1532); `main` is ahead by the
items and fixes of 2026-12-13 to 18. Branch `main`, remote `origin` = https://github.com/thekim1/kalla. Lasting
knowledge is not kept here: how we work, lessons, known gaps, how-tos and the dated watch list are in
[`plans/work/main-handbook.md`](plans/work/main-handbook.md).

## How work runs

**Work is divided by item** (Decisions "Work is divided by item"). Read, in this order: [`AGENTS.md`](AGENTS.md)
*Working on an item*, [`plans/work/items/README.md`](plans/work/items/README.md),
[`plans/work/prompts/item.md`](plans/work/prompts/item.md) (the start prompt for an implementer).

- **The queue** is `plans/work/items/`; the next item is the lowest `order` with `status: ready` that no open pull
  request claims (`python3 -I scripts/plan-entries.py queue`).
- **Claim** with a draft pull request before any code (`work/<id>-<slug>`, empty commit `Claim <id>: <slug>`).
- **Branches by kind:** `work/…`, `design/…` (plans and protected paths), `fix/…`, `release/…`.
- **A request for work is an issue**; a design session turns it into a proposal and items. An item that waited only
  on a merged item is set `ready` by a design branch (with `roadmap.html`), as #1428 did for K-14 to K-19.
- **Review:** a fresh-context subagent with its own brief (the diff, the item, the design sections; never the author's
  conclusions); a second review of any commits that fix review findings. **Approval on `main`:** the user's word, asked
  with the question tool by PR number.
- **Repeating tests** (K-13, #1426): `scripts/ci/verify-local.sh --repeat N --class <full name> [--beside <project>]
  --jobs 2 [--out <dir>]`; `--projects`/`--all` run on an unchanged tree; `docs/develop/local-development.md`. The rule
  (proposal `flaky-tests.md`, *Decided*): the classes a PR adds or changes pass 10 repeats before it; a flaky failure on
  an unrelated PR is re-run by hand (`gh run rerun <run> --failed`) and the run added to its issue; no CI retry.

## Rules of the repository

- **`main` is protected:** a pull request, one approving review, the required checks. Never `gh pr merge --admin` as
  `ume-nichlas`; `thekim1` may. **Release tags** are `thekim1`'s to push, with the user's go-ahead: the tag rule refuses
  `ume-nichlas` and `Crotalus` alike (tried 2026-12-12).
- **Accounts:** the session works as `ume-nichlas`. To approve on the user's word: `gh auth switch -u Crotalus`,
  `gh pr review <n> --approve`, switch straight back, squash-merge as `ume-nichlas` with `--match-head-commit`.
  `gh auth status` before every push or post.
- **Push** with `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push …`. No force push; catch
  up with `main` by merging it, not rebasing.
- **One of the session's pull requests runs the heavy CI at a time** (a draft runs only the guard job).
- **A decision for the user** is four alternatives with one recommendation (the question tool).

## State (2026-12-18)

- **Since `v0.14.1`, `main` has** the items K-22, K-23, K-24, K-25, K-27, K-28, K-29, K-30, K-36, K-37, K-38, K-39 and
  K-40, and these fixes:
  - #1532: Fors 0.15.1, the Portainer stack pins its images;
  - #1498 (#1493), #1518 (#1509), #1534 (K-28's change note), and the flaky-test fixes #1499 to #1503;
  - #1531, #1544 (#1535), #1546, and the Dependabot groups of 2026-12-14 to 16;
  - thekim1's #1554 (#1552) and #1560 to #1562 (#1559, the backend suite's memory; #1524 closed).
- **The main session of 2026-12-14 to 18, merged:**
  - #1527 and #1530: K-40's design and its implementation. #1543 (design): K-41, SA-13 done.
  - #1548 and #1549: **#1528's slowdown was the measurement's, not the engine's.** The engine serves every released
    claim of a URL in one `fetch` job (`ContentJobHandlers.UrlAsync`). K-28's simulation followed connectors §6.2 step
    4's wrong text and is fixed: www.umea.se at 9.99 of 10 requests/s, 739 rounds instead of 5,308, no orphans,
    releaser p95 97–102 ms (to-verify row 196's second result). #1528 is closed.
  - #1550: **one lock order** (#1545, closed): the crawl run, then the frontier rows in `UrlHash` order, then the
    claims, in the engine's commit, the store's completion and the listing.
  - #1553: `IX_Jobs_DedupKey_Failed` for the lookup of a URL's failed fetch (#1529, closed), with a migration.
  - #1556 (design): K-41 ready, `roadmap.html` up to date.
- **Reviewed for thekim1:** K-25 (#1541) and #1554 approved and merged; #1551, #1552, #1555 checked and commented.
- **Decided by the user** (four alternatives each; the recommended option every time):
  - 2026-12-16: #1528 (the design text and the simulation fixed, closed), #1529 (a partial index), #1545 (frontier
    first);
  - 2026-12-17: #1541 approved with the partly met done-when; #1200 diagnosed first on a `fix/` branch (#1557); #1554
    and #1558 approved; #1529 closed;
  - 2026-12-18: **fold `ClearListedSql` into admission** (below), on a `fix/` branch by the main session.

## Open at the end of this session (do these first)

1. **The `ClearListed` fold** (user, 2026-12-18; not started). Branch `fix/clear-listed-in-admission` (or
   `fix/1558-…`). Why: `ClearListedSql` runs right after the removal checks are admitted (`CrawlTraversal.cs` :242),
   when those claims are the running run's pending claims, and `ReleaseHostSql` (removal checks first) can lock the same
   claims in another order: a claims-only deadlock. The fix:
   - `AdmitSql`'s `DO UPDATE`: `"Listed" = CASE WHEN EXCLUDED."RemovalCheck" THEN false ELSE
     content."CrawlClaims"."Listed" OR EXCLUDED."Listed" END` (the insert path already writes `false`; a removal-check
     admission has no `lastmod`);
   - remove `ClearListedSql`, `ClearListedAsync` (`PostgresCrawlStore`, `ICrawlFrontierStore` in `CrawlStores.cs`,
     the call in `CrawlTraversal`, the in-memory store in `tests/Kalla.Worker.Tests/Connectors/CrawlTestKit.cs` :243);
   - `ConnectorStoreTests` :577 calls `ClearListedAsync`; :681 checks `NOT "Listed"` after a removal check, which must
     still hold without the call; the in-memory store's admission must clear `Listed` the same way;
   - check the design: connectors §6.2 *Removal checks* (lines ~630–640) says a listing "clears" `Listed`, which stays
     true; add nothing unless a sentence names the separate step;
   - premise behind it: a source runs one run at a time (`SyncJobHandler.OtherRunAsync`), so admission's takeovers
     never meet the releaser; `ClearListedSql` is the only multi-row claims-only writer beside `ReleaseHostSql`.
   Then review, 10 repeats of the changed classes, `verify-local.sh`, and the user's approval.
2. **#1558** (this handover and the design lines): thekim1 requested changes on the *Lock order* sentence ("none of
   them deadlocks"); the answer on the thread names the `ClearListed` pair and the fold. After the fold merges, ask
   thekim1 to re-review, and the user for a new approval (this handover's push dismissed the earlier one), then merge.
3. **#1557** (#1200's diagnosis, draft): an unreachable robots.txt keeps its cause (`RobotsEntry.UnreachableCause`,
   `HttpFetchResult.Error.Detail` for `net.connect` and TLS, not part of equality), and every `FetchPathTests` fetch
   fails with the cause when robots.txt was unreachable. Two reviews done, findings fixed; 10 of 10 repeats at
   78ebad2f. Still to do: `verify-local.sh` (never completed), out of draft, the user's approval. When #1200 fails
   again, its message names the cause; fix by cause.
4. **thekim1's new issue #1563** (flaky `ClientEndpointsTests.Lowering_a_clients_ceiling_below_an_offered_assistan…`)
   is not checked yet. #1559 (backend memory) has merged fixes (#1560 to #1562): don't review merged PRs.
5. **`IdleSql`/`CompleteSql` don't filter on `RunId`** (found by #1550's review): the releaser's give-up can idle a
   claim a newer run re-admitted in between. Ask the user whether it gets an issue or a fix. (The earlier "two running
   runs of one source" deadlock is not reachable: one run per source.)

## Next

1. **The queue** is thekim1's unless the user says otherwise (`python3 -I scripts/plan-entries.py queue`). Ready: K-21,
   K-1, K-26, K-31, K-32, K-33, K-41. K-34 and K-35 wait on K-33.
2. **Review thekim1's pull requests and issues as they come:** a fresh-context review of each against the code, and a
   second review of the commits that fix the first's findings; the approval on `main` only on the user's word, asked by
   PR number. Before merging, re-read the PR's review state: a push or a change request since the question changes it.
3. **#1551** (the handbook search doesn't rank the open tab's file) is a design question for §18.2 and §19.3: four
   alternatives to the user; the checked options are in the issue's last comment. Recommended: reorder in
   `search_handbook` only (fetch up to `MaxLimit`, the tab's file first, cut to `limit`).
4. **Flaky, open:** #1200 (#1557), #1409, #1455 (K-21), #1506, #1547, #1555 (record `docker events` when it happens
   again; thekim1 agreed), #1563. The rule: a hand re-run, the run added to its issue, an item only when one keeps
   failing.
5. **On 2026-12-27:** check `aspnet:10.0.16-noble-chiseled-extra`'s digest (`docker buildx imagetools inspect …`). If
   Microsoft rebuilt it, re-pin and drop the five CVE-2026-136270 lines in `scripts/audit/image-scan-exceptions.txt`; if
   not, renew them to 2027-01-31 (user, 2026-12-13).
6. **Lessons of this session:**
   - **Check a measurement's model against the code, not the design text** (#1528).
   - **Check a reviewer's scenario too:** thekim1's admission-vs-releaser deadlock couldn't happen (one run per source),
     but the check found a real one next to it.
   - **A design paragraph about edge cases:** state the main behaviour exactly and point to the code for retry rules.
   - **One heavy thing at a time:** twice a background `verify-local.sh` ran beside a foreground `dotnet test`. Abort a
     background run by its script id (`running()`), then check `ps` before starting another.
   - **No force push** (an amend slipped through once). **Read the lines a rewrap touches** before committing.
   - **Questions can wait hours:** re-check `main`, the PR's head and its review state before acting on the answer.

## Waiting on the user

- **The live block's inputs.** None has a named owner or date: A1, G1 (the DPIA), U1 (the umea.se inventory, A-L1),
  W1 (Källa and chat.umea.se), W2, R1 (the release runner) and the test host (`plans/roadmap.md`).
- **The test chatbot, T2 to T6:** the user's team. Agents fix only what they report.
- **The DPIA and the admin assistant** (Decisions "Admin assistant"): `Eu` ceiling, what stays on-prem, and the *Writes*
  sentence. *Writes* stays off in a real deployment until then.
- **Postponed:** the gold set's scope; the support chatbot's features F1, F2, F5, F9; U1 (pictures) until T6.
- **The NVDA pass** (to-verify row 96), and **to-verify row 79** (`NerMinScore` for the int8 NER model).

## This machine (`~/research/rag`)

- **Memory:** run one heavy thing at a time: one Testcontainers suite, one image build, or the E2E stack. After long
  sessions, `dotnet build-server shutdown`.
- **Docker Desktop** must be running for image builds and Testcontainers (`docker.exe desktop start` from WSL). Its
  start also brings up the user's three **immich** containers: stop them (`docker stop $(docker ps -q --filter
  name=immich)`), never remove them.
- **The Aspire CLI** is at `~/.nuget/packages/aspire.cli.linux-x64/13.6.1/tools/net10.0/linux-x64/aspire`. The NuGet
  cache was emptied once; restored on 2026-12-11 from nuget.org's `aspire.cli.linux-x64` 13.6.1 package (unzip into
  that folder, `chmod +x`).
- **Browser tests** without pwsh: remove the `kalla-e2e-postgres` volume; export
  `DevelopmentVolumes__Postgres=kalla-e2e-postgres Seed__Enabled=true FakeGateway__Enabled=true E2E__Enabled=true`;
  `aspire start --apphost <worktree>/src/Kalla.AppHost --non-interactive`, `aspire wait admin-ui --apphost …
  --timeout 600`; in `tests/e2e`: `npx playwright test --project=pilot --project=accessibility`, then
  `--project=upload`; `aspire stop`, remove the volume.
- **Image checks locally:** Grype 0.121.3 is in the session scratchpad only; install it as `audit.yml` does (sha256
  checked). `python3 -I scripts/audit/audit.py grype <image>=<json>` gives the audit's verdict for one image.
- **WSL's wall clock steps forward** about every 30 s: tests must not compare wall and monotonic clocks.
- **No dev stack runs.** Volumes kept: `kalla-dev-postgres`, `kalla-clamav-db`, `kalla-openwebui-data`,
  `kalla-m25-copy`. `docker system df` counts them as reclaimable because no stopped container references them: **never
  `docker volume prune`**.
- **Parser work:** the local uv is 0.8 (`uv run --frozen`, revert `uv.lock` and the ODF fixtures after runs); trust
  `docker build --target test src/parser`; move `src/parser/.venv` aside before `verify-local.sh`.
- **Subagents:** they can't run git writes here (the coordinator commits); a report waits while their own background
  command runs; tell them to leave nothing running.
- **Worktrees now:** `../rag-design-1216` (#1558) and `../rag-1200-robots-reason` (#1557) are open; `../rag-1528-sim`,
  `../rag-design-1528`, `../rag-1545-lock-order`, `../rag-1529-failed-index` and `../rag-k41-ready` are merged and can
  go (`git worktree remove`). `../rag-dryrun` is not ours.
- **Measuring the releaser:** `FrontierReleaserCostMeasurements` (explicit) now plays one job per URL as the engine does
  and takes about a minute; `KALLA_MEASURE_REPORT=<file>` keeps the report.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.1 released 2026-12-14).
