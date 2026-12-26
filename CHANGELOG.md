# Changelog

Notable changes per release. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow
[Semantic Versioning](https://semver.org/). A pull request does not edit this file: it adds its note as
`changes/<branch>.md` ([`changes/`](changes/README.md)), and the release preparation folds the notes in here. The notes
of releases before 0.9.0 are on the [releases page](https://github.com/thekim1/kalla/releases).

## Unreleased

## 0.16.0 (2026-12-26)

**Websites that aren't open to everyone, a source's information class that reaches what it already has, and Fors
0.17.1.** Källa can now read an intranet that everyone who works in the organisation can read: a department
administrator marks the website, a platform administrator approves it for 12 months with its owner's agreement, and what
is fetched is kept apart from every other source. When a source's information class is changed, its documents are
processed again and stored with the new one. What nothing uses any more now leaves the store: deleted and replaced
files, uploads that were never finished, copies of old page versions. The parser image no longer contains FFmpeg, Källa
has a logo, and its own texts name no municipality. The gateway is Fors 0.17.1, with Amazon Bedrock, Google Vertex AI
and the Gemini API as providers. The handbook search's recall@5 on this release's handbook is **81.0%** (Swedish 76.2%,
English 85.7%). **Rolling update: yes** from 0.15.1 for kalla-api and kalla-admin, **not for the worker**, which stops
when the migration runs and goes on with its new version; the database keeps running. Six migrations; no variable is
required. **Before the update, enter your own values** where the installation relied on a default, since the defaults no
longer name a municipality, and **take a backup**: going back to 0.15.1 needs it ([upgrade
guide](docs/upgrade-guide.md#0160)).

### Security

- **The parser image no longer contains FFmpeg** (#818, CVE-2026-154752). OpenCV's Python package bundles it for video,
  which the parser never reads, and no package with the fix has been released. The image build now puts empty libraries
  in FFmpeg's place. That takes away the fourteen known vulnerabilities in the image that are rated high or critical and
  have a fix, and all others in FFmpeg. Documents are read as before.

### Added

- **Websites that aren't open to everyone** (#1658): when adding a website or an address list, a department
  administrator can say that it isn't open to everyone, for example an intranet that lets Källa's server in. Källa
  asks who can read the pages today; only *Everyone who works here* is accepted, and the other two answers say why
  they are refused. Two confirmations are given once and saved with who and when: everyone who can use the knowledge
  base gets answers from every page the server can open, and the website's owner has agreed. An existing website or
  address list is marked from its ⋯ menu. The mark can't be taken back.
- **What follows from the mark** (#1658): the source and its knowledge base are never `public`, and their information
  class can only be raised, until the source is deleted and its pages have been purged. MCP clients and other callers
  with a token or key of their own can't search the knowledge base, whatever *Access over MCP* lists, until a platform
  administrator chooses *Allow MCP clients* on the *Sharing* tab. Another such website, also in the same source, turns
  it off again, and only an administrator can add one. Sharing works as before, with a line that names the website,
  also where an app with one key for all its users gets an assistant that answers from it.
- **A website that isn't open to everyone is approved by a platform administrator** (#1658), for 12 months, before
  anything is fetched from it: its hosts, how Källa gets in, who can read it and the owner's agreement. Another host
  needs a new approval; taking one out doesn't. The source's page has an *Approval* card, and *Home* says what waits
  and reminds 30 days before an approval ends. A platform administrator can end it at once.
- **When an approval ends** (#1658) the crawl stops, also a run that is going, and nothing is deleted. After 90 more
  days the website's content is out of every search, answer, MCP call, document and download link. It is kept, and a
  renewal brings it back at once without a crawl. The same happens 90 days after a website was marked, if nobody has
  approved it. The admin UI shows no text of such content either, nor test questions and test answers made from it.
- **The pages can be taken out of the answers at once** (#1658), for an owner who no longer agrees: a platform
  administrator chooses it when ending an approval, or afterwards. Only a new approval brings them back.
- **An approved website's hosts are reserved** (#1658): no other source in any department fetches them, checks them,
  previews them, follows a redirect to them or loads parts of a page from them. The approval shows the sources that
  fetch a host today, those in a public knowledge base first. They then skip it, keep what they have, and say so on
  their page and on *Home*. An editor can no longer add such a website as an open one.
- **Previews of such a website** (#1658) are for administrators of its department, also those stored earlier, and each
  is in the audit log.
- **What is fetched for a website that isn't open to everyone is its own** (#1658): its pages and files, their links,
  its list of addresses and its requests are kept apart from every other source's, also from another such source of the
  same website. Open sources of one information class still share a page: one request, one stored copy.
- **A source that is marked as not open to everyone** (#1658) keeps what it has, which goes on answering. When the
  website is approved, every page is fetched once more into the source's own part of the store, and the old copies are
  removed after the blob purge delay (35 days), unless another source uses the same content.
- **When a website that isn't open to everyone gets its page layout learned** (#1658), only pages that the source itself
  takes in are read: what its administrator left out, such as personal pages, is not part of the sample.
- **A website fetched as `public` can be marked as not open to everyone** (#1708) without deleting it first: raise its
  information class, and mark it when no page is left with the old one.
- **A source with uploaded files can be edited** (#1713): *Edit* beside *Upload files* on the source's page changes its
  name, its information class and, in a public knowledge base, what happens to a file that may contain personal data.
  Until now only websites and address lists had *Edit*, so an administrator who raised the class of a knowledge base
  could not raise that of its files in the admin UI. Before it is saved, the page says that every file is processed
  again and which assistants use it, and afterwards how many documents are left with the old class.
- **The holiday calendar's tool server in every deployment form, off by default** (#1655): `kalla-mcp-evenemang` runs
  with the new profile `mcp-evenemang` (Compose and the Portainer stack) or the component `components/mcp-evenemang`
  (Kubernetes), with or without `kalla-mcp-kommun`. It has a certificate, a sign-in client, a role and a scope of its
  own and sits on the internal network `mcp`. It calls the calendar's page, the sign-in provider and the OTLP endpoint;
  with `--hardened` the host firewall holds it to those three. New variables, each with a default: `KALLA_EVENTS_URL`,
  `KALLA_MCP_EVENEMANG_AUDIENCE` and `KALLA_MCP_EVENEMANG_IMAGE`. Its image is built, scanned and pinned with the others
  from this release on. How to turn it on, the values to register it with and its alarm:
  [tools](docs/tools.md#the-holiday-calendars-server).
- **Platform → Health shows both hosted tool servers** (#1655), each while it is registered: `kalla-mcp-evenemang`
  beside `kalla-mcp-kommun`.
- **The handbook says when a removed or replaced file is gone for good** (#1712), on the page about a knowledge base's
  content.
- **Källa has a logo**: a stone cut by a spring, where the water forms a K. The admin UI shows it in the menu and on
  the sign-in page, in the text colour of each theme, unless the organisation has set its own logo in Fors. The browser
  tab, a phone's home screen and the website have it too.

### Changed

- **On Fors 0.17.1**: the Portainer stack pins the gateway's 0.17.1 images. The gateway gets Amazon Bedrock, Google
  Vertex AI and the Gemini API as providers and can send email notifications, no longer loses a budget's warning when
  several requests run at once, and leaves out a setting that a model does not have instead of refusing the request.
  Its integration contract is unchanged.
- **The Portainer stack file says where to take it from**: a release, not the repository. Between releases the
  repository's copy can need a newer database than its images create; `kalla-migrate` then fails and Källa does not
  start until the release's file is applied.
- **Källa's own texts and default values name no municipality any more.** Assistants, the MCP servers and the notice
  above an answer from general knowledge say *kommunen*, the crawler presents itself as `KallaBot/1.0`, and Open WebUI's
  sign-in button says *SSO* until you name it. A new installation begins without any e-mail domains of its own and
  without hosts that answers may link to besides their own documents: the setup guides say where to enter yours. What
  you have saved stays as it is. The holiday calendar's server (`kalla-mcp-evenemang`) still names the municipality
  whose calendar it reads.
- **The documentation names no municipality as the platform's owner or as the example:** addresses are under
  `example.se`, and the website's pictures show *Exempelkommun*. The admin API's text about general knowledge on a
  public assistant says *your organisation*, as the admin UI's does.
- **Nothing carries an installation over from before the rename to Källa any more:** every deployment runs a later
  release. The script for Compose hosts (`deploy/upgrade/`), the Portainer stack's copy of the old volumes and the
  renaming of the database roles at every start are gone, with their tests, the guides' steps and this file's releases
  before 0.9.0. `kalla-roles` now only updates the database's vector extension. What was encrypted before the rename
  and the keys issued then work as before.
- **An uploaded file is removed only when an administrator deletes it** (#1708). Until now a file that could not be read
  or scanned in four runs in a row was removed as a page that no longer answers is, if it was more than 14 days old.

### Fixed

- **A source's new information class reaches the documents it has** (#1708): when the class of a website, an address
  list or a source with files is raised or lowered, all its documents are fetched or processed again and stored with
  the new class, within a minute and without anybody asking for it. Until now they kept the class they were first
  fetched with, so new text of a source raised from `public` to `internal` was still stored as `public`, without
  encryption. Answers use a document's old copy until the new one is ready, and what was stored with the old class is
  then removed. The *Edit source* drawer says what it takes before it is saved, and the source's page how many
  documents are left with the old class. Files that were refused or quarantined are stored with the new class too,
  without a new virus scan of a file whose scan is done, and a file that fails on the way to the new class is tried
  again once a night. The admin API asks for the impact token for such a change, as for a change of the addresses.
- **A second personal-data decision is no longer lost** (#1617, #1667): when a document is approved or marked as a false
  positive while an earlier such decision on it is still being applied, or rejected while an earlier reject is, the
  admin now says so and asks to try again, and nothing is saved. Until now the second decision was written to the audit
  log but never applied, and a document rejected again after an approval could stay approved.
- **A deleted or replaced uploaded file is removed from the store** (#1712). Until now only deleting the whole source
  removed its files: a file that was deleted on its own, and the earlier version of a replaced one, stayed in the store
  for good. Now a deleted file can be restored for 14 days as before, and the stored file is removed after the delay for
  deleted content, about seven weeks after the delete. The earlier version of a replaced file is kept while it still
  answers and for 14 days more, and goes after the same delay. Refused and infected files, a file uploaded twice and the
  copies made by a change of the information class go too, and so do the lists of the uploads of a deleted source.
- **A deleted file can always be restored within its 14 days** (#1712), also when *Deleted files
  kept (days)* is shorter, and an earlier version that is uploaded again is not lost if the nightly clean-up runs at the
  same moment.
- **Text in the store that nothing uses any more is removed** (#1708): the processed copies of a page's earlier
  versions and of deleted documents, which stayed until now, go with the nightly maintenance and the delay for deleted
  content.
- **An upload that is never finished is removed from the store** (#1716). The files of an upload that was started and
  neither saved nor cancelled, for example because the browser was closed, stayed in the store for good. The nightly
  maintenance now removes them two to three days after the last file was sent.
- **An e-mail's attachment that never became a document is removed from the store** (#1716). An infected, refused or too
  deeply nested attachment stayed there for good, also when the e-mail was deleted. It is now removed about six weeks
  after the e-mail was processed; an infected one stays in quarantine for its own time. When the e-mail is processed
  again, such an attachment is read from the e-mail again.
- **What an interrupted processing left in the store is removed** (#1735): a page or a file is stored step by step while
  it is processed. When the processing was overtaken or given up and the content then changed or was deleted, what the
  steps had stored could stay for good. The nightly maintenance finds such files within a week now, those from before
  the update too, and they are removed after the blob purge delay (35 days).
- **A restored Portainer stack fetches every source again** (#1668): when the backup held a sync job of a source, or
  the worker had queued one, `restore-stack.sh` skipped its forced sync without saying so, and an unchanged page could
  stay without its stored original. A waiting sync is made the forced one now, and a run that had begun is cancelled for
  it.
- **A tool's definition can be read with the keyboard alone** (#1676): the boxes with the input schema, the annotations,
  the changes since the approved definition and a tool server's instructions take the focus, so a long text scrolls with
  the arrow keys, and a screen reader says what each box holds.
- **A space after a comma in `COMPOSE_PROFILES`** (`clamav, openwebui`), which Compose accepts, no longer hides the
  profile from `kalla-bootstrap`, the host firewall, `init-deployment.sh` and `doctor.sh` (#1655).

### Plans

- **Handover of 2026-12-23**, K-66 ticked in the roadmap, and the browser tests' start without the real gateway in the
  main handbook (#1695).
- **Plan:** the first closed sources are sites that everyone who works here can read; pages for some departments follow
  when an assistant can be offered to departments (#1658).
- **Design:** the rules of websites that aren't open to everyone stand in the design documents (#1658).
- **Design:** what a changed information class moves, and when an uploaded file is gone for good (#1708, #1712).
- **Design:** the approval, the reserved hosts and the own part of websites that aren't open to everyone, and how long
  raw content is kept, stand in the design documents (#1658, #1716).

## 0.15.1 (2026-12-23)

**A security release: what an answer may link to, load and run.** An answer is text, whatever a document or a model
puts in it. Källa now checks every address in an answer by one strict rule, and the bundled Open WebUI loads nothing
from other sites and no longer opens a preview of code by itself. **Update every installation**, first of all one that
uses Open WebUI. The handbook search's recall@5 on this release's handbook is **82.5%** (Swedish 79.4%, English
85.7%). No migration and no variable changes, on **Fors 0.16.0** as 0.15.0. **Rolling update: yes** from 0.15.0, and
**the database keeps running**: this release names 0.15.0's `kalla/postgres` image ([upgrade
guide](docs/upgrade-guide.md#0151)).

### Security

- **Security: only allowed addresses are clickable in an answer** (#1655): the check of what an answer may show is
  rewritten and holds for every answer, streamed or not, with or without tools, and in the test panel. A web or e-mail
  address stays clickable only when it goes to an allowed host or is exactly the address of a document found for the
  question. The rest of a document's site is no longer allowed with it: add the site under *Settings → Chat*, *Hosts
  answers may link to*, to allow all of it. Every other address shows as plain text, in code as well, where the
  backslash that keeps it from becoming a link can show. A code block in a language that an app may draw or run (for
  example `mermaid`, `html` or `python`) is shown as plain text. The passage and the titles that Open WebUI shows for
  a source follow the same rule. A streamed answer now comes out the same as one delivered whole. Update to this
  release.
- **Open WebUI loads nothing from other sites, and code in an answer is shown, not run.** The preview of HTML and SVG
  code no longer opens by itself, runs no script and loads nothing. The text behind a citation is shown as plain text.

### Added

- **A link from a tool reaches the reader** (#1655): an answer may also show an `https` address that one of its own tool
  calls returned in a field named `url`, such as an event's page, exactly as the tool gave it. Look at the `url` fields
  of a tool before you approve it ([tools](docs/tools.md#links-in-the-answer)).
- **The holiday calendar's tool server reads the real page** (#1655): `kalla-mcp-evenemang` fetches the municipality's
  page *Händer på lovet* when it starts and then every hour (`Events:RefreshMinutes`, 15 to 300), and keeps the last
  good copy in memory; a question never starts a fetch. An answer that fails, is slow, is over 2 MiB, is a redirect or
  no longer looks like the calendar leaves the old copy in place, and a calendar that suddenly has no coming events is
  taken only when the next fetch says the same. After a failure the server tries again in 5, 15 and 30 minutes and
  keeps the site's `Retry-After`. The metrics `rag.mcp.events.fetch` (by `outcome`) and `rag.mcp.events.age`, a
  warning in the log and *Degraded* on `/health/ready` say when something is wrong. No deployment starts the server
  yet.

### Fixed

- **Everyday text in answers** (#1655): `<` before a number, a space or `=` shows as `<` in Open WebUI, `<br>` within a
  line is a line break, and a link with a title keeps the link.

## 0.15.0 (2026-12-23)

**Personal-data review with decisions, a crawler that learns websites and keeps what it has, and Fors 0.16.0.** A
document flagged for personal data is approved, marked as a false positive or rejected, and a rejected one leaves the
search at once. When a website is redesigned, Källa learns it again, shows what that changed, and one click restores
the version before; when a website starts to ask for a sign-in, its content stays. *Platform → Health* shows every
deployed part, the Portainer stack has a tested backup and restore, and Källa's telemetry has variables and alerts of
its own. The database image carries pgvector 1.0.0. The handbook search's recall@5 on this release's handbook is
**82.5%** (Swedish 79.4%, English 85.7%). **Rolling update: no**: the database restarts once with its new image. Seven
migrations; no variable is required. **Before the update, replace gateway keys that begin with `ume-sk-`**: Fors
0.16.0 refuses them ([upgrade guide](docs/upgrade-guide.md#0150)).

### Added

- **Personal-data decisions: approve and false positive** (#1376): a document flagged for personal data is decided with
  *Approve* (the personal data is real and may be shown) or *False positive* (what was found is not personal data, with
  the kinds that were wrong ticked), each with a reason of at least 10 characters, on the knowledge base's *Documents*
  tab and in the source's personal-data report. The decision is stored on the document and audited as `pii.clear` with
  the verdict; a later version flagged with more personal data than the version decided on reopens the review. The
  report now covers every source in a public knowledge base, with a *Decision* column and an *Only not reviewed*
  filter, and *Needs attention* on *Home* counts the same documents. A document cleared before the upgrade becomes
  approved, unless a later version was flagged again.
- **Personal-data decisions: reject** (#1376): a document can now be rejected in the personal-data review, with a reason
  of at least 10 characters, on the knowledge base's *Documents* tab and in the source's personal-data report. A
  rejected document leaves the search at once in every knowledge base, public or not, and every later version of it
  stays out, whatever personal data it holds, until someone approves it or marks it as a false positive; a document
  approved before reads as not cleared once rejected. For a page of a website source the dialog offers to add the
  page's addresses to the source's excluded addresses, so it is no longer fetched. The decision is audited as
  `pii.reject`, and a version kept out because of it has the run reason `pii.rejected`. Decisions on one document now
  take effect in the order they were made, even when they are carried out in another order: an older one changes
  nothing.
- **False positives per type on Settings → Personal data** (#1376): below the flag rules, platform administrators see,
  for each kind of personal data, how many documents a person marked as a false positive in the last 90 days with that
  kind among the wrong ones, and the newest 50 of them with links to the document and its source
  (`GET /api/pii/false-positives`, platform administrators only). A document counts by its latest decision; the list is
  a report and changes no rule.
- **Platform → Health** (#1366): a page for platform admins that lists every deployed part with its state, version and
  last heartbeat: kalla-api per slot, kalla-admin, each worker, the parser, the renderer and ClamAV as the workers
  report them, `kalla-mcp-kommun` when it is registered, Postgres (the last migration applied) and the AI gateway. Each
  .NET service writes its own row of `config."ServiceInstances"` every 30 seconds; a part without one for 2 minutes is
  *silent*, and instances of one service on different builds are flagged *Version mismatch*. Home shows an attention
  item when a part is unhealthy, or silent without a newer instance replacing it. Rows of gone instances are purged
  after 24 hours. Open WebUI and the proxy stay with the host's monitoring.
- **The run page counts failures, traps and removals:** a website run's report adds *Failures by reason* (each
  reason's count with up to ten example addresses, and the broken links on a line of their own), *Traps* and the pages
  not requested because their sitemap entry had not changed. Every run that proposes a removal adds *Deletions*: per
  reason, how many are waiting, removed, kept, dropped or replaced by a later run. A failure's reason filters the run's
  documents to it. The admin assistant's `get_run` returns the counts without the example addresses.
- **What learning did is shown:** the page of a website's run has a *Site profile* card: for each website, how the
  pages read before the run and in it, what changed, and whether the profile was learned again and with what result.
  *Settings → Site profiles* shows each profile's *History*: every version with who made it and put it to use, its
  check, why it was not used at once, and the run it was learned after.
- **Site profiles, one-click restore:** *Restore the previous version* puts back the version used before the current
  one. When another admin has changed the profile in the meantime the change is refused with a message, and a second
  change while the first is still being carried out is refused instead of being dropped without a word. After a
  change, the list says when it has taken effect or why it has not.
- **Add source, Preview:** the preview of a website Källa has no site profile for now learns one, from up to about 60
  more of the website's pages, and shows the text with it (#160): "Learned from 40 sampled pages; saved when the source
  first fetches". Nothing is saved by the preview; the source's first fetch learns the website again and saves the
  profile. The pages are read in the website's own pace and the preview still ends within two minutes. When too few
  pages could be read, or there was too little time, the built-in preset is shown with the reason. With
  `Crawl:LearnSiteProfiles` off the preview doesn't learn either.
- **A document's details show how well it was read** (#1651): the panel a document's name opens on a knowledge base's
  *Documents* tab has a *Parse quality* section with the latest reading (method and share of the pages, rule, score,
  OCR confidence, tables, empty pages) and up to four earlier ones, and `GET /api/documents/{id}` returns them as
  `parseObservations`. Each reading now records the applied parse rule, the parser's build, the number of tables, and
  the full file type and method, which were cut to 30 characters; processing one web page or text file again records a
  reading too. Readings from before the update stay as they were until the retention removes them.
- **A tested backup and restore for the Portainer stack** (#1379): `deploy/backup-stack.sh --project <stack> --to
  <dir>` dumps Källa's and the gateway's databases, copies the uploads as stored and writes a manifest of the release
  and the images; it exits non-zero with one `backup-stack: FAILED` line for the scheduler. `deploy/restore-stack.sh`
  restores the escrow set into new volumes, then, once the stack runs at the backup's release, the databases, the
  gateway's credential keys for Källa (written again from the restored database), the uploads, and queues a
  reprocess or a sync of every active source. `escrow-keys.sh` also takes the cache and crawl key peppers, the tool-call
  audit key, Open WebUI's key for kalla-api and, in a Portainer stack, the gateway's pepper and Data Protection
  certificate. The release runs `deploy/tests/portainer-restore.sh` after the Portainer boot test. Open WebUI's
  chats are not backed up.
- **Monitoring over OTLP: Källa's own telemetry variables, queue and backup gauges, and an alert list** (#1374).
  Källa's services read `KALLA_OTEL_ENDPOINT` and `KALLA_OTEL_TRACES_SAMPLER`/`_ARG` (default
  `parentbased_traceidratio`, 0.1); in the Portainer stack the endpoint falls back to the gateway's
  `FORS_OTEL_ENDPOINT`, and the sampler never does, so each product's rate is its own. On a Compose host the
  gateway's `FORS_OTEL_*` are no longer read and are listed as retired. kalla-admin emits `rag.jobs.queued` and
  `rag.jobs.age` by class (the ready jobs and the longest wait since one became ready) and, where the backup overlay
  sets `Backup:StatusFile`, `rag.backup.age`, `rag.backup.wal_archive_age` and `rag.backup.status_age` by Home's
  rules. `deploy/otel/collector-kalla.example.yaml` is an example pipeline for both products' metrics and logs, and
  the runbook has an *Alerting* section.
- **Uploads take the `.markdown` extension** (#1537): a file named `.markdown` is accepted by the upload pickers and
  the admin API and read as Markdown, as a `.md` file is.
- **A tool for the municipality's holiday calendar, in development only so far** (#1655): the new tool server
  `kalla-mcp-evenemang` has one tool, `search_events`, which finds the holiday activities of *Händer på lovet* by day,
  weekday, weekend, category, price and words, and says how far the calendar reaches and how old its copy is. It works
  out the days itself, never fills in an activity that is not there, masks phone numbers and e-mail addresses in the
  organisers' texts, and links only to the calendar's own site. In the development stack it reads a file of invented
  activities. It does not fetch the real calendar yet, and no deployment runs it, so nothing changes for you.

### Changed

- **On Fors 0.16.0**, from 0.15.0: the Portainer stack pins the gateway's 0.16.0 images. The gateway can post alerts
  to Teams or Slack (`FORS_ALERT_WEBHOOK_URL`, `FORS_ALERT_WEBHOOK_FORMAT`), skips a provider whose account does not
  work, and no longer accepts the names from before Fors. Its integration contract loses only the old copy of the
  model facts. From 0.15.1 come GDM prices from GDM's model status API and Riksbanken's daily SEK/USD rate as a choice
  per GDM provider.
- **A slow model's streamed answer is not cut off.** The gateway now sends a stream's headers with the model's first
  event, so Källa waits 60 seconds for them instead of 15 (`Chat:GatewayHeadersTimeoutSeconds`). The wait counts
  towards the answer's whole limit (`Chat:MaxAnswerDurationSeconds`, 240 seconds). In the metric
  `rag.chat.stage.duration`, the stage `gateway_headers` now includes the model's time to its first event.
- **The database image carries pgvector 1.0.0** (from 0.8.7; #1626), and the deployment updates the extension in an
  existing database itself. In the Portainer stack and on a Compose host the one-shot `kalla-roles` runs `ALTER
  EXTENSION vector UPDATE` before the migrations; `rolling-update.sh --with-postgres` and the Kubernetes `deploy.sh`
  ran it already. It changes nothing when the version is current, and a failure stops before the migrations. The search
  finds the same documents as before, as fast as before, and no index is rebuilt.
- **Site profiles, a rejected proposal stays rejected** (#1650): when a website is learned again with a result that a
  platform admin has already rejected, nothing is proposed and *Needs attention* gets no new item. The run's
  *Site profile* card says which version it was rejected as. Once another version of the profile is in use, the same
  result can be proposed again.
- **Site profiles:** a website's profile that a platform admin edited by hand is never replaced by itself when Källa
  learns the website again; the learned profile waits as a proposal. So does one that would change how pages are told
  apart or which files are fetched, and the proposal says why it waits. What the sample pages cannot show (the ignored
  parameters, excluded file types and `lastmod` setting of the profile in use, and its rule for page identity when too
  few pages answered to check it) is kept. Learning needs at least ten different pages of the website read within its
  time limit: with fewer, or when it fails, the website keeps the profile or preset it has and the next try waits a
  week; a website without a profile is then listed under *Settings → Site profiles* with none yet, where its first
  profile can be saved. The run that set a new learning off records its outcome in its report.
- **A wrong personal-data decision is corrected directly** (#1639): a document that was approved or marked as a false
  positive offers *Show highlights* and *Reject*, on the knowledge base's *Documents* tab and in the source page's
  personal-data report. A later version flagged with more personal data still offers all the decisions.
- **The audit log is kept as long as its setting says** (#1601): each night entries of the audit log, and the records
  of tool calls and of changed tool definitions, older than *Audit log kept (days)* (default 730, at least 90 whatever
  is stored) are removed, and a night that removed some adds one entry by `system:retention` with the count. An empty
  setting keeps them for ever. *Quarantined files kept (days)* now sets the removal date of each file the malware scan
  holds back from then on; files already held keep theirs. The *Preview budget (USD)* is no longer on the *Processing*
  settings, since no preview uses a language model yet; the value stays saved and the API still reads and writes it.
- **Quarantined files are removed when their date has passed** (#1636): each night the worker removes the files the
  malware scan held back whose *Deleted on* date has passed (*Quarantined files kept (days)*, 30 by default) from the
  source's quarantine, and their stored copy is purged after *Deleted files kept (days)*, so a restored backup still
  finds it. Until now nothing removed them.
- **Settings → Website fetching: a value the worker cannot read is refused on save** (#1493): `freshnessHours` must be
  a whole number of 0 or more, `incompleteRunsAlert` a whole number, `allowedPorts` a list of ports (1–65535),
  `blockedHosts` and `municipalHosts` lists of host names, each written in that case. Before, a value such as `1.5`
  was saved and the worker then stopped reading every crawl setting, host politeness and blocked hosts included,
  without a word in the admin. The save now answers `crawl_settings_invalid` with the member named. The worker reads
  the section as before, and when a row written outside the admin cannot be read, its warning names the member.
- **The admin assistant knows the tab you are on, the first one too** (#1542): the page context sends the tab the
  page shows, as the page header registers it for *Help*, instead of the address's `tab` value. An assistant's
  *Build*, a knowledge base's *Overview*, a skill's *Draft* and the first tab of *Platform → Clients* now put their
  handbook file first; a skill's reader whose address says *Draft* sends *Versions*. A shared knowledge base opened at
  a tab it does not have shows *Overview*, and *Help* opens *Overview*.
- **The admin assistant's handbook search puts the open tab's page first** (#1551): when the page the user has open
  shows a tab with its own handbook page, `search_handbook` returns that page's sections before the others, still in
  one search with one embedding call. Help's search box keeps the query's order.
- **The admin assistant looks in the open tab's handbook page first** (#1314): the page context carries the page's tab
  (`?tab=…`, no other query value), and the frame names that tab's handbook file first; a tab with no handbook file is
  ignored. The frame also tells the model to name buttons, tabs, fields and roles exactly as the admin UI shows them,
  in English, also in a Swedish answer and when the user wrote the name in Swedish, to say it is not sure after a weak
  handbook search (`found` false), and to say first what the handbook doesn't cover when it covers only part of a
  question.
- **A rolling update moves the profile services to the new images** (#1380): `deploy/rolling-update.sh` now also
  replaces `kalla-mcp-kommun` and `kalla-openwebui`, where their profiles run, last and one at a time (a short
  interruption of that service alone), runs `kalla-openwebui-setup` after Open WebUI as `up` does, and its last lines
  name every service and whether it was replaced, left as it was, run, or left for the operator. The stack's TLS proxy
  (`kalla-proxy`) is never replaced by the script; where it runs, the last lines give the command.
  `deploy/tests/compose-rolling-e2e.sh` runs with the profiles `mcp`, `openwebui` and `proxy` and checks every
  service's image after the update.
- **The adaptive embedding limit compares like with like** (#1421): the worker now keeps its embedding calls'
  per-minute p95 and its 24-hour baseline in three bands by the call's input count (1–8, 9–32, 33–64), and a minute is
  slow only when a band with calls that minute is above twice its own baseline. A minute of small calls no longer makes
  full batches read as overload, so the limit (`rag.embed.concurrency_limit`) no longer sits near 1 under normal load.
- **The parser stays on docling 2.151.1** (#1373): every newer docling, up to 2.159.0, needs a docling-parse that
  makes the OCR of scanned PDF pages worse (stray punctuation glues words) and marks fewer table cells as headers.
  Dependabot skips docling's minor releases until a docling-parse release gives the old OCR text back; the lock file
  keeps docling-parse at 7.23.0.
- **The frontier releaser measured on a frontier of a whole municipal website's size** (#1476): over a whole crawl
  with two running runs, its tick's p95 (`rag.crawl.releaser.duration`) is 97–102 ms against the 500 ms budget, and
  163–219 ms in the first tenth of a crawl, so no index or query changes. Each host keeps its full rate where the two
  runs share URLs: one `fetch` job serves every claim of a URL (#1528 came from a simulation that served one claim per
  job). Known: the orphan pass reads the whole `Jobs` table once per orphan, which comes only from a failed or lost job
  or a claim its job passed over (#1529).
- **Runbook: how a rendered page is paced, and the freshness window** (#1424, #1418): *Crawl politeness per host* now
  says how a page rendered in the browser is paced and what it does not fetch, and that a scheduled crawl reuses a
  page fetched within `freshnessHours` (12 by default; 0 turns the window off), by another source or by the same
  source's earlier run.
- **Leftovers after the P2 wave 3 formats removed** (#1509): the upload check's unused `upload.format_deferred` class
  and the admin UI's messages for `upload.format_deferred` and `http.format_deferred`, which nothing emits; the
  parser's macro module states its index-part caps as the code has them (32 MB a part, 64 MB a package).
- **The images take the fixes for the image scan's High findings** (#1594): Playwright 1.66.1 in the worker and the
  renderer (its driver's Node 26.15.1 fixes CVE-2026-143941, -143942, -143943 and -143948), and shadow's fix for
  CVE-2026-150246 (`login.defs` and `passwd`, and on the renderer `login`) in the Postgres, ClamAV, parser and renderer
  images.
- **Images:** the five .NET images (api, admin, worker, migrations, mcp-kommun) and the MCP server template are built on
  Microsoft's rebuild of `aspnet:10.0.16-noble-chiseled-extra` (`sha256:d423e62c…`), whose libc6 2.39-0ubuntu8.13 fixes
  CVE-2026-136270. The image scan's five exceptions for it stay until this release replaces the images it scans.
- **The worker build downloads libatomic1 from Launchpad**: Ubuntu's archive pool dropped `14.2.0-4ubuntu2~24.04.1`
  once `~24.04.2` superseded it, so every worker publish failed with a 404. The worker image now ships
  `14.2.0-4ubuntu2~24.04.2` (SHA-256-pinned, as before) from Launchpad's file URL, which keeps every published version.
- **A dated audit exception for Pillow's CVE-2026-137940** (#1648): a crash in `ImageMath`, with no fixed version yet.
  Nothing in the parser image uses it, which a test now holds. The exception ends on 2027-01-31, or as soon as
  the advisory names a fixed version.
- **`parse5` 8.1.1 in the admin UI's test environment** (GHSA-wp8c-jm64-5g84): a crash on malformed text, in a package
  that only `jsdom` uses in the unit tests. The admin UI as shipped does not contain it.
- **`YamlDotNet` 18.1.2 in the development AppHost** (GHSA-r5w3-c3gf-w53h): a crash on crafted YAML, in a package that
  comes with Aspire. No image contains it.

### Fixed

- **A website that starts to ask for a sign-in no longer loses content** (#1660): a sign-in page is recognised, by a
  password field on a page with little other text or by the address it was reached at, and is never stored. The
  page's last good text stays, and so do the pages below it, in website sources, address lists and pages fetched
  with a browser. The same goes for a redirect that is not followed: out of the source, in a circle, from https to
  http, or to an address the crawler may not fetch. Such a page counts as a failure, as a 403 does, and is removed
  only after four runs over 14 days. *Check* and *Preview* say *Sign-in page found* and name the host. A sign-in
  page in robots.txt's place counts as an unreachable robots.txt instead of as no rules, and an unreachable
  robots.txt no longer removes an address list's pages. A rendered page's cookies and other headers stay at the host
  they were meant for.
- **A document kept out of the search no longer shows as *Searchable*** (#1639): a rejected document, and one held
  because of personal data, shows *Not searchable* on the knowledge base's *Documents* tab, on the document's page and
  in the file list, and the document counts of knowledge bases and sources leave it out.
- **The admin pages' faults found while the handbook was written** (#1260, #1271): what each page offers and says now
  matches what it does.
  - *Assistants:* a role that cannot edit sees the draft's fields and *Test* disabled; an assistant that was never
    published shows a *Draft* badge; *Keep* is gone from the test report; the draft's problem list runs publish's
    check as the assistant's AI gateway key, so an embedding-residency refusal shows before *Publish*, and
    `gateway_unavailable` when the gateway does not answer; *Shared with us* lists only knowledge bases shared with
    the assistant's department (`GET /api/collections` takes `departmentId`); the admin console is no longer listed as
    an app (`GET /api/clients?apps=true`); the *Usage* card shows only to roles that read feedback.
  - *Knowledge bases, sources, runs and publications:* an upload run names its files (`GET /api/runs/{id}/items` adds
    `name`); the *Documents* filter, *Show removed* and the *Personal data* card say what is true; *Continue* is not
    offered for a paused source; the publish plan prices its embedding tokens at each knowledge base's embedding
    model's input price instead of showing 0; *Keep* is gone from the publication page; an editor no longer gets the
    topic rules link, and a processing editor reads a file's passages.
  - *Home, Costs, Feedback, Audit log, Apps and keys:* *Create the embedding profile* opens the *Embedding* tab; Costs
    offers no export over 36 months; Feedback drops the *Comment* filter (no comment is stored), adds the
    general-knowledge outcome, drops *Dismissed* from *State*, and tells a platform admin who marks ratings handled;
    the audit log's lead and *Service* hint are right for each role; a key managed by the deployment opens no form;
    `run_not_continuable` names *Fetch now*.
  - *Models and Settings:* the generic forms' messages are in English; the Models tab shows a model's type, where it
    runs and its source in words; the create drawers read "New site profile" and "New assistant template"; every
    Settings field has a label of its own and a hint without design text, and the three that are saved but not yet
    applied say so (#1601); Data protection names its classes and history modes; the *Processing* and *Retention*
    descriptions name the fields they have.
- **A URL list's page whose fetch failed for good is a failed item of its document** (#1482): the item links to the
  page's document and carries its canonical identity, as a crawl's does, and the document's persistent-failure count
  goes up one, as after any other failed fetch.
- **A page's failure counts once** (#1505): a known document's persistent-failure count now goes up in the same
  commit as the fetch job's outcome, so an execution that loses its lease, or a job that runs again, does not count
  the failure twice.
- **A crawled page that fails for good counts towards persistent-failure** (#1505): a crawled page whose fetch answers
  a server error or times out until its attempts run out, or whose fetch the crawl gives up on, now raises its
  document's failure count as a URL list's page does, once per failing fetch and in the same commit as its outcome. A
  page that keeps failing for four runs and 14 days becomes a `persistent-failure` deletion candidate; a page seen
  again starts its count over.
- **A stale fetch no longer resets a page's failure count or ends a crawl claim** (#1519): when the platform takes a
  fetch back from a worker that is in fact still running it, the first execution's late success no longer resets the
  page's failure count after the second execution has counted a failure, and a crawl fetch whose attempts run out ends
  its claim and counts a failed seed in the same commit as its failed outcome, so a fetch that has lost its job writes
  neither. The page then keeps its failed outcome for the run, and the count towards `persistent-failure` stays exact.
- **A failed crawl seed counts once** (#1535): when another job ended a seed's claim first (the releaser giving up on
  the URL, for example), the fetch's commit no longer counts the seed as failed a second time. One seed counted twice
  could mark a run incomplete, or fail it as unreachable when the count reached the number of seeds.
- **A URL whose fetch failed for good is not fetched again** (#1584): a fetch job enqueued just as the URL's earlier job
  died (a run's fetch phase that read the URL as not failed a moment before) no longer fetches it with five fresh
  attempts. Each URL fetch now checks, as it starts, whether the URL's fetch failed for good, and if so gives its claims
  up with `fetch.abandoned` as the frontier releaser would.
- **A URL list's pages are fetched in full after a restore** (#1610): the sync that a Portainer stack's restore queues
  for a source of listed addresses no longer asks the site whether a page changed, as a crawl's already did not. A "not
  modified" answer pointed at a stored page that the backup does not hold, so the page could not be processed again when
  it needed to be.
- **A job reclaimed from a live worker runs once** (#1434): each job carries a lease number that every dequeue and
  every reclaim raises, and the heartbeat, complete, fail and release, and a fetch's lease reads, match it with the
  lease owner. When the reaper takes a running job back from a worker that is still alive and the same worker leases
  it again, the first execution is cancelled at its next heartbeat, its claims and outcome are refused, and its model
  calls are not counted; the second execution finishes the job. A new migration adds the column.
- **A clean worker stop releases every job it was running** (#1577): a job that started, or was leased, just as the
  stop began could be left running for the reaper instead of going back to the queue without an attempt. The worker
  now waits for its dispatch loops before it collects the running jobs, and leases nothing more once stopping.
- **A crawl's commit no longer deadlocks with a redirect or an admission of the same URL** (#1545): every transaction
  that writes a URL's claim and its shared frontier row locks the frontier row first, as admission and a redirect
  target's record already did. A page's commit and a redirect to that page recorded at the same moment could each hold
  the row the other waited for, and Postgres aborted one of them (a retried job or a failed admission, and an error
  line).
- **A removal check's admission clears the claim's `Listed` itself** (#1545): the separate update that cleared it after
  the removal checks were admitted is gone, so no statement that writes a run's claims alone runs beside the frontier
  releaser's, and the two can't deadlock on the same claims.
- **A crawl claim's completion ends only the claim of its own run**: when the frontier releaser gave up a URL of a run
  that ended in between, and the source's next run had admitted the URL again, the give-up marked the new run's claim
  done, and that run never fetched the page. The store now completes a claim only for the run that holds it, as the
  engine's commit already did.
- **The crawl's lookup of a URL's failed fetch reads an index** (#1529): `IX_Jobs_DedupKey_Failed` holds the fetch jobs
  that ended failed or dead by their key, so the frontier releaser's orphan pass and a run's fetch phase no longer read
  the whole `Jobs` table once per orphan or released claim. A migration adds the index.
- **Tool definitions, approvals and drift observations are ordered by the database's clock** (#1578): a new definition
  is stamped after the tool's newest one, and an observation after the tool's newest approval. Before this, a newer
  definition could be refused as older than the approved one, and a drift observation ignored, when two replicas'
  clocks differed or a clock stepped back.
- **The tool drift leader's writes have an advisory lock key of their own** (#1613): it shared the handbook sync's, so
  each could hold up the other. A test keeps every key distinct.
- **Admin assistant: a link to Help in an answer is a link** (#1403): `[Help](/help)` in an answer is now clickable
  without a lookup having named it, like the list pages. A handbook page (`/help/<page>`) is still a link only when the
  handbook search gave it, and a settings route stays plain text.
- **Assistant, Language model, and the admin assistant's *Model*:** a greyed-out model names the assistant's own AI
  gateway key only when the AI gateway checked that key, and the platform's key when it did not;
  `GET /api/gateway/models` says which in `availableTo` (#1605).
- **Admin assistant:** the card of a proposed draft change warns as the *Build* tab does for the same draft, checked
  as the assistant's AI gateway key (#1605).
- **Assistant audiences:** `admin-console`, the test panel's own client, can no longer be added to an assistant's
  audience, from the assistant or from the client; a change of apps on the *Access* tab drops one held
  from before (#1605).
- **Publication:** the plan says that the model's price is unknown, instead of a cost of 0, when an embedding model in
  it has no price in the model list (#1605).
- **Settings, Data protection:** the refusal of another history mode says that chat content is not stored yet, without a
  phase name (#1602).
- **Source page:** the start times in *Runs* and *Edit on the Topics tab* are at least 24 px high on narrow screens
  (WCAG 2.2, target size) (#1597).
- **Dialogs opened from the source page's personal-data report are left-aligned** like every other dialog.

### Plans

- **Plans: stale paths and facts corrected, and the 10-repeat rule in `AGENTS.md`** (#1442, #1436, #1427): the admin
  API's file paths after the move to feature folders, `Retrieval:AttemptTimeout` where the design named a key nothing
  binds, Decisions "Upgrades in one step" (0.6.0), the renderer image's row, and the rule that the test classes a pull
  request adds or changes pass 10 runs each before it.
- **Plans: ten items from the issue triage** (K-21 to K-30; #1455, #1201, #1482, #1403, #1314, #1260 with #1271,
  #1380, #1476, #1373, #1434), `/help` in the admin assistant's link guard and the page's tab in its page context
  (admin design §18.9, §18.2, §19.3), what a rolling update replaces (repo-and-deployment §7.3) and to-verify rows
  196 and 197.
- **Plans: the job lease number** (#1434): a `LeaseNumber` on each job, raised by every dequeue and reclaim and
  checked with the lease owner by the heartbeat, complete, fail, release and the two lease reads (engine design §7.5,
  §9.4; data-model §4.1, §4.2). K-30 is ready.
- **Plans: four proposals decided by the user (2026-12-13).**
  - Monitoring over OTLP (#1374): Decisions "Monitoring", item K-31.
  - A tested backup and restore for the Portainer stack (#1379): Decisions "Postgres hosting", repo-and-deployment
    §7.4, item K-32.
  - The personal-data review's steps 2 to 4 (#1376): Decisions "Personal data", processing §9.5, engine §14, admin
    §4.5, data-model `Documents`, items K-33 to K-35.
  - The admin pages' design points (#1260): admin §3.3, §6.6, §7.2, §7.4 and V39, lines in K-26.
- **K-26:** #1271 point 14 is as designed and leaves K-26.
- **Plans: the design follows the code where merged items listed deviations:**
  - site-profile re-learning (A-46);
  - the formats read since P2 wave 3 (A-47, A-49);
  - the shared frontier and its claims (A-50, A-51);
  - a rendered page's subrequests (A-54).
- **Other text fixes:**
  - connectors §8.3: a paused host's subrequests are refused;
  - `docs/tools.md`: the `/mcp` limit is per instance (#1190);
  - the support-assistant case pages' upload types.
- **Plans: two decisions of 2026-12-13:**
  - the adaptive embedding limit compares each batch-size band with its own baseline (#1421, item K-36);
  - a re-learned site profile's boilerplate share is compared as the code does (A-46).
- **Plans: the user's answers of 2026-12-13:**
  - a crawled page that fails for good counts towards `persistent-failure`, as a URL list's does (#1505; connectors
    §5.4, §13.1; K-37, and a line in K-30);
  - `.markdown` uploads (SA-13, K-38);
  - the gold set's scope is postponed, and the support chatbot's open features wait.
- **Plans: `/mcp`'s open points are later work** (#1190): the per-user limit counts per instance until Källa has a
  Redis (tools §7.6), and department audiences wait for data-plane tokens that carry departments (roadmap).
- **Plans:** the failure count's reset checks the job's lease in the same statement, and a crawl's abandon commits
  in the fenced commit (#1519; engine §7.5, item K-39).
  `roadmap.html` is brought up to date with the items merged since.
- **Handover:** the state after the design session of 2026-12-13 and 14.
- **Plans:** the crawl report's failures by reason, traps, `lastmod` skips and deletions, from what a run already
  stores, shown on the run page (connectors design §5.5, admin design §5.5.3, item K-40).
  `roadmap.html` is brought up to date with the items merged since.
- **Plans:** the admin assistant's page context sends the tab the page shows, its default tab included (#1542, admin
  design §18.2, item K-41); SA-13 is marked done on the support-assistant case page (#1540), and items no longer name
  a case-page line as their result. `roadmap.html` is brought up to date with the items merged since.
- **Plans:** connectors §6.2 step 4 says what the code does: one `fetch` job serves every released claim of its URL,
  and the orphan pass enqueues a job only for a URL whose released claims have none (#1528). The releaser's
  measurement is recorded again with every claim served in one job: each host keeps its full rate, p95 97–102 ms
  (to-verify row 196).
- **Plans:** K-41 (the admin assistant's page context sends the tab the page shows) is ready now that K-25 is merged;
  `roadmap.html` shows K-25 and K-40 done.
- **Plans:** connectors §6.2 names one lock order for a crawl's rows (the crawl run, then the frontier rows in
  `UrlHash` order, then the claims; #1545), connectors §5.4 describes a removal check as the source's claim, admitted
  with its `Listed` cleared, and data-model §4.4 the index on failed and dead jobs' `DedupKey` (#1529).
- **Plans:** the admin assistant's `search_handbook` puts the open tab's handbook file first: it searches for ten
  sections, moves that file's to the front and returns `limit` (#1551, admin design §18.2 and §19.3, item K-42).
- **Plans:** *Platform → Health*'s design lines (data-model `ServiceInstances`, admin design §5.10, the heartbeat flow
  in the architecture view; #1590, #1591), items K-43 (the audit log's and quarantined files' retention, #1601) and
  K-44 (admin follow-ups, #1605, #1602, #1597), and `roadmap.html` with K-1, K-26 and K-31 done.
- **Plans:** connectors design §6.2 says that any URL fetch job gives its claims up when the URL's fetch failed for
  good, not only the releaser's give-up job (#1584, #1614).
- **Plans:** the self-learning crawl researched against the code and decided (`plans/proposals/self-learning-crawl.md`,
  Decisions "Site profiles"): a re-learning no longer replaces a hand-checked site profile or changes its identity and
  scope rules by itself, the source preview learns a new host's profile, the parse observations and what learning did
  are shown, parse rules get a page with a preview, and the re-learn thresholds are measured (items K-45 to K-51).
  `roadmap.html` is brought up to date with the items merged since.
- **Plans:** pgvector 1.0.0 with the extension updated by the deployment itself (K-52, #1626); *Reject* offered on a
  document already approved or marked a false positive (K-53, #1639); the design lines K-34, K-43 and K-44 left open.
- **Plans:** K-46 and K-48 are ready now that K-45 is merged; the design lines K-45 and K-53 left open (what counts as a
  page of the sample, the re-learning's outcome in the report, what *Searchable* means); the roadmap brought up to date.
- **Plans:** how assistants will answer questions about the municipality's holiday events (*Händer på lovet*), through a
  second hosted tool server that is off by default (`plans/proposals/events-tool.md`, tools design §8.6, items K-54 to
  K-58) (#1655).
- **Plans:** a proposal for taking in websites that need a sign-in (`plans/proposals/signed-in-sources.md`): who may get
  answers from such content, how a site behind single sign-on can let the crawler in, what Källa should never automate,
  and what today's crawler does at a sign-in page. The support assistant's case plan now says that its intranet needs a
  sign-in, and how the test starts without the crawl (#1658).
- **Plans:** K-55 (the hourly fetch of the holiday calendar) and K-57 (a link from a tool's result reaches the reader)
  are ready, with K-57's design lines; the event tool's contract as built (#1655).
- **Plans:** websites that need a sign-in are decided (#1658): closed sources with rules that follow the content, a
  door opened by the site's owner before single sign-on, and the items K-59 to K-65. K-59 comes first and mends what a
  sign-in wall does to open sources today (#1660).
- **Plans:** a re-learned site profile equal to a rejected one is not proposed again (#1650, K-67), and the user's
  answers about the events tool (#1655).
- **Plans: stale values corrected and the roadmap's open work as a table** (#1609, #1617): the condense timeout is
  1,200 ms everywhere, as in the code; the architecture diagrams follow `v0.14.1` with both installs' backups; the
  handbook search is on by default; the design lines of #1610 and #1636; and K-66 for a personal-data decision that is
  audited but dropped.
- **Plans:** K-67 (a rejected site profile is not proposed again) is ready, and the design describes the
  previous version of a profile as built.
- **Plans:** the designs describe sign-in walls (#1660) and the wait for a streamed answer with Fors 0.16.0 (#1675) as
  built.

## 0.14.1 (2026-12-13)

A patch release: **one releaser paces website crawling across sources, and a release keeps the database image when
nothing it is built from changed**, with **the parser and renderer images with the operating-system fixes the image
scan of 0.14.0 asked for.** The worker releases crawl fetches from one shared releaser: a host never holds more than
its rate × 2 seconds of fetches, whichever sources crawl it, and sources that crawl the same page share one request.
The parser has Debian's glibc, OpenSSL and D-Bus fixes and, with them, LibreOffice 26.8.3; the renderer has Ubuntu's
fixes up to 2026-12-08 and Node 26.15.0. The handbook search's recall@5 on this release's handbook is **83.3%**
(Swedish 79.4%, English 87.3%). No migration, no variable changes, on **Fors 0.15.0** as 0.14.0.
**Rolling update: yes** from 0.14.0, and **the database keeps running**: this release names 0.14.0's `kalla/postgres`
image ([upgrade guide](docs/upgrade-guide.md#0141)).

### Changed

- **Crawling: one releaser paces every source on a host** (A-51): the worker releases crawl fetches from one shared
  releaser instead of each source topping up its own hosts. A host never holds more than its rate × 2 seconds of
  fetches at once, whichever sources crawl it; removal checks go first, then a manual run's pages, then the shallowest.
  Sources that crawl the same page share one fetch: one request serves them all. A scheduled crawl outside its night
  window shows "Waiting for crawl window" and when it opens on the run and source pages. `Crawl:FetchBatchPerHost` is
  gone; no deployment set it.
- **Crawling: a new site's `Crawl-delay` holds from its first request** (#1423): its robots.txt was read before the site
  had a pacing record, so the delay was lost and the first requests ignored it.
- **Crawling: a page whose fetch failed for good is given up, not fetched again** (A-51): when a page's fetch job ended
  failed or was given up by the job reaper, the run's fetch phase could queue it again as an ordinary fetch before the
  frontier releaser gave it up, so the page was fetched again (and a page that kept killing its job could cycle) instead
  of ending as failed with its document kept. The fetch phase now leaves such a page to the releaser.
- **A release reuses the previous release's database image when nothing it is built from changed** (#1469): the
  release names the previous `kalla/postgres` image (its tag and digest) when `images/postgres/` and
  `deploy/pgbackrest/pgbackrest.conf` are unchanged since that release's tag, so updating the stack leaves
  `kalla-postgres` running. The release notes say *Database image: new* or *unchanged from vX.Y.Z*. A dry run's
  `rebuild_postgres` input builds it anyway.
- **Renderer: Ubuntu's security fixes from a dated snapshot, Node pinned** (#1463): the renderer image upgrades its
  Ubuntu packages from a dated snapshot of Ubuntu's archive instead of the live one, which a cached release build never
  reached, and takes Node from NodeSource at an exact version. This release's renderer has Ubuntu's fixes up to
  2026-12-08, among them glibc 2.39-0ubuntu8.13 and dbus 1.14.10-4ubuntu4.2, and Node 26.15.0 (its security release of
  2026-12-07); `kalla-renderer` restarts with the new image when the stack is updated.
- **Parser: Debian's glibc, OpenSSL and D-Bus fixes, and LibreOffice 26.8.3** (#1454): the parser image installs its
  Debian packages from the snapshot of 2026-12-09, which brings glibc 2.41-12+deb13u6, OpenSSL 3.5.10 and D-Bus
  1.16.6, the fixes the image scan asked for. From that snapshot on Debian's security archive carries LibreOffice
  26.8.3 in place of 25.2.3, so legacy `.doc`, `.xls` and `.ppt` files and RTF are now converted by LibreOffice 26.8.3,
  under the same memory and file-size limits as before. `kalla-parser` restarts with the new image when the stack is
  updated.

## 0.14.0 (2026-12-11)

**Everything since 0.13.0 in one release: the .NET 10.0.16 security update, Fors 0.15.0, and ingestion breadth.**
The services build on .NET 10.0.16 (GHSA-jhxf-6qff-p2jg and the runtime advisories) with the images' Debian fixes,
ClamAV 1.4.7 and `kalla/postgres`'s glibc and openssl, and the Portainer stack runs the gateway on **Fors 0.15.0**.
Website crawling: sources that crawl the same pages share one frontier and one request per page (A-50), a rendered
page is one visit to its hosts (A-54), the embedding concurrency adapts to the gateway (A-53), legacy and
macro-enabled Office files are read when crawled (A-47, A-49), and a site profile is learned again after a redesign,
with proposals a platform admin approves or rejects (A-46, B-101). **The handbook search is on by default** (switch it
off under *Settings → Admin assistant*); its recall@5 on this release's handbook is **83.3%** (Swedish 81.0%,
English 85.7%; real BGE-M3 embeddings). The documentation is reorganised by reader (`docs/README.md`). Three
migrations; the crawl frontier is emptied once, so each website source's next crawl fetches every page in full.
**Rolling update: no**: `kalla-postgres` gets a new image and restarts once. No variable is required ([upgrade
guide](docs/upgrade-guide.md#0140)).

### Added

- **Site-profile proposals in the admin** (B-101): a website profile learned again that failed its check (a sample page
  loses more than 10 % of its text, ends empty, or the boilerplate share rises) is no longer left unseen. *Settings →
  Site profiles* shows *Made by* (learned, edited by hand or preset) and *Proposal* for each host; a row with a proposal
  shows its check, the profile fields it changes and its sample pages, with *Approve proposal* and *Reject proposal*
  (`POST /api/site-profiles/{id}/versions/{v}/approve` and `/reject`, platform admins, audited; the worker's
  `approve-site-profile` and `reject-site-profile` commands). Platform admins see the proposal in *Home*'s *Needs
  attention* (`site_profile_proposal`). `GET /api/site-profiles` returns each host's open `proposal`, and
  `GET /api/site-profiles/{id}/versions/{v}` a learned version's `sample`. New error code `site_profile_not_proposed`
  (409).
- **Site profiles re-learn after a redesign** (A-46): when a crawl's run shows a quality drop on a host (more pages
  whose profile root matched nothing, a higher boilerplate share, or a large change in text per page, against the
  host's parses before the run), the run report says so and the host's profile is learned again, at most weekly. A
  re-learned version that keeps every page's main text, leaves no page empty and doesn't raise the boilerplate share
  is applied at once; any other is stored as a proposal with its check, for a platform admin to approve or reject
  (the worker commands `approve-site-profile` and `reject-site-profile`; the admin screens follow).
- Every parse now writes its quality observation (`content."ParseObservations"`, kept 180 days), which the trigger
  reads.
- **One request for every source** (A-50): website sources that crawl the same pages share one crawl frontier, so
  two sources on one host in one window send one request per page; the second source's documents are served from that
  response, and their run items carry `fetch.shared`. A page fetched less than 12 hours ago
  (`Settings.Crawl.freshnessHours`, 0 turns it off) is served without a request in a scheduled run; a manual or
  revalidating run fetches it. A page that left one source's sitemap but not another's is checked with the normal `GET`
  both need; `HEAD` only when every source's claim is a removal check.
- **Embedding concurrency adapts to the gateway** (A-53): the worker's limit on concurrent embedding requests is no
  longer fixed. It starts at `Worker:Concurrency:embed` and never goes above it; it halves when a minute's p95 latency
  of the embedding calls is more than twice the baseline (the lowest per-minute p95 of the last 24 hours, at least
  200 ms), and at once on a `429` or a capacity refusal, never below 1; otherwise it grows by one a minute. The new
  gauge `rag.embed.concurrency_limit` shows the current limit.
- **Websites and URL lists take legacy Office and RTF files** (A-47): `.doc`, `.xls`, `.ppt` and `.rtf` found by a crawl
  or listed in a URL list are fetched and converted by the parser as uploads of those types are, with the same limits
  and failure reasons, instead of ending as "This file format is not supported yet." (`http.format_deferred`).
- **Macro-enabled Office files are read as text**: `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, are indexed
  like `.docx`, `.xlsx` and `.pptx`. The parser converts a copy without the macros (the VBA project, its signatures
  and Excel 4.0 macro sheets, found by name, relationship and content type) and never opens them. The result carries
  the warning `macros_removed`, and the original file is never offered for download. A plain `.docx`, `.xlsx` or `.pptx`
  that carries macro code is handled the same way. The upload dialog and the admin API take the three types; archives
  are still refused. The failure reason `upload.macro_enabled` is gone.
- An assistant template can carry an information class, which *Create assistant* preselects with the template (Citizen
  service public, the other two internal); the admin can change it, and *No template* leaves the choice as it was.
- *Your access* (the user menu, and Home's) names the running Källa release and the AI gateway's (Fors) version from
  its context; `/bff/user` returns them only after sign-in, so the sign-in page does not reveal them.
- **`scripts/ci/verify-local.sh`** (K-4): one command for the checks a change needs before a push. It runs
  `verify.yml`'s own path filter on the change, the guard job's checks, the build and only the backend test projects
  the change reaches in the project graph (every project for a package, build-file, contract or fixture change), the
  admin UI's lint, typecheck and Vitest, and prints one line for the pull request, saying when the browser tests are
  needed. `scripts/ci/backend-tests.sh` takes an optional list of test projects.
- **Repeat tests locally** (#1426): `scripts/ci/verify-local.sh --repeat N --class <name>` builds once, runs the guard
  checks once and then the class N times, and prints each test that failed at least once with its failures out of the
  runs, then a summary line. `--class` takes a full class name or `'*.<Class>'` and finds its project; `--projects` and
  `--all` pick whole projects; `--beside` runs projects as load beside every run, out of the exit code; `--jobs N` (also
  in `scripts/ci/backend-tests.sh`) keeps at most N test processes alive; `--out <dir>` keeps the runs and lets a long
  run go in batches. With none of them, both scripts behave as before.
- **`scripts/plan-entries.py queue`** (K-5): the ready work items by order, each with the open pull request that claims
  it, and the next free one (`--all`: every item). `plan-entries.py check`, run by the guard job, also checks each
  item's header: the fields, a known status and area, a unique id and order, and `waits-on` IDs that exist.
- **`scripts/inflight.py`** lists the open pull requests that change the same files as a branch or a list of paths
  (read-only; `--warn` prints notices for CI and always exits 0). Run it when starting an item.

### Changed

- **The handbook search is on by default** (#1386): `Settings.AdminAssistant.Handbook` is on where it was never saved,
  so the admin assistant searches the handbook and Help has its search box without a platform admin switching it on; a
  saved *off* stays off. While the assistant can't search the handbook, it says why when asked how the platform works:
  the search is switched off (and where to switch it on), or the handbook can't be searched on this deployment yet, and
  the pages are in Help.
- **On Fors 0.15.0**: the Portainer stack pins the gateway's 0.15.0 images (the GDM AI provider, .NET 10.0.16 for four
  high runtime and ASP.NET Core advisories, trace sampling at a tenth by default). The stack's proxy lets requests to
  the gateway be up to 100 MB (was 52 MB), for GDM's document conversion. The gateway's integration contract is
  unchanged.
- **Security updates: .NET 10.0.16 and the image scan's Debian fixes** (from the nightly audit): the services build on
  `aspnet:10.0.16` with the Microsoft packages at 10.0.16, the gateway's pins, and `Microsoft.Bcl.Cryptography` is
  pinned at 10.0.16 above the 10.0.2 that `Microsoft.IdentityModel.Tokens` brings in (GHSA-jhxf-6qff-p2jg, a .NET
  denial of service); the MCP server template follows. The aspnet base's libc6 (CVE-2026-136270) waits for
  Microsoft's rebuild of the image, excepted in the scan until 2026-12-28. The parser takes filelock 4.3.2 and uv
  0.13.13; its image's glibc and openssl fixes come with a newer LibreOffice (#1454). `kalla/clamav` builds on ClamAV
  1.4.7 (CVE-2026-76411, -76414, -76415, -76422) and `kalla/postgres` installs the fixed glibc and openssl over its
  base. **Rolling update: no**: the new `kalla/postgres` image restarts the database once (ClamAV restarts too).
- **The crawl frontier is re-keyed** (A-50): the migration empties `CrawlFrontier` and `CrawlClaims`, so each website
  source's next crawl fetches every page in full once (no conditional requests, no `lastmod` skips).
- **A rendered page is one visit** (A-54): the page's main document takes the host's slot as before, and its own
  subrequests (data, uncached scripts and stylesheets) take none: they go as the browser issues them, each holding a
  connection of the host's cap (on the page's own host the page's own connection, one after another), bounded per page
  by `Render:MaxRequests` and `Render:MaxBytes`. When the page is done, its own host and every host its subrequests
  reached wait the full interval (`Crawl-delay` included) from then, so a `Crawl-delay` spaces pages, not the requests
  of one page. A host in back-off still gets its subrequests' slots one by one, a paused or blocked host is refused, and
  the guard, robots.txt, the method policy and the blocked-hosts list still apply to every subrequest. On a fixture
  single-page app at 1 request a second a page with 8 data requests renders in about 0.6 s instead of 7.8 s.
- **The admin's query embedding takes the `Retrieval` limits** (#1273): the test panel and the retrieval test now read
  `Retrieval:AttemptTimeout` and `Retrieval:TotalTimeout` as kalla-api does, instead of the built-in 1.5 s and 2 s that
  no configuration reached. The defaults are unchanged.
- The `mcp` network's default subnet moves from 172.30.17.0/24 to 10.217.17.0/24, outside Docker's default address
  pools, so an update no longer fails ("Pool overlaps", HTTP 500 in Portainer) on a host whose networks took that
  range (#1355). `KALLA_MCP_SUBNET` still sets it; the firewall and `Tools:HostedNetworks` follow.
- The seeded assistant templates have English names and descriptions (Citizen service, Staff policy questions, Case
  handling support), as the rest of the admin UI; their instructions stay Swedish, the language of the answers.
- **Admin UI dependencies:** the admin UI's lock takes minimatch 11.0.10 (npm `overrides`, was 11.0.9) for
  GHSA-3924-r96c-gp9w, and the dated audit exceptions for minimatch and cross-spawn are removed. Development
  tooling only; the built bundle is unchanged.
- **The image scan's nine exceptions for 0.12.0's parser are gone** (#1258, #818): the released 0.13.0 parser image
  carries opencv-python-headless 5.1.0.95 (FFmpeg 9.0.2), which has none of them, and audit.yml now scans that image.
  The thirteen findings fixed only in FFmpeg 9.1 stay excepted until 2027-01-31.
- **Fewer merge conflicts: sorted registries.** The admin error codes (`AdminErrorCodes.cs`, `error-codes.json`), their
  texts and the worker's failure texts in `messages.ts`, the groups of `labels.ts` (but those that list an enumeration
  in its order) and kalla-admin's lists of route groups and services are kept sorted by key, so two pull requests that
  each add an entry no longer both write at the end. `scripts/check-sorted.py` checks it in `verify.yml`'s guard job,
  and `--fix` sorts. The handbook's error-code and failure-reason references follow the new order.
- **The handbook's manifest is no longer committed:** `scripts/handbook/generate.py` writes `manifest.json` only into a
  bundle (`--bundle`: the release, the AppHost) and builds it in memory for `--check` and `check.py`. A change to a page
  file or a `docs/` page needs no regeneration any more.
- **kalla-admin's registrations moved out of `Program.cs`:** the `/api` route groups are mapped in `AdminEndpoints.cs`
  and the services registered in `AdminServices.cs` (one method per feature; the hosted services in the order they
  start). Program.cs keeps the host, the database, authentication and the pipeline. No behaviour changes.
- **Results and decision lines are one file each:** to-verify results go in `plans/work/results/`
  (`<stream>-<row>-<slug>.md`) and new dated decision lines in `plans/decisions-log/`; `scripts/plan-entries.py`
  prints them together, checks them in the guard job and folds them into `plans/archive/` at a release.
- **The developer pages are in `docs/develop/`** (K-7): `local-development.md` and `ci-runner.md`, out of Help and
  the release bundle, on the website under *Develop*. `local-development.md` adds the hosted MCP server
  (`mcp-kommun`, port 7405), the realm's tool clients and the generated tool secrets, and takes in the dev seed of a
  URL-list source and the retrieval check; `ci-runner.md` adds the release's `portainer_upgrade_from` input.
- **The install pages, one path per target** (K-8): `docs/optional-components.md` is new (the malware scan, ClamAV
  signatures through a proxy, the renderer, rerank, telemetry and Open WebUI, each with its Compose, Portainer and
  Kubernetes switch), and `docs/keycloak.md` is now the sign-in page for every provider, with the setup wizard, the
  `/mcp` clients' `Mcp.Use` scope and the tool identity. `production-setup.md` stays the Compose reference;
  `portainer.md` points to its `v0.12.0` version for an upgrade from before the rename and says that a stack has no
  restore procedure yet. Stale statements are fixed against `deploy/` and `src/` (the gateway CA's path, the `mcp`
  profile, `--data-root` and `host-paths`, the `kalla-mcp-kommun` image, kalla-api's `/mcp` token checks, the
  development ports), and the install pages end with `deploy/doctor.sh`.
- **Running it: the runbook split by task** (K-9): `docs/backup-and-restore.md` (backups, the point-in-time restore and
  its drill, key escrow, the upload copy), `docs/secrets-and-certificates.md` (renewals and rotations, one procedure for
  the internal certificates and the CA), `docs/costs.md` (the platform's cost beside the gateway's, gateway keys and
  budgets) and `docs/public-records.md` are new; the runbook keeps ownership, the everyday commands, the daily checks
  (now with `deploy/doctor.sh`), updates and restarts, crawl politeness, new departments and incidents, with a contents
  line. The Portainer specifics went to `portainer.md`, the host firewall's commands to `network-and-ports.md`. Stale
  statements are fixed against `deploy/` and `src/` (the admin UI's *Tool servers* page, the firewall override's env
  file, the restart timer only with `--hardened`, the configured 35-day retention, the escrow set's files). The
  website's *Security and compliance* group is now *Admin and compliance*, with the costs and public-records pages.
- **The guard checks protected paths on every branch** (K-2, #1388): `.github/stream-ownership.txt` is now the
  protected-paths list, and `scripts/check-ownership.py` checks each pull request by its branch's kind (`work/`,
  `design/`, `fix/`, `release/`, `dependabot/`; any other prefix fails, `a/`, `b/` and `main-session/` until the
  branches open at the switch are merged). Design documents and the root files change only on `design/…`, a
  `work/<id>-…` branch may tick its own item and results, and `release/…` may write what a release folds. The guard
  runs the base's copies of the script and the map. The release's pinning pull request opens on
  `release/<version>-pin-portainer`.
- **Admin and compliance pages** (K-10): `docs/admin-assistant.md` (what the admin assistant can look up and propose,
  what it sends to the model and what is kept, switching it on, its cost, limits, metrics and failures) and
  `docs/tools.md` (the hosted MCP server on Compose, Portainer and Kubernetes, the tool identity's sign-in, registering
  a server, approvals, grants, drift, the Entra certificate's renewal, and `/mcp` for MCP clients) are new, gathered
  from the production setup, the runbook, `how-it-works.md`, `portainer.md` and `kubernetes.md`. `how-it-works.md`
  describes `/mcp` as built (`search_knowledge` and `list_collections`), and adds skills and tools; `admin-assistant.md`
  says the handbook search is off by default. `security-events.md` lists only the 5014 `SourceKind` emitted
  (`tool_result`), drops the reason `skill_audience`, names 6005's *Stay signed in* and points each alert to its page.
  `accessibility-statement.md` gives the tested pages, themes and widths as of 2026-12-03. `keycloak.md` says that an
  MCP client is registered through the admin API, since the admin UI still shows the type as *Later*.
- **The documentation index, the introduction and the upgrade pages** (K-11): `docs/README.md` (new) lists every page
  by reader (overview, install, run it, admin and compliance, develop) with the reading paths and the page template
  for writers; Help leaves it out. `docs/introduction.md` describes the platform as of 0.13.0 (skills and tools,
  `/mcp`, the admin assistant, Help, e-mail ingestion, site-profile learning, the renderer), every service of
  `deploy/compose.rag.yaml` with its profile, and where the project stands. `docs/upgrade-guide.md` starts with the
  procedure every upgrade uses (*Upgrade procedure (Compose host)*, *Image pins* with `KALLA_MCP_KOMMUN_IMAGE`,
  *Superuser steps*, *Change types*, *Rolling back*), then the release sections, unchanged; the doctor's
  `--env-file` sentence says what `deploy/doctor.sh` reads. `docs/zero-downtime-updates.md` follows the upgrade
  procedure, runs `docker compose up -d` after `rolling-update.sh` for the profile services, and points to the upgrade
  guide for the releases that can't roll. The website lists the
  quick start under *Deploy* and the CI runner under *Develop*, and no longer the test host.
- **Docs: the team's notes and history out of `docs/`** (#1378): `test-host.md` is in `plans/work/`, the phase-named
  `p1a-local-run.md` and the stakeholder pages `phase1-guide.html` and `stakeholder-report.html` in
  `plans/archive/docs/`; the root README's documentation list follows `docs/README.md`; the release bundle carries
  the introduction instead of the test host.
- **CI for big items** (K-3): `verify.yml`'s heavy jobs run only on a pull request to `main` that is not a draft; a
  draft, and a pull request to another branch (a big item's part), run only the guard job (`changes, ownership,
  doc-refs`), which now runs on drafts too. `pages.yml`, `entra.yml` and `parser.yml` take only pull requests to
  `main`. A dispatch of `verify.yml` takes an optional input `base`: `main` runs only the jobs the branch's changes
  since `main` need. A big item no longer falls back to one draft with one commit per part.
- **Issues carry area labels** (K-6): `area:worker`, `area:admin`, `area:deploy`, `area:ci` and `area:docs` replace
  `stream-a` and `stream-b`, which are gone; the open issues were relabelled by what they are about.

### Fixed

- **The Files list's e-mail link is a full-size target** (B-104 follow-up): the e-mail's name after "Attachment
  of" in an attachment's row is 24 px high, as WCAG 2.5.8 asks of a target next to another. The browser tests' e-mail
  spec runs as its own project after the accessibility checks (it adds a parser document to the shared files pipeline)
  and scans its own pages.
- **The gateway key read-back's help text names Help's Costs page** (#1389), where the reasons moved; the runbook's
  pointer section is gone.
- **Legacy Excel sheet names** (#1407): the chunks of an uploaded or crawled `.xls` workbook now carry the sheet name in
  their heading path, as those of an `.xlsx` do.
- **Settings on a phone** (#1392): after choosing to stay with unsaved changes, the *Section* picker shows the open
  section again instead of the one that was not opened.

## 0.13.0 (2026-12-03)

**P2 waves 3 to 6: tools and MCP, the admin assistant, and the handbook.** New: skills and hosted MCP tool servers with
their approvals, grants and drift checks, and the agent loop that lets an assistant call them (B-84 to B-107; nothing
runs until a platform admin registers a server, and only read-only tools are approved); the platform MCP server
`/mcp`, with *Access over MCP* on a knowledge base's *Sharing* tab (#1190); the admin assistant, which reads as the
signed-in user with thirteen read tools (B-108 to B-111; off until a platform admin chooses a model and a ceiling),
and its *Writes* switch, which ships off and stays off in a real deployment until the data protection officer has
answered (B-113 to B-115, A-59); the handbook, the admin UI's documentation in the image, read under *Help* (A-60 to
A-62, B-116 to B-118). **The handbook search ships off by default**: a platform admin switches it on under *Settings →
Admin assistant*. Its recall@5 on this release's bundle is **86.5%** (Swedish 82.5%, English 90.5%; 126 questions,
real embeddings). Ingestion: e-mail (`.eml`, `.msg`) with its attachments as child documents (A-48), shown in the
admin's Documents tab and Files list (B-104), site-profile
learning (A-45), publish plans from effect tags shown as a table (A-52, B-102); the worker split into libraries (#511).
The parser's opencv wheel bundles FFmpeg 9.0.2 (#818). On **Fors 0.14.0**, as 0.12.0. Twelve migrations; **Rolling
update: no**: `kalla-migrate` keeps the old kalla-api, kalla-admin and worker out of the database until their new
versions start, with nothing to stop by hand. No variable is required; the new ones have defaults ([upgrade
guide](docs/upgrade-guide.md#0130)).

### Added

- **Backup items on Home** (#1134): platform admins see in *Needs attention* what `deploy/doctor.sh` blocks on in the
  backups: no pgBackRest stanza, the WAL archive behind (over 5 minutes, or more than 2 segments waiting), no full
  backup or none in 26 hours, and a `backup.prom` that can't be read or is 10 minutes old. kalla-admin reads
  `backup.prom` from `/var/lib/kalla`, which `compose.backup.yaml` mounts read-only (`Backup:StatusFile`); without that
  overlay no backup item is raised. `backup.prom` gains `rag_backup_wal_ready_segments`.
- **The skills and tools schema** (B-86, #1135): one migration adds `config."Skills"`, `SkillVersions`,
  `SkillVersionFiles`, `SkillVersionLinks`, `SkillShares`, `ToolServers` (with `CK_ToolServers_Clearance`: a
  `sensitive` server runs on-prem, an `internal` one on-prem or in the EU, an external one is `public`), `Tools`,
  `ToolDefinitions`, `ToolApprovals` and `ToolDepartmentGrants`, each with the config outbox trigger (draft skill
  versions skipped); `audit."ToolCallEvents"` and `audit."ToolDefinitionObservations"`; and `AssistantVersions.Skills`
  (at most 20 links), also in the view `PublishedAssistantVersions`. kalla-admin manages the tables, kalla-api reads
  them and appends the tool audit, the worker reads none. Nothing uses them yet (B-87 onwards).
- **Tool policy and the tools' pure rules in `Kalla.Domain`** (B-85, #1135): `ToolPolicy.Visible` and `Authorize` over
  `RunPolicyState` and the config snapshot, with tools design §5.1's four layers (server, skill, assistant, client),
  built-ins passing by construction and names sorted; the clearance, result level and residency rules of §5.3;
  `LethalTrifecta.Evaluate` (§5.4); the definition hash over RFC 8785 canonical JSON (§4.4, `icons` and `_meta`
  excluded); model names `{serverSlug}_{toolName}` with the 55 + 8-hex cut (§6.4); `CostEstimate` (the gateway's text
  formula) and `AgentLimits` (§6.5); `SwedishCalendar`. No behaviour changes yet: the tool tables and the hub follow
  (B-86, B-89). `CanonicalJson` moved from `Kalla.Pipelines` to `Kalla.Domain` unchanged.
- **`kalla-mcp-kommun`, the first hosted MCP server** (B-93, tools design §8.1, §8.5): the project
  `src/Kalla.Mcp.Kommun` with the mock fee calculator's tools `list_fee_types` and `calculate_fee` (read-only,
  idempotent, closed-world; structured results that name their source and validity date and say `sample_data: true`).
  Stateless Streamable HTTP on `/mcp`; an app-only token for its own audience with the role `Tools.Invoke` (401 without
  a valid token, 403 for another audience, a missing role or a user's token); tariffs as data in
  `Data/tariffs/*.json`, checked against `Contracts/tariff.schema.json` at start (an invalid file stops the server);
  `/health/live`, `/health/ready`, `/version`. Its golden `tools/list` is `Contracts/tools.golden.json`, and
  `tests/Kalla.Mcp.Kommun.Tests` holds the contract tests. The AppHost runs it as `mcp-kommun` against the local
  Keycloak. Not yet in a deployment: the Compose overlay and the image come with A-56, the realm's client, role and
  client scope with B-89.
- **The crawl claims table** (B-100, #1135): one migration adds `content."CrawlClaims"`, one source's claim on a URL of
  the shared crawl frontier (key (`Classification`, `UrlHash`, `SourceId`), `RunId`, `Depth`, `Leaf`, `Listed`,
  `RemovalCheck`, `ClaimedAt`; index on `RunId`). The worker reads and writes it, kalla-admin reads it. Nothing uses it
  yet: A-50 re-keys `CrawlFrontier` and moves the crawl onto it.
- **Skills in the admin API** (B-87, #1135): `/api/skills` creates a skill (a platform skill, with no department, by a
  platform admin only) with one draft: description, body, license, level, up to 20 text files under `references/` or
  `assets/`, up to 15 tool links, test questions as `evals/evals.json` and `kalla.json`, checked against the new
  `contracts/skill/v1/manifest.schema.json` (a `collections` member is refused). Saving refuses the format and limits
  of tools §3.1 and §3.4 (ASCII name, description ≤ 1,024, body ≤ 20,000 characters, reserved tags, paths, `scripts/`)
  with `skill_format` and returns the links' grants and levels as warnings; **validate** lists what publish would
  refuse; **publish** makes an immutable version whose label is greater than every existing one; **serve** and
  **rollback** re-check every assistant whose published version links the skill (V4, V5, V6, V12, V13, V14) and refuse
  with the list (`serve_breaks_assistants`); **retire**; and the share list, whose removal of a department is refused
  while one of its assistants links the skill. Audited as `create`, `update`, `draft.save`, `publish`, `serve`,
  `rollback`, `retire` and `share` on `skill`. *Settings → Role groups* gains **Skill editors** (`rag-skill-editor`).
- **Skills on assistants** (B-88): an assistant draft links skills (`skills: [{ skillId, excludedToolIds }]` on
  `PUT /api/assistants/{id}/draft`; absent keeps the links), checked on save as warnings and on publish and restore as
  refusals (V4, V12, and V34: a linked skill exists and is served). On the RAG path every linked skill's served body is
  appended to the system prompt as `<skill_content name="…">` in link order and counts in the mandatory part; more than
  6,000 estimated tokens of bodies is refused (`skill_bodies_too_long`). kalla-api's snapshot carries the served
  versions, so serving or rolling back a skill reaches the next turn without republishing an assistant. The tag
  neutraliser now also breaks the skill and tool tags in sources. The detail carries `usesTools`, versions and the
  diff carry the skills, a copy keeps the skills the target department may use, and the test panel lists the skills
  it included.
- **The tool hub's connection layer** (B-89, tools design §4.1–§4.4, §4.6): the library `src/Kalla.Tools`, run in
  process by the chat role of kalla-api and by kalla-admin (never the worker). One pooled MCP client per tool server and
  config version (Streamable HTTP only, no client capabilities, no redirects, recreated after a closed transport or a
  session 404, closed after 10 minutes idle, at most `Tools:MaxPooledClients`, default 50); the tool identity
  `kalla-tools` asks the OIDC authority (`Tools:Authority`, default `Oidc:Authority`) for a client-credentials token per
  server scope, signed with the certificate `Tools:CertificatePath` when it is mounted, otherwise with the client secret
  `Tools:ClientSecret`; a server's host must resolve into `Tools:HostedNetworks` (the `mcp` network) on every
  connection; every connection re-lists the tools and holds back a tool whose definition changed or vanished (event
  5012 and a row in `audit."ToolDefinitionObservations"`); a refused credential or a failed token is event 5013 and no
  request. Readiness fails while an active server needs the credential and there is none, or the certificate expires
  within 7 days. The policy snapshot now carries the tool servers, tools and their pinned definitions. The Keycloak dev
  realm gains `kalla-tools`, `kalla-mcp-kommun` (client role `Tools.Invoke`) and the client scope `kalla-mcp-kommun`,
  and `deploy/keycloak/rag-additions.tools.json` holds the same rows for a shared realm; the AppHost wires them.
  `FakeMcpServer` in `Kalla.TestKit` is the tool server of the tests.
- **The MCP server template `kalla-mcp-server`** (B-99): `templates/mcp-server/`, packaged as `Kalla.Templates`
  (`templates/Kalla.Templates.csproj`), makes a hosted MCP server for a team's own repository with
  `dotnet new kalla-mcp-server -n Kalla.Mcp.<Name>`: tools design §8.1's tree and conventions (stateless `/mcp`, an
  app-only JWT with `Tools.Invoke` for `kalla-mcp-<name>`, health and version endpoints, OpenTelemetry, JSON logs, a
  chiseled non-root image), one sample tool, the golden `tools/list` in `contracts/tools.golden.json`, the contract,
  auth and `ReadOnly` tests, and a verify workflow. `tests/Kalla.Mcp.Kommun.Tests` packs it, generates a server into a
  temporary directory and runs that server's contract tests.
- **E-mail attachments as child documents: the schema and the serving side** (B-103, #1135): one migration adds the
  `attachment` identity kind to `content."Documents"` with `ParentDocumentId` (foreign key to the e-mail, `ON DELETE
  CASCADE`: purging an e-mail purges its attachments), `AttachmentOrdinal`, `Depth` (default 0) and the check
  `CK_Documents_Attachment` (the three set together, depth 1 or 2, and only for an attachment). The Knowledge API cites
  an attachment by its file name with `parent` `{ id, title }`; its `url`, `download_url` and `source_type` follow the
  e-mail at the top of the chain (an uploaded e-mail's attachment is downloaded by grant, a crawled one's links to the
  e-mail and is not served), and it is visible only while its e-mails are. The chat label reads "Bilaga *name* i
  *subject*" / "Attachment *name* in *subject*". A macro-enabled Office file is never served: no `download_url`, and
  `GET /v1/documents/{id}/content` answers 404 `content_not_served`. Nothing writes attachments yet (A-48).
- **The platform MCP server `/mcp`** (B-95; tools design §7): the `mcp` role of kalla-api serves `search_knowledge` and
  `list_collections` to MCP clients over stateless Streamable HTTP, for users signed in at the deployment's identity
  provider with the delegated scope `Mcp.Use` (`RagApi:Authority`, default the admin's `Oidc:Authority`;
  `RagApi:McpScope`, default `Mcp.Use`). Only clients registered as `mcp-client` (by their token's `azp`) are served,
  capped by their ceiling and by the new collection audiences (`config."CollectionAudiences"`); download links last an
  hour. The protected-resource metadata is at `/.well-known/oauth-protected-resource/mcp`. Unknown clients raise
  security event 5009; `Mcp:CallsPerMinutePerUser` (60) limits tool calls per user.
- **The admin assistant's tool registry and its first three tools** (B-108, admin design §18.3, §18.4):
  `AdminToolRegistry` in `Kalla.AdminApi` lists the tools a user may call (`AdminToolPolicy`, the routes' policies
  from the permission matrix, sorted by name) and calls one by name in the user's own request: arguments checked
  against the tool's closed JSON Schema (`invalid_arguments`), a refused or unknown name `denied` with event 6006
  through the routes' throttle, an object outside the user's departments `not_found`. `get_overview`,
  `list_assistants` and `get_assistant` run the queries of `GET /api/overview`, `GET /api/assistants` and
  `GET /api/assistants/{id}`, which moved out of the route lambdas unchanged, and return at most `limit` rows (20, at
  most 50) with the total, instructions cut at 8,000 characters, every object with its admin UI path, the level of
  the objects returned and their links. Nothing calls the registry yet: the loop and its routes follow (B-109).
- **The admin assistant's knowledge base tools** (B-110, first part; admin design §18.4): `list_collections` (`view`
  mine, shared or all, and `q`), `get_collection` and `list_sources` run the queries of `GET /api/collections`,
  `GET /api/collections/{id}` and `GET /api/collections/{id}/sources`, which moved out of the route lambdas unchanged.
  A department a knowledge base is shared with gets its shared summary only from `get_collection`, as from the route,
  and no sources (`not_found`). Results hold at most `limit` rows with the total, every knowledge base, source,
  linking assistant and latest run with its admin UI path, and the level of the objects returned. Nothing calls the
  registry yet (B-109).
- **Direct tool links on assistants** (B-105): an assistant version links approved tools directly, without a skill
  (`AssistantVersions.Tools`, `[{ toolId }]`, at most 20; migration `AssistantDirectTools`, also on the view
  `PublishedAssistantVersions`). `PUT /api/assistants/{id}/draft` takes `tools: [{ toolId }]` (absent keeps the links;
  more than 20 refused as `too_many_tools`); V12 warns on save and refuses on publish a tool that is not active, not
  allowed or not granted to the assistant's department (`tool_not_granted`), and V5, V6, V13 (`lethal_trifecta`,
  naming the tool) and V14 now consider the direct tools with the skills' tools. A direct link alone makes the
  assistant use tools (`usesTools`, the agent mode); the tool policy lets a direct link pass layers 2 and 3, listing a
  tool linked both directly and through a skill once. Versions, the diff (`toolsAdded`, `toolsRemoved`), restore and
  the next draft carry the links, and a copy keeps the tools granted to the target department.
- **User menu** (B-112, as Fors #129): the user card at the bottom of the side menu is now a menu button. Its menu
  holds the theme (Light, Dark, Lumen; it was above the card and missing between 768 and 1,024 px), *Your access* (the
  roles and departments of the session, the same as Home's) and *Sign out*. On a phone the card in the Menu sheet opens
  the same menu as a sheet with a Close button. The theme's storage key and the three themes are unchanged.
- **The admin assistant's loop, routes, settings and conversation row** (B-109, admin design §18.2, §18.5–§18.8):
  `GET /api/admin-assistant/capabilities` (`{ "enabled": false }` while off) and `POST /api/admin-assistant/chat`, one
  turn as `text/event-stream` with the events `status`, `tool_read`, `delta`, `done` and `error`
  (`contracts/admin/v1/admin-assistant-stream.json`), policy `Read`, 15 turns a minute per user, one turn at a time per
  conversation (409 `turn_in_progress`), text messages only and a new conversation with one message (400
  `conversation_required`). `AdminAgentLoop` runs the caller's visible tools through Fors with the shared tool-calling
  parts (`x-fors-step: admin-assistant-{n}`, the turn as `x-fors-run-id`, the conversation as `x-fors-session`), within
  the agent limits and a final step with `tool_choice: none`, text held back while a step may still call tools (tools
  design §6.7), every result wrapped as untrusted (event 5014 on a neutralised tag). `Settings.AdminAssistant`
  (`GET/PUT /api/settings/admin-assistant`, platform admins): the model (V32: a chat model with tool support, servable
  at the ceiling and listed for the key), the ceiling (`Eu` or `OnPrem`, no default), an optional gateway key and the
  limits (V30); the assistant stays off (409 `admin_assistant_off`) until a model and a ceiling are chosen.
  `config."AdminAssistantConversations"` keeps one row per conversation with its session and ceiling and no content: a
  `sensitive` result or page sets it to `OnPrem` before the next model call, and without an on-prem model the turn ends
  with `residency_not_met`; sign-out and the retention step remove the rows. Metrics `rag.admin.assistant.turns`,
  `.tool_calls`, `.step.duration`, `.tokens`, `.cost_usd`. FakeGateway's demo answer reads Home for a question about a
  sync, a run or a failure. A FakeGateway script step `{"text": …, "calls": […]}` writes text before its calls.
- **The admin assistant's panel** (B-111, admin design §18.9): while `GET /api/admin-assistant/capabilities` says the
  assistant is on, the top bar has an *Assistant* button beside search and search lists it. From 1,280 px the panel is
  docked on the right beside the page (440 px, resizable 360–600 px with the pointer or the arrow keys, but never so
  wide that the page gets less room than at 1,280 px with 440 px); below that it is a drawer. It answers in a strict
  Markdown subset with links to admin pages only, shows what it checked and each answer's model, residency, tokens and
  cost, offers starter prompts for the page, sends the page's object as context (removable), says when a chat has gone
  on-prem only, and has *Scope*, *New chat* and *Stop*. Messages stay in memory: only the panel's open state and width
  are kept in the browser (`ume-assistant-panel`). Off, or when the capabilities can't be read, nothing of it shows.
  The answers come with B-109.
- **The admin assistant's run and content-gap tools** (B-110, second part; admin design §18.4): `list_runs` (a source's
  runs newest first, paged by the route's `after` cursor), `get_run` (one run with its crawl report as JSON text cut at
  8,000 characters) and `get_content_gaps` (an assistant's content-gap report for `from` to `to`) run the queries of
  `GET /api/sources/{id}/runs`, `GET /api/runs/{id}` and `GET /api/assistants/{id}/gaps`, which moved out of the route
  lambdas unchanged. Each object comes with its admin UI path, and the level is that of the run's source and knowledge
  base, or of the assistant and the knowledge bases the report names. Arguments a route refuses with its 400 (a period
  ending before it starts or longer than 400 days, an unknown cursor) give the tool's `invalid_arguments`. Nothing
  calls the registry yet (B-109).
- **The admin assistant's cost and access tools** (B-110, last part; admin design §18.4): `get_object_costs` (one
  assistant's or one knowledge base's cost for a period, `kind` picking the route; a knowledge base's cost for its
  owning department only), `get_cost_report` (the cost report of the user's departments with the route's period,
  department and kind filters; `Manage`) and `explain_access` (why an assistant is or isn't available to a client and a
  subject; `Manage`) run the queries of `GET /api/assistants/{id}/costs`, `GET /api/collections/{id}/costs`,
  `GET /api/costs` and `POST /api/access/explain`, which moved out of the route lambdas unchanged. Cost results are
  `internal` at least; a `rag-editor` gets `get_object_costs` but not the report or explain access. With these the
  registry holds the twelve tools of §18.4. Nothing calls it yet (B-109).
- **Settings: the Admin assistant section** (A-57, admin design §18.6, §18.9): `/plattform/settings/admin-assistant`
  in the Settings page's *Platform* group, and in search (Ctrl K). The model (chat models with tool support, those the
  key may not use or the ceiling does not allow greyed out), the ceiling as two radio cards *EU* and *On-prem* with
  neither chosen until one is saved and the sentence about what is sent and the data protection assessment beside it,
  *Switch off* to clear both, the optional gateway key (the assigned keys of every department; none runs the calls as
  the admin service's own key) and the three limits per question with their units and hard caps. While the saved
  model or ceiling is unset the section says the assistant is off. The server's refusals show on their fields, and
  after a save the top-bar *Assistant* button appears or goes without a reload.
- **The admin assistant in the docs** (A-58): `docs/how-it-works.md` says what the assistant is and is not (reads as
  the signed-in user, changes nothing, keeps no transcript, links only to admin pages), what its twelve read tools
  cover, how the panel works, what a tightened chat is and what to expect of real models; `docs/production-setup.md`
  has switching it on (model, ceiling and what each choice sends where, the DPIA condition, the optional gateway key,
  the limits); `docs/runbook.md` has its cost in the gateway, its metrics, turn and tool-call outcomes and security
  events 6006 and 5014, which `docs/security-events.md` now describes for the assistant too.
- **The handbook's layout, generator and checks** (A-60): `handbook/` holds the documentation for the people who use
  the admin UI (admin design §19.2), with `handbook/README.md` stating the writing rules, the front matter and the
  folders. `scripts/handbook/generate.py` writes the reference from the code (error codes and messages, the V-rules,
  Needs attention kinds, settings, roles and policies, run states, failure reasons, deny codes, security events,
  metrics, the glossary) and `handbook/manifest.json` (per file its path, source and SHA-256; the `docs/` pages are
  listed as `operations/`). `scripts/handbook/check.py` checks routes, marked labels, links, section length, headings
  and front matter; both run in `verify.yml`'s guard job. The website publishes the handbook under `/docs/handbook/`.
  Nothing is searched yet.
- **The admin image carries the handbook** (A-60; admin design §19.1): `release.yml` writes the handbook's bundle
  (`handbook/` with `manifest.json`, the release's version and each file's SHA-256) and the admin publish adds it to
  the image. Nothing reads it yet. The pull request template has a *Handbook* section.
- **The handbook's page files, and the assistants written** (A-61): every admin route and tab has a page file in
  `handbook/pages/` (admin design §19.2). `scripts/handbook/generate.py --pages` writes the skeleton of a missing one
  from the router and the page's view (front matter, the fixed sections, one `TODO` per field, button, column and
  state) and never overwrites a file that exists; `check.py` now fails on a route or tab without a page file and on a
  page file whose route or tab does not exist, and `check.py --release` on a `TODO` left in one. The assistants' pages
  are written: the list, the assistant's *Build*, *Quality*, *Versions*, *Access* and *Usage* tabs, and the test
  panel; the other areas' pages are skeletons until A-62.
- **The admin assistant's confirmation protocol for writes, shipped off** (B-113, admin design §18.11, §18.14):
  `Settings.AdminAssistant.Writes` (`off` by default, `on`; `GET/PUT /api/settings/admin-assistant`, platform admins)
  and `capabilities.writes`. With writes on, a write tool the user's own role allows is listed; its call never runs in
  the loop: the tool's preview runs as the user, a pending action is stored in the new `config."PendingAdminActions"`
  (five minutes, one unconsumed per conversation, a new proposal replaces the old), the stream sends
  `confirmation_required` (a card of fixed texts and stored values), and one final step with `tool_choice: none` ends
  the turn `proposed`. A second write call in a step, or one beside reads, gets `one_change_at_a_time`; one in a turn
  that neutralised reserved tags gets `confirm_with_user_first`. `POST /api/admin-assistant/actions/{id}` with
  `{ "decision": "apply" | "reject" }` consumes the action of the caller's own session and subject in one statement
  (404 `action_gone` otherwise, 6006 for another session's or subject's), decides the tool's policy again and runs the
  stored arguments through the route's own write with the stored version (409 `concurrent_change`); with writes off it
  answers 409 `admin_assistant_writes_off`. `audit."AuditLog"."Origin"` is `admin-assistant` for such a write, with the
  action's id in `Details`. The one-turn lock moves to the conversation's row (`TurnStartedAt`, stale after 120 s), so
  two `kalla-admin` instances share it. Metric `rag.admin.assistant.actions{tool, outcome}`. No write tool ships yet
  (B-114). FakeGateway's `fake-tools:propose [tool] [id]` makes the fake model call a write tool.
- **The admin assistant's first five write tools, shipped off** (B-114, admin design §18.12): with
  `Settings.AdminAssistant.Writes` on, a user with `Edit` gets `pause_source`, `resume_source`, `sync_source`,
  `cancel_run` and `save_assistant_draft`. Each mirrors its route (`POST /api/sources/{id}/pause`, `/resume`, `/sync`,
  `POST /api/runs/{id}/cancel`, `PUT /api/assistants/{id}/draft`): the route's write is now one method that the route
  and the tool's confirmed change both call, beside a preview half that runs the route's checks without saving, so the
  policy, the department scope, the refusals (`source_not_pausable`, `source_paused`, `run_not_active`), the version
  check and the audit entry are the route's own. A card shows fixed texts per tool and field, in the admin UI's words
  (a source is fetched; states, phases and times as the pages write them), and stored values only: the source with its
  knowledge base, schedule and next scheduled fetch; the last fetch and the fetch that starts; the run with its
  progress; the draft's changed fields before and after with every V-rule finding as a warning.
  `save_assistant_draft` never publishes and takes only the instructions, the model or the knowledge bases to change;
  every field it is not given keeps the draft's value, or the published version's. A sync expects the source as the
  preview saw it, a cancel the run's state, a draft save the draft (without one, the assistant): a change since is
  `concurrent_change`. With writes on, the assistant's frame no longer sends the user to the page for these changes.
- **The admin assistant's proposal card** (B-115; admin design §18.13): with writes on, a change the assistant proposes
  shows in the panel as a card where the turn ended: the server's title, the object as a link, the changes as a before
  and after table (a long text such as an assistant's instructions as a line diff, folded past ten lines), the warnings,
  *Apply* and *Reject*, and the time left. The title, the labels and the warnings are the server's fixed texts and the
  values are shown as plain text; nothing of a card is stored in the browser. A card shows what the server said
  (*Applied* with a link to the page, *Rejected*, *Changed by someone else* with *Preview again*, or why it was not
  applied) and turns *Expired* or *Replaced* by itself; only a waiting card can be applied, focus never lands on
  *Apply*, and Enter in the input only sends questions. After *Applied*, an open assistant, source or run page of the
  object changed reloads, or, with unsaved edits, says *This was changed elsewhere* and keeps them. The Scope line says
  the assistant can propose changes while writes are on.
- **The admin assistant's *Writes* switch and the audit log's origin** (A-59; admin design §18.11, §18.13, §18.14):
  *Settings → Admin assistant* has a switch *Let the assistant propose changes*, shown only while a model and a
  ceiling are chosen, off by default, with the sentence that each change is shown first and runs only when the person
  confirms it, as that person; the form always sends `writes`, and sends `off` while the assistant is off. `GET
  /api/audit` and `GET /api/audit/{id}` return each entry's `origin` (`admin-assistant` or null), and `GET /api/audit`
  takes `origin=pages|admin-assistant` (anything else `400 invalid_value`) within the route's department scope. The
  *Audit log* shows *via the assistant* beside the actor and in the detail, and has an *Origin* chip (*All*, *The
  pages*, *The assistant*) kept in the address. The *Admin assistant* and *Network* sections' descriptions say what
  they hold. `production-setup.md`, `runbook.md`, `security-events.md` and `how-it-works.md` describe the switch, the
  five changes and what is never proposed, the data protection sentence, the origin, `rag.admin.assistant.actions`'
  outcomes, the card's refusals and 6006 for a confirmation of another session's action. No upgrade step.
- **Handbook:** the pages for knowledge bases (the list and the six tabs), a source and a publication are written
  (A-62), read against the running pages as five roles on a FakeGateway stack.
- **Handbook:** the pages for a run, Home and the Map are written (A-62), read against the running pages as five
  roles on a FakeGateway stack.
- **Handbook:** the pages for Costs and Feedback are written (A-62), read against the running pages as five roles
  on a FakeGateway stack.
- **Handbook:** the pages for Organisation, the Audit log and *Apps and keys* (both tabs) are written (A-62), read
  against the running pages as five roles on a FakeGateway stack.
- **Handbook:** the pages for *Models* (both tabs) and *Settings* are written (A-62), read against the running pages
  as three users on a FakeGateway stack. No page file holds a `TODO` once the five areas are in.
- **The tool hub executes calls** (B-90, tools design §4.7–§4.11, §9, §10): `IToolHub.CallAsync` in kalla-api's chat
  role and kalla-admin re-checks the tool policy over the run's own state and the process's registry (a refusal is
  `denied` with event 5002 and its tool reason), validates the arguments (a JSON object of at most
  `Tools:MaxArgumentBytes`, 8 KiB) against the pinned input schema with a 50 ms pattern timeout, applies three rate
  limits a minute (the tool's `CallsPerMinute`, its `CallsPerMinutePerUser`, 60 per subject over all tools; in memory,
  in Redis when `ConnectionStrings:redis` is set), a bulkhead per server (`MaxConcurrentCalls`, 1 s wait) with a
  circuit that opens after 5 failures for 30 s, calls with the earlier of the run's deadline and the server's
  `TimeoutMs`, aborts a response over `MaxResponseBytes` (`too_large`, event 5015), and retries once only when the
  connection could not be made to a read-only, idempotent tool. Results are normalised (images, audio, binary resources
  and links replaced, NFC, controls removed, reserved tags neutralised with event 5014, cut to `Tools:MaxResultChars`,
  16,000) and wrapped in `<tool_result … trust="untrusted|municipal">`. Every call writes one row to
  `audit."ToolCallEvents"` in batches, with an HMAC of the arguments under the new secret `Security:ToolAuditKey` and
  never the arguments or the result. Metrics `rag.tools.*` and `rag.mcp.requests`, span `rag.tools.call`.
  `Tools:AllowWrite` must stay false. A pooled client in steady use re-verifies before a call once
  `Tools:VerifyInterval` (5 min) has passed, so a changed definition is not called after that.
- **The handbook's built-in knowledge base** (B-116; admin design §19.1): on start kalla-admin creates the *Källa
  handbook* knowledge base and its *Handbook* upload source (fixed ids, no department, `public`, the default embedding
  profile) and keeps it in step with the bundle the image carries (`Handbook:Path`, default `handbook/` beside the
  binaries): new and changed Markdown files go in as an ordinary upload batch, files no longer listed are removed, and
  a start with the same manifest enqueues nothing. Without a bundle or an embedding profile it waits. Platform admins
  see it on *Knowledge bases*, marked *Built in*, read-only; nobody else sees it, and every change to it or its source
  (edit, share, publish, move, delete, pause, upload, link to an assistant) is refused with the new error code
  `collection_built_in`. `Collections.Kind` (`standard`, `handbook`) and `Collections.DepartmentId` nullable, with a
  check that only the one handbook has no department; the handbook's jobs and usage rows have no department and count
  in the platform-wide cost report only. The worker takes a Markdown file's front matter off its text and, for the
  handbook's files, maps `topics` to the chunks' topics and `kind`, `policy`, the admin route and the chunk's Help
  address (`/help/<page>#<section>`) to the new `Chunks.Metadata`. A development stack gets the bundle from a Debug
  build of the AppHost (`docs/local-development.md`).
- **The admin assistant searches the handbook** (B-117; admin design §19.3): a thirteenth read tool, `search_handbook`,
  finds the handbook's best sections for a question through the retrieval test's core, fixed to the built-in *Källa
  handbook* knowledge base: per section the page's title, its file, the heading, its Help address
  (`/help/<page>#<section>`, which the answer may link), the text cut at 2,000 characters, the page's policy and the
  handbook's version; at most 5 (10 asked for). Every role with access to the admin may use it, the one tool whose
  policy (`Read`) is not its route's. It is listed while the assistant is on, *Search the handbook* is on and the
  handbook has live content with an embedding profile. The assistant is told to search it for how the platform works
  and to say when it has nothing, and, on a page, which handbook file belongs to that page. Its query embedding counts
  against the question's cost limit and in the caption's cost. Only counts are kept: the metric
  `rag.admin.assistant.handbook_searches{outcome}` (`found`, `missed`) and one row per day in the new table
  `config."HandbookSearchDays"` (kept two years by the retention step); never the question, a page or a user. The
  shared search (`HandbookSearch`) is ready for Help's search box (B-118).
- **Tool servers in the admin API** (B-91): `/api/tool-servers` registers a hosted MCP server (V22: the clearance its
  residency can hold, a host in the `mcp` network), tests the connection and discovers its tools, each new one pending
  approval with its definition and the server's instructions kept for the approvers only.
  `/api/tool-definitions/{id}/approvals` takes the platform admin's approval (with the heuristic warnings and the
  read-only confirmation; write tools are refused) and a listed system owner's, by two different people; withdrawing
  one disables the tool. System owners pre-register a coming release's `tools/list`, which one platform admin
  approves. `/api/tools` allows tools and grants them to departments; a revoke or a change that would break a
  published assistant is refused with the assistants named. `/api/tool-observations` lists what the hub saw differ
  from the pins.
- **The drift leader** (B-91): kalla-admin re-lists every active tool server every `Tools:DriftCheckInterval` (15 min),
  and a server with an approved pre-registration every `Tools:PreRegisteredCheckInterval` (30 s) for 24 hours: a
  pre-registered definition is repinned (`tool.repin`), anything else disables the tool for every process through the
  outbox within a minute. **Check now** (`POST /api/tool-servers/{id}/check`) re-lists at once.
- **Admin UI: Skills, and skills on the assistant page** (B-97): a *Skills* page in *Build* lists the skills of your
  departments, those shared with them and the platform's, with *Create skill*. A skill's page has the draft editor
  (description, instructions with a token estimate, level, licence, files, test questions; tool links kept as loaded),
  *Validate* and *Publish draft* (a version label greater than every existing one), *Versions* with *Serve*, *Roll back*
  and *Retire*, and *Sharing*. Every refusal is shown in plain words, and a serve that would break assistants names them
  with their problems. The assistant's *Build* tab links skills in order, shows each one's served version, size and
  tools, **Uses tools**, and whether the skills are included statically or loaded on demand; the header shows **Uses
  tools** and *Compare* lists skills added and removed. The gate report, the limits and choosing excluded tools come
  with the skill gate, the agent loop and the Tool servers page.
- **The agent loop, part 1** (B-92, #1255; tools design §6.1–§6.6, §6.8–§6.10): an assistant that uses tools now answers
  through `AgentAnswerStrategy` instead of the RAG path. The prefetch's sources go into the first prompt under
  the agent frame, the loop offers the built-ins `search_knowledge` (run-wide source numbers) and `current_date`, runs
  calls in parallel up to `maxParallelCalls`, stops at the call, clock and cost limits with a final `tool_choice: none`
  step (an unknown price fails closed), answers the third identical call without running it, and keeps the prompt within
  the context budget. Each step is `x-fors-step: agent-{n}`. The limits are set per assistant with
  `PUT /api/assistants/{id}/limits` (`QuerySteps.agent`, audited `assistant.limits`; above the defaults only a platform
  admin, never above the hard caps: `limit_above_default`, `limit_above_cap`). Server tools, skills in a turn, status
  events and stored tool calls follow in B-94.
- **Help in the admin UI** (B-118, admin design §19.4): `/help` lists the handbook's pages by group and `/help/<page>`
  shows one (the bundle path without `.md`, such as `/help/pages/assistants#what-it-is-for`), with a table of contents,
  links between handbook pages that stay in Help, the bundle's images and the handbook's version at the foot. Every page
  header's ⋯ menu has *Help*, which opens that page's handbook page, the shown tab's on a page with tabs. kalla-admin
  serves the bundle under `Handbook:Path` (default `handbook/` beside its binaries, where the image has it) at
  `GET /api/handbook` and `GET /api/handbook/files/{path}` to every signed-in role, only the files the manifest lists; a
  deployment without the bundle shows "Help is not available in this deployment". A search box on the contents and on
  each page searches the handbook's knowledge base (`POST /api/handbook/search`, the words in the body, not counted),
  shown while the handbook search is available. *Help* is also in the user menu and in the Ctrl K search, with every
  handbook page by its title.
- **Site-profile learning columns** (A-45, A-46): `content."SiteProfiles"` gets `LastLearnedAt` and
  `NextLearnAfter`; `content."SiteProfileVersions"` gets `LearnedFromRunId` and `Sample jsonb`, the origin
  `learned`, the states `proposed` and `rejected`, and an index of the open proposals (data-model §2.2). Migration
  `SiteProfileLearning`; existing profiles keep their versions.
- **The handbook's Skills pages** (admin design §19.2; #1311): `skills`, `skill?tab=draft`, `skill?tab=versions` and
  `skill?tab=sharing` are written, read against the running pages as each role that sees them, so
  `scripts/handbook/check.py --release` passes. No upgrade step.
- **The parser converts e-mail** (A-48, part 1; parser design §5): `.eml` and `.msg` are sniffed (`message/rfc822`;
  an Outlook message by its root CLSID or its property streams) and converted: Docling's e-mail backend reads the body
  (no attachment list, no calendar parts), our splitter returns the attachments (`.eml` by the standard library, `.msg`
  by python-oxmsg 0.0.2 with embedded messages rebuilt as RFC 822; inline images under 50 KB referenced from the HTML
  body dropped; reference attachments listed `skipped: "reference"`). The result has an `email_header` block (subject
  and date only), `email` metadata and `attachments[]`, and the response one `att-<index>` part per attachment with
  bytes; the limits `attachments` (100), `attachment_bytes` (1.5 × the input, at most 90 MB) and `mime_depth` (10) give
  `limit_exceeded`. `/v1/info` lists every named format as supported and none as deferred; an OLE file the sniffer
  cannot name is `unsupported_format` `unknown` instead of `format_deferred`. New parser packages: mail-parser 4.11.0,
  python-oxmsg 0.0.2, olefile 0.47, beautifulsoup4 4.15.0, soupsieve 4.1.3. The worker still refuses e-mail until
  part 2 (child documents) is merged.
- **Assistants call server tools and use skills in a chat turn** (B-94, part 1): the agent loop offers a directly linked
  tool, or a linked skill's tools, through the tool hub, which checks, limits, calls, normalises and audits every call.
  Skills within 4,000 estimated tokens are included in the prompt with their tools offered from the first step; above
  that the model sees a catalogue and loads a skill with `load_skill`, whose tools are offered from the next step.
  `read_skill_file` reads a loaded skill's reference files (tools design §3.8, §3.9, §5.2, §6.1, §6.6).
- **An assistant's answer streams while it uses tools** (B-94, part 2): the answer of an assistant that uses tools
  starts streaming as soon as the first model call is checked. Open WebUI shows a status line for each tool call (a
  fixed text per built-in, the tool's approved title for a server tool), other clients get none, and a silent run
  sends a `: ping` comment every 10 seconds (`Chat:AgentKeepAlive`). Text a step writes before it calls a tool is held
  back and not shown unless it runs past 200 characters (tools design §6.7).
- **Tool calls are recorded and counted, and the test panel runs tools** (B-94, part 3): every call of an agent turn
  gets a `chat."ToolCalls"` row with its metadata only (tool, outcome, duration, sizes and the arguments' HMAC, the
  same value as the tool audit's), never the arguments or the result; the day's totals count tool calls, failed calls
  and runs that hit a limit. The admin test panel answers a version that uses tools through the agent loop and shows
  each call, its outcome, the arguments and the start of the result, and how the skills were included (tools design
  §6.11, admin design §4.9).
- **Agent runs are measured and the injection fixtures run in CI** (B-94, part 4): `rag.agent.runs` counts runs by
  outcome (`answered`, `limit_calls`, `limit_time`, `limit_cost`, `error`, `cancelled`), level and client kind, with
  per-run steps, calls, duration and estimated cost, held-back text that was discarded, repeated calls and
  `rag.skills.mode`; the deterministic prompt-injection fixtures of tools design §11.3 run with the backend tests.
- **Tools in the deployment** (A-56, tools design §2.2, §4.6, §8.3): the hosted MCP server `kalla-mcp-kommun` runs
  with the Compose profile `mcp` (Compose, the Portainer stack) or the Kubernetes component `components/mcp-kommun`,
  in zone `tools-hosted` (0.5 CPU, 384 MB), on the internal network `mcp` with kalla-api and kalla-admin only, never
  the worker; the tool hub's `Tools:HostedNetworks` is that network's fixed subnet (172.30.17.0/24,
  `KALLA_MCP_SUBNET`). Its own network `mcp-kommun-egress` (172.30.8.0/24 with `--hardened`) reaches only the sign-in
  provider's keys and the OTLP endpoint. `kalla-bootstrap` issues its certificate, generates the tool-call audit key
  (`Security__ToolAuditKey` of kalla-api and kalla-admin, also on an existing deployment), writes the tool identity's
  `Tools__ClientSecret` for kalla-api and kalla-admin from the optional `KALLA_TOOLS_CLIENT_SECRET`, and copies an
  Entra certificate `kalla-tools-entra.pfx` from the PKI directory. New optional variables, each with a default:
  `KALLA_TOOLS_CLIENT_SECRET`, `KALLA_TOOLS_CLIENT_ID`, `KALLA_MCP_KOMMUN_AUDIENCE`, `KALLA_MCP_SUBNET`,
  `KALLA_MCP_KOMMUN_IMAGE`, and `KALLA_API_MCP_SCOPE` (`RagApi__McpScope`, #1189). The release builds, pins and
  scans the image `kalla/mcp-kommun`; `infra/entra/tools.bicep` holds approval package 2's registrations
  (`kalla-tools` with a certificate, `kalla-mcp-kommun` with the app role `Tools.Invoke`), applied only with
  `includeTools`. `deploy/tests/compose-mcp.sh` checks a running server's reachability.
- **Tool servers in the admin UI** (B-98): a *Tool servers* page under Build (platform and department admins, skill
  editors) lists the servers, and a platform admin registers one. A server's page, open to every role so that a listed
  system owner can reach it, has the connection test, discovery and **Check now**. Its tools table shows each tool's
  state, kind and access. The definition drawer shows what the model reads, the heuristic warnings and the diff against
  the approved definition after drift, and takes the platform admin's approval (with the read-only confirmation) or the
  system owner's. A second approval by the same person is refused in the drawer's own words. Withdrawing an approval
  names the assistants that lose the tool. The access drawer allows the tool, grants and revokes departments and sets
  the rate limits. System owners upload planned changes, and platform admins see what the tool hub observed.
- **Tools on the assistant page** (B-98): the Build tab links and unlinks tools directly (active, allowed and granted to
  the assistant's department, at most 20). It also shows the agent loop's limits (tool calls, seconds, cost, calls at
  the same time), up to the defaults or, for a platform admin, up to the hard caps; they are saved with the draft.
- **Home's tool items** (B-98): *Needs attention* raises a tool turned off by drift (`tool_drift`) and the definitions
  waiting for an approval the person can still give (`tool_approvals`), for platform admins and the server's system
  owners, and links each to the tool server.
- **The handbook's tool server pages** (admin design §19.2; #1311): `tool-servers` and `tool-server` are written, read
  against the running pages as each role that sees them, and the assistant's *Build* tab gains *Tools* and *Limits of
  the agent loop*; `check.py --release` and the admin UI's `help.spec.ts` pass again. No upgrade step.
- **Site-profile learning** (A-45; connectors design §5.6): a `preview` job of kind `site-profile` learns the site
  profile of a (level, host) without one from 30-50 sitemap pages spread over its path sections, fetched through the
  host budget, and applies it as a `learned` version (sample, audit entry, `LastLearnedAt`/`NextLearnAfter`). A
  crawl's first sync on such a host enqueues it; `Crawl:LearnSiteProfiles` (default `true`) switches that off. The
  stage preview's before/after names a learned version as `learned`.
- **E-mail attachments become child documents** (A-48, part 2; connectors design §10): uploaded and crawled `.eml` and
  `.msg` are no longer `format_deferred`. In the e-mail's `parse` job each attachment part is written to its raw blob
  (`raw/{level}/{sha256}`); the e-mail's fenced commit upserts the child `Documents` rows (`attachment`,
  `<parent>#att/<n>`, `ParentDocumentId`, `AttachmentOrdinal`, `Depth`, the sanitised name as `DisplayName`),
  soft-deletes the children whose ordinal is gone (`deleted` `attachment.removed`) and queues one `fetch` per new or
  changed child (`fetch.payload` gains `attachment`). The child's fetch scans it with ClamAV, sniffs it and applies
  the upload type rules (an archive is `unsupported` `upload.archive`, a finding `malware` with its quarantine and a
  degraded run), then runs the source's pipeline with its own run item. Past depth 2 an attachment is `skipped`
  `attachment.depth`; a reference `skipped` `attachment.reference`. Deleting an e-mail (upload delete, confirmed
  deletion) soft-deletes every descendant in the same transaction; the deletion guard counts leave children out. An
  e-mail's title is its subject.
- **The skill gate** (B-96, tools §3.7): publishing a skill version runs its test questions on the models of the active
  assistants that link the skill, as they would answer with the new version (`x-fors-step: skill-gate`, temperature 0,
  tools through the admin's hub as the gate's service subject). The report gives each model's retrieval (recall@10,
  MRR), tool use and restraint against the served version's last run and lists what got worse; *Run again* starts a
  new run; a run a restart left unfinished is started again. Serve waits for the version's run (`gate_not_finished`,
  V18). The cost of the runs is estimated before a publish (`GET …/draft/gate-estimate`).
- **The skill gate's report in the admin UI** (B-96, tools §3.7, admin §7.2): a skill's Versions tab shows the chosen
  version's test run, each model's retrieval, tool use and restraint against the served version, and the questions that
  got worse; *Run again* starts a new run, *Serve* is offered once it has finished, and the publish dialog says what the
  run will cost.
- **Access over MCP on a knowledge base's Sharing tab** (#1190): a department administrator chooses which MCP clients
  may search a knowledge base over `/mcp`, by client (an `mcp-client` whose highest information class reaches the
  knowledge base's) or by a value of the user's `groups` claim. Until now these rows could only be written in SQL, so no
  MCP client could search anything. `PUT /api/collections/{id}/audiences` saves the list, audited as
  `collection.audience`; the knowledge base's detail lists `audiences` for its owning department.
- **An e-mail's attachments in the admin** (B-104; connectors design §10): the Documents tab shows an attachment with
  "Attachment of *subject*" under its name, linking the e-mail; a row's name opens the document's page (`?document=`),
  where an e-mail lists its attachments with their outcome and a link to each. The Files list shows an uploaded e-mail's
  attachments under its row and in its details, with no selection, Replace or Remove. `GET /api/documents` gains
  `parentDocumentId` and `parentTitle`; `GET /api/documents/{id}` gains the parent, `attachmentOrdinal`, `depth` and
  `attachments`; `GET /api/sources/{id}/files` gains `attachments` per file. A delete, replace or restore that names an
  attachment is refused with the new code `attachment_follows_parent` (409); the held list and the impact's document
  count leave attachments out.

### Changed

- **CI runner host: old Docker leftovers are removed** (#1140): `scripts/ci/runner-docker-cleanup.sh` and its timer,
  installed on the runner host by hand (`docs/ci-runner.md`), remove old unused networks, stopped containers and test
  stacks, so cancelled jobs no longer use up Docker's address pools ("fully subnetted"). `release.yml`'s `build` and
  `verify.yml`'s `backend` prune old networks when they start, and `release.yml` removes its boot tests' stacks in an
  `if: always()` step.
- **The worker's first library, `Kalla.Worker.Core`** (#511, step 1): the job contracts (handler, result, context,
  usage, gateway refusals, options, metrics, running jobs, the reaper), the plain-SQL helpers and the media types with
  their parse routes move out of `Kalla.Worker` into a class library at the bottom of the worker. Same process, image
  and `Kalla.Worker.dll`; nothing to do for operators. An architecture test checks which worker assemblies each may
  reference.
- **The worker's processing stages become the library `Kalla.Worker.Processing`** (#511, step 2): parse with the parser
  client, clean, detect, HTML extraction, chunking with the BGE-M3 token counter, personal data, embedding and their
  stores move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core` among the worker's
  projects, never the connectors. Same process, image and `Kalla.Worker.dll`; nothing to do for operators.
- **The worker's connectors become the library `Kalla.Worker.Connectors`** (#511, step 3): crawl, render, HTTP fetch,
  egress, hosts, robots, sitemaps, uploads, URL lists, malware scanning, deletion and their stores move out of
  `Kalla.Worker` into a class library that references only `Kalla.Worker.Core` among the worker's projects. The egress
  types (the crawl HTTP client, the egress guard, the DNS resolver) are internal to it, and an architecture test checks
  that no other worker assembly opens a raw socket, HTTP handler or Playwright. Same process, image and
  `Kalla.Worker.dll`, with Playwright's driver and libatomic still in the image; nothing to do for operators.
- **The worker's engine becomes the library `Kalla.Worker.Engine`** (#511, step 4): the pipeline engine (sync, fetch,
  parse and embed handlers, runs, the index writer, the scheduler, the reconciler, the drift sweep, HNSW index health)
  and the command kinds move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core`,
  `.Processing` and `.Connectors` among the worker's projects, checked by the architecture test. The preview and
  evaluation are registered by the host, no longer by the engine. Same process, image and `Kalla.Worker.dll`; nothing to
  do for operators.
- **The worker's evaluation and preview become the library `Kalla.Worker.Evaluation`** (#511, step 5): the retrieval
  evaluation (handler, runner, scoring, nightly schedule, set generation) and the preview (handler, stages, preflight,
  publish plan, blob sweep) move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core`,
  `.Processing`, `.Connectors` and `.Engine` among the worker's projects, checked by the architecture test. Same
  process, image and `Kalla.Worker.dll`; nothing to do for operators.
- **Model checks say why the gateway was unavailable** (#1115): when an admin save's model check answers
  `gateway_unavailable`, kalla-admin logs a warning with the cause (time-out, HTTP status and gateway code, a refused
  residency or a missing echo). The check's wait for `GET /v1/models` is the new optional `Gateway:ListModelsTimeout`
  (default 5 s, as before).
- **The worker libraries' types are internal unless another project uses them** (#511, step 6, the last): CA1515 is on
  in `Kalla.Worker.Core`, `.Processing`, `.Connectors`, `.Engine` and `.Evaluation`
  (`src/Kalla.Worker.Libraries.globalconfig`), so a new public type there fails the build. 195 types became internal;
  the ones the host, a library above, `Kalla.Benchmarks` or `Kalla.ContractTests` uses, or a public member exposes,
  stay public and are listed in each library's `PublicSurface.cs`. No behaviour changes; nothing to do for operators.
- **`Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing`, the shared projects of hosted MCP servers** (B-107, tools design
  §8.1): `kalla-mcp-kommun`'s `/mcp` set-up (`AddKallaMcpServer`, `MapKallaMcp`), its JWT check, `ToolCallGuard`,
  `ToolResults` and the standalone service defaults move to `src/Kalla.Mcp.Hosting`, and its contract, auth,
  golden-file and convention test helpers to `src/Kalla.Mcp.Testing`, whose golden check hashes with `Kalla.Domain`'s
  `ToolDefinitionHash` and `CanonicalJson` as the hub does. The template `kalla-mcp-server` now carries copies of the
  two projects, stamped with the Källa version in `KALLA_VERSION`, and a test fails when the copies differ. Every input
  schema is closed (`"additionalProperties": false`, no `null` in types, items or defaults), so `list_fee_types` and
  `calculate_fee` advertise new definitions (`Contracts/tools.golden.json`). `ToolCallGuard` validates the arguments in
  one pass and logs a tool's unexpected exception with the tool's name and the exception's type, never the arguments.
- **Shared tool-calling parts for the agent loops** (#1203): `GatewayChatClient.OpenToolStepAsync` and
  `ReadToolStepAsync` make a streamed chat call with function tools (`tools`, `tool_choice`, assistant `tool_calls` and
  `tool` messages, `x-fors-step` as given, `x-fors-run-id`, `x-fors-session`) and surface the call fragments;
  `ToolCallStreamParser` puts them together into calls and reports malformed arguments per call; `ResultNormaliser`
  (`Kalla.Tools`) normalises, neutralises, cuts and wraps a tool result as `<tool_result>`; `RepeatedToolCalls` finds
  the third identical call; security event 5014 `rag.content.tag_neutralised` is defined for the loops to raise. The
  RAG answer path sends the same bytes as before. FakeGateway answers a call that offers tools with scripted tool modes
  (`fake-tools:<mode>` in the question, or a script under `FakeGateway:ChatScripts:<step family>`) and, without one, a
  small demo answer.
- **Admin UI dependencies:** the admin UI's lock takes glob 14.0.6 and minimatch 11.0.9 (npm `overrides`, were
  14.0.3 and 11.0.3) for GHSA-qxr8-q827-836c, and cross-spawn 7.1.2 (was 7.0.6) for GHSA-ghv9-86vm-4v8m. Development
  tooling only; the built bundle is unchanged.
- **The lethal-trifecta check fails closed on free text** (B-106): a tool's input schema now takes free text when an
  object schema leaves `additionalProperties` absent or `true`, an array has no `items`, a schema names no type, or a
  string is reachable through `patternProperties`, `prefixItems` or a local `$ref` (`#/$defs/…`, `#/definitions/…`).
  Any other `$ref`, a `$ref` cycle and a schema the walk can't resolve count as free text. An open-world tool whose
  schema isn't closed this way now makes the exfiltration leg true, so publishing an assistant with it may be refused
  with `lethal_trifecta` where it was accepted before.
- **The Assistant button is at the right end of the top bar** (admin design §18.9; user, 2026-12-01): it sat beside
  search, in the middle of the bar, while its panel opens at the right edge. On a phone it stays the last control,
  after search.
- **The admin assistant, tuned against real models** (admin §18.4, §18.5; `gpt-6-luna` and `claude-haiku-5-5`
  through Fors): the frame now says how many tool calls a question has, that ids are never invented, that a change
  request gets the page and not an investigation, that routes are copied and never built, and that the answer follows
  the question's language also when the data is Swedish. `get_overview`'s attention items say what their kind means
  (`meaning`) and give the object's own page (`objectRoute`); the tool descriptions say where to start, that sources
  have no search by name, where a run's failure is in its report, and that `explain_access` never takes a person's
  name.
- **Admin assistant: tests for the rest of its loop** (admin design §18.5, §18.6, §18.10): a turn on the assigned
  gateway key and on kalla-admin's credential key, the 48,000-character cap over a turn's results, the browser closing
  the connection (cancelled, nothing more written, the conversation free again), the gateway's
  `context_length_exceeded` and 402 as `limit_reached` and `budget_exceeded`, at most four tool calls at once, and
  injected text in a run report, a knowledge base's and a source's name and a document title neutralised (5014) and
  wrapped as untrusted.
- **The admin assistant's panel, four fixes from use** (admin §18.9): on an assistant's page, `Manage` now offers *Who
  can use this assistant, and why might someone be refused?* in place of *Why can't this person use the assistant?*,
  and other pages drop the access starter, since no tool finds a person by name. Escape closes the docked panel too,
  with focus back on the top bar's *Assistant* button; the conversation and the typed question survive reopening.
  *Scope* is a disclosure that shows its sentence as a line under the header instead of a popover over the
  conversation. A second skip link, *Open assistant*, opens the panel with focus in its input.
- **The admin assistant docks from 1,536 px** (admin §18.9): below that it is the drawer over the page, as pages built
  on `md:` breakpoints were squeezed beside the docked panel at 1,280–1,535 px.
- **The admin assistant links only the admin routes it was given** (admin §18.2, §18.9): each `tool_read` event lists
  in `routes[]` every admin route its tool result gave the model, and the panel keeps them in memory with the
  conversation, beside the page context sent. A link in an answer is a link only when its path, without the query, is
  one of those or one of the list pages (`/`, `/assistants`, `/collections`, `/costs`, `/feedback`, `/organisation`);
  any other admin path shows as its label in plain text, so a route the model built or mistyped never leads anywhere.
- **The admin assistant's three refusals have one sentence each in the admin UI's texts** (`admin_assistant_off`,
  `turn_in_progress`, `conversation_required`): the panel's table takes them from the contract's table. No visible
  change.
- **The dated npm exception for picomatch is gone** (#853): GitHub withdrew the advisory (GHSA-fc5q-39xc-vjpf) on
  2026-11-18 and the admin UI's production audit reports nothing, so nothing is excepted there any more.
- **The parser takes opencv-python-headless 5.1.0.95** (#818): the wheel bundles FFmpeg 9.0.2 instead of 8.1.2, which
  clears the image scan's excepted FFmpeg findings of the 4.14 wheel and one more that the scanner added on 2026-11-28.
  Thirteen newer FFmpeg findings are fixed only in FFmpeg 9.1, which no opencv wheel ships yet: they are excepted
  until 2027-01-31, for the same reason as before (FFmpeg is reached only through video capture, which the parser
  never calls). The wheel no longer bundles OpenSSL 1.1.1k. Docling's calls into cv2 are unchanged. Nothing to do on
  upgrade.
- **The admin assistant's key picker asks once** (admin design §18.9): `GET /api/gateway/keys/all` (platform
  admin) lists every department's assigned gateway keys, each department with its keys exactly as
  `GET /api/gateway/keys?departmentId=` lists them, so the *Admin assistant* section of Settings makes one request
  instead of one per department. A key of an inactive department is now listed, not selectable, with its reason; a
  key the gateway names no department for is not listed. The per-department route is unchanged.
- **Who published a version, by name** (#1253): an assistant's Versions tab names the person who published or created
  each version, from the assistant's audit entries (`publishedByName`, `createdByName` in
  `GET /api/assistants/{id}/versions`); the subject id is shown only when the audit log has no name. Compare and the
  ⋯ menu sit on one line.
- **CI:** a pull request that changes only `handbook/` no longer starts the `backend` job; the guard job checks the
  handbook, and no backend test reads it.
- **Release check:** `release.yml` fails on a `TODO` left in a handbook page file (`check.py --release`), now that
  every page file is written (A-62).
- **The browser tests run locally, never in CI** (Decisions "E2E runs locally"; user, 2026-12-02): `release.yml` has no
  e2e job and its dry run no `e2e` input, and the `RELEASE_E2E` variable is no longer read; `e2e.yml` runs only by hand.
  A change to the admin UI, its API or `tests/e2e` runs them on `scripts/Start-E2E.ps1`'s stack before the push, and
  its pull request says which ran.
- **Website: Källa's mark is a K, and the docs are wider** (user, 2026-12-02): the header's mark and the favicon say
  *K* instead of *U*; a docs page is up to 1600 px wide instead of 1280 (its header and footer too), so the text column
  holds about 1000 px on a wide screen and tables need less sideways scrolling.
- **Browser tests survive the shared runner's network changes** (#1272): Chromium failed requests in flight with
  `net::ERR_NETWORK_CHANGED` whenever the other runner's job changed Docker networks, so pages showed "The server cannot
  be reached" and the pilot journey failed at random steps. The specs now send the admin UI's GETs through Playwright,
  load a page or the sign-in form again when a network change took it, and write failed requests and page errors to the
  test output.
- **Publish plans from effect tags** (A-52): the `publish-plan` preview now gives each live document of the pipeline's
  sources its first affected stage, from the parameters that differ between the published and the candidate version
  and apply to the document's route, and from the stage versions that differ; the rest are only re-keyed. The result
  (`contracts/jobs/v1/preview.publish-plan.result.schema.json`) has `groups[]` in stage order (`fromStage`,
  `documents`, `parserPages`, `embeddingTokens`, `llmTokens`, `estimatedMinutes`), `rekeyedOnly`, the sums and
  `sources[]`; P1's top-level `fromStage` is gone. A changed chunk size plans every document from *Chunk* with no
  parser pages; a changed OCR mode plans only the parser documents.
- **The agent loop makes tool steps at ordinary model prices** (#1291, #1299): the cost reserve is a floor of 2,000
  output tokens for the final answer instead of its full length, a tool step runs while the cost limit still buys it
  256 tokens after that floor, and every step's `max_tokens` is what the limit leaves, at most the answer length (no
  fixed 1,024 for an intermediate step). Before, an assistant using tools on a model at $10–15 per million output went
  straight to its final step under the $0.05 default and never called a tool (tools design §6.5, §6.9).
- **Tool definitions readable by granted departments only** (#1295): the admin API's tool-server reads (the server list
  and detail, `/api/tools`, a tool's grants, `/api/tool-definitions/{id}`) show a caller the tools granted to one of
  its departments (a grant or *all departments*), and only their pinned definitions. Platform admins and a server's
  listed system owners read every tool, with the server's URL, owners, instructions, approvers and pending
  definitions; anyone else gets 404 for what is not granted to them.
- **The handbook's Swedish search** (admin design §19.2 rule 7; #1313): a handbook file's `also:` words now reach the
  keyword search (every chunk's `SearchText`; nothing shown changes), where before the pipeline dropped them. The page
  files' `also:` lines name each *Why …?* section's symptom in Swedish and the reference files' Swedish words for their
  subject; `docs/local-development.md` and `docs/test-host.md` (the team's own notes) are no longer in the bundle; the
  quick start's, the runbook's and the network page's headings no longer name only the product, which matched questions
  about a source (*källa*); the knowledge base's *Quality* page states the found-nothing threshold's direction in a
  troubleshooting section. On that change's bundle the handbook's recall@5 (M-24's 126 questions, real embeddings) rose
  from 84.1% (Swedish 74.6%) to 87.3% (Swedish 81.0%); the release's own figure is in the summary above. A deployment
  re-indexes the handbook files that changed on its next start; no upgrade step.
- **E-mail can be uploaded** (#1319): `.eml` and `.msg` pass the admin's upload pre-check like any allowed type (the
  worker sniffs them and makes the attachments child documents, A-48); the error code `upload_format_deferred` is gone.
- **The handbook search is off by default** (admin design §19.1): `Settings.AdminAssistant.Handbook` is `off` when it
  has not been saved, so the admin assistant's `search_handbook` is not listed and Help has no search box until a
  platform administrator switches *Search the handbook* on under *Settings → Admin assistant*. Help's pages stay, and
  the handbook's knowledge base is still brought up to date with each release. No upgrade step: no release before this
  one had the switch.
- **CI builds on .NET SDK 10.0.403** (#1199): SDK 10.0.401 ran no tests through `dotnet test` on
  Microsoft.Testing.Platform 2.5.1. The MCP server template's README says to use 10.0.1xx or 10.0.403 and later.
- **The publish plan as a table** (B-102): a pipeline publication's *Plan* shows one row per group of the worker's
  grouped plan (engine §12.2), by the step the documents start from (*Read*, *Passages*, ...), with documents, pages
  to read, embedding tokens and time, a total line and the estimated cost under it. A zero is a dash, a column with
  only zeros is left out (*LLM tokens* appears only when a group has any), and "N documents need no new work" names the
  documents that are only re-keyed. A plan with nothing to process again shows that sentence alone, and *Confirm*
  stays available. The one-line plan (documents, time, pages) is gone.
- **The handbook's Publication page describes the plan as a table** (#1341, after B-102): *Starts from*, the columns,
  the *Total* line, *Time* in place of *Estimated time*, and a plan with nothing to process. The unused label
  *Estimated time* is gone.
- **`audience_above_ceiling` fits a knowledge base too** (#1190): the message now reads "An app cannot reach an
  assistant or a knowledge base with the information class {level}." A save of a knowledge base's MCP access replaces
  any `department` rows written in SQL; the audit entry names them.
- **The release's boot and upgrade tests give the `mcp` network subnets of their own** (0.13.0's dry runs):
  `portainer-boot.sh` `10.216.17.0/24` beside the smoke test, which keeps the default; `portainer-upgrade-boot.sh` and
  `compose-upgrade-odd.sh` `10.216.18.0/24` and `10.216.19.0/24`, outside Docker's default pools, where the default
  `172.30.17.0/24` can collide with a network made earlier (#1355). Test only; deployments are unchanged.

### Fixed

- **A grouped menu's sheet on phones keeps its items in a list** (the user menu's theme choices): the group role is
  on the wrapper, so a screen reader hears a list of three and the accessibility check (axe `listitem`) passes.
- **A model row added by hand no longer hides the gateway's** (#1236): when the gateway lists a model or alias of the
  same name, the next model sync turns the hand-made row into the gateway's, with its tool support, prices and
  residencies. A hand-made row of a name the gateway does not list is kept. Nothing to do on upgrade.
- **Admin UI waits for its data before it speaks** (#1253): Home shows a loading line until its overview has come (and
  Try again when it fails), not a page with only the greeting; a knowledge base's Quality tile shows a dash until the
  evaluation has been read, not *Not measured*; an assistant's knowledge bases show a loading line until their names
  are known, not their ids.
- **Used by, one assistant per line** (#1253): on a knowledge base's Overview, the assistants that use it are a list,
  so a long name that wraps no longer leaves a comma at the start or the edge of a line.
- **Admin UI: filter chips' focus ring goes round the whole chip** (user, 2026-12-02): a chip's focus ring was drawn
  round the select inside it and cut through the filter's name ("Kind:"). It now goes round the whole chip, and the ×'s
  ring stays inside the chip. A chip is at most 20rem wide, so a long value (an assistant's name) ends in "…" instead
  of widening the chip to its longest option.
- **Admin UI: the Audit log's text filter has its focus ring round the whole chip** (user, 2026-12-02): like the select
  chips in #1289, the text chip's ring was drawn round the field inside it and cut through the filter's name; it now
  goes round the whole chip, and the ×'s ring stays inside it.
- **Costs names the handbook's group *Platform*** (B-116's follow-up; admin design §19.1): the platform-owned handbook's
  embedding cost, which has no department, showed on the platform-wide report under an empty heading with "Total for
  null"; its group is now *Platform*, as *Knowledge bases* names the handbook's owner.
- **Tool server pages fixed** (#1325): a tool granted to the assistant's department is no longer called "not usable"
  after a reload; a refused planned `tools/list` upload says why; rule errors no longer name internal constraints or
  configuration keys; the connection test card goes after discovery or *Check now*; rate-limit ranges are formatted;
  the access panel no longer says "Not granted to any department" for a tool for every department; the list's lead
  names system owners; *Check now* on a server not in the catalog yet says to discover its tools first.
- **Skills and tool server pages show people by name** (#1317, #1325): who published, shared, approved, granted or
  uploaded, and a server's system owners, by the name in the object's audit entries instead of the user id.
- **Skills pages fixed** (#1317): a skill never published shows *Draft*, not *Draft changed*; advice is kept apart from
  what must be fixed before a publish; the instructions limit reads "20 000" and names *instructions*; the check card
  goes after a publish and a refusal once the form is edited; read-only roles no longer read editing sentences; Help
  opens the tab that is shown; the create panel leaves out inactive departments and says which field is missing; a
  share list refused for assistants in use says so beside the departments and lists them.

## 0.12.0 (2026-11-28)

**P2 wave 2 and a Compose host layout every script knows.** New: the drawn Map (B-67), unused assistants on Home
with *Archive* and *Keep* (B-68), accuracy over time on a knowledge base's *Quality* tab (B-69), and the topic form
with its match preview (B-65), with topics stored host-first. Compose hosts (#1101): the env file and the gateway's CA
move to the state directory `/etc/kalla`, `deploy/doctor.sh` checks a host before and after an upgrade, data on a host
disk is a supported layout, and the host units act on the project by name. An answer that stops at the model's limit
with no text is retried once and is otherwise `unavailable`, never an empty `answered` (#1106). Releases reuse the same
commit's dry run (#1084). On **Fors 0.14.0** (from 0.13.0: a rolling update with nothing to do). One migration, a
nullable column; no variable is required. **Rolling update: yes** for the Portainer stack; a Compose host follows the
upgrade guide's steps (the env file's move and `install.sh` again, [upgrade guide](docs/upgrade-guide.md#0120)).

### Added

- **Topic rule preview** (B-65, part 1): `POST /api/collections/{id}/topic-rules/preview` says what one topic rule
  matches among a source's live documents before it is saved ("Matches N of M"), with the first ten, through the same
  matcher the worker tags with; an invalid rule is refused as it would be at Save. The Topics tab's suggestions now
  read an upload's file names exactly as the rules do, so a name written with a leading slash is in no folder section.
- **Topic form** (B-65, part 2): the Topics tab has *Add topic*, and *Edit* on each rule: a form for the documents
  under an address or folder, whose title contains a text, or of a file type, with *Advanced* for every rule kind and
  a rule the form can't show in words as its JSON. Before saving it says how many documents the rule matches, with the
  first ten, and a rule that matches nothing is asked about again at Save. *Remove topic* is in the row's ⋯ menu.
  Every change is saved through the processing's publication plan, confirmed once. The source page's *Topics* is now
  read-only, in words with a link to the tab, and is kept as it is when other processing settings are published.
- **The drawn Map** (B-67): the Map has **Table** / **Drawing** at the end of its filter row (`?view=drawing`). The
  drawing is one card per department, with a column each for the sources, the knowledge bases, the assistants and the
  channels. Each item links to its page, and arrows show what feeds what; a link only an assistant's draft has is
  dashed. Under every item the same relation is written out ("Feeds: …", "Used by: …", "Offered in: …"), and on a phone,
  where the columns stack, only that text shows. Pointing at or focusing an item highlights everything upstream and
  downstream of it. The map's API now lists the sources of each of the department's own knowledge bases.
- **Unused assistants** (B-68): Home's *Needs attention* lists a published assistant nobody has asked anything in 90
  days (published at least 90 days ago), with when it was last asked. **Archive** hides it from every client after a
  confirmation, as on its page; **Keep** keeps it off the list for 90 days (`POST /api/assistants/{id}/keep`, audited
  `assistant.keep`). Health's *By department* is a larger touch target on a phone.
- **Accuracy over time** (B-69): the knowledge base's *Quality* tab shows recall@10 and MRR of its latest 30
  evaluations as a chart, one line per measure and question layer, the organisation's own test questions first, with
  the same runs in a table under it (`GET /api/collections/{id}/evaluation/trend`). It replaces the *Earlier
  evaluations* table.
- **`deploy/doctor.sh`, a check before every upgrade of a Compose host** (#1101): read-only, it reports the project
  (found by its containers' labels, never a guess between two), the services' versions, each volume's host path and free
  space (named, bind-backed or a direct bind), the overlays and profiles, the pgBackRest stanza, the WAL backlog and the
  newest backups, the newest key escrow set (`--escrow-dir`), and which deploy directory the host units run from. It
  exits 1 on what blocks an upgrade: no running project or two without `--project`, and with backups configured a
  stanza that isn't ok, a WAL backlog beyond 5 minutes, or no backup in 26 hours (`--max-backup-age`).
- **Release gate** (#1120):
  - `docs/ci-runner.md` spells out the release flow: the dry run runs on `main` after the release PR merges, and the
    tag goes on that exact commit.
  - A gate that fails runs every test instead of blocking the release.
  - The gate reads 100 runs instead of 20.
  - The build job's checkout no longer leaves its token in `.git/config`.
- **Data on a host disk is a supported layout** (#1101 D1): `init-deployment.sh --data-root DIR` adds
  `compose.host-paths.yaml`, which binds `kalla-postgres-data`, `kalla-blobs` and the two local backup volumes to
  `DIR/postgres`, `DIR/blobs`, `DIR/pgbackrest` and `DIR/upload-copy`. It creates them with their owners, refuses a
  non-empty directory that isn't Källa's, and refuses a deployment whose volumes exist already. Named volumes stay the
  default.
- **The release dry run upgrades an odd Compose host** (#1101 D7): the last release's bundle with a project, ports and
  host paths of its own is upgraded as the upgrade guide says, and its project, ports, host paths and data must stay.

### Changed

- **Home and the filters, after review** (#1062, #1063): on a phone the *Menu* sheet no longer shows a "Home" heading
  over Home. Health greys what hasn't happened yet: no fetches in 24 hours, and a sync that has never succeeded. The
  *Assistants in use* title is inside its card. An unknown `?view=` on the knowledge base list reads as *Ours*, and the
  search runs a moment after typing, so a copied link always holds a search that has run. On the Audit log, an event
  from the address brings its type of object, *Clear filters* folds *More filters*, and assistant templates, assistant
  test questions and departments have names as types of object. The Map reads another department's id from the
  address as all of yours. *Clear filters* and the custom date fields are 44 px tall on a phone.
- **Topics, after review** (#1075, #1076):
  - **Saving no longer stores a rule twice:**
    - A rule that matches as an existing one adds its topics to that rule.
    - A retried Confirm publishes only what the failed one left.
    - The list and suggestions are read again after every attempt.
    - Open section levels close after a save.
  - **The source page shows and keeps the published topics**, so a topic change cancelled on the Topics tab doesn't go
    live with the next processing change.
  - **Editing a rule with several topics as JSON** replaces that rule instead of copying it.
  - **Rules without topics** (only a document type or date) no longer break the page.
  - **No second change starts while one is being planned.**
  - **A refused plan keeps the form open**, with the reason.
  - **The rule form:**
    - *Whose title contains* ignores case.
    - JSON rules must name valid topics.
    - The file types include Word, Excel and PowerPoint 97–2003, OpenDocument and CSV.
  - **The match preview** stops after 3 seconds and says how far it got, and a new keystroke cancels the previous count.
  - **Suggestions** count a section as covered on any of its hosts, show while a level loads, and announce an empty
    level.
  - **Smaller:** a single address reads "at /kontakt", and a pasted address is shown without its query. If the plan
    replaces an unpublished change to the processing, the confirmation says so.
- **The Map and the audit log, after review** (#1083, #1072):
  - The Map's table has a *Source* column, one row per source path, as the drawing has.
  - Long names wrap in the drawing instead of spilling into the next column.
  - A channel can be selected by keyboard to highlight what feeds it.
  - A department in the address that isn't yours is caught also after back or forward.
  - The table no longer shows "nothing to show" before it has loaded.
  - The audit log names the assistant template and assistant test events, and no longer offers *Department* as a type of
    object.
  - Enter in the knowledge base search loads the list once.
- **Topics: host-first rules and Pending removal** (#1082, Decisions "Topics editor"): a website section picked on the
  Topics tab is saved as one rule per host it was found on (`www.example.se/omsorg/`), so a host the source gains later
  isn't tagged by it; an upload folder is saved as before. A removed topic stays in the list as *Pending removal*,
  with its count and without its menu, until its documents have been processed again.
- **Platform pages** (#1028, #1055): Models has two tabs, *Models* (first) and *Embedding*, under the *AI gateway* card,
  and the test gateway's `fake-*` models behind *Show test models*; its menu icon is its own. Settings groups its
  sections as *Answers*, *Content*, *Data protection* and *Platform*, with each section's JSON under *Advanced: edit as
  JSON* and its form at most 680 px wide. Apps and keys shows only an *Off* badge for an app that is off, and *Never
  used* and a key's *Never* expiry in grey. Number fields are short, and Add app's type cards show the one chosen.
- **Faster CI** (#1084): a release builds its four Dockerfile images at the same time, beside the admin UI and the .NET
  publishes, and runs the bundle's smoke test and the Portainer boot side by side while the oldest supported release's
  images are pulled for the upgrade test. `verify.yml` folds the `ownership` and `doc-refs` guards into `changes`, runs
  the evaluation smoke inside `backend` on its build, runs the admin UI's lint, typecheck and unit tests at once, and
  leaves the worker image's driver check to the release's build job.
- **Save bar on the Settings page** (#1034): every section, Prompt texts, Website fetching and Personal data among them,
  saves through the save bar with its count of unsaved changes and Discard, and opening another section or leaving the
  page with unsaved changes asks first.
- **Path rules compile once** (#1079): a rule's regex or glob is compiled once and reused, not once per document, so
  the chunk stage and the Topics tab's match preview check more documents in the same time.
- **Faster admin start-up and tests**: kalla-admin and kalla-api build their endpoints' request handling at compile time
  (ASP.NET's request delegate generator) instead of at each start, so a test host starts without compiling them again.
- **`deploy/doctor.sh` trusts less and checks more** (#1121):
  - A stale `backup.prom` that can't be read fresh now blocks, and the backups' ages include how old the file is.
  - The key escrow match takes only this project's sets, and warns when a key changed after the newest set.
  - The WAL backlog is also counted by the segments waiting in `pg_wal`.
  - The project comes from `--project`, then the shell's `COMPOSE_PROJECT_NAME`, then the env file.
  - It reports the profiles the containers show, a site overlay by its file name, and `rag-upload-backup.timer`.
  - It exits 3 when docker doesn't answer.
- **The host units act on the project by name** (#1101 D6): `deploy/host/install.sh` writes `/etc/kalla/host.env`,
  which names the deploy directory and the Compose project. Every unit reads that file, so a project that isn't called
  `kalla` is backed up, and the units follow a new bundle's directory.
  - `install.sh --check` verifies the units and `host.env`.
  - `deploy/doctor.sh` blocks when the units act on another project.
- **The env file lives outside the bundle** (#1101 D4): `init-deployment.sh` writes `/etc/kalla/.env`, in the state
  directory `KALLA_STATE_DIR`, and the gateway's CA beside it.
  - Every script reads the state directory's env file, else `deploy/.env`.
  - An upgrade unpacks the new bundle and runs its `init-deployment.sh`, which points `COMPOSE_FILE` at it.
  - A second state directory, or a `deploy/.env` beside the state directory's, is refused.

### Fixed

- **The ⋯ menu shows its icon** (thekim1/fors#130): the icon fonts are regenerated from the admin UI's own icon
  names, so `more_horiz` (the ⋯ menu) and `swap_horiz` (*Replace* in a file's menu) are no longer shown as their names.
  The shared components are Fors's again (Fors `5038efa`): the ⋯ menu, save bar, filter chips, period picker, summary
  tile and breadcrumb are copied back unchanged, and a filter chip or select no longer overflows a narrow row.
- **`init-deployment.sh` keeps a site overlay** (#1101 D7): a re-run used to rebuild `COMPOSE_FILE` from the bundle's
  own overlays and drop a file of the operator's own. It now keeps every other file, after the bundle's.
- **An answer with no text is never `answered`** (#1106): when the answer model stops at its output limit before
  writing any text (a reasoning model that spent `max_tokens` thinking), Källa asks once more with the full output
  limit and the platform's lowest reasoning effort (`Settings.Chat.CondenseReasoningEffort`). The client sees only the
  extra time. If that answer is empty too, the turn ends with the unavailable text and outcome `unavailable`, and a
  Warning logs `answer_empty` with both calls' `max_tokens` and output tokens. An answer that wrote text and then
  stopped at the limit stays `answered`.

## 0.11.0 (2026-11-24)

**The admin UI reworked** (the UX pass, B-74 to B-82): one primary action per page and the rest in ⋯ menus, a save
bar on every form with a warning before leaving unsaved changes, the assistant page in five tabs with the test beside
the draft, the knowledge base page in six tabs with summary tiles, filters as chips kept in the address, the side
menu and Home reordered, and a Publish dialog that shows what changes. Topics are picked from the sections found on
the Topics tab (B-64). New reports: cost per outcome (B-61), content gaps (B-62) and downvotes per document (B-66);
the chat extension gains progress, step times and the nearest subject (B-72, B-73); an upload with a known name
replaces the file (B-83). Still on **Fors 0.13.0**. Three migrations, each a new table; no variable changes.
**Rolling update: yes** from 0.10.0, with nothing to do ([upgrade guide](docs/upgrade-guide.md#0110)).

### Added

- **An upload with a known name replaces the file** (B-83, support case SA-11): when a file added to a knowledge base's
  file list has the name and folder of a file already there (case ignored), one dialog lists those files before
  anything is sent and asks *Replace the existing files* (the default) or *Keep both*. Replacing sends each into that
  file's slot, as the row's *Replace* does, so the document keeps its id and the old version leaves the search; the
  other files upload as new. A byte-identical file still changes nothing. A new browser spec, the `tests/e2e` project
  `upload`, covers it.
- **Cost per outcome** (B-61): every assistant turn now adds one turn and its full cost (all its model calls, the
  gateway's cost and the estimate apart) to a daily row per outcome, `chat."AssistantDailyOutcomes"`, kept 3 years. A
  turn that fails after a model call counts as *Error* or *Unavailable*; test-panel and test-question turns count under
  the test panel's client. `GET /api/assistants/{id}/costs` returns them as `outcomes`, and the assistant's *Cost* card
  on the Statistics tab shows the turns, the cost and the cost per turn by outcome, real use and the test panel apart.
- **Progress and step times in the chat extension** (B-72, #959): two new optional members of the chat API's `kalla`
  extension, `true` or `false` (any other value is 400 `invalid_request`). With `kalla.progress`, a streamed turn that
  gets a model answer starts with one `kalla` chunk `{"progress":"writing"}`, written once the gateway has accepted the
  answer call, so a spent budget or an unusable key is still an HTTP error before the first byte; it carries the related
  documents, without `cited` and `number`, when those are asked for too. A fixed text and a non-streamed answer have
  none. With `kalla.timings`, the answer's `kalla` has `timings`: `condense`, `retrieve`, `first_token` and `total` in
  whole milliseconds, each left out when its step did not run, and a non-streamed answer also gets them in a
  `Server-Timing` header. A request without the members gets the same answer as before, byte for byte.
- **Content-gap report** (B-62): every assistant turn that ends *Not found* or *Answered from general knowledge* now
  adds one to a daily count by its nearest hit, the knowledge base and document of the search's first result (*no hit*
  when the search found nothing), in `chat."AssistantDailyGaps"`, kept 3 years. No question, answer, subject or
  conversation is stored with it, and test-panel turns are left out. `GET /api/assistants/{id}/gaps` (with
  `format=csv`) returns the period's share of such turns and the documents they came nearest to, most first (another
  department's knowledge base is named only while it is still shared with the assistant's department), and the
  assistant's Statistics tab shows them on a new *Content gaps* card.
- **Feedback on documents** (B-66): every rating of an answer, from `POST /v1/feedback` or the Open WebUI import, now
  also counts once for each document the answer cited, however many of its passages were cited, in
  `chat."DocumentDailyFeedback"` (kept 3 years), in the rating's own transaction; a changed rating moves one count, and
  no count goes below 0. No question, answer or comment is stored with it, so it works in history mode `none`. `GET
  /api/collections/{id}/feedback` (with `format=csv`) lists a knowledge base's documents by the downvotes of the answers
  that cited them, summed over every assistant that cites them and only for the owning department; the knowledge base's
  Overview shows them on a new *Feedback on documents* card, whose *Show the ratings* opens the Feedback page filtered
  by the document (`documentId`). A document cited in 3 or more downvoted answers in the last 7 days is a new item in
  Home's *Needs attention*.
- **Topics on related documents and the nearest subject in the chat extension** (B-73, #959): every
  `kalla.related_documents` entry now has `topics`, the topic tags of the document's best-ranked chunk as stored (`[]`
  when it has none), in the list after the text and in the progress chunk alike. A new optional member
  `kalla.nearest`, `true` or `false` (any other value is 400 `invalid_request`), adds `nearest` to the answer's `kalla`:
  for a turn that ended `not-found` or `answered-general`, `{ "collection", "topics" }` of the search's first result
  (the knowledge base's slug and that chunk's tags), and `null` for every other turn and when the search found nothing.
  It names no title, address or document id, and with `kalla.topics` it is the first result of what the narrowed links
  searched. The tags come with the hits the search already reads: no extra query.
- **The Publish dialog** (B-82, admin §5.5.4): *Publish draft* opens a dialog before it publishes: what changes against
  the published version (the diff of *Compare*), the draft's remaining warnings (a refusal disables *Publish*), and,
  when the assistant has test questions, the test run's estimated model calls. A public assistant with general
  knowledge is confirmed with a checkbox there instead of a dialog of its own; a first publish says what it does.
- **`GET /api/feedback/summary`** returns `lastUsedOn`, the last day with an answer, whatever the period.
- **Topic suggestions** (B-64, part 1): `GET /api/collections/{id}/topic-suggestions` lists, per source, the sections of
  its live documents: the first path segment of the URLs (website) or the first folder of the display names (upload),
  with `under=` for one section's next level. Sections under 5 documents are left out. Each section has its document
  count, its page's title, the tag to propose and the topics whose path rules already cover it. Only the owning
  department sees them. `GET …/topics` lists a published rule's tag as `pending` while its source is processed again.
- **Topics tab** (B-64, part 2): the knowledge base's *Topics* lists one row per topic, with its rules in words ("under
  /bygga/", "PDF files"), their sources, and the document count, or *pending* until the documents have been processed
  again. Whoever may edit processing also sees *Suggested from {source}*: the sections of each source to tick, each
  with an editable topic name and *show the sections under it*. **Add N topics** saves the new rules through each
  affected processing's publication plan, confirmed once with each plan's document count.

### Changed

- **A paused source's page** (#1007): *Resume* is the primary action, and *Fetch now* and *Continue* are no longer
  shown (the API refuses both while the source is paused). A banner says the source is not fetched on schedule and that
  a fetch already running finishes; the earlier text said *Fetch now* still worked, which was wrong.
- **An upload source can't be paused** (#1007): it has no schedule, and a paused upload source took a batch whose files
  were then never processed. `POST /api/sources/{id}/pause` answers 409 `source_not_pausable` for one, and its page
  shows no *Pause*.
- **The phone's bottom menu** (B-74, admin §5.2): Home, Knowledge bases, Assistants and Feedback, then Menu. Each tab
  is filtered by role as in the side menu, so the editor roles have no Feedback tab; *Menu* is highlighted on every
  other page.
- **Admin UI layout rules, first part** (B-75, admin §5.12): number fields are short and page forms are at most 680 px
  wide, with their selects about 380 px; zeros in lists and counts are grey; a chosen radio card has the accent border
  and soft background; *Not scanned for malware* is said once in the file list's summary ("13 files were not scanned
  for malware: the scan was off when they were stored") instead of on each row, and
  `GET /api/sources/{id}/files/summary` returns `notScanned`; the source and run pages keep their section titles inside
  the cards; detail pages have a breadcrumb (*Knowledge bases / …*), which replaces the run page's *Back to the
  source*, and the menu item stays lit on them.
- **Admin UI names, second part** (B-75, admin §5.7): Home greets by the time of day and first name ("Good morning,
  Anna"), with the departments and roles under it; the knowledge bases' search has the placeholder *Search by name* on
  the tabs' row, the column *Class*, and *Last fetch* "Today, 01:17" for today; the assistants list shows the model in
  plain text and "· draft has changes" after the published version; the assistant's model name is on *Audience* with a
  copy button instead of in the subtitle; a source's kept documents and quarantine are one card, *Held and
  quarantined*; Organisation's *Knowledge bases* reads "1 own · 0 shared", no member groups is a grey dash and
  *Fetched* drops the date today; the demo seed's changes read *Demo data*; the empty Feedback page keeps the API
  endpoint behind *Details*; drawer subtitles are no longer monospaced.
- **One primary action and ⋯ menus** (B-76, admin §5.12 rule 1): the knowledge base's header has *Publish* until it is
  published, then *Add content*; the assistant's has *Publish draft* beside *Compare with published*; a source's has
  *Fetch now* and *Pause* (a website or address list) or *Upload files* (an upload source, which has no *Fetch now*).
  *Edit name and contact*, *Copy*, *Change department*, *Archive* and *Delete…* are in a ⋯ menu (a bottom sheet on a
  phone, which also holds *Compare with published*). A file row's *Replace* and *Remove…* and a version's *Restore*
  are in the row's ⋯ menu, and a source's files come after its runs.
- **The save bar** (B-77, admin §5.12 rule 7): the assistant's draft, *Audience* and *Storage*, the knowledge base's
  search settings and its sharing save through one bar at the bottom of the page, "3 unsaved changes · Discard · Save
  changes", with the consequence when there is one ("Version 2 stays published until you publish the draft"; before
  the first publish "Saving keeps a draft; publish it to make the assistant available"). It appears only with unsaved
  changes, sits above the bottom menu on a phone, and *Discard* asks once. Leaving the page, or the tab, with unsaved
  changes asks first. *Publish draft* waits until the draft's changes are saved or discarded. The per-form buttons
  (*Save draft*, *Save audience*, …) are gone.
- **The assistant page's five tabs** (B-78 part 1, admin §5.5.4): *Build*, *Quality*, *Versions*, *Access* and *Usage*
  replace the seven tabs. *Build* has the draft and, beside it from 1,280 px, the test panel, sticky; below that the
  panel folds under the form as *Try the draft*, and on a phone *Try the draft* in the save bar opens it as a sheet.
  *Quality* holds the test questions, the answer evaluation and the content gaps. *Access* tells one story with one save
  bar: who can use it, the apps, the storage of conversations, the model name, and *Check access* folded at the end.
  *Usage* shows the last use and a period's questions, not found and ratings above the Cost card. Old `?tab=` values
  open the tab their content moved to; the app's own links use the new names (`build`, `quality`, `versions`, `access`,
  `usage`).
- **The assistant's Build tab, part 2** (B-78, admin §5.5.4, §5.12 *Drawers*): *General knowledge* is one scale of four
  (*Off*, *Supplement*, *Fallback*, *Open*) with the chosen level's line of help under it. The knowledge bases are rows
  with "all topics" or the topic count, *Limit to topics*, which opens the topic field, and a row ⋯ menu with *Remove*.
  *Create assistant* shows *Start from* as template cards with one line each, and its department select asks *Choose a
  department*.
- **The knowledge base page's six tabs** (B-79 part 1, admin §5.5.2): *Overview*, *Content*, *Documents*, *Topics*,
  *Quality* and *Sharing* replace the eight tabs. *Overview* opens with four tiles (documents, last fetch, quality, used
  by; only one that needs action is marked, in text), then *Get started*, the sources, and the *Gateway key*, *Cost* and
  *Feedback on documents* cards. *Content* has the sources and an upload source's file list, and opens straight onto
  the file list when an upload is the only source. *Quality* has the test questions and the evaluation, then *Tune the
  search*. A dot marks *Content* after a failed fetch and *Quality* without a measurement or after a worse one, and the
  tab's name says so ("Quality, needs attention"). Old `?tab=` values open the tab their content moved to.
- **The knowledge base drawers** (B-79 part 2, admin §5.12 *Drawers*): *Create knowledge base* asks in the order of
  the decision, name → what goes in → who may read it → department and contact, with the contact pre-filled and folded
  into one line ("Contact: Anna Andersson, anna@… · Change"). *Add source* keeps the type cards on top and puts
  *Sitemaps* with the advanced crawl fields under *More options*, which opens itself on one of their errors.
- **Filters as chips, kept in the address** (B-80 part 1, admin §5.12 *Filters*): Feedback and Costs filter with one
  row of chips. A period chip offers *Last 7 days*, *Last 30 days*, *This month* and *Custom…*, a range of two date
  fields. Each filter's chip names the filter and its value ("Rating: Thumbs down"), and a set chip is coloured with
  an × of its own. *Clear filters* shows while any filter is set, and the count ends the row in a polite live region.
  The filters are kept in the address (`?period=7d&rating=down`), so a filtered view can be linked and survives a
  reload. On Costs, *Export* in the header downloads the CSV by day or by month.
- **Filters as chips on the Audit log, the Map and the knowledge base list** (B-80 part 2, admin §5.12 *Filters*): the
  Audit log has the period, *Who* and *Type of object* as chips, with *Event*, *Service* and the object id under *More
  filters*; the Map has its department and *Show* as chips; both end the row with the count. The knowledge base list
  keeps its search and view in the address (`?q=bygg&view=all`), as the other pages keep their filters.
- **The side menu and Home** (B-81, admin §5.2, §5.5.1): Home stands alone at the top of the menu with its badge,
  then *Build* (knowledge bases, assistants), *Follow-up* (feedback, costs and the Map, moved in) and
  *Administration*. Home is, top to bottom, the greeting with a *Your access* link (the roles and departments now open
  in a drawer, and the card is gone), the notices, *Needs attention*, *Get started*, *Assistants in use* as a table,
  most asked first with zeros grey, and *Health* as one line of four states, with the counts per department behind it.

### Fixed

- **A paused upload source takes no files** (#1024): one paused on 0.10.0 answers a new upload batch and a batch's
  commit with 409 `source_paused` until it is resumed, instead of taking files the worker then never processes.
- **B-75's follow-ups** (#1036): Organisation's *Knowledge bases* reads "N own · M shared" as every knowledge base the
  department owns and how many of those reach other departments. The knowledge base search is named "Search knowledge
  bases by name", 320 px wide, with the password managers' opt-outs. Links in the cost, content-gap, document-feedback,
  run, publication, source and upload views are underlined in the link colour (their `link` class was never defined).
- **Filter fixes after B-80** (#1051): *Show the ratings* on *Feedback on documents* opens Feedback over the card's own
  period. Removing a chip or pressing *Clear filters* keeps focus on the filter row. Leaving *Custom…* drops its dates.
  A value in the address a filter doesn't know reads as its default instead of an error. Feedback can be filtered by
  whether a rating has a comment. On Costs an open custom range ends today, and a backwards one is turned round. The
  × is 44 px on a phone.
- **Fixes after B-79 and #1036** (#1049): *Try without saving* now shows its run when it ends. The knowledge base's
  *Quality* dot and tile call a run worse by Home's rule, 5 points or more below the run it is compared with
  (`GET …/evaluation` runs gain `comparedRecallAtK`). The texts name *Content* and *Quality*, and *Tune the search* is
  its card's own title. The *Last fetch* tile waits for the sources, the *Quality* tile asks for a run once questions
  exist, and the tiles sit two by two on a phone. The *Gateway key* card shows the key's settings, and `?tab=files`
  becomes `?tab=content`. The knowledge base search is named "Search by name in knowledge bases".
- **Topics** (#1059): a topic reads *pending* only while its source is processed again after a publication or a
  rollback, not during the nightly drift sweep, and the topics are listed in Swedish order (å before ä) for the owner
  and for a department the knowledge base is shared with alike.

## 0.10.0 (2026-11-23)

The first P2 release: **assistants and answer quality** (P2 wave 1). Assistants start from a template, can be copied
and compared version by version, and have test questions that run after every publish; a nightly answer run rates
the published assistants' answers; Home lists what needs attention; a source can be paused and has its own schedule.
On **Fors 0.13.0**, whose logo feature the admin UI now shows. Three migrations, all additive; no variable changes.
**Rolling update: yes** from 0.9.2; from 0.9.1 or earlier, as for 0.9.2. After the update, restart `kalla-proxy` if
the stack runs it, and note that **the nightly answer evaluation is on** ([upgrade guide](docs/upgrade-guide.md#0100)).

### Added

- **A source's own schedule, and when it next runs**: the URL-list and website forms have *Fetch again*: the platform
  default for the type, every night at 02:00, every Saturday night at 01:00, or a cron expression of its own (Swedish
  time). The source page shows the schedule in force and the next scheduled fetch (the per-source spread included), or
  that the source is paused. `GET /api/sources/{id}` answers `scheduleInForce` and `nextRunAt`.
- **Assistant templates: three starting points for a new assistant** (B-54): *Create assistant* has *Start from*, with
  *Allmän rådgivning* (citizen service) preselected, *Intern policy* (staff questions on internal policies, answered
  only from the documents, naming the document's owner) and *Handläggningsstöd* (step-by-step guidance from the
  routines, never deciding a case). The template's instructions, not-found texts and query steps are copied into the
  first draft, and a later change to the template leaves existing assistants alone. Emptying the field starts the
  draft from the platform's default instructions, as before. The three are seeded into an empty table at the update,
  the first with the deployment's own default instructions. Platform admins manage templates through
  `/api/assistant-templates`, and every role can read them. The migration `AssistantTemplates` adds
  `config."AssistantTemplates"`, which only `kalla-admin` reads and writes.
- **Assistant templates on the Settings page** (B-54): *Settings*, *Chat and answers*, *Assistant templates* lists the
  templates. A platform admin can add, edit and delete them, and a delete asks first. A long text in a platform form,
  such as a template's instructions, is now edited on several lines and keeps its line breaks.
- **Copy an assistant** (B-55): the assistant page has **Copy**, which asks for a name and a department and opens the
  copy's draft. The copy starts as a draft of the source's published version, or of its draft when it was never
  published, with the same instructions, model, knowledge bases, topics, not-found texts and query steps, and the same
  description, contact, information class, history and retention. Who may use it (audiences, origins), its gateway key,
  the other versions and the statistics are not copied, and the source is unchanged. A knowledge base the target
  department can't use shows as a warning on the copy's draft. `POST /api/assistants/{id}/copy`, audited `copy`.
- **Compare assistant versions** (B-56): *Versions* on the assistant page has **Compare** on each version. It shows
  what differs from the draft, or from the published version when there is no draft: changed settings by name,
  knowledge bases added or removed, changed topics, and the instructions and not-found texts line by line, with added
  and removed lines marked by a sign as well as by colour. Publishing a draft that was started before a restore now
  shows that diff in its dialog (*Publish anyway*) instead of a plain question. `GET
  /api/assistants/{id}/versions/{n}/diff?against={m|draft}`, and the 409 `draft_base_changed` of publish carries `diff`.
  Texts over 20,000 characters are reported as changed without a line diff.
- **Test questions per assistant** (B-57): the assistant page has a **Test questions** tab. Add up to 30 questions
  people really ask, each with what a good answer does, and optionally a document the answer should cite and a phrase it
  should contain. **Save as test question** in *Test* starts one from the question just tried. The questions run after
  every publish and restore, and on demand with **Run test questions**, on the draft or the published version. Each is
  answered once as the test panel answers it. The expected document and phrase are checked exactly, and an AI judge
  (*Settings*, *Evaluation*, the judge model) compares the answer with what a good answer does. The report shows how
  many came out as expected, compared with the previous version, with the questions that changed and the judge's
  reasons. After a publish it offers **Keep** or **Restore the previous version**. Nothing is blocked by the result.
  Each question costs two model calls (the answer and the judgement), counted under the test panel's usage. The
  migration `AssistantTestQuestions` adds `config."AssistantTestQuestions"` (only `kalla-admin` reads and writes it),
  the result columns of `content."EvaluationResults"`, and `AssistantVersions.TestRunId`.
- **The nightly answer run**: every night at 04:00 each published assistant answers up to
  `Settings.EvaluationAnswerQuestions` test questions of its knowledge bases (people's questions first, then the newest
  generated ones) with its published settings, and a judge (`Settings.EvaluationJudgeModel`) rates each answer's
  faithfulness and citation precision. The calls run as the assistant's gateway key and are counted under the test
  panel's client, as the steps *Nightly answer evaluation* and *Nightly answer judging*. A refused key or a spent
  budget ends that assistant's run for the night. The assistant's *Statistics* tab shows the last run's figures beside
  the run before and the share of chat answers without a citation. The setting is in the Settings page's *Evaluation*
  section (0 to 100 questions a night, default 100; 0 switches the run off). The last 60 runs per assistant are kept.
- **Home's *Needs attention***: a card at the top of Home lists what needs someone, each line with a link to where it is
  dealt with, and the Home menu item shows how many. It covers:
  - a removal waiting for a decision
  - an evaluation 5 points worse than the run before
  - a nightly search quality 5 points below its usual (the 28-day median)
  - documents with personal data in a public knowledge base
  - a source whose last fetch had remarks, whose last 3 fetches failed, or whose last 3 crawls did not reach the
    whole site
  - an assistant or knowledge base whose gateway key cannot be used for what it does
  - an assistant whose test questions came out worse than the version before, or whose nightly answer evaluation is 5
    points below its usual
  - a template version no worker runs
  - for platform administrators, a failing feedback import, a failing organisation or model sync and a platform model
    setting whose model is no longer available
  Department administrators see the items of their own departments.
- **The nightly answer evaluation's switch**: the Settings page's *Evaluation* section shows the nightly answer run as a
  switch, *Run the nightly answer evaluation*, with the questions per assistant and night below it while it is on.
  Switched off it saves 0; switched on again it starts at 100.
- **Show highlights and Clear on a document flagged for personal data** (B-63): in a knowledge base's document list
  and in a source's personal-data report, platform and department admins get **Show highlights** on a flagged
  document that is not cleared. It shows the document's passages with what the check found marked, by type, and is
  recorded in the audit log as `pii.view`. **Clear** asks why the data may be shown (at least 10 characters) and says
  what clearing does: a held version is released to the search at once, and later versions stay covered while no
  count rises. The badges and the report show the document as cleared afterwards, and
  `GET /api/sources/{id}/pii-report` gains `piiClearedAt`.
- **Pause and resume a source from its page**: the source page has **Pause** beside **Fetch now**, and **Resume** while
  the source is paused. A paused source shows *Paused* and *Next scheduled fetch: None: the source is paused*; Fetch now
  still works. If someone else changed the source first, the page reloads it and says so.
- **The gateway's organisation logo shows in the admin UI**: the menu, the phone header, the sign-in page and the setup
  wizard showed the organisation name from the gateway's context but always the built-in mark, because the gateway
  exposed its admin console's logo only to its own console. With a gateway that offers it (feature
  `organisation-logo`, thekim1/fors#126), kalla-admin reads the logo from the gateway's Integration API with
  its credential key (no scope needed), holds it for 5 minutes and serves it from its own origin
  (`/bff/branding/logo`, named as `logoUrl` in `/bff/user`), so the Content-Security-Policy is unchanged. Without the
  feature, the Integration API address or a logo, the built-in mark stays, and a failed read never stops the page
  loading. A wide logo keeps its shape. No configuration change.
- **The prompt estimate is measured**: the chat API records `rag.chat.prompt.estimate_ratio` (a histogram) on every
  answer that reports its prompt tokens: the prompt's estimated tokens (characters / 3, plus 4 per message) over the
  tokens the gateway counted. Above 1 the estimate errs on the safe side. The pilot weeks use it to check the estimate
  against the real models, Swedish and English (#986).

### Changed

- **The admin UI's favicon is a "K"** on the same green, in place of the "U" mark the gateway's console has too, so the
  two tabs can be told apart.
- **Test-question runs per person are capped**: one person may have at most 3 test-question runs they started waiting
  or running at a time; a fourth is refused until one has finished. The runs after a publish or a restore are not
  counted.

### Fixed

- **No more 502 after signing in**: after a release, users coming back from Keycloak to Källa's or the gateway's
  admin could get `502 Bad Gateway` until they cleared their cookies. The sign-in response's cookies outgrew nginx's
  4 KB header buffer. The stack's TLS proxy and `deploy/proxy/nginx.conf.example` now give headers 32 KB.
- **Word documents are parsed again**: an uploaded or crawled .docx (and .odt) failed in its parse job with "required
  property missing" and the job went dead. The fetch job stored the document's detect output without the page count a
  Word document lacks, and the parse job could not read it back. Stored stage outputs now read a left-out value as
  empty; what is stored, and its hash, are unchanged.
- **A stored stage output missing a required value fails again** (#998, after the .docx fix above): only a value that
  may be empty (a Word document's page count, a section's heading or pages) reads as empty when it is left out. A
  missing route or format fails the job as before, instead of reading as a default (a missing route would have sent a
  document down the HTML route).
- **Load more lists keep the right place, and say when they fail**: on a run's documents and a source's runs, an older
  answer that arrived after a newer one could leave *Load more* continuing from the wrong place. The held documents,
  the quarantine and the deletion decision now show an error when their list cannot be read, instead of an empty list.
- **Nothing loads after a page is left, and a failed job check says so** (#960): the audit log's filters, the test
  questions' search and the question dialog's document search no longer fetch once their page or dialog is closed
  while a change waits. A job whose status can't be read ends the wait as failed instead of showing it as running:
  *Run evaluation* says the evaluation failed. A run or publication page whose refresh fails stops refreshing and
  shows the error.

### Security

- **A draft no longer reaches another department's knowledge bases**: the test panel, the assistant's test runs and the
  nightly answer evaluation search only the knowledge bases its department may link, its own and those shared with it
  (#983). Copying an assistant into another department leaves out links that department may not make, and the test
  questions' expected documents those links no longer reach; the notice after the copy says how many. A test question
  whose expected document is in another department's unshared knowledge base no longer shows that document's title.
  Running test questions is rate-limited like the test panel, and the version comparison names only knowledge bases you
  can see.
- **Feedback is its four roles' in the API too** (#980): the feedback list and its totals (`GET /api/feedback`,
  `GET /api/feedback/summary`) answer platform and department admins, reviewers and viewers, as the Feedback page
  already did (admin design §3.3); the editor, pipeline-editor and skill-editor roles get 403. Home's thumbs and a
  knowledge base's downvotes per document are unchanged.
- **Debian security fixes in the postgres, clamav and parser images**: the nightly image scan of 0.9.2 failed on High
  findings with a fix in Debian 13's Kerberos libraries (krb5 1.21.3-5+deb13u2, CVE-2026-112314, -112320 to -112323,
  -119079) and glibc (2.41-12+deb13u5, CVE-2026-19499, -5435). The pinned base images have no rebuild with them yet,
  so `kalla/postgres` and `kalla/clamav` install the fixed packages on top of their base, and `kalla/parser` takes
  them from the Debian snapshot of 2026-11-23. Three stale FFmpeg exceptions in the scan's exception list are gone.

## 0.9.2 (2026-11-21)

A patch release: **JavaScript rendering works again** (every render failed on 0.9.0 and 0.9.1), and topics are easier
to set. On **Fors 0.12.2**, as 0.9.1. No migration, no variable changes. **Rolling update: yes** from 0.9.1; from 0.9.0
or earlier, as for 0.9.1 ([upgrade guide](docs/upgrade-guide.md#092)).

### Fixed

- **JavaScript rendering works again** (#927): since 0.9.0 every render failed with `render.unavailable`, because
  Playwright 1.65.1's Node driver links `libatomic.so.1` and the worker's chiseled image had none (the worker logged
  `error while loading shared libraries: libatomic.so.1`). The worker image now carries Ubuntu noble's
  `libatomic1` (`14.2.0-4ubuntu2~24.04.1`, SHA-256-pinned) next to the driver, and CI and the release start the driver
  inside the built image.
- **Topic rules take a pasted address** (#929): a `path` rule on a website source may be written as the address from
  the browser (`https://www.example.se/bygga-bo/bygglov/`) or with the host first (`www.example.se/…/**`). The host
  must be the page's, and the query and fragment are dropped. Before this, such a rule was compared with the path alone
  and tagged nothing. A rule that ends in `/` now also covers every page under it, for uploads too (`HR/`).

### Changed

- **Topics explain where and how to set them** (#929): the knowledge base's Topics tab links each source whose
  processing holds the rules, says to choose *Edit processing* and fill in *Topics*, and shows how to write a rule with
  an example. The *Topics* field in *Edit processing* describes the rule with an example in place of "Leave it as it
  is if you are unsure".

## 0.9.1 (2026-11-21)

The upgrade to Källa runs without SQL by hand, and the images need no registry login. On **Fors 0.12.2**. No migration.
**Rolling update: no** (the update recreates `kalla-postgres` and the gateway's `postgres` once, a short restart of
each, [upgrade guide](docs/upgrade-guide.md#091)).

### Changed

- **The guides say Källa's images are public:** `ghcr.io/thekim1/kalla/*` pulls without a registry login since 0.9.0,
  so the Portainer, Compose quick start, production, runbook and Kubernetes guides no longer ask for a `ghcr.io` token.
  The site names the gateway Fors and the credential keys `rag-api`, `rag-admin` and `rag-worker`.

### Added

- **The admin shows evaluation questions whose expected documents were deleted** (#893): a human test question whose
  expected document was deleted says so in the questions table, with a shortcut from a notice above it; the editor
  marks the deleted document, so it is replaced or removed before saving, or the question is retired. The report card
  shows the run's `documentGone` ("N questions left out: their documents were deleted"), read from the run's job
  result; a run whose job is past the 7-day job retention shows no count.

### Fixed

- **The admin says Källa:** the menu's heading, the browser tab's title, the sign-in page and the setup wizard said
  "Knowledge platform", the placeholder from before the product was named.

## 0.9.0 (2026-11-21)

Ume.Rag is now **Källa**, and the gateway is now **Fors**. Every name changes (variables, services, volumes, database
roles, images, the repository), and the licence is **Apache-2.0**. Källa needs **Fors 0.12.1** or later, and its
Portainer stack runs it. What an installation has encrypted stays readable, and keys issued before the rename keep
working. Knowledge bases, sources and assistants can be deleted in the admin UI, and what they held leaves the database
on its own. The chat API gets source dates on citations, an escalation hand-off and narrowing by topic, and the parser,
worker, renderer and Postgres images get the security updates the image scan of 0.8.0 asked for. **Rolling update: no**
(the rename, whose database roles are renamed by hand once; the migrations `CollectionSlugUniqueAmongLive`,
`AssistantsDeletedAt` and `PurgeDeletedSourcesAndCollections`).

### Changed

- **Ume.Rag is now Källa** (#899, Decisions "Product names"): the platform is called Källa (Kalla in ASCII) and the
  gateway Fors. The projects are `Kalla.*` (`Kalla.slnx`), the images `ghcr.io/thekim1/kalla/*`, the variables
  `KALLA_*` (the gateway's `FORS_*`), the services, volumes and networks `kalla-*`, the database roles `kalla_*`, and
  the repository thekim1/kalla (`https://thekim1.github.io/kalla/`). The chat extension is `kalla` (`kalla.topics`,
  `kalla.related_documents`, …) and its metric `rag.chat.kalla`. New keys are `kalla-sk-…` and `kalla-pk-…`; keys
  issued before the rename (`ume-rag-sk-…`) keep working. Källa calls the gateway with the `x-fors-*` headers and
  `/v1/fors/context` and reads the `fors` model facts, so it needs **Fors 0.12.1** or later (0.12.0 loses the
  gateway's stored secrets on its upgrade from 0.11, thekim1/fors#116).
- **Licence:** Apache-2.0, copyright Kim Vallén and Nichlas Löfdahl. Releases up to and including 0.8.0 were published
  under EUPL-1.2.
- **The Portainer stack runs Fors 0.12.1** (`deploy/portainer/compose.portainer.yaml`, the gateway's images pinned by
  digest). 0.12.1 keeps the gateway's Data Protection names from before the rename, so a gateway upgraded from 0.11
  still reads its provider credentials and the sign-in client secret saved in its setup wizard (thekim1/fors#116,
  #117). The gateway contract is unchanged.
- **The guides ask for one DNS record:** a wildcard record and a wildcard certificate for a sub-domain of the
  installation's own cover every host name (`docs/portainer.md`, *What you need*; `docs/production-setup.md`,
  *Reverse proxy and PKI*). Each service keeps a host name of its own; a test host needs only its own name.
- **The "search is temporarily unavailable" text ends with the platform's contact links** when the assistant has none
  of its own, as the not-found text does, so it always matches `kalla.escalation`'s `contacts` (chat §10.2).
- **The setup wizard's test stack starts without the demo content** (#877 review): `Setup:Try` stands for a first
  install, so the AppHost leaves the demo seed out there.
- **kalla-bootstrap names the setup wizard's address with its port** (#874): without the TLS proxy serving kalla-admin's
  host name, the closing line gives `https://<admin host>:<KALLA_ADMIN_PORT, 9543>/setup` (and the form behind a
  reverse proxy of your own), with it the proxy's address. kalla-bootstrap now gets `KALLA_ADMIN_PORT` and
  `KALLA_PROXY_PORT` for it. `init-deployment.sh`'s next steps name the same address.
- **The Compose quick start says the cost and budget read-back is off after it** (#874), and points at
  production-setup.md's *Cost and budget read-back*.

### Added

- **Delete a knowledge base or a source in the admin UI** (#878): *Delete* on the knowledge base's and the source's page
  (department and platform admins) asks for the name to be typed. A knowledge base still used by an assistant or
  holding sources names them instead. A deleted knowledge base's name is free for a new one at once.
- **A deleted source's documents are removed** (#878): the worker's new command `delete-source` cancels the source's
  running run, soft-deletes its documents and their chunks, and deletes its upload files, whose stored copies go after
  the blob purge delay. The nightly maintenance then removes the documents for good after 14 days. Searching already
  left a deleted source out.
- **Deleting a source in the admin UI takes its content out at once** (#878): the delete queues the worker's
  `delete-source` command in the same change.
- **Delete an assistant** (#878): *Delete* on the assistant's page (department and platform admins), from any
  state, asks for its name and shows the apps it is offered to and its questions of the last 7 days. No app lists
  or reaches it from then on, and its name is free for a new assistant at once. Its conversations and statistics
  stay their own time, and the row is removed 30 days later once no conversation names it. A deleted assistant no
  longer keeps a knowledge base in use.
- **Deleted sources and knowledge bases leave the database** (#878): the nightly retention removes a deleted
  source's row once its documents are purged (14 days after the delete) and its upload blobs are purged (the blob
  purge delay), and a deleted knowledge base's row, with its shares, once its last source's row is gone.
- **Documents a source no longer has are removed for good** (#878): a document removed from a source that still exists
  was soft-deleted but never purged. The nightly maintenance now deletes it with its chunks 14 days after the removal,
  unless a later run found it again in the meantime, and its stored raw copy goes after the blob purge delay unless
  another document has the same content.
- **A deleted document no longer lowers the evaluation scores** (#878): an evaluation question whose expected document
  was deleted (removed from its source, or its source deleted) is left out of every retrieval run and counted as
  `documentGone` in the run's result instead of as a miss. A human question becomes `stale` at the run that finds it,
  until an editor points it at other documents or retires it, and turns `active` again when its document comes back
  within its 14 days. A generated question is still retired at the next top-up.
- **Source dates on every citation** (#857, F4): a citation's label reads "(2026-03-02, kontrollerad 2026-11-18)": the
  date the source states, then when a crawl last confirmed the page, in the turn's language. A crawled page that states
  no date no longer shows its fetch time as its change date. The Knowledge API's `document` and each
  `kalla.related_documents` entry carry `modified` and the new `checked`; an upload has `modified` (its upload time when
  the file states none) and no `checked`.
- **Escalation hand-off** (#857, F3): a client other than Open WebUI may add `"escalation": true` to the chat request's
  `kalla`. A `not-found`, `answered-general` or `unavailable` turn then carries `kalla.escalation`: the reason, the
  assistant's contact links (else the platform's) and a short summary of the user's problem for a second-line ticket.
  The summary comes from one condense-model call within `Chat:EscalationTimeout` (2 s; 0 turns it off), with links
  removed and personal identity numbers, e-mail addresses and phone numbers masked; it is never stored. An `answered`
  turn gets `"escalation": null`. The instructions are a new prompt text on *Settings → Prompt texts*.
- **Narrow a chat turn by topic** (F8): a client other than Open WebUI may send `kalla.topics` (1–20 topics in the
  tag format) to search only chunks with one of those topics, inside what the assistant's links allow: a link with
  topics keeps the common ones and is left out when none is, a link without topics is searched for the asked ones.
  The answer's `kalla.topics` lists the asked topics a link searched; a turn with no link left ends `not-found`
  without a search. Open WebUI's requests ignore it.
- **The dev stack starts with its demo content** (#873): on an empty database with the FakeGateway, the migration
  service seeds a public example knowledge base with the 13 smoke documents as an upload (the worker
  indexes them on the first start), its department and team from the fake catalog, and *Demo-assistent*, published and
  offered to the Open WebUI (dev) client. A later start adds the 30 smoke questions as its evaluation set, once the
  documents are searchable.

### Fixed

- **kalla-admin starts on a Compose install without a domain** (#865): an empty `Admin:GatewayAdminUrl` or
  `Admin:ApiPublicUrl`, as the one service file renders them when no host or domain is set, counts as unset instead of
  failing the URL check at start.
- **The admin UI shows its own font** (#869): the tokens and the Tailwind config name the bundled `Geist Variable` and
  `Geist Mono Variable` first, so a machine without Geist installed no longer falls back to Segoe UI or DejaVu. The same
  change as the gateway's (thekim1/fors#111).
- **Clickable table rows meet the 24 px target size** (WCAG 2.5.8): the row button of a one-line row was 20 px tall
  (the audit log), and now has a minimum height of 24 px.
- **`init-deployment.sh` says to run as root when it cannot enter `--gateway-secrets-dir`** (#874), instead of a bare
  `cd: Permission denied`.

### Security

- **Security updates of the parser, worker, renderer and Postgres images** (the image scan of 0.8.0): the parser
  installs from a Debian snapshot of 2026-11-19, which has LibreOffice `25.2.3-2+deb13u12` (nine High findings in
  twenty packages); the worker's Playwright is 1.65.1, whose driver runs Node 26.13.1 (seven High findings in Node
  24.22.1), and the renderer image follows on `playwright:v1.65.1-noble` with `playwright-core` 1.65.1; the Postgres
  image upgrades `zlib1g` to `1.3.1-1+deb13u1` (one High finding), since its pgvector base has no newer build.
