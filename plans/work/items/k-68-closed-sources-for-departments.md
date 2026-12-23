---
id: K-68
status: waiting
order: 819
waits-on: [K-60]
area: knowledge
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-68 Closed sources that only some departments or groups can read (#1658)

- **Do:** the second answer to *Who can read these pages today?*, which K-60 refuses: the departments or groups are named, and
  they bind. The knowledge base isn't shared outside its department, and an assistant that links it is offered to
  those departments or groups only, never to an app as a whole. Checked when they are set and when something else changes
  later: a new audience, a wider share, an app without users of its own, a moved department (a move adds shares by itself
  today, `src/Kalla.AdminApi/Organisation/DepartmentMoves.cs`), a narrower answer.
- **Paths:** as K-60.
- **Done when:** a test for each rule and for each way around it, as K-60; the permission matrix; the browser tests locally.
  10 repeats.
- **Waits on:** K-60, and **assistants that can be offered to departments or groups**. Today they are offered to apps only
  (`AssistantAudienceKinds`, the check `CK_AssistantAudiences_Kind`), and a user's departments don't reach Källa through
  Open WebUI until E1 has passed (identity design §9.4; roadmap, *A second department or a group audience*).
- **Read:** the proposal, *Choice 2*; identity design §5, §9.4.
