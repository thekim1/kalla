# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`). **Last
release `v0.14.1`** (2026-12-13, on Fors `v0.15.0`; `main` is on Fors `v0.15.1` since #1532); `main` is ahead by the
items and fixes of 2026-12-13 to 21. Branch `main`, remote `origin` = https://github.com/thekim1/kalla. Lasting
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

## State (2026-12-21, 16:30)

- **Since `v0.14.1`, `main` has** the items K-1, K-22 to K-33, K-36 to K-42, and the fixes listed in
  the handover of 2026-12-18 (`git log -- HANDOVER.md`) and below. **Not released yet;** release tags are thekim1's.
- **thekim1, 2026-12-19 to 20** (merged without an approving review on record, as the owner may):
  - K-1 (#1586; parts #1588, #1589): *Platform → Health* and every service's heartbeat in `config."ServiceInstances"`.
  - K-26 (#1592; parts #1595, #1598, #1600, #1603): the admin pages' faults from the handbook read (#1260, #1271).
  - K-31 (#1606): monitoring over OTLP; K-32 (#1607): the Portainer stack's tested backup and restore (Kubernetes moves
    to #1608); K-33 (#1615): the personal-data verdicts; K-41 (#1620); K-42 (#1623).
  - #1596 (#1594): the images take the fixes for the image scan's High findings (node in the Playwright driver,
    shadow's CVE-2026-150246).
- **The main session of 2026-12-19 to 21, merged** (each approved as `Crotalus` on the user's word):
  - #1585 (design): K-42 for #1551.
  - #1587 (#1578): tool definitions, approvals and drift observations ordered by the database's clock.
  - #1593 (#1573, #1574, #1575, #1579): four tests no longer trust a clock that steps back.
  - #1611 (#1599): two stale docs lines. #1612 (design): K-1's design lines, K-43, K-44 (#1590, #1591, #1601, #1605).
  - #1614 and #1619 (#1584): a URL fetch enqueued just after its URL's job died gives its claims up; connectors §6.2
    step 4 says any URL fetch job does. #1618 (#1565): the cached libatomic `.deb` carries its version in its name.
  - #1622 (#1580) and #1624 (#1613): a test picks the command by its action; the drift leader's lock key is `0x17`, and
    a test keeps every advisory lock key distinct.
  - **#1625 (design): the self-learning crawl** (`plans/proposals/self-learning-crawl.md`). Research against the code,
    a premise review before the questions (it corrected three premises), seven questions answered with the
    recommended option, Decisions "Site profiles" rewritten, items K-45 to K-51, a fresh-context review whose findings
    were all fixed. The main finding: a re-learning would replace umea.se's hand-checked profile (learning cannot derive
    five of its seven `ignoreQueryParams`) and start a full sync; K-45 stops that.
  - #1629 (design): the .NET images' aspnet base re-pinned to Microsoft's rebuild with libc6 8.13
    (CVE-2026-136270). #1630: the side menu's comment names Health and Tool servers. #1631 (design): this handover.
- **Decided by the user** (four alternatives each; the recommended option every time): 2026-12-19, #1578 (one clock,
  then the observations too) and the four clock tests; 2026-12-20, the triage of #1601, #1605, #1602, #1597, #1599,
  #1590 and #1591, #1584's fix and design line, #1565's follow-up, #1580, #1613; 2026-12-20/21, the self-learning
  crawl's seven questions (`plans/decisions-log/2026-12-20-self-learning-crawl.md`), including the go-ahead for K-51's
  local crawl of at most 300 umea.se pages at the municipal rate, the web editors not told first. 2026-12-21: the five
  libc6 exceptions stay to 2027-01-31 until a release on the rebuilt base (#1629).
- **2026-12-21:** the aspnet libc6 check, due 2026-12-27, done early: Microsoft rebuilt
  `aspnet:10.0.16-noble-chiseled-extra` (`sha256:d423e62c…`, libc6 `2.39-0ubuntu8.13`, read from the image's
  `/var/lib/dpkg/status`), so #1629 (merged) re-pins it. Its five CVE-2026-136270 exceptions stay, to 2027-01-31,
  because the audit scans the last release's images (still on the old base): drop them at the first release on the new
  digest (`plans/work/main-handbook.md`'s watch list; user, 2026-12-21). Fors still pins the earlier build.

## Open at the end of this session (do these first)

1. **thekim1's issues with no answer yet:** #1608 (Kubernetes backup and restore), #1609 (`architecture.md` and
   `backup-stack.sh`), #1610 (a URL-list sync ignores `force` after a restore), #1616 (flaky Vitest on a loaded
   runner), #1617 (a second personal-data decision while the first is queued is dropped), #1621 (`HandbookPages`' stale
   comment); also #1559 (the backend suite's memory, 2026-12-18), whose PRs (#1560 to #1562, #1564, #1566, #1576, #1583)
   merged and which has no comment. Check each against the code, then put the open ones to the user (four alternatives
   each) in a design session; write items or `fix/` branches for what the user chooses.
2. **Dependabot, 2026-12-21:** #1626 (base images: `images/postgres`, `src/parser`), #1627 (npm minor, two
   directories), #1628 (parser minor). Review each (the 7-day rule is suspended in development, Decisions; exact pins
   and digests still), check its CI, and ask the user for the approval by PR number.
