- **Tool policy and the tools' pure rules in `Kalla.Domain`** (B-85, #1135): `ToolPolicy.Visible` and `Authorize` over
  `RunPolicyState` and the config snapshot, with tools design §5.1's four layers (server, skill, assistant, client),
  built-ins passing by construction and names sorted; the clearance, result level and residency rules of §5.3;
  `LethalTrifecta.Evaluate` (§5.4); the definition hash over RFC 8785 canonical JSON (§4.4, `icons` and `_meta`
  excluded); model names `{serverSlug}_{toolName}` with the 55 + 8-hex cut (§6.4); `CostEstimate` (the gateway's text
  formula) and `AgentLimits` (§6.5); `SwedishCalendar`. No behaviour changes yet: the tool tables and the hub follow
  (B-86, B-89). `CanonicalJson` moved from `Kalla.Pipelines` to `Kalla.Domain` unchanged.
