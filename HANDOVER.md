# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`).
**Last release `v0.14.1`** (2026-12-13, on Fors `v0.15.0`; prepared again with A-51 and K-20). Branch `main`, remote `origin` =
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


## State (2026-12-13)

- **Release `v0.14.1` is out** (thekim1, 2026-12-13, tag at `6126e497`; the pin #1489 is merged). It was held on the
  user's word until A-51 (#1470) and K-20 (#1479) were in, then prepared again from `main`: the parser's and the
  renderer's image fixes, the crawl releaser, and the database image reused, so the update leaves `kalla-postgres`
  running. **The tag rule refuses `ume-nichlas` and `Crotalus`** ("creations being restricted"): release tags are
  thekim1's to push. The audit is green on the 0.14.1 images (run 49102596107, dispatched by hand on the user's word).
- **Issue triage done** (the user's focus): 38 open on 2026-12-11, 26 now. Each was checked against `main`; every open
  issue's last comment says where it stands.
  - **Closed with evidence, 2026-12-12 and 13:** #1371, #1189, #993, #1226, #1273, #1399, #1444 and #1484 (joined into
    #1201), #1459 (joined into #1456), #1147 (#1467), #1442, #1436, #1427 (#1490), #1418, #1424 (#1492).
  - **New:** #1472 (the parser's 8-second bound that took 49 s in a dry run) and #1493 (a crawl setting of the wrong
    type saves, and the worker then stops reading the whole section; the runbook warns about it).
- **A design session wrote ten items** (#1491; `plans/work/items/README.md`, *Issue triage*): K-21 to K-25 (the B-97
  accessibility case, the failed-start tests, a URL list's given-up page, the assistant's Help link and its frame)
  come before K-1 by `order`; K-26 is the admin pages' faults as one big item (#1260, #1271); K-27 the rolling update
  of the profile services; K-28 the releaser's query cost; K-29 the docling evaluation; **K-30 (a lease number per
  job, #1434) is `waiting`** for its design lines. Design text changed with them: admin §18.9 (`/help`), §18.2 and
  §19.3 (the page's tab), repo-and-deployment §7.3 (a rolling update never replaces `kalla-proxy`).
- **Three drafted items were withdrawn after their reviews**, each with the open points on its issue: monitoring over
  OTLP (#1374), the `/mcp` limit on a shared store (#1190: Källa has no Redis; the user accepted the doubled limit on
  two slots until it has one) and a restore for the Portainer stack (#1379: the keys, the uploads and the gateway's
  database beside `pg_dump`).
- **Decided by the user on 2026-12-12 and 13, on the issues:** #1147, #1380, #1403, #1423 (with A-51), #1434 (a lease
  number), #1271 point 7 (the *Comment* filter goes), #1190 (above), #1379 (the Portainer stack first, tested).
- **The aspnet base is not rebuilt yet** (checked 2026-12-13: the tag still answers with the pinned digest).

## Next

1. **The queue:** K-21 is next (`python3 -I scripts/plan-entries.py queue`). Nine items are ready; none is claimed.
2. **A design session**, in this order of use:
   - **K-30's design lines:** the lease number in engine §7.5 (the fence statements) and §9.4 (heartbeat, reaper) and
     data-model §4 (the jobs table, the dequeue); then set K-30 `ready` with `roadmap.html`.
   - **Proposals with questions for the user:** #1374 (monitoring: the user's final word, a standalone host's
     `FORS_OTEL_ENDPOINT`, the sampler, the queue-age gauge that is designed but not emitted), #1379 (the restore
     sequence with the escrow set, the uploads and the gateway's database; how the boot test gets data in), #1376
     (personal-data review steps 2 to 4: Decisions entry, design text, items), K-26's excluded points (#1260 points 3,
     6 and 7, #1271's design differences).
   - **Items to write:** #1493 (the crawl section checked on save, by the reader's own rule).
   - **Text only:** #1421 (the adaptive limit's baseline), the A-46/47/49/50/54 deviations into the design text,
     admin §18.5 (K-25's two frame rules, once worded), connectors §8.3 (it says a paused host's subrequests are paced
     one by one; the code refuses them), `docs/tools.md` (the `/mcp` limit is per instance, #1190), and the
     support-assistant case pages' upload types (`plans/cases/support-assistant/02-knowledge-base.md:86-87`,
     `README.md:66` still say `.eml`, `.msg` and macro-enabled Office wait; `UploadEndpoints.Allowed` has them).
3. **Before 2026-12-28:** check again whether Microsoft has rebuilt the aspnet tag with libc6 8.13 (re-pin; drop the
   five exception lines), or ask the user whether to renew the exception.
4. **Flaky, open and not reproduced:** #1200, #1340, #1409, #1451, #1456, #1472; #1201 and #1455 have items (K-22,
   K-21). The rule as before: re-run by hand, add the run, an item only when one keeps failing. #1438 (day
   boundaries) has not failed.
5. **`verify.yml`'s filter:** a file under `tests/spikes/` started the whole backend suite (#1467). Worth leaving out,
   as `docs/` and `handbook/` are.
6. **A lesson for the next design session:** an item written straight from an issue and one answer was wrong three
   times in one day (no Redis, a restore without the keys, a metric that is not emitted). Check the premise in the
   code and the deploy files before the question goes to the user, and have a fresh reviewer read each item against
   them.

## Waiting on the user

- **The DPIA and the admin assistant** (Decisions "Admin assistant"): whether G1 has to name the assistant before a
  platform admin chooses the `Eu` ceiling, and whether anything it sends must stay on-prem; and the assistant's writes
  (the sentence: *it changes only what the signed-in person confirms, as that person, and each change is in the audit
  log with its origin*). The *Writes* switch stays off in a real deployment until the answer. `OnPrem` waits on M2's
  hardware (to-verify #190, #191).
- **The umea.se inventory (A-L1):** the first input of the live block (`plans/roadmap.md`).
- **The NVDA pass (to-verify row 96):** the user's team, with `plans/work/nvda-pass.md`; result in
  `plans/work/results/main-96-<slug>.md`.
- **The gold set's scope:** the "Kommun och politik" slice or the full umea.se crawl (`plans/gold-set/README.md`).
- **The support-chatbot proposal:** F1, F2, F5, F9 are the user's pick; the support assistant's UI is the other team's.
- **To-verify row 79:** whether `NerMinScore` moves for the int8 NER model.
- **U1 (pictures in uploads)** waits for DoIT's files at T6.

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
- **Worktrees now:** this handover's `../rag-handover-1213` (can go once merged); `../rag-dryrun` is not ours.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.0 released 2026-12-11).
