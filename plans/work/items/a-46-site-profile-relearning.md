---
id: A-46
status: done
order: 100
waits-on: [A-45]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---

# A-46 Site-profile re-learning, the guardrail and proposals (connectors §5.6, *Applied automatically*, *Re-learning*) (#1404)

- **Do:** re-learn when a run report shows a quality drop (empty-root rate, boilerplate share or text yield moved by
  more than a threshold), at most weekly per host (`NextLearnAfter`); the check on the sample: no page loses more than
  10 % of its main-text words, no page ends empty, the boilerplate share does not rise. A passing profile is applied
  with its effects (§5.6 *Effects of a new version*: the `reprocess`, or the `sync` when `excludedTypes`, `identityRule`
  or `ignoreQueryParams` change); a failing one is stored `proposed` with the check result in `Sample`. The commands
  `approve-site-profile` (applies it, same effects) and `reject-site-profile` (`rejected`), with `decidedBy`, in
  `contracts/jobs/`; tune the thresholds on the fixture corpus.
- **Paths:** as A-45.
- **Done when:** a fixture redesign (the umea.se pages with a new root) triggers a re-learn; a lossy one is stored
  `proposed` with the words lost per page, empty pages and the boilerplate share before and after; `approve` applies it
  and enqueues the reprocess per source with live HTML on the host, `reject` leaves the applied version; a passing
  re-learn applies itself; a second trigger inside the week does nothing; to-verify #159 recorded with the thresholds.
- **Waits on:** A-45. B-101 (the admin side) waits on this item's command contracts.
- **Read:** connectors §5.6, §12.3; engine §12.2 (the plan for a new profile version); admin §4.5 (*Site profiles*),
  §4.7; to-verify #159.
