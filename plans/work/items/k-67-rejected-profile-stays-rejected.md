---
id: K-67
status: done
order: 822
waits-on: [K-48]
area: connectors
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-67 A rejected site profile is not proposed again (#1650) (#1683)

- **Do:** connectors §5.6 as changed on 2026-12-22 (#1650, its first point only). On a host whose quality drop stays, every
  due re-learning can store the profile an admin has already rejected again, with a new item on Home each week.
  - In the re-learning's commit (`LearnedSiteProfiles.RelearnAsync`), under the profile's row lock: when the learned profile
    equals a `rejected` version that was checked against the version applied now (`Sample.check.againstVersion`), nothing is
    stored. `NextLearnAfter` moves as for any outcome, and the run's entry gets the outcome `rejectedBefore` with the
    rejected version's number. Profiles are compared as the `unchanged` test compares them.
  - A rejected version without a check, or one checked against another version, does not count: once another version is
    applied, the same profile can be proposed again.
  - The run page's card (K-48) says "Yes, with a result that was already rejected as version N. Nothing was proposed." The
    handbook's site-profile text says it.
- **Paths:** `src/Kalla.Worker.Engine/Commands/LearnedSiteProfiles.cs`, `src/Kalla.Pipelines/**` (the result's outcome),
  `contracts/**`, `src/admin-ui/src/components/runs/**`, `src/admin-ui/src/utils/labels.ts`, `handbook/**`, the tests of each.
- **Done when:** worker tests show: rejected, then learned again the same: no version, no Home item, the outcome in the
  report; learned differently: proposed; rejected, another version applied, learned the same: proposed; two rejected
  versions, the older one learned again: not proposed. Vitest covers the card's text. The browser tests run locally. The
  changed test classes pass 10 repeats.
- **Waits on:** K-48 (the card).
- **Read:** #1650; connectors §5.6; K-45's and K-48's pull requests (#1649, #1663).
