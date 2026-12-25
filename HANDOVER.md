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

## State (2026-12-25)

- **`v0.15.1`** is published and its pins are on `main`. **Nothing is released since:** the user says when (2026-12-23: more
  features first). `main` is green at `b837c112`.
- **On `main` for the next release:** K-66 (#1677); the events tool's deployment, off by default (K-56, #1698); websites
  that aren't open to everyone (K-60 #1707, K-61 #1722, K-62 #1723); a source's new level reaches its documents (K-69,
  #1710); deleted and replaced files, unfinished uploads and refused attachments leave the store (#1715, #1721); *Edit* for
  uploaded files (#1718); more time for the UI tests (#1705).
- **For its release notes and upgrade guide:** closed websites wait for a platform admin's approval after the upgrade; no
  way back to an earlier release once one is approved; sources whose level was changed earlier are fetched again once; files
  left behind by earlier deletes are found in the first week. All of it is in `changes/`.
- **`thekim1`'s session stopped here on the user's word** (2026-12-24: "finish the next 2 tickets then stop"). It has no open
  pull request and no worktree but the old `../rag-k25`.
- **Every deployment is past `0.11.0`** (user, 2026-12-22). One first installed before `0.9.0` can still hold `ume-sk-`
  gateway keys, which Fors 0.16.0 refuses: replaced before the update (upgrade guide, *0.15.0*).
- **When Open WebUI's image is bumped**, check the output filter (chat design §9.4) and its lock-down again: the filter
  relies on what that version does to the text afterwards.

## Next session: start here

1. **Three approved pull requests wait for their author:** #1699 (the browser tests' stack never reaches a real gateway,
   #1695), #1700 (#1676) and #1703 (#1668). They were read against `main` of 2026-12-23: bring them up to date first. Until
   #1699 is merged, start a browser-test stack as under *This machine*.
2. **Before the first sign-in with a credential (K-63):** point 1 of #1724.
3. **The user's answer to #1717:** whether a deleted file's name and uploader go with the file (proposed: yes).
4. **The events tool's live check (K-58)** needs a release before the calendar ends, 2027-01-10, else it waits for the next
   school holiday. The user approves as platform admin, `ume-nichlas` as system owner (user, 2026-12-23). The new package
   `kalla/mcp-evenemang` on ghcr.io must be public after that release: try a pull without a login. The half of K-58 on the
   invented calendar needs no release.
5. **After the next release:** the five CVE-2026-136270 exceptions in `scripts/audit/image-scan-exceptions.txt` can go, if
   the audit is green without them.

## Next

1. **The queue** (`python3 -I scripts/plan-entries.py queue`). The order agreed with the user: K-63, K-64, K-49, K-50. K-65 (the
   single sign-on spike) can run beside them; K-21 is left out (user, 2026-12-14); K-51 waits for the user's word; K-68 for an
   assistant that can be offered to departments. A-55 stays held.
2. **Open issues without an item,** for a design session with the user: #1608 (Kubernetes backup and restore), #1643 (the
   vector extension's update skipped when a stopped update runs again), #1652 (Fors's UI kit), #1661 (a linked tool says
   *not usable* while loading), #1675, #1678 (a listed address that redirects to an unlisted page), #1680 (a link to Fors
   in the key picker), #1682 (pages below a page that keeps answering 5xx), #1688 (pinned Debian packages can leave the
   mirror and break a release build), #1559 (the backend suite's memory), #1701, #1702, #1704 (the architecture page), #1714
   and #1720 (small leftovers of K-69 and #1713).
3. **Not built, and named to the user:** the backup's copy of uploaded files is never pruned, so a file that must be gone is
   removed there by hand (`docs/backup-and-restore.md`).
4. **Flaky, open:** #1200, #1409, #1455 (K-21), #1506, #1555, #1563, #1571, #1633, #1662, #1681. The rule: a hand re-run, the run
   added to its issue, an item only when one keeps failing. `RetrievalTests.Generic_plans…` (#297, not in the gate) depends on
   its class's order.
5. **Fors:** its `Directory.Build.targets` pinned the aspnet build `ec3eec86…` on 2026-12-21; `sha256:d423e62c…` carries
   libc6 8.13 (#1629). Check whether Fors 0.16.0 took it, else tell its side.
6. **Lessons of these days:**
   - **Code that deletes or hides gets a reviewer who is asked to break it, and a second look at the fixes.** Each of the six
     changes had a real fault that every test had passed: a nightly retry that would have deleted a document that answers,
     closed text stored without encryption, stored test answers that came back.
   - **Check an item's premise against the code before it is taken.** K-60 as written would have crawled sources that no
     assistant could use.
   - **"Designed" isn't "built":** `source.reclassified`, the tombstone of a replaced upload and the 24 hours of an unfinished
     one stood in the design documents and nowhere in the code.

## Waiting on the user

- **The live block's inputs.** None has a named owner or date: A1, G1 (the DPIA), U1 (the inventory of the pilot's
  website, A-L1), W1 (Källa and that website's own chat), W2, R1 (the release runner) and the test host
  (`plans/roadmap.md`).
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
