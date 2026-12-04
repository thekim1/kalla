---
id: A-55
status: held
order: 170
waits-on: ["the user's release after a measurement", A-54]
area: connectors
wave: "Held"
---

# A-55 Renderer: an asset cache kept across runs with conditional revalidation (A-13)

- **Held** 2026-11-29 (user, #1135 answer 10): left wave 3. The asset cache lives for the run (connectors §8.3); one
  kept across runs is held until a measurement shows that a run's cold first pages matter, which A-54's burst makes
  cheap.
- **Do:** connectors §8.3 *Asset cache* across runs with conditional revalidation, if the user releases it.
- **Paths:** as A-54.
- **Done when:** set when the user releases it.
- **Waits on:** the user's release after a measurement (A-54's page times); A-54.
- **Read:** connectors §8.3; roadmap *P2 Broaden* (*Held until measured*); `results/a-item-a-13-live-…`.
