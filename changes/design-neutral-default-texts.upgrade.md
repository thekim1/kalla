- **Umeå kommun's name and addresses are gone from the default values.** Whatever you have saved stays as it is:
  settings, assistants with their instructions, templates. An installation that relied on a default enters its own
  value, best before the upgrade:
  - **Whom the assistants work for:** *Settings → Prompt texts*, *First line*. The default now says *en assistent för
    kommunen*; write your organisation's name there.
  - **Links in answers:** *Settings → Chat*, *Hosts answers may link to*. An empty list meant `umea.se` and
    `*.umea.se`, and now means none: an answer links to the documents it was given, and other links are removed. Add
    the hosts of your own websites.
  - **The crawler's name** was `UmeaKommunBot/1.0` and is `KallaBot/1.0`, in robots.txt too. If a website lets the old
    name in, in its robots.txt or its firewall, keep it with `Crawl__UserAgent="UmeaKommunBot/1.0"` on
    `kalla-worker`.
  - **Open WebUI's sign-in button** says *SSO* unless you have set `KALLA_OPENWEBUI_OIDC_PROVIDER_NAME` or the
    provider name in *Settings*.
- **Look at *Settings → Personal data*, *Our own e-mail domains*:** every installation so far began with `umea.se`
  there. Remove it if it is not yours, or a page with such an address is not flagged.
- **If you run `kalla-mcp-kommun`:** the descriptions of its two tools have changed. Upload its new
  `Contracts/tools.golden.json` as a planned change before the upgrade
  ([tools](tools.md#planned-changes-and-drift)), or the hub turns the tools off until they are approved again.
- Programs that read `owned_by` in `GET /v1/models` now get `kalla`. MCP clients see kalla-api's server as
  `kalla-kunskap`, *Kommunens kunskapsbanker*. On Entra ID the registrations get names without the municipality the
  next time you apply `infra/entra`.
