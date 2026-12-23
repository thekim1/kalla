# Sources that need a sign-in

> **Status:** **decided** (user, 2026-12-22, #1658): every question below was answered with the recommended option (a), and
> every *Choice* with its option A; the order of *Choice 2*'s answers was settled on 2026-12-23 (*As built first*).
> Decisions "Sources that need a sign-in"; items K-59 to K-65 and K-68. Until an item moves its
> part into the design documents, this page is that item's design, and its rules bind.
> **Scope:** how Källa can take in websites that need a sign-in, for any organisation that runs it; what must hold for
> access; what the admin decides, and what Källa warns about or refuses. Replaces the sketch SA-8 in
> [`../cases/support-assistant/06-gaps.md`](../cases/support-assistant/06-gaps.md).

Code references are to `main` at `f164eea9`, read, not run. **[A]** marks an assumption or a judgement. Sizes: **S**
is one small pull request, **M** an item of a few days, **L** a big item in three or more parts. Paths under
`Connectors/` are in `src/Kalla.Worker.Connectors/`.

## Summary

1. **The sign-in is the easy half; access is the hard half.** Källa has no permissions per document. Everyone who may
   use the knowledge base gets answers from everything the crawl's account can read. So the first thing to build is a
   mark, **closed source**, with rules that follow the content; the sign-in methods come on top of it.
2. **The best route is a door for the robot,** opened by the site's owner: the site lets Källa's server in by address,
   by a key in a header, by HTTP Basic, by a token or by a client certificate, to the parts Källa may read. It works
   for a site behind single sign-on too, because the robot does not go through the single sign-on at all.
3. **Signing in to single sign-on as a robot is possible but fragile.** It is worth a time-boxed test early, not a
   promise. It stays off by default, and needs a service account that the identity provider's owner has approved.
4. **Källa should never automate** a person's own account, MFA, BankID, SITHS or other e-identification, CAPTCHAs, or
   a session cookie copied from somebody's browser.
5. **The source's admin decides the content.** A platform admin approves the connection once: which site, which
   account, whose consent. Källa blocks a few things (never `public`, never a credential to another host), asks for
   confirmation on a few, and only informs about the rest.
6. **Some weaknesses in today's crawler should be fixed whatever is chosen**, first that a sign-in page can be stored
   as content and that a site which starts to need a sign-in can lose documents (*What the code does today*).

## What the code does today

**Fetching.** One HTTP client serves all crawling: no cookies, no proxy, no automatic redirects
(`Connectors/Egress/CrawlHttpClient.cs:30-40`). `HttpFetcher` follows at most five hops itself and checks each against
the egress guard, robots.txt and, for a crawl, the scope; https to http is refused
(`Connectors/Http/HttpFetcher.cs:148-203`). Private addresses are refused unless the deployment lists them
(`Connectors/Egress/CrawlOptions.cs:17-21`).

**What happens at a sign-in wall** depends on how the site shows it:

| The site answers | Crawl | URL list |
|---|---|---|
| 401 or 403 | failed; the content stays, but is proposed for deletion after 4 runs and 14 days (`Connectors/Deletion/DeletionProposals.cs:34-72`) | the same |
| A temporary redirect to another host, or a `<meta http-equiv=refresh>` within 5 s, which counts as one | skipped, `redirect.out_of_scope` (`Connectors/Http/RawContentWriter.cs:186-187`) | **followed to any host**, because a list has no scope check (`Connectors/UrlList/UrlListConnector.cs:141-142`); **the sign-in page is stored and processed**, then removed at the end of the run as not listed |
| A permanent redirect (301, 308) to another host | `http.moved_out_of_scope`: a deletion candidate at once | followed, as above |
| A redirect to a sign-in page inside the scope | **stored as a document**, unless the address matches `**/login*` or `**/logout*` (`src/Kalla.Pipelines/Sources/SourceSettingsRecords.cs:115`) | stored, then removed, as above |
| 200 with a sign-in form at the page's own address | **stored, and replaces the page's good content**. Nothing looks for a sign-in form. Only a site that shows the same form for every address, made-up ones too, is caught, by the soft-404 check, on an `http` crawl (`Connectors/Crawl/SoftNotFound.cs:9-22`) | **stored, replaces the good content** |

Three things follow:

- **A wall can delete content.** A page reached by a link and skipped is not counted as failed, so after a complete
  traversal it is a `not-seen` candidate (`src/Kalla.Worker.Engine/Engine/CrawlSourceRunner.cs:82-96`), although
  connectors §3.2 says a sign-in wall is "never a deletion". The same goes for every page below a start page that is
  skipped. The deletion guard stops it only from 5 documents *and* above 20 %
  (`Connectors/Deletion/DeletionGuard.cs:83-86`), so a section behind a new wall, or a small source, goes silently.
- **The preflight says all is well.** It follows a redirect to any host and reports `http.200`
  (`src/Kalla.Worker.Evaluation/Preview/Preflight.cs:258`, `:298`).
- **A robots.txt answered with a sign-in page** reads as "no rules" (`Connectors/Robots/RobotsCache.cs:120-127`).

**Sharing between sources.** All sources at one level share one frontier, with the key (level, URL): one request
serves every source that claims the page (connectors §6.2; `Connectors/Persistence/PostgresCrawlStore.cs:45`). Raw
content is stored once per `raw/{level}/{contentHash}`, write-once (`Connectors/Http/RawContentWriter.cs:112-117`),
and the hash leaves out noise such as session tokens. With a sign-in on one of two sources this sharing would hand
signed-in content to a source that never signed in, or the reverse. Site profiles and parse observations are also
shared per level and host.

**The renderer** gives each page a fresh browser context with that page's own cookies, thrown away afterwards; every
request goes through the worker (connectors §8.3). The worker passes on what the browser sends, cookies only from the
same page. Before any credential passes there, headers and bodies must be dropped at every change of host (RFC 9110
§15.4 recommends it). A `POST` is let through to the page's own host only, so a browser sign-in across two hosts cannot
work today.

**Who reads the content.** An assistant's audience decides who may chat
(`src/Kalla.Domain/Access/AccessPolicy.cs:93-122`); its knowledge bases are not checked per user. Sharing lets another
department's assistant link the knowledge base and choose that audience (Decisions "Organisation"). An `integration`
app is one subject for all its users. `internal` content can reach an MCP client raised to `internal` (Decisions
"Tools and MCP"). Anonymous users reach only `public` (`AccessPolicy.cs:199`). Whoever holds `Edit` may lower a level
when nothing else conflicts (`src/Kalla.AdminApi/Collections/CollectionEndpoints.cs:96-136`, `:442-461`).

**Who can aim the crawler.** Preflight and preview reach what the deployment allows, by design, and their output is shown
to editors. A site that trusts Källa's server address therefore trusts every editor of the installation, until hosts can
be reserved (*Choice 3*).

**Logs.** Outgoing spans drop host, port and query and keep the path
(`src/Kalla.ServiceDefaults/Extensions.cs:125-135`), and an address with a user name and password in it is refused
(`Connectors/Egress/EgressGuard.cs:225-228`). A secret in a path or a stored page address would still show.

**Secrets.** Three patterns exist: files under `/run/app-secrets` made by the bootstrap or a Kubernetes secret; values
an admin types, encrypted in the database with Data Protection
(`src/Kalla.Infrastructure/Security/SettingsSecrets.cs`); and data keys wrapped by a named master key
(`src/Kalla.Infrastructure/Blobs/KeyProvider.cs:10-25`). The worker has the blob master keys, but not the Data
Protection certificate (`deploy/portainer/compose.portainer.yaml:1622`). The master keys are in the escrow set by name
(`deploy/escrow-keys.sh:98`).

## How others do it

| Product | Sign-in for websites | Permissions |
|---|---|---|
| [Onyx](https://docs.onyx.app/admins/connectors/official/web) | documented as none: "It reads only what a signed-out visitor can reach". The code has one OAuth client for the whole deployment (`backend/onyx/utils/playwright_fetch.py:174`) | per-document only in its own connectors, in the paid edition ([`onyx.md`](../../platforms/onyx.md) §3.2) |
| [Eneo](https://github.com/eneo-ai/eneo) | HTTP Basic, encrypted, bound to the site's origin (`websites/domain/http_auth_credentials.py`) | none: access to the space decides ([`eneo.md`](../../platforms/eneo.md) §3) |
| [Glean, Website](https://docs.glean.com/connectors/native/website/) | Basic, bearer, custom header, cookies, NTLM; sent only to addresses that match a pattern, checked again after each redirect. No sign-in for rendered pages | "does not enforce or propagate" the site's permissions |
| [Microsoft 365 Copilot, websites](https://learn.microsoft.com/en-us/microsoft-365/copilot/connectors/enterprise-web-connector) | Basic, SiteMinder, OAuth client credentials; not SAML or forms. The [on-premises version](https://learn.microsoft.com/en-us/microsoft-365/copilot/connectors/enterprise-web-connector-onprem) adds Windows and, as a preview, SAML by filling in the form | visible to "Everyone" only |
| [Amazon Kendra](https://docs.aws.amazon.com/kendra/latest/dg/data-source-v2-web-crawler.html) | Basic, NTLM/Kerberos, form and SAML, the last two by filling in fields the admin points out by XPath; secrets in a vault | not looked at |
| [Elastic crawler](https://github.com/elastic/crawler/blob/main/config/crawler.yml.example) | Basic or a raw header per domain; refused without https unless allowed | not looked at |
| [Scrapy](https://docs.scrapy.org/en/latest/topics/downloader-middleware.html), [Crawlee](https://crawlee.dev/python/docs/guides/logging-in-with-a-crawler) | libraries: Basic with a required domain "risks leaking credentials to unrelated domains"; a kept browser session | not their task |
| [Azure AI Search, SharePoint](https://learn.microsoft.com/en-us/azure/search/search-indexer-sharepoint-access-control-lists) | through Graph, not a crawl | copies a subset of the ACLs; "stale indexed grants can persist" |

The pattern: headers, Basic and tokens are normal; single sign-on is absent, a preview, or form filling; **no website
crawler carries the site's permissions over**; permissions come only through a system's own API, and then they lag.

## The kinds of sign-in

"Common" is a judgement about Swedish municipalities [A]. "Unattended" is whether a robot can do it night after night.

| Kind | Common | Unattended and legitimate | The site's owner must | Källa |
|---|---|---|---|---|
| Server address allowed (IP allow-list, or a bypass in the proxy) | very | yes, the most stable; protects nothing against others on that address | open the address, limit the paths | **yes, first** |
| Fixed header or API key | some | yes | add a rule in the proxy or CMS | **yes, first** |
| HTTP Basic | older systems, test sites | yes, over TLS | create an account | **yes, first** |
| OAuth client credentials (bearer) | newer systems and APIs | yes, the standard for machines | register a client and accept its token | **yes, second** |
| Client certificate (mTLS) | proxies, between authorities | yes; expiry must be watched | trust the certificate | **yes, second** |
| Kerberos or NTLM (Windows sign-in) | intranets on a domain | yes for Kerberos with a keytab; NTLM is being phased out [A] | create a service account | later; Kerberos only |
| Form sign-in on the site itself | some CMS and suppliers | works until the form changes | create a service account without MFA | after a test, off by default |
| OIDC or SAML single sign-on, service account | **very, for intranets** | possible, fragile: needs an account the identity provider lets in without MFA, and breaks when its pages change | approve the account, limit it to one application and one address | **a door first**; else after a test, off by default |
| Session cookie copied from a browser | – | no: it is a person's session, short-lived, and gets round MFA | – | **never** |
| A person's own account | – | no: the person's rights become everyone's, and the site's log names the wrong person | – | **never** |
| MFA codes, BankID, SITHS, Freja, CAPTCHA | very, for people | no: they exist to prove that a person is there | – | **never** |

[Microsoft's
guidance](https://learn.microsoft.com/en-us/entra/identity/conditional-access/howto-conditional-access-policy-all-users-mfa)
is to leave service accounts out of the MFA rule for people, and to replace them with managed identities where scripts
use them. Such an exception is the identity owner's decision, never something Källa works around.

## Choice 1: how a site behind single sign-on gets in

Its first page is often a redirect in HTTP or in HTML to an identity provider on another host, then a form post back
and a session cookie. Four routes:

| | Route | For | Against |
|---|---|---|---|
| **A** | **A door for the robot** (recommended): the owner's proxy or CMS lets Källa in by address, header, Basic, token or certificate, for chosen paths | no password for the single sign-on; the owner limits the content; stable; small in Källa | the owner has to do something; not every hosted CMS can |
| B | The content by another way: the CMS's API, an export, a feed, scripted uploads (SA-9 with SA-11) | no crawl; can give clean text and dates | needs a script or a connector per system; citations need the page's address |
| C | Källa signs in as a service account in the renderer | works without changes to the site | fragile; needs an account without MFA; a wide secret; L |
| D | Källa signs in with Kerberos at the identity provider, without a browser | no password form to break | needs a domain account, a keytab and a provider that offers it [A]; L |

**Recommended: A now, B as the second way in, and C tested early.** A site behind single sign-on then has a real route
in the first phase that ships a credential. The test of C is a short spike against a Keycloak realm of our own, so
that the answer "it works, at this price" or "it does not" exists before an organisation has to depend on it.

**When A is not possible, be honest about C.** It breaks when the identity provider changes its page, adds a step
("stay signed in?"), requires MFA for the account, or flags a robot's sign-in as a risk. It would need the renderer to
allow a `POST` to the declared identity host during the sign-in, and only then.

**A short guide for the admin** (in the docs and beside the source form):

1. Is the content in SharePoint or another system with an API? Use that connector when Källa has one (SharePoint is
   planned, connectors §14).
2. Can the site's owner let Källa's server in, for just the pages you need? Ask for that. It is the best route.
3. Can the owner give Källa a key, a machine account or a certificate? Use it.
4. Can the pages be exported, or are they few? Upload them.
5. Only single sign-on, and nobody can open a door? Talk to the identity provider's owner about a service account.
6. Only with BankID, SITHS or a code from a phone? Källa can't take it in.

## Choice 2: who may get answers from it

A **closed source** is one whose site is not open to everyone: any sign-in method, *and* a site that lets Källa in by
address. The admin says so; Källa sets it itself when a credential exists. A knowledge base with a closed source is a
closed knowledge base until the source is deleted and its documents are purged.

| | Rule | For | Against |
|---|---|---|---|
| **A** | **The site's own audience is stated, and binds** (recommended) | the reach follows the site's | the admin must know it; coarse |
| B | As today: level and sharing only, with a text | nothing to build | an intranet section for managers can reach everyone |
| C | Closed knowledge bases are never shared and only for the own department | simple, safe | stops the normal case, an intranet for all staff |
| D | The site's permissions per page | right in principle | L or more; see below |

With **A** the admin answers *Who can read these pages today?*

- **Everyone who works here** → sharing works as for any `internal` knowledge base.
- **Some departments or groups** → the knowledge base is not shared outside its department, and an assistant that
  links it must have an audience of departments or groups, not an app that is one subject for all its users.
- **It differs from page to page, or I don't know** → refused, until the scope or the account is narrowed.

Whatever the answer: **never `public`.** The level of the source and the knowledge base is `internal` or higher, and
neither can be lowered. This also keeps out anonymous users and unencrypted files (`public` files are not encrypted).
**MCP is off** for a closed knowledge base until a platform admin turns it on, since the text then goes to another
product's model.

**As built first** (user, 2026-12-23): K-60 accepts *everyone who works here* only. The rule for *some departments or
groups* needs an assistant offered to departments or groups, and today an assistant can be offered to apps only: a
user's departments don't reach Källa through Open WebUI before E1 (identity design §9.4). Such a source could be crawled
but never answer in chat, so it is refused until then (K-68). All three answers are shown, and a refused one says why.
Not chosen: the rule as first written; department audiences before anything else; an admin's word on who can open each
app, which Källa can't check.

**Per-user content.** The robot sees the pages as its own account: "My pages", notices for its unit, names in the
header. Exclude such pages; the account should belong to no unit. **Permissions per document (D)** would need each
page's readers (a website does not tell; Graph does in part), every user's groups, a filter in every search, and a
fast way to take access back. Only worth designing with a connector that can read permissions, and for clients with
per-user identity.

## Choice 3: who decides and approves

| | Who | For | Against |
|---|---|---|---|
| **A** | **The source's admin decides the content; a platform admin approves the connection once** (recommended) | the user's direction, plus a second pair of eyes on the account and the consent | a wait at the start |
| B | The source's admin alone, with an attestation | fast | one person gives a wide account to everyone |
| C | A platform admin does all of it | one gate | the wrong person judges the content |
| D | Two admins for every change | strict | a queue; people click without reading |

- **Alone** the source's admin (`Manage`, not `Edit`) chooses start pages, scope, schedule and exclusions inside the
  approved hosts, replaces the secret for the *same* account, pauses, and deletes.
- **A platform admin approves** the hosts, the method, the account's name and the consent. A new host, account or
  method, or a wider stated audience, needs a new approval. Where the only platform admin made the source, the
  approval is their own and marked so.
- **The attestation** records who, when and what: the account is a service account with read rights only; who at the
  site's owner agreed, and when; who can read the pages today. It is in the audit log and on the source page.
- **It lasts 12 months.** Home reminds 30 days before. After that the crawl stops and the answers go on with a note to
  the admin; after 90 more days the knowledge base's closed content leaves the index until somebody renews it.

**An approved closed host belongs to its sources.** No other source, preflight or preview may fetch it, signed in or
not. That closes the hole where one department's open door serves every editor.

## Choice 4: where the secret lives

| | Place | For | Against |
|---|---|---|---|
| **A** | **In the database, wrapped by a master key of its own** (`rag-source-credentials`) through the key provider (recommended) | the admin can set it in the UI; admin and worker have the key provider already; follows to a key vault later (Decisions "Key service"), where the admin may only wrap | one more key in bootstrap, Kubernetes and escrow |
| B | In the database with Data Protection | the pattern of the setup wizard | the worker would get the certificate that also opens sessions and keys |
| C | A secret file per source, named in the deployment | never in the database | every new source and rotation needs the operator |
| D | An external vault only | strong | no small installation has one |

- A table of its own (`SourceCredentials`), never the settings JSON. The settings and the job payloads carry only an
  id, so the secret is not in audit rows, job rows, exports, previews or the admin assistant's tools.
- **Write-only:** the UI shows method, account name, hosts, who set it, when, last use and expiry. Never the value,
  not to platform admins either.
- Bound to the source and its hosts: changing the hosts requires typing the secret again.
- Replaced in one step, with a test sign-in before the old one is dropped. Deleted with the source at once, not after
  14 days. Old backups hold it, encrypted, until they expire, so the advice is to turn off the account at the site
  too.
- A restore needs the escrowed key. Without it the sources stop and ask for their secrets again; nothing else is lost.
- Security events for *set*, *replaced*, *removed*, *refused* and *signed out*, without values.

## The crawl itself

- **The credential goes only to exact approved hosts, over https,** never to a subdomain by pattern. Each redirect hop
  is checked again, and at any other host the crawl stops with *signed out*. The worker adds it as the request leaves,
  so the browser in the renderer never sees a key; `Authorization` and `Cookie` are dropped at every change of host.
- **A partition per closed source** in the frontier, the fetch jobs, the raw content and its links: (level, source,
  URL) and `raw/{level}/{source}/{hash}`. A page two sources need is fetched twice; that is the price. Embeddings stay
  shared by text hash: only a source that already has the text can hit them. Profiles hold selectors, not text, and
  can stay per level and host, but learning samples only within the closed source, and its sample addresses are shown
  only to those who may see the source.
- **`GET` is not always harmless.** RFC 9110 §9.2.1 names `page?do=delete` and automated crawls in the same breath.
  The real protection is an account that can only read. On top: a fixed exclusion list for signed-in crawls (sign-out,
  delete, remove, approve, subscribe, edit, `action=`, `do=`, in Swedish too), which the admin can extend but not
  empty; and no `POST` from rendered pages unless the source allows named paths.
- **robots.txt** is honoured as everywhere. It "is not a form of access authorization" (RFC 9309 §1), so it is never
  read as the owner's consent; the owner can use it to steer the robot.
- **The site's log** shows one account reading everything, often at night. The owner should know the User-Agent, the
  address and the hours, or an alarm goes off. Rates stay at the host's politeness profile.
- **Previews** show what the account sees. On a closed source only those with `Manage` in the owning department see
  them, and each is audited.

### Knowing that it is signed out

Four signals, cheapest first: 401, or a redirect (HTTP, HTML or script) to another host or to a known sign-in address;
a password field on a page with little other text; the same main text on several different addresses; and a **check
page**: an address and a text that only show when signed in, which the admin picks from the preview.

The check page is asked at the start, at intervals, and **before anything is deleted**. When it fails, the run stops
as *signed out*: no page is stored after the first sign, no document is proposed for deletion, the failure count that
leads to `persistent-failure` stands still, and the documents changed since the last good check go back to their
previous version (kept 14 days anyway). One new sign-in is tried where the method can; then the source waits. No
repeated tries: they lock accounts. Home shows the source at once, not after several failed runs. Known expiry dates
warn 30 days ahead.

The same detector, without the check page, protects open sources: the result is `http.sign_in_page`, a failure that
keeps the good content.

## Risks: inform, confirm or block

Few and specific. *Inform* is a line beside the field; *confirm* is a checkbox that is saved with the source; *block*
cannot be passed.

| Risk | Källa | Draft text |
|---|---|---|
| Everyone who can use the knowledge base gets what the account can read | **confirm** | "Everyone who can use this knowledge base will get answers from every page this account can open. Källa does not check who may read each page." |
| Level `public`, or lowering the level later | **block** | "This source needs a sign-in, so its content can't be public. Choose Internal or higher." |
| Only some departments or groups can read the pages (until K-68) | **block** | "Källa can't limit an assistant to some departments yet, so it can't use these pages. Choose pages that everyone who works here can read." |
| The readers differ from page to page, or are unknown | **block** | "Källa can't follow different access rights for different pages. Narrow the source to pages that the same people can read, or use an account that only sees those pages." |
| A personal account | **confirm** | "This is a service account made for Källa, with read access only. It is not a person's own account." |
| The account name looks like a person's (an e-mail address, a name in the staff list) | inform | "This looks like a person's account. If that person leaves, the source stops, and their rights become everyone's." |
| No consent from the site's owner | **confirm** | "The site's owner has agreed that Källa reads these pages. Agreed by: … Date: …" |
| Sharing outside the site's own readers (K-68) | **block** | "Only some departments can read these pages today, so this knowledge base can't be shared outside {department}." |
| Sharing when everyone may read | inform | "Shared with the whole organisation. Its pages come from {host}, which needs a sign-in." |
| An app without users of its own links it | **block** or inform, by the stated readers | "{app} doesn't tell Källa who is asking. Everyone who can open {app} can get answers from {host}." |
| MCP | **block** until a platform admin allows it | "Answers from this knowledge base would go to another product. Ask a platform admin." |
| http, or a certificate that is not trusted | **block** | "Källa only sends sign-in details over a secure connection (https)." |
| A host that is not approved | **block** | "{host} is not approved for this sign-in. A platform admin must approve it first." |
| Links that change something | inform | "Källa skips links that look like sign out, delete or approve. Give the account read access only: that is the real protection." |
| Personal pages in the preview | inform | "These pages name the signed-in account. Exclude personal pages, such as My pages." |
| Personal data | inform, with the report that exists | "Pages for staff often hold names, phone numbers and case details. Check the personal-data report after the first run." |
| Signed out | inform, on Home | "{source} is signed out since {time}. The answers use the content from {date}. Nothing was deleted." |
| Approval runs out | inform, on Home | "The approval for {source} ends on {date}. Check the account and who can read the pages, then renew it." |
| Copied cookie, MFA, BankID | not offered | "Källa can't sign in with BankID, SITHS or a code from a phone. Ask the site's owner for a way in for servers." |

At most three confirmations, on one page, once. No warning is repeated at each save.

## Personal data and law

For the docs, in general terms; Källa is not legal advice, and the organisation is responsible.

- **Secrecy.** In Sweden secrecy can hold between branches of the same authority when they are independent of each
  other ([OSL](https://data.riksdagen.se/dokument/sfs-2009-400.text) 8 kap. 2 §). That staff can open a page does not
  mean that everyone in the organisation may have its content in an answer. Content under secrecy should not be in a
  shared knowledge base.
- **GDPR.** Taking in staff pages is a new processing of staff data, with a purpose, a legal basis, information to the
  staff and a retention time. Whether an impact assessment (DPIA) is needed is judged before the first crawl; a new
  technique and employees both speak for one [A]. The model provider belongs in it: `internal` goes to EU-hosted
  models.
- **Public records.** The index holds copies of the site's pages. What they and the logs count as is a question for
  the organisation's records manager [A].
- **Contracts.** A supplier's terms may forbid automated reading. The owner's consent should cover it.

The attestation stores a reference to the DPIA, or "judged not needed, by …". It informs; it does not block.

## Architecture

- **`ISourceSignIn`** in the worker: `Method`, a settings schema, `PrepareAsync` (get a token or a session), `Apply`
  (add to one request for one approved host), `Verify`, and what the UI needs to draw the form. Built in: *server
  address* (no secret), *header*, *basic*, then *client credentials*, *client certificate*. Others are added by code
  in the repo, registered like connectors; no plug-ins loaded at run time, since a method handles secrets.
- **Settings contract** (`contracts/sources/v1/`, crawl and URL list): `access: { closed, readers, signIn: { method,
  credentialId, hosts, checkPage } }`. A new effect tag: a change of method or account fetches everything again
  without validators, since the account may see other pages.
- **Preflight and preview:** the credential is saved first, as a draft that only this source can use and that is swept
  after 24 h; the job carries its id. The preflight gains *signed in*, *sign-in page found* and *these pages differ
  when signed in*. The preview's learning (K-46) fetches through the same path, so it samples what the crawl will see.
- **Renderer:** unchanged for the first methods, since the worker makes every request. Client certificates need a
  connection pool per credential, never the shared one. A session (route C) is a cookie jar in the worker's memory,
  not in the renderer and not on disk.

## Order

| Phase | What | Size | Gives |
|---|---|---|---|
| **0** | Fix today's weaknesses: the sign-in page detector for every source; a skipped wall is never `not-seen`; a URL list stops at another host's sign-in page; the preflight says *sign-in page found*; headers and bodies dropped at a host change in the renderer | M | open sources are safe when a site gets a wall |
| **1a** | Closed sources: the mark, stated readers, level floor, sharing and MCP rules, approval, attestation, hosts reserved, the partition | L | a site that lets the **server address** in can be used safely; no secret yet |
| **1b** | Header and Basic: the credential table, the key, the UI, the check page, *signed out* on Home | M–L | **a site behind single sign-on, through a door in its proxy or CMS** |
| **1c** | The spike: single sign-on with a service account against our own Keycloak (OIDC and SAML), in the renderer, and Kerberos on paper. At most 3 days, thrown away afterwards | S | an answer about route C before anyone depends on it |
| **2** | Client credentials and client certificates; a scripted upload (SA-9; replace by name, SA-11, is already built) | M + M | systems with an API; the export route without hand work |
| **3** | Only if 1c says yes and the user agrees: service account at single sign-on, a deployment switch that is off, marked experimental | L | sites where nobody can open a door |
| later | Kerberos; SharePoint through Graph (its own design); permissions per document with it | L each | |

**Phase 1 is the smallest useful step** (0, 1a and 1b). 1a comes before 1b because a credential without the access
rules is the dangerous half. 1c runs beside 1a, so that the harder route is judged early. The easy methods are not
first because they are easy: they are the same thing a door at a single sign-on site needs.

## Until then: the test chatbot

The case's intranet needs a sign-in (user, 2026-12-22), so its crawl waits. How it signs people in is not described
here. The test does not have to wait; its team can do this today, in this order:

1. **Upload.** The Word, PDF and Markdown files, and the pages that matter most saved as PDF or HTML, into an
   `internal` upload source. Start with the articles the common tickets need, some tens of pages. Put the page's
   address at the top of the text, since the citation opens the uploaded copy. Updates are by hand, with *Replace* or
   by file name (SA-11).
2. **An export.** If the CMS can export a section, or publish it as plain files on an internal server without a
   sign-in, upload it or crawl it as an ordinary source. A nightly export keeps itself current through the crawl.
3. **A page set the owner opens to the server.** The owner lets the test server's address read just the support pages;
   Källa crawls them as today, with `include` set to that path. Before phase 1a nothing in Källa enforces the care
   this takes: the knowledge base stays `internal` and unshared, only pages that all staff may read are opened, and
   every editor in that installation can preview them. Check in the first preview that the text is the article, not a
   sign-in page.

In all three, everyone who can open the test app can get the answers: the app has one shared key.

## Questions for the user (all answered with (a), 2026-12-22)

1. **The order.** (a) phases 0, 1a, 1b with the single sign-on test beside them (**recommended**); (b) the easy
   sign-ins only, single sign-on later; (c) single sign-on in the browser first; (d) no sign-in in the crawler, only
   uploads, exports and APIs.
2. **Signing in to single sign-on as a service account**, if the test works: (a) offered, off by default, turned on
   per deployment and approved per source (**recommended**); (b) never; (c) offered as any method; (d) only without a
   browser (Kerberos).
3. **Who approves.** (a) the source's admin decides the content, a platform admin approves the connection once
   (**recommended**); (b) the source's admin alone; (c) a platform admin for everything; (d) two people for every
   change.
4. **Readers.** (a) the admin states who can read the pages, and sharing follows it; mixed access is refused
   (**recommended**); (b) only a warning; (c) never shared; (d) wait for permissions per document.
5. **Never `public`, without exception?** (a) yes (**recommended**); (b) a platform admin may; (c) with a second
   person; (d) a warning only.
6. **When the yearly approval is not renewed.** (a) the crawl stops at once, the content leaves after 90 days
   (**recommended**); (b) the crawl stops, the content stays; (c) both at once; (d) reminders only.
7. **The test chatbot now.** (a) uploads at once, and the owner is asked for an opened page set (**recommended**); (b)
   uploads only; (c) an export; (d) wait for phase 1.

## Not verified

- The findings are read from the code, not run. Phase 0 starts with a failing test for each row of the table.
- Whether a listed address that redirects to an unlisted page *inside* the site is also stored and then removed in
  each run, as the code suggests.
- Kerberos in the worker's Linux image, and client certificates per connection pool, on .NET 10.
- The detector's limits (how little text, how many equal pages) need a set of real sign-in pages, some from sites with
  a sign-in box on every page.
