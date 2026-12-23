# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`). **Last
release `v0.15.1`** (2026-12-23, on Fors `v0.16.0`). Branch `main`, remote `origin` = https://github.com/thekim1/kalla. Lasting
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
- **Read a pull request's newest comments right before merging it.** `thekim1` asks there for a hold while a release is
  tested on `main`: the tag must sit on the tested commit.

## State (2026-12-23, 09:45)

- **`v0.15.1`, a security release** (K-57 #1691, #1692), is tagged; `release.yml` was still running at 09:42. Two reviewers
  broke the output filter, so it was rewritten with one default-deny rule for every answer (chat design §9.4), and Open
  WebUI is locked down as a second barrier. **When its image is bumped**, check both again: the filter relies on what
  that version does to the text afterwards.
- **`v0.15.0`** (2026-12-22) holds everything between `v0.14.1` and #1687. Left out on purpose (user, 2026-12-22): the
  events tool's deployment, closed sources (K-60 to K-65), K-49, K-50 and #1675's two questions.
- **On `main` since `v0.15.1`:** K-66 (#1677), for the next release.
- **K-55** (#1690): the events server reads the real page. While it was tested, runs on one machine fetched that page by
  mistake (at most about 39 requests); the tests now refuse such a start.
- **Every deployment is past `0.11.0`** (user, 2026-12-22). One first installed before `0.9.0` can still hold `ume-sk-`
  gateway keys, which Fors 0.16.0 refuses: replaced before the update (upgrade guide, *0.15.0*).

**The main session of 2026-12-22 to 23** looked for five low-hanging fruits and worked through them:

| # | What | Result |
|---|---|---|
| 1 | Quarantined files were never deleted (#1636) | #1669, in `v0.15.0`: a nightly purge; the blob waits out the blob purge delay |
| 2 | A forced URL-list sync sent validators (#1610); a second personal-data decision was audited but dropped (#1617, #1667) | #1670, in `v0.15.0`; K-66 (#1677): 409 `decision_pending` for a clear and a reject (user, 2026-12-23) |
| 3 | A sign-in page could replace good content (#1660) | K-59 by `thekim1` (#1673), in `v0.15.0` |
| 4 | Stale values in the design documents (#1609) | #1666. **Left:** a check that documented defaults match the code |
| 5 | Answer quality on real uploads is unmeasured | The user's team: about 20 anonymised DoIT tickets in the test panel (T4) |

Found on the way and filed: #1668, #1676, #1695.

## Next session: start here

1. **#1695 before any browser test on the user's machine:** a test stack can reach the real gateway. The safe start is
   under *This machine*. The fix is small: `Start-E2E.ps1` passes its settings as arguments, and the AppHost refuses
   `E2E:Enabled` without the fake gateway.
2. **Two more small faults, found with their fix described:** #1668 (a sync job restored from the backup swallows the
   forced one) and #1676 (a scroll box the keyboard can't reach, which makes the accessibility test fail now and then).
3. **#1645 is approved and not merged** (#1621, a comment's text; worktree `../rag-fix1621`): merge it, or bring it up to
   date first.
4. **After `v0.15.1` is published:** the pull request with its image pins; then the five CVE-2026-136270 exceptions in
   `scripts/audit/image-scan-exceptions.txt` can go, once the audit scans a release on the new base (the main handbook's
   watch list).
5. **The deployments:** the VM's update to `v0.15.1` first, a crawl of umea.se there, then the other stacks (user,
   2026-12-22).

## Next

1. **The queue** is `thekim1`'s unless the user says otherwise (`python3 -I scripts/plan-entries.py queue`). Ready: K-21,
   K-56, K-60, K-65, K-49, K-50 and K-51 (live; waits for the user's word). K-61 to K-64 follow in order; K-58 waits on
   K-56 and the user. A-55 stays held.
2. **Open issues without an item,** for a design session with the user: #1608 (Kubernetes backup and restore), #1643 (the
   vector extension's update skipped when a stopped update runs again), #1652 (Fors's UI kit), #1661 (a linked tool says
   *not usable* while loading), #1675, #1678 (a listed address that redirects to an unlisted page), #1680 (a link to Fors
   in the key picker), #1682 (pages below a page that keeps answering 5xx), #1688 (pinned Debian packages can leave the
   mirror and break a release build), #1559 (the backend suite's memory).
3. **Review `thekim1`'s pull requests and issues as they come:** a fresh-context review of each against the code, and a
   second review of the commits that fix the first's findings; the approval on `main` only on the user's word, asked by
   PR number.
4. **Flaky, open:** #1200, #1409, #1455 (K-21), #1506, #1547, #1555, #1563, #1571, #1633, #1662, #1681. The rule: a hand
   re-run, the run added to its issue, an item only when one keeps failing. On 2026-12-22, at load 20 to 32, a full local
   run also failed `EngineCrawlTests.Two_sources_open_claims_…` (a timeout) and
   `PreviewLearnsProfileTests.A_preview_cancelled_while_it_samples_…`; both passed alone.
5. **Fors:** its `Directory.Build.targets` pinned the aspnet build `ec3eec86…` on 2026-12-21; `sha256:d423e62c…` carries
   libc6 8.13 (#1629). Check whether Fors 0.16.0 took it, else tell its side.
6. **Lessons of this session:**
   - **Check an issue's state again before starting on it:** within a day `thekim1` had queued and built #1660.
   - **A reviewer's hand-off can be the bigger fault:** the review of K-66 found that a lost *reject* leaves personal data
     visible, which the issue had not said.
   - **A count over a shared test database counts other tests' rows:** assert on the test's own source.
   - **CI's .NET SDK (10.0.403) is newer than the local one (10.0.116):** its IDE0005 found an unused `using` that the
     local build let through.

## Waiting on the user

- **The live block's inputs.** None has a named owner or date: A1, G1 (the DPIA), U1 (the umea.se inventory, A-L1),
  W1 (Källa and chat.umea.se), W2, R1 (the release runner) and the test host (`plans/roadmap.md`).
- **The test chatbot, T2 to T6:** the user's team. Agents fix only what they report.
- **The DPIA and the admin assistant** (Decisions "Admin assistant"): `Eu` ceiling, what stays on-prem, and the *Writes*
  sentence. *Writes* stays off in a real deployment until then.
- **Postponed:** the gold set's scope; the support chatbot's features F1, F2, F5, F9; U1 (pictures) until T6.
- **The NVDA pass** (to-verify row 96), and **to-verify row 79** (`NerMinScore` for the int8 NER model).

## This machine (`~/research/rag`)

- **Memory and load:** run one heavy thing at a time: one Testcontainers suite, one image build, or the E2E stack. Other
  projects' sessions use the machine too: look at `uptime` before you trust a timeout. After long sessions,
  `dotnet build-server shutdown`.
- **Docker Desktop** must be running for image builds and Testcontainers (`docker.exe desktop start` from WSL). Its
  start also brings up the user's three **immich** containers: stop them (`docker stop $(docker ps -q --filter
  name=immich)`), never remove them. **Never `docker volume prune`.**
- **No dev stack and no `kalla-*` volume exists** (2026-12-23). `kalla-dev-postgres`, `kalla-clamav-db`,
  `kalla-openwebui-data` and `kalla-m25-copy`, kept according to earlier handovers, were already gone when this session
  first listed them (2026-12-22, 14:44); why is not known. The next dev stack starts empty.
- **The Aspire CLI** is 17.0.2, on the PATH.
- **Browser tests** without pwsh. The user secrets here point at the **real gateway** and win over environment variables
  (#1695), so pass the settings as arguments:
  `aspire start --apphost <worktree>/src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive -- --FakeGateway:Enabled=true
  --DevelopmentVolumes:Postgres=kalla-e2e-postgres --Seed:Enabled=true --E2E:Enabled=true --ClamAv:Mode=off`. **At once,**
  check that `aspire describe --apphost …` lists `fake-gateway`; if not, `aspire stop`. Then `aspire wait admin-ui` and
  `aspire wait parser`; in `tests/e2e`: `npm ci`, `npx playwright install chromium`, `npx playwright test
  --project=pilot --project=accessibility` (21 to 32 minutes); `aspire stop`, and remove `kalla-e2e-postgres` and the
  `kalla-openwebui-data` that the start made.
- **Image checks locally:** Grype 0.121.3 is not installed; install it as `audit.yml` does (sha256 checked).
  `python3 -I scripts/audit/audit.py grype <image>=<json>` gives the audit's verdict for one image.
- **The clocks step back:** WSL's wall clock 0.4 to 0.8 s and Docker Desktop's VM (the test Postgres) about 0.5 s,
  about every 15 s (measured 2026-12-19). Tests must not order rows by a time two statements wrote or trust
  `AvailableAt <= now()` right after an enqueue; order by ids, or move the time back (#1587, #1593).
- **Parser work:** the local uv is 0.8 (`uv run --frozen`, revert `uv.lock` and the ODF fixtures after runs); trust
  `docker build --target test src/parser`; move `src/parser/.venv` aside before `verify-local.sh`.
- **Subagents:** they can't run git writes here (the coordinator commits); a report waits while their own background
  command runs; tell them to leave nothing running.
- **Worktrees now:** `../rag-fix1621` (#1645); `../rag-dryrun` is not ours. The clone's own `main` is behind: pull first.
- **Local files, not in the repository:** `261222_low_hanging_fruits.md` (the five items) and
  `261203_rag_architecture_audit.md`.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.16.0 released 2026-12-22).
