- **A second hosted tool server, off by default** (#1655): `kalla-mcp-evenemang`, over the municipality's holiday
  calendar. Nothing changes until you turn on its profile `mcp-evenemang` (on Kubernetes its component): no service,
  network, port or firewall opening is added, also where the profile `mcp` is on. It is the only hosted server that
  fetches something from the web: one page, every hour. Only `--hardened` restricts where it can go (the page, the
  sign-in provider and the OTLP endpoint).
- **To turn it on:** an existing realm first needs this release's `rag-additions.tools.json`: copy it over the old one
  in the gateway's additions directory and run the gateway's Keycloak `up` again. The secret stays the same and nothing
  is deleted. On Entra ID, apply `infra/entra` again and assign `Tools.Invoke` on the new registration to `kalla-tools`.
  Then follow [tools](tools.md#the-holiday-calendars-server): the profile, the firewall and the registration. With
  `ca.key` kept offline, put it back in `kalla-certs` for the first start with the profile, since the server gets a
  certificate of its own.
