- **The gateway moves to Fors 0.16.0** (from 0.15.x: a rolling update, no variable to change; Fors's upgrade guide,
  *0.16.0*). The stack file pins its images. If `Chat__GatewayHeadersTimeoutSeconds` is set to less than 60, remove it:
  it now also covers the time until the model begins to answer. **A gateway that runs elsewhere**: update Källa first.
- **Upgrade in one update from 0.9.1 or later.** From 0.9.0 or earlier, update to 0.14.1 first
  ([Portainer](portainer.md#upgrade)): the gateway no longer converts a stack from before the rename to Fors.
- **Replace gateway keys from before the rename first, if the installation is from before 0.9.0.** Keys that begin with
  `ume-sk-` (and the Data API's `ume-dk-`) are refused with `401` after this update, Källa's own credential keys too.
  Find them in the gateway's admin under *Access* by their prefix, or with the query in Fors's upgrade guide. Rotate each
  one and give the new key to its application. For Källa's three keys, *Rotate* with a grace period, delete the file
  `rag-<service>` under `Kalla/` (or `Ume.Rag/`) in `<stack>_integration-secrets` and update the stack (*First deploy* step 7 in
  [Portainer](portainer.md#first-deploy)); a key set as `KALLA_*_GATEWAY_KEY` is changed in that variable.
- The volumes `<stack>_ume-certs` and `<stack>_ume-secrets` are no longer used. Remove them when the stack runs.
