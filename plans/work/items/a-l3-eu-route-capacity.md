---
id: A-L3
status: live
order: 200
waits-on: ["the gateway session (EU routes, pilot keys)"]
area: live
wave: "Live"
---

# A-L3 EU-route capacity and initial-load cost

- **Do:** `scripts/capacity/` against the EU embedding and chat routes.
- **Done when:** numbers recorded, with the TTFT p99 of the slowest pilot answer model for a full 16k-token prompt
  (#149); the user told the expected initial-load time and cost for umea.se.
- **Waits on:** the gateway session (EU routes, pilot keys).
- **Read:** performance pass §3.9.
