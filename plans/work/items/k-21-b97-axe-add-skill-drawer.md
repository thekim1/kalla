---
id: K-21
status: ready
order: 510
waits-on: []
area: ci
wave: "Issue triage (user, 2026-12-12)"
---

# K-21 The B-97 accessibility case passes every time: the add-a-skill drawer's small control (#1455)

- **Do:** `tests/e2e/specs/accessibility.spec.ts`'s B-97 case fails about 1 in 3 on `main` with one axe violation in the
  *add a skill* drawer, `label-content-name-mismatch` on a `.h-ctl-sm` control, in any theme (#1455). Name the control
  and show whether its `aria-label` and its visible text can differ while the drawer opens (a loading or toggled state).
  If they can, fix the control so its accessible name always contains its visible text; if axe reads it mid-change, make
  the scan wait for the drawer's settled state as `tests/e2e/helpers.ts` already does for colour transitions. No rule is
  switched off and no retry is added.
- **Paths:** `src/admin-ui/src/**` (the skill pages' drawer and the control it renders), `tests/e2e/helpers.ts`,
  `tests/e2e/specs/accessibility.spec.ts`.
- **Done when:** the cause is named in the pull request with the control and the two states seen; `npx playwright test
  --project=accessibility --grep B-97 --repeat-each 10` passes on the local E2E stack (FakeGateway, seed) in the three
  themes; the whole `accessibility` project passes once; a screen-reader name check of the control (its name read out
  matches what is shown). Closes #1455.
- **Waits on:** nothing.
- **Read:** #1455; admin §5.12 (*How a change is checked*); `tests/e2e/README.md`; the main handbook, *Browser checks
  and this harness*.
