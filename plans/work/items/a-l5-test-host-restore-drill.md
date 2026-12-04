---
id: A-L5
status: live
order: 220
waits-on: ["test host", "backup target", "key-escrow location"]
area: live
wave: "Live"
---

# A-L5 Test host: deploy and restore drill

- **Do:** deploy the current release behind the municipal proxy; point-in-time restore drill at a realistic size;
  read escrowed keys back.
- **Done when:** health green through the proxy; RPO ≤ 5 min and RTO ≤ 4 h achieved and documented (#90, #129,
  #145, #161); Chromium's sandbox under the host's Docker Engine (#29); the backup and restore of a Portainer
  deployment (Postgres and the Open WebUI volume) written in `docs/portainer.md` and drilled (#995 item 1).
- **Waits on:** test host, backup target, key-escrow location (user).
- **Read:** repo-and-deployment §7.4.
