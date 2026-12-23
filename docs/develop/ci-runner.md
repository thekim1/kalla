# CI runner host

What the machine that runs the CI workflows needs, and what to know when working with the workflows.

**For:** maintainers of the runner host and whoever drives a release.

The self-hosted runners `ume-rag` and `ume-rag2` share one machine and one user (Decisions "CI on the self-hosted
runner for every pull request"). This page lists what that machine needs on a fresh **Ubuntu 26.04**. The workflows
install .NET (`actions/setup-dotnet`), Node (`actions/setup-node`), the Aspire CLI, PowerShell (as a .NET tool) and the
Playwright browser themselves, so they are not installed by hand.

The browser tests run **locally before a push**, not in CI (Decisions "E2E runs locally"): no pull request, push,
release or schedule runs them. `e2e.yml` remains for a run by hand from the Actions tab.

If you do dispatch it, run it **alone**: only when no other workflow is running (`gh run list --status in_progress`).
With `verify.yml`'s backend and renderer jobs on the other runner at the same time, the admin UI's requests failed in
the browser ("The server cannot be reached") although the same commit passed alone.

**One backend job at a time.** `verify.yml`'s `backend` job runs every test project at once, with their containers,
and needs about 12 GB: more than the host has. It runs only on a runner with the custom label `kalla-backend`, which only
`ume-rag` has, so a second backend job waits for the first instead of running beside it. `ume-rag` still takes any other
job, so a backend job also waits while it runs one, and while it is offline. To move the label, add it to the other
runner before removing it from `ume-rag`, so that no job waits for a label no runner has (Settings → Actions → Runners,
or `gh api -X POST repos/<owner>/<repo>/actions/runners/<id>/labels --input -` with `{"labels":["kalla-backend"]}`,
then `gh api -X DELETE repos/<owner>/<repo>/actions/runners/<id>/labels/kalla-backend`).

## Working with the workflows

- **Before a push, run what CI would run for your change** with `scripts/ci/verify-local.sh` (from anywhere in the
  repository; `--base origin/<branch>` when the pull request targets a branch other than `main`, `--plan` to see the
  selection without running it). It reads the change since the merge base (committed or not), runs `verify.yml`'s own
  filter step on it, and runs the guard job's script checks, the build and the backend test projects the change
  reaches through their `<ProjectReference>`s (every project for a change to `Directory.Packages.props`,
  `Directory.Build.*`, `global.json`, `contracts/`, `tests/fixtures/`, `deploy/postgres/`, `Kalla.TestKit` or another
  path the graph doesn't place), the evaluation smoke, the admin UI's lint, typecheck and Vitest, and the grading
  script's tests. Images, the renderer, the deploy checks, the audits and the browser tests stay with CI or with you;
  its last line names them and says whether the browser tests are needed. Exit code 1 when a step failed.
  `scripts/ci/backend-tests.sh Release <project> ...` runs only the named test projects.
- **Repeat a test before you blame the runner.** A test that fails on a pull request that doesn't touch it usually
  fails under load. Repeat its class locally with load beside it, and in batches for a long run:
  `scripts/ci/verify-local.sh --repeat 10 --class '*.<ClassName>' --beside <project> --jobs 2 [--out <dir>]`.
  It prints each test that failed at least once with its failures out of the runs, and a summary line;
  [Local development, *Build and test*](local-development.md#build-and-test) has the options.
- **Before a release, run a release dry run of the commit you will tag**, and fix what it finds. The gate matches the
  exact commit, so the dry run runs on `main` after the release PR has merged, and the tag goes on that same commit,
  with nothing merged in between. A dry run of the release branch doesn't count: the squash merge is a new commit.

  ```bash
  gh workflow run release.yml --ref main -f version=X.Y.Z-dryrun
  git fetch && git rev-parse origin/main   # the commit the dry run runs on: tag this one once the run is green
  ```

  About 13 minutes. Once it is green, the tag run of the same commit skips `verify.yml` and `parser.yml`: its
  `gate` job finds the dry run and says so in a notice. It still builds, boot-tests and publishes the images; without a
  green dry run of that commit it runs everything. The dry run is the only way to run the
  bundle's smoke test (`deploy/tests/release-smoke.sh`) and the Portainer stack's boot test
  (`deploy/tests/portainer-boot.sh`: the release's `compose.portainer.yaml` with the gateway's pinned release, `clamav`,
  `openwebui` and `proxy`) before the tag, and it never reaches the publish job. `-f portainer_boot=X.Y.Z` runs only
  the boot test, against that version's published images; add `-f portainer_upgrade_from=X.Y.Z` to boot that earlier
  release's stack first and upgrade it instead.
- **Actions are pinned by commit SHA** (`uses: owner/name@<40-hex commit> # vX.Y.Z`), and `verify.yml`'s guard job
  (`changes, ownership, doc-refs`) fails on a tag. To move one: take the commit of the release's tag
  (`gh api repos/<owner>/<name>/commits/<tag> --jq .sha`), check it is the release you mean, and change the SHA and
  the comment in every workflow that uses it.
- **The runner has no sudo, no .NET 8 and no `gh`.** A workflow that needs a tool downloads a pinned, checksummed copy
  (as `release.yml` does for Syft and `gh`) or rolls forward (`DOTNET_ROLL_FORWARD: Major` for the net8-only SBOM tool).
- **Reading a failed smoke test:** `gh run view <id> --log-failed` is long; grep `ok:|error:` for the script's own
  lines. An `up --wait` "not healthy within 900s" a few seconds after the start means a one-shot container failed:
  read its log lines.
- **A flaky test can be a real bug:** read the failed attempt's full log (`gh run view <id> --attempt 1
  --log-failed`) before calling it a race.
- **`/tmp` on the runner host is a tmpfs** (half the RAM, about 5.5 GiB), not disk. A tool that unpacks images or
  large archives there fills it and takes the RAM with it: the 0.11.0 tag run's Syft scan left 2.9 GiB behind, and the
  next attempts failed with *no space left on device* and out-of-memory kills of test containers.
  `release.yml` points Syft's `TMPDIR` at `$RUNNER_TEMP` and stops a leftover scan at the start and the end of the
  job; give any new tool of that kind a `TMPDIR` under `$RUNNER_TEMP` too. If a release job dies hard, check the host
  for `syft scan` processes and `stereoscope-*` directories (`/usr/local/sbin/runner-cleanup.sh` prunes old ones).
- `gh pr checks --watch` right after a push returns at once with "no checks reported": wait about 30 s first.
- **Docker's address pools:** both runners share one Docker daemon, and its default address pools hold about 31
  networks. A release's `build` uses about ten at once, `verify.yml`'s backend (Testcontainers) a few more. A cancelled
  or hard-killed job leaves its stacks and networks behind (it skips the scripts' `trap ... down -v`), and once the
  pools are used up a new network fails with `all predefined address pools have been fully subnetted`. Three things
  clean up: the runner-docker-cleanup timer on the host (below); `release.yml`'s `build` and `verify.yml`'s `backend`
  prune unused networks older than 2 hours when they start; and `release.yml` runs `down -v` of its boot tests' projects
  (`kalla-smoke`, `kalla-portainer-boot`, `kalla-portainer-upgrade`, `kalla-odd`) in an `if: always()` step. Check the
  host with `docker network ls | wc -l` (a handful when idle; near 31 is trouble) and `docker ps -a`.
- **Fixed test subnets:** the renderer image test uses `10.214.0.0/24` and `10.214.1.0/24`, the worker's renderer
  container test in `verify.yml` `10.215.0.0/24`, and `deploy/tests/compose-mcp.sh`, by hand, `10.216.20.0/24`. Both
  runners share one Docker daemon, so two renderer jobs at once can collide.

## Packages (once, with sudo)

```bash
sudo apt-get update
# Runner and .NET prerequisites
sudo apt-get install -y git curl ca-certificates tar unzip libicu-dev libssl-dev libkrb5-3 zlib1g
# Docker Engine; the runner user must reach the daemon without sudo
sudo apt-get install -y docker.io docker-compose-v2 docker-buildx
sudo usermod -aG docker "$RUNNER_USER"        # the user the runner services run as; restart the services afterwards
```

Docker must use cgroup v2 with the systemd driver, as on the test host:
`docker info --format 'driver={{.CgroupDriver}} version={{.CgroupVersion}}'` prints `driver=systemd version=2`.

## Docker clean-up timer (once, with sudo)

`scripts/ci/runner-docker-cleanup.sh` removes what jobs left on the daemon, by age, so a job running on the other
runner is never touched: unused networks older than 2 hours, stopped containers older than 6 hours, Testcontainers'
containers older than 6 hours, and the test stacks' Compose projects (`kalla-*`, `fors-*`) whose newest container,
volume or network is older than 6 hours (`docker compose -p <name> down -v`). The runner host runs no deployment of its
own, so every such project on it is a test's. It runs every 30 minutes, beside `/usr/local/sbin/runner-cleanup.sh`
(Syft's leftovers). From a checkout of `main`:

```bash
sudo install -m 0755 scripts/ci/runner-docker-cleanup.sh /usr/local/sbin/runner-docker-cleanup.sh
sudo install -m 0644 scripts/ci/runner-docker-cleanup.service scripts/ci/runner-docker-cleanup.timer \
  /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now runner-docker-cleanup.timer
sudo systemctl start runner-docker-cleanup.service && journalctl -u runner-docker-cleanup.service -n 20 --no-pager
```

Install again after a change to the script. `systemctl list-timers runner-docker-cleanup.timer` shows the next run.

Optionally, give the daemon more, smaller networks: with /24 networks from one /16 pool it has 256 instead of about 31.
In `/etc/docker/daemon.json` (merge with what is there), then restart the daemon when no job runs; it stops every
container, the runners' jobs included:

```json
{ "default-address-pools": [ { "base": "172.17.0.0/16", "size": 24 } ] }
```

```bash
sudo systemctl restart docker
docker network create pool-check && docker network inspect -f '{{(index .IPAM.Config 0).Subnet}}' pool-check \
  && docker network rm pool-check
```

The subnet printed is a /24. The fixed test subnets above (`10.214.*`, `10.215.0.0/24`, `10.216.20.0/24`) are outside
that pool.

## Chromium's system libraries (for `e2e.yml`)

The runner has no sudo, so the workflow only downloads the browser; its shared libraries come from the host. From a
checkout of the repository, with the Playwright version pinned in `tests/e2e/package.json`:

```bash
cd tests/e2e
npm ci
sudo npx playwright install-deps chromium
```

If `install-deps` does not know Ubuntu 26.04 and refuses, install the libraries directly (the Ubuntu 24.04 list
Playwright uses for Chromium; the `t64` names carry over):

```bash
sudo apt-get install -y libasound2t64 libatk-bridge2.0-0t64 libatk1.0-0t64 libatspi2.0-0t64 libcairo2 libcups2t64 \
  libdbus-1-3 libdrm2 libgbm1 libglib2.0-0t64 libnspr4 libnss3 libpango-1.0-0 libx11-6 libxcb1 libxcomposite1 \
  libxdamage1 libxext6 libxfixes3 libxkbcommon0 libxrandr2 fonts-liberation fonts-noto-color-emoji
```

## Check

As the runner user, after one `e2e.yml` run (dispatch it from the Actions tab) (or `npx playwright install chromium` in
`tests/e2e`):

```bash
ldd ~/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell \
  | grep 'not found'
```

prints nothing. A library it still names is the package to add (`apt-file search <lib>` finds it). A missing library
shows in CI as `browserType.launch: Target page, context or browser has been closed` after 0 ms.