3. **Fors:** its `Directory.Build.targets` still pins the aspnet build `ec3eec86…`; tell its side (thekim1) that
   `sha256:d423e62c…` carries libc6 8.13 (#1629).

## Next

1. **The queue** is thekim1's unless the user says otherwise (`python3 -I scripts/plan-entries.py queue`). Ready: K-21,
   K-34, K-35, K-43, K-44, K-45, K-47, K-49, K-50, K-51 (live, ready now). K-46 and K-48 wait on K-45; when K-45 merges,
   a design branch sets them `ready` with `roadmap.html`. A-55 stays held.
2. **Review thekim1's pull requests and issues as they come:** a fresh-context review of each against the code, and a
   second review of the commits that fix the first's findings; the approval on `main` only on the user's word, asked by
   PR number. Before merging, re-read the PR's review state.
3. **Flaky, open:** #1200 (#1557), #1409, #1455 (K-21), #1506, #1547, #1555, #1563, #1571, #1616. The rule: a hand
   re-run, the run added to its issue, an item only when one keeps failing.
4. **Lessons of this session:**
   - **A premise review before the question round pays:** a fresh-context reviewer of the proposal found three wrong
     premises (the manual profile replaced on re-learn, identity churn mistaken for exempt deletion, a planned intranet
     host) before the user chose anything.
   - **The PR's review found what the proposal's didn't:** two items marked `ready` that waited on another, and a
     preview payload that needed a collection and a pipeline version. Check every item's `status` against its *Waits
     on*.
   - **A paragraph-wide rewrap touches bullets you didn't change:** rewrap the bullet you edited, not the list; read the
     diff before committing (two files were restored and edited again).
   - **The nightly audit scans the last release's images, not `main`:** a fix on `main` doesn't lift an image-scan
     exception; it stays until a release carries the fix (#1629, the user's choice of 2026-12-21).
   - **A chiseled image's packages can be read without running it:** `docker create`, then
     `docker cp <id>:/var/lib/dpkg/status`, compare the `Version:` lines; `docker rm` after.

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
- **The clocks step back:** WSL's wall clock 0.4 to 0.8 s and Docker Desktop's VM (the test Postgres) about 0.5 s,
  about every 15 s (measured 2026-12-19). Tests must not order rows by a time two statements wrote or trust
  `AvailableAt <= now()` right after an enqueue; order by ids, or move the time back (#1587, #1593).
- **No dev stack runs.** Volumes kept: `kalla-dev-postgres`, `kalla-clamav-db`, `kalla-openwebui-data`,
  `kalla-m25-copy`. `docker system df` counts them as reclaimable because no stopped container references them: **never
  `docker volume prune`**.
- **Parser work:** the local uv is 0.8 (`uv run --frozen`, revert `uv.lock` and the ODF fixtures after runs); trust
  `docker build --target test src/parser`; move `src/parser/.venv` aside before `verify-local.sh`.
- **Subagents:** they can't run git writes here (the coordinator commits); a report waits while their own background
  command runs; tell them to leave nothing running.
- **Worktrees now:** none of the session's; `../rag-dryrun` is not ours.
- **Measuring the releaser:** `FrontierReleaserCostMeasurements` (explicit) now plays one job per URL as the engine does
  and takes about a minute; `KALLA_MEASURE_REPORT=<file>` keeps the report.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.1 released 2026-12-14).
