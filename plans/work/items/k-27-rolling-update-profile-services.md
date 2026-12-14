---
id: K-27
status: done
order: 620
waits-on: []
area: deploy
wave: "Issue triage (user, 2026-12-12)"
---

# K-27 A rolling update also moves the profile services to the new images (#1380) (#1520)

- **Do:** `deploy/rolling-update.sh` replaces the api and admin slots, the worker and the parser, and leaves
  `kalla-mcp-kommun`, `kalla-openwebui` and `kalla-proxy` on the old image until a plain `up -d` (#1380;
  `docs/zero-downtime-updates.md`, step 3). The script updates the enabled profiles' services too, last and one at a
  time with `--no-deps --wait`: `kalla-mcp-kommun` and `kalla-openwebui` (each a single instance, so a short
  interruption of that service alone, which the script says). **`kalla-proxy` is not replaced by the script**
  (repo-and-deployment §7.3): a two-slot deployment has a reverse proxy of the operator's own in front, since the
  stack's proxy knows one slot of each; where the profile `proxy` runs anyway, the script's last lines say that it is on
  the old image and give the command. The last lines name every service and whether it was replaced, left as it was, or
  left for the operator.
- **Paths:** `deploy/rolling-update.sh`, `deploy/tests/compose-rolling-e2e.sh` (the rolling-update test),
  `docs/zero-downtime-updates.md`, `docs/upgrade-guide.md` (*Upgrade procedure*). The design is repo-and-deployment
  §7.3, changed with this item's design pull request.
- **Done when:** the rolling-update test starts a stack with the `mcp` and `openwebui` profiles, runs the script and
  finds every service on the new image, with the requests sent meanwhile answered as the test already asks for the
  slots; with the profile `proxy` enabled the script leaves `kalla-proxy` running and its last lines name it with the
  command; step 3 of the docs' procedure says only what is left (the proxy). Closes #1380.
- **Waits on:** nothing.
- **Read:** #1380; repo-and-deployment §7.3; `docs/zero-downtime-updates.md`; Decisions "Upgrades in one step".
