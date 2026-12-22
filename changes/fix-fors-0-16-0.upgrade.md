- **The gateway moves to Fors 0.16.0** (from 0.15.x: a rolling update, no variable to change; Fors's upgrade guide,
  *0.16.0*). The stack file pins its images. If `Chat__GatewayHeadersTimeoutSeconds` is set to less than 60, remove it:
  it now also covers the time until the model begins to answer. A proxy of your own in front of kalla-api needs a read
  timeout well above 60 seconds (the examples have 300 to 600): nothing is sent while the model thinks.
- **A gateway that runs elsewhere**: update Källa first, then the gateway. From Fors 0.12.1 or older, it goes to 0.15.1
  before 0.16.0.
- **Portainer: one update from 0.9.1 or later.** From 0.9.0 or earlier, update to 0.14.1 first
  ([Portainer](portainer.md#upgrade)): the gateway no longer converts a stack from before the rename to Fors.
- **An installation from before 0.9.0: replace its old gateway keys before this update.** A key that begins with
  `ume-sk-` (or `ume-dk-`, the Data API's) is refused with `401` as soon as the gateway runs 0.16.0, also during a
  grace period. Search for `ume-` under *Access* in the gateway's admin:
  - **Role *Assigned*** (the keys assistants and knowledge bases run on): do nothing. They are never sent, so they keep
    working, and they can't be rotated.
  - **An application's key:** *Rotate*, and give the application the new key before the update.
  - **Källa's three keys** (`rag-api`, `rag-admin`, `rag-worker`): *Rotate* with a grace period, then delete the file
    `rag-<service>` under `Kalla/` and under `Ume.Rag/`, where they exist, in the volume `<stack>_integration-secrets`,
    and update the stack with its **present** file. On a Compose host, rotate as in
    [the production setup](production-setup.md#gateway-credential-keys). A key set as `KALLA_*_GATEWAY_KEY` is changed
    in that variable. Check that Källa answers, then do this update.
- The volumes `<stack>_ume-certs` and `<stack>_ume-secrets` are no longer used. Remove them when the stack runs.
- **Alerts to Teams or Slack** need outbound HTTPS from the gateway to that service.
