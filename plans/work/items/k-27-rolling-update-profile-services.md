---
id: K-27
status: ready
order: 620
waits-on: []
area: deploy
wave: "Issue triage (user, 2026-12-12)"
---

# K-27 A rolling update also moves the profile services to the new images (#1380)

- **Do:** `deploy/rolling-update.sh` replaces the api and admin slots, the worker and the parser, and leaves
  `kalla-mcp-kommun`, `kalla-openwebui` and `kalla-proxy` on the old image until a plain `up -d` (#1380;
  `docs/zero-downtime-updates.md`, step 3). The script updates the enabled profiles' services too, last:
  `kalla-mcp-kommun` and `kalla-openwebui` one at a time with `--no-deps --wait`; `kalla-proxy` only when its image or
  configuration changed, and then by the way that drops the fewest connections (say which in the pull request: a
  reload, or a replace with the measured gap). The script's last lines name every service and whether it was
  replaced, left as it was, or left for the operator.
- **Paths:** `deploy/rolling-update.sh`, `deploy/tests/compose-rolling-e2e.sh` (the rolling-update test), `docs/zero-downtime-updates.md`,
  `docs/upgrade-guide.md` (*Upgrade procedure*), the design lines in `plans/platform/repo-and-deployment.md` §7.3
  (written by a design branch first, or listed as design deviations).
- **Done when:** the rolling-update test starts a stack with the `mcp` and `openwebui` profiles, runs the script and
  finds every service on the new image, with the requests sent meanwhile answered as the test already asks for the
  slots; the gap of a `kalla-proxy` replace is measured and written in the docs; step 3 of the docs' procedure is
  gone or says only what is left. Closes #1380.
- **Waits on:** nothing.
- **Read:** #1380; repo-and-deployment §7.3; `docs/zero-downtime-updates.md`; Decisions "Upgrades in one step".
