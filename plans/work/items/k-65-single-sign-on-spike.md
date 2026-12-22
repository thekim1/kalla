---
id: K-65
status: ready
order: 818
waits-on: []
area: connectors
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-65 Spike: a service account at single sign-on, against a Keycloak of our own (#1658)

- **Do:** phase 1c of the proposal, at most three days, thrown away afterwards. A test site behind OIDC and one behind SAML,
  both on a local Keycloak, signed in by the renderer with a service account; Kerberos on paper only. What breaks it (a
  changed page, an extra step, a required second factor, an ended session), what the renderer's request rules would have to
  allow, where the secret and the session would be, and the cost of keeping it alive.
- **Paths:** `plans/work/results/k-65-*.md` only. The spike's code is not merged. No real site and no real account.
- **Done when:** the result file answers *does it work, at what price, and should Källa offer it off by default* with the
  evidence. The user gets the answer before any item is written for it.
- **Waits on:** nothing. Best after K-60, when the rules it must follow exist.
- **Read:** the proposal, *Choice 1*, *Order*; connectors §8.
