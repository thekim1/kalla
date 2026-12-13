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


## State (2026-12-12)

- **Release 0.14.1 was held, then prepared again** (user, 2026-12-12: "hold 0.14.1 til a51 and the db fix is done so it
  can be included"). #1468 (`4b032fbe`) was not tagged. A-51 (#1470) and K-20 (#1479) merged on 2026-12-13, and
  0.14.1 was prepared again from `main` with both (thekim1, on the user's word: release what is on `main`, docs to
  match). It ships the parser's and the renderer's image fixes (#1464, #1465), the crawl releaser and the reused
  database image: the update leaves `kalla-postgres` running. **The tag rule refuses `ume-nichlas` and `Crotalus`**
  ("creations being restricted"): release tags are thekim1's.
- **Issue triage done** (the user's focus): 38 open on 2026-12-11, 31 now (#1476 is thekim1's, from A-51). Each was checked against `main`.
  - **Closed with evidence:** #1371, #1189, #993 (its last line carried to #1442), #1226, #1273, #1399 (flaky, the K-15
    to K-17 fixes have held), #1444 (joined into #1201), #1459 (joined into #1456), #1147 (#1467: the renderer spike is
    retired as a record).
  - **Checked point by point, status tables on the issues:** #1260 (11 of 12 points open; point 10 is not a fault) and
    #1271 (24 of 25 open).
  - **Rewritten or retitled:** #1190, #1314, #1380, #1442, #1201, #1456.
  - **New:** #1469 (every release gives `kalla/postgres` a new image id, so every release restarts the database or
    needs `--with-postgres`; found while writing 0.14.1's upgrade section) and #1472 (the parser's
    `test_a_long_relationship_chain_costs_its_length`, an 8-second bound that took 49 s in the dry run).
- **Decided by the user today, recorded on the issues:** #1147 retire the spike (done); #1380 an item through a design
  session; #1403 `/help` joins the assistant's link list, the settings route stays text; #1423 fixed with A-51; #1434
  and #1455 become items.
- **A-51 and K-20 are done** (#1470, #1479). Their follow-ups: #1482 (the URL list's give-up links its document) and
  #1476 (measure the releaser on a large frontier); #1484 is a new flaky MCP startup test.
- **Flaky sightings in the dry run:** #1340 (second CI sighting, with the failed context reads in the log) and #1201
  (fifth sighting of its cause: it has earned an item).
- **The aspnet base is not rebuilt yet** (checked 2026-12-12:
  `mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra`
  still answers with the digest `Directory.Build.targets` pins).

## Next

1. **After the tag `v0.14.1`:** the pin pull request `release.yml` opens (close and reopen it so its checks start,
   then the user's approval); check that the audit's images job is green and that it scans `postgres:0.14.1` (the
   reused image's new tag, K-20).
2. **A design session**, in this order of use:
   - **Items to write:** #1260 with #1271 (one big item, parts by page group; #1271's point 7 and the design differences
     first), #1314 (the assistant's frame), #1434 (the fencing token: a design question first), #1455 (the B-97 axe
     failure, 1 in 3 on `main`), #1201 (the disposed provider where a host's start must fail), #1380 (rolling update of
     the profile services), #1403 (`/help` in `LIST_PAGES`, admin §18.9), #1373 (the docling evaluation), #1374 (the
     monitoring item, thekim1's three conditions), #1376 (PII review steps 2 to 4: Decisions entry, design text, items),
     #1190 (department audiences and the shared `/mcp` limit), #1379 (restore for Portainer and Kubernetes), #1482.
   - **Text only:** #1421 (the adaptive limit's baseline), the A-46/47/49/50/54 deviations into the design text, and
     the support-assistant case pages' upload types (`plans/cases/support-assistant/02-knowledge-base.md:86-87`,
     `README.md:66` still say `.eml`, `.msg` and macro-enabled Office wait; `UploadEndpoints.Allowed` has them).
     Done on 2026-12-13: #1427, #1442, #1436, the renderer row (#1490); #1418 and #1424 (#1492).
3. **Before 2026-12-28:** check again whether Microsoft has rebuilt the aspnet tag with libc6 8.13 (re-pin; drop the
   five exception lines), or ask the user whether to renew the exception.
4. **Flaky, open and not reproduced:** #1200, #1340, #1409, #1451, #1456, #1472 (#1484 is closed into
   #1201). The rule as before: re-run by hand, add the run, an item only when one keeps failing. #1438 (day
   boundaries) has not failed.
5. **`verify.yml`'s filter:** a file under `tests/spikes/` started the whole backend suite (#1467). Worth leaving out,
   as `docs/` and `handbook/` are.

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
- **Worktrees now:** this handover's `../rag-handover-1212` (can go once merged); `../rag-dryrun` is not ours.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.0 released 2026-12-11).
