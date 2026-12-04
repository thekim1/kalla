---
id: A-L8
status: live
order: 250
waits-on: [A-L1, "7 days after A-L1"]
area: live
wave: "Live"
---

# A-L8 `lastmod` sample result

- **Done when:** re-fetched ≥ 7 days after A-L1; `lastmodReliable` set (incremental runs on) or full traversals kept
  (#170).
- **Waits on:** A-L1 + 7 days.
