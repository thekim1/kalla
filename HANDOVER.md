# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`).
**Last release `v0.14.0`** (2026-12-11, tag at `1155a330`, on Fors `v0.15.0`). Branch `main`, remote `origin` =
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
  `ume-nichlas`; `thekim1` may. **Release tags** are `thekim1`'s or the user's, with the user's go-ahead.
- **Accounts:** the session works as `ume-nichlas`. To approve on the user's word: `gh auth switch -u Crotalus`,
  `gh pr review <n> --approve`, switch straight back, squash-merge as `ume-nichlas` with `--match-head-commit`.
  `gh auth status` before every push or post.
- **Push** with `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push …`. No force push; catch
  up with `main` by merging it, not rebasing.
- **One of the session's pull requests runs the heavy CI at a time** (a draft runs only the guard job).
- **A decision for the user** is four alternatives with one recommendation (the question tool).


## State (2026-12-11, evening)

- **Release `v0.14.0`** (thekim1, 2026-12-11): everything since 0.13.0, the security update (#1453, #1443) and Fors
  0.15.0 (#1458); the pin PR #1462 merged. The user chose one release over a 0.13.1 patch: `release/0.13.1` stays on
  the remote as an untagged branch (it can go once nobody needs it).
- **Merged today:**
  - **#1453:** .NET 10.0.16 (GHSA-jhxf-6qff-p2jg), with `Microsoft.Bcl.Cryptography` pinned as Fors does, plus
    filelock 4.3.2, ClamAV 1.4.7, Postgres's glibc and openssl. It also carries a **dated exception** for the aspnet
    base's libc6 (CVE-2026-136270, five .NET images) **until 2026-12-28**: re-pin the aspnet digest in
    `Directory.Build.targets` and drop the lines when Microsoft rebuilds the tag.
  - **#1464** (#1463): the renderer's apt upgrade comes from a dated Ubuntu snapshot (`UBUNTU_SNAPSHOT`), Node from
    NodeSource at an exact version (`NODEJS_VERSION` 26.15.0, checked after the upgrade). A release's build cache had
    kept 0.14.0's renderer on the old packages.
  - thekim1's B-101 (#1457) and #1439 steps 3–4.
- **#1465** (#1454, merged 2026-12-12): the parser's Debian snapshot is 20261209T000000Z (glibc deb13u6, openssl
  3.5.10, dbus 1.16.6), which brought **LibreOffice 26.8.3** (trixie-security replaced 25.2.3 on 2026-11-30). To-verify
  row 71 was re-measured on 26.8 (`plans/work/results/row-71-libreoffice-26-8.md`): every test file converts under
  the 3 GiB limit, as on 25.2. Not covered: large image-heavy DOC/PPT and real municipal files (live block).
- **Release 0.14.1** (user, 2026-12-11): #1454 and #1463's renderer fix, **both merged: ready to prepare.** thekim1 or
  the user tags it; `main` quiet during the dry run (the handbook, *CI and releases*: a `Verify` beside a dry run
  starved it to 370 MiB free on 2026-12-11).
- **Audit on `main`:** dotnet, parser, admin-ui green. The images job is red on the 0.14.0 images: parser and renderer,
  both fixed on `main`; they clear with 0.14.1.
- **Decided today, recorded on the issues:**
  - **#1373 (docling 2.153):** evaluate first. A design session queues a parser item; Dependabot's #1432 is held until
    then.
  - **#1374 (monitoring):** OTLP push. thekim1 agreed with three conditions: `KALLA_OTEL_ENDPOINT` /
    `KALLA_OTEL_TRACES_SAMPLER*` of Källa's own (the `FORS_OTEL_*` fallback only in the joined stack); sampling stays
    with the caller; Källa ships its own example collector pipeline. The gateway metrics to alert on are in their
    comment, and Fors #158 has the runbook's *Alerting*. DoIT's collector, Prometheus or agent is still unconfirmed:
    the item can be written now. Note: today the stack's `FORS_OTEL_TRACES_SAMPLER*` set Källa's sampling as well as
    the gateway's.
- **New flaky issues:** #1455 (B-97 axe in the add-skill drawer; fails on `main` too, 1 in 3), #1456
  (GatewayModelSyncFixture's connect timeout under load, 29 tests at once), #1459 (thekim1: ToolRealmAdditionsTests).
- **Housekeeping done:** the old worktrees and 63 local branches are gone; 67 of our merged remote branches are
  deleted. 88 stopped test containers and 46 old `parser:<hash>` images are removed. Volumes are untouched.

## Next

1. **GitHub issue triage** (the user's focus for the next session): 38 open on 2026-12-11. For each: still true on
   `main`? Close with an evidence comment (allowed, memory *close-issues-approved*), sharpen it, or route it (design
   session / item / waiting). Candidates to look at first:
   - **Possibly done or overtaken:** #1371 (the process notice to the other machine: acknowledged?), #1442 (thekim1
     closed #1449 as a duplicate; are the plans paths fixed by #1439's later steps?), #1427 (the 10-repeat rule: in
     AGENTS.md yet?), #1147 (renderer spike vs Playwright 1.65.1), #993 (docs contradictions after K-7…K-11), #1189 and
     #1190 (B-95 hand-offs), #1260, #1271 and #1314 (UI faults: which are fixed?), #1380 (rolling-update.sh images).
   - **Flaky, not reproduced:** #1200, #1201, #1226, #1273, #1340, #1399, #1409, #1444, #1451, #1455, #1456, #1459.
     The rule: re-run by hand and add the run; an item only when one keeps failing (#1451 is at 2 in 60 under load).
   - **Design session work:** #1376 (PII review steps 2–4: decided 2026-11-21, needs a Decisions entry, design text and
     items), #1374 (write the monitoring item), #1373 (the docling evaluation item), #1421, #1423, #1424, #1434 (a job
     run twice: fencing token), #1436, #1418, #1438, #1379 (restore for Portainer and Kubernetes).
   - **Waiting on others:** #48 (hardware), #1439 (thekim1's steps 5–7).
2. **0.14.1** (above): ask the user whether thekim1 or this session prepares it (the handbook's release steps; one
   dry run with the runners idle).
3. **A-51 (the frontier releaser),** next in the queue. Read: the item, connectors §6.0–§6.6, A-50's ten design
   deviations (#1416's body). Proposed settlements (put to the reviewer, list as deviations):
   - **Run accounting:** keep `CrawlClaims.State` as each claim's open part of its run. The releaser marks every open
     claim of a URL `released` with its one job, and the job sets each claim it serves to `idle`, so `IdleRunsSql` and
     `RunProgress.cs` stay right.
   - **Identity:** `DedupKey` per URL `fetch:{classification}:{urlHash}`; the payload's `SourceId`/`RunId` are the
     *lead* claim's, the one whose `FetchUrl` the request uses (lowest depth, then `ClaimedAt`, §6.2).
   - **Mixed night windows:** release when any open claim may fetch now (window, manual trigger, host `crawlWindow:
     any`) and serve every open claim from that one request (no extra load on the host; a deviation).
   - **Retire** `FetchTopUp`, `fetch.shared_wait` and `Crawl:FetchBatchPerHost` (bootstrap's retired list,
     `KALLA_RETIRED_SET`, upgrade guide).
4. **A design session:** the A-46/47/49/50/54 deviations into the design text; `roadmap.html` (it still lacks the 0.13.0
   and 0.14.0 releases and the ticks since); `plans/platform/repo-and-deployment.md:465` (the renderer row: snapshot
   and Node pin, #1464's hand-off); #1442.
5. **Before 2026-12-28:** check whether Microsoft has rebuilt `aspnet:10.0.16-noble-chiseled-extra` with libc6 8.13
   (re-pin; drop the five exception lines), or decide to renew the exception.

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
- **Worktrees now:** this handover's `../rag-handover-1211` (can go once merged); `../rag-dryrun` is not ours.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`
  (clone of `thekim1/fors`; v0.15.0 released 2026-12-11).
