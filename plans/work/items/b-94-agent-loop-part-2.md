---
id: B-94
status: built-live-check-open
order: 300
waits-on: [B-90, B-91, B-92]
area: tools
wave: "P2 wave 3: tools and MCP"
---

# B-94 The agent loop, part 2: server tools and skills in a turn (tools §3.8, §3.9, §6.3, §6.7, §6.11)

- **Code merged** in four parts (#1303, #1305, #1309, #1310): only to-verify #52 is left (the status events in a
  real Open WebUI).
- **Do:** server tools through the hub in the loop; skills included statically within `Settings.Tools.StaticSkillTokens`
  or progressively (the catalogue, `load_skill` with its enum and effects from the next call, `read_skill_file` with
  the `SkillFileCache`); hold-back and Open WebUI `status` events (§6.7, `open-webui` clients only), `: ping` during long
  tool steps; `chat."ToolCalls"` rows (metadata only under history mode `none`) and the daily totals' `ToolCalls`,
  `ToolErrors`, `AgentLimitHits`; the test panel's `usesTools`, `toolCalls[]` and skill inclusion as `admin-console`
  (admin §4.9); the deterministic prompt-injection suite of §11.3; the metrics of §10.
- **Paths:** as B-92, plus `src/Kalla.Tools/**`.
- **Done when:** §11.2's loop cases end to end: a directly linked fee tool called with no skill on the assistant; a
  static skill's tool visible at step 1 and the fee tool's result in the
  answer with citations from the prefetch; a progressive skill loaded, then its tool; parallel calls; a slow server
  hits the bulkhead and the circuit while the answer still comes; status events render in Open WebUI with `source`
  events and `[n]` chips (to-verify #52); every fixture of §11.3 gives its expected outcome.
- **Waits on:** B-90, B-91, B-92.
- **Read:** tools §3.8, §3.9, §6, §11.2, §11.3; chat §9, §12; admin §4.9; to-verify #52.
