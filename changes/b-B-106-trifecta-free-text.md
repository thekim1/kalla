- **The lethal-trifecta check fails closed on free text** (B-106): a tool's input schema now takes free text when an
  object schema leaves `additionalProperties` absent or `true`, an array has no `items`, a schema names no type, or a
  string is reachable through `patternProperties`, `prefixItems` or a local `$ref` (`#/$defs/…`, `#/definitions/…`).
  Any other `$ref`, a `$ref` cycle and a schema the walk can't resolve count as free text. An open-world tool whose
  schema isn't closed this way now makes the exfiltration leg true, so publishing an assistant with it may be refused
  with `lethal_trifecta` where it was accepted before.
