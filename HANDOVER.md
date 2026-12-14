# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`).
**Last release `v0.14.1`** (2026-12-13, on Fors `v0.15.0`); `main` is ahead by the items and designs of 2026-12-13 and 14. Branch `main`, remote `origin` =
https://github.com/thekim1/kalla. Lasting knowledge is not kept here: how we work, lessons, known gaps, how-tos and
the dated watch list are in [`plans/work/main-handbook.md`](plans/work/main-handbook.md).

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


## State (2026-12-14)

- **Release `v0.14.1`** (thekim1, 2026-12-13) is the last release. Since then `main` has the items **K-22, K-23, K-24,
  K-27, K-30, K-36 and K-37** (all thekim1's), the fixes for #1493, #1509 and the flaky tests #1340, #1438, #1451,
  #1456 and #1472, and seven design PRs of the main session. **The aspnet base is not rebuilt yet**: the tag still
  answers with the pinned digest on 2026-12-13.
- **The design session of 2026-12-13 and 14 finished its list.** Each question was asked as four alternatives with
  one recommendation, after the premise was checked in the code and `deploy/`. Each change had a fresh-context review
  against the code, plus a second review of the commits that fixed what the first one found:
  - **#1504:** K-30's lease number, in engine §7.5 and §9.4 and data-model §4.
  - **#1507:** four proposals, every answer the recommended one:
    - monitoring over OTLP: Decisions "Monitoring", **K-31**;
    - the Portainer stack's tested backup and restore: Decisions "Postgres hosting", **K-32**;
    - the personal-data review's steps 2 to 4: Decisions "Personal data", **K-33 to K-35**;
    - #1260 points 3, 6 and 7, folded into K-26.
  - **#1508:** the A-46, A-47, A-49, A-50/51 and A-54 deviations written into the design. #1421's batch-size bands
    became **K-36**, now done. A-46's boilerplate rule follows the code.
  - **#1510:** crawled pages count towards `persistent-failure` (#1505, **K-37**, now done), and `.markdown` uploads
    (**K-38**).
  - **#1522:** a stale execution's failure-count reset and abandon write nothing (#1519, **K-39**).
- **Decided by the user, 2026-12-13 and 14** (the recommended option each time, except where noted):
  - the decisions above;
  - Open WebUI's chat backup stays with the data protection officer and the DPIA (G1, W2; to-verify 185);
  - **postponed:** the gold set's scope (the slice, or the full crawl);
  - **not now:** the support chatbot's open features (F1, F2, F5, F9);
  - **the queue stays with thekim1**: this session took no item.
- **Open:**
  - 16 issues, each with a last comment that says where it stands.
  - Dependabot pull requests:
    - #1515 (NuGet group) fails `TemplateTests`: `templates/mcp-server/Directory.Packages.props` needs the three new
      pins on its branch.
    - #1513 (parser group) brings docling's table change and is held for K-29. Its `LICENSES.md` also needs
      regenerating.
    - #1511 passed on a hand re-run (flaky, recorded as #1524).
    - #1512 and #1514 are green.

## Next

1. **The queue** (`python3 -I scripts/plan-entries.py queue`) is thekim1's unless the user says otherwise. K-21 is next
   by `order`. Ready: K-21, K-25, K-1, K-26, K-28, K-29, K-31, K-32, K-33, K-38 and K-39. K-34 and K-35 wait on K-33.
   By value (the roadmap analysis of 2026-12-13): K-33 then K-34, K-32, K-26, K-31.
2. **Review thekim1's pull requests and issues as they come**:
   - a fresh-context review of each against the code;
   - the approval on `main` only on the user's word, asked by PR number with the question tool;
   - a decision the user must make goes to them as four alternatives with one recommendation, after the premise check.
3. **The crawler and self-learning** (the user asked on 2026-12-14). Most of what is left is measurement on the live
   crawl (A-L4), to-verify rows:
   - 137: site-profile learning on umea.se;
   - 159: the re-learn thresholds;
   - 160: the preview's deadline for a new host;
   - 170: `lastmod`'s reliability;
   - 101: the ingestion targets;
   - 92: IPv6 on the crawl network;
   - 94: the about-page URL and robots.txt, the web editors' answer.

   Code that waits on nothing:
   - **K-28**, the releaser's query cost;
   - **K-39**;
   - **the crawl run report's missing sections.** Connectors §5.4's table lists failures by reason, exclusions, traps,
     duplicates, short pages, noise and deletions as not built. The code writes completeness, verdict, removal checks,
     demotions and site profiles. Check first whether the admin's run page derives any of them from run items.

   The report is the one proposed to the user as an item. Ask it as four alternatives, then write the item.

   Later (designed, unbuilt): the report's Crawlee extras, the impact preview's removed-document count, `fetchMode`
   `auto`, the render replay check, shadow roots and iframes. A-55 is held.
4. **Before 2026-12-28:** on 2026-12-27, check `aspnet:10.0.16-noble-chiseled-extra`'s digest
   (`docker buildx imagetools inspect …`). If it is rebuilt, re-pin and drop the five CVE-2026-136270 lines in
   `scripts/audit/image-scan-exceptions.txt`; if not, renew them to 2027-01-31 (user, 2026-12-13; the main handbook's
   watch list).
5. **Flaky, open:**
   - #1200, #1409, #1455 (K-21), #1506 and #1524;
   - the rule as before: a hand re-run, the run added to its issue, and an item only when one keeps failing.
6. **`verify.yml`'s filter:** a file under `tests/spikes/` started the whole backend suite (#1467). Worth leaving out,
   as `docs/` and `handbook/` are.
7. **Lessons of this session:**
   - The premise checks before each question, and the fresh reviews after each change, caught real errors every
     time: a restore test that needed a sign-in provider, a broken table row, a claim on #1505 that was half wrong, an
     SQL guard that did not fit a CTE. Keep both steps.
   - A script that edits Markdown (rewrapping, `roadmap.html`'s entries) needs its output read before the commit: it
     broke a table row and put item bodies into titles once.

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
- **Worktrees now:** this handover's `../rag-handover-1214` (can go once merged); `../rag-dryrun` is not ours.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.0 released 2026-12-11).
