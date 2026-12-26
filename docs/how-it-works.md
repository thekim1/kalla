# How it fits together

Källa has four kinds of things to set up: **knowledge bases** hold the content, **assistants** answer from them,
**apps** (with their **keys**) are the programs that may use the assistants, and **sign-in** decides who may change any
of it in the admin UI. **Skills** and **tools** add know-how and actions to an assistant. This page explains each one
and how a request is checked. The admin UI uses the same names: *Knowledge bases*, *Assistants*, *Skills*, *Tool
servers* and *Apps and keys*.

## Departments own the content

Departments and their teams come from the AI gateway's organisation. kalla-admin reads them every 5 minutes, and
*Organisation → Fetch now* reads them at once. Every knowledge base and every assistant belongs to one department,
with an optional owner team. A department's admins see and change only their own department's objects, and an object
of another department answers *not found*, as if it did not exist. Platform admins see every department.

## Information classes

Every knowledge base, source, assistant and app has an **information class**: `public`, `internal` or `sensitive`. The
class decides two things:

- **Where models may run.** Every model call goes through the gateway with a residency ceiling, and the gateway refuses
  any route further out. `sensitive` content only uses on-prem models, `internal` content on-prem or EU-hosted models,
  and `public` content any model the gateway offers.
- **Who may see it.** An app has a ceiling, and it never reaches content above it. An assistant's class must cover
  every knowledge base it links: an `internal` assistant may link `public` and `internal` knowledge bases, never a
  `sensitive` one.

A source's class also decides how its documents are stored: everything but `public` is encrypted. When it is changed, all
the source's documents are fetched or processed again and stored with the new class, and what was stored with the old one
is removed. Answers use a document's old copy until the new one is ready.

## Knowledge bases

A knowledge base is the content an assistant searches. It holds one or more **sources**:

| Source | What it fetches |
|---|---|
| **Website** | Crawls from a start address within the limits you set (pages, depth, include and exclude rules), with robots.txt and sitemaps. Pages that need JavaScript go through a headless browser. |
| **Address list** | Exactly the addresses listed. |
| **Files** | Uploaded files: PDF, Office and OpenDocument files, images and scans. Every file is virus-scanned before anything reads it. |

Each source runs on a schedule or on *Fetch now*. A fetch parses each document, splits it into chunks, looks for
personal data and embeds the chunks for search. A document that disappears from a website is proposed for deletion
first: when a fetch would remove more than the deletion guard allows, an admin confirms or rejects it.

**A website that isn't open to everyone**, for example an intranet that lets Källa's server in by its address, can be taken
in when everyone who works in the organisation can read it. Källa doesn't know who may read each page, so everyone who can
use the knowledge base gets answers from every page the server can open. A department admin says so when adding the
website, and confirms once that the website's owner has agreed. A website that was already fetched as `public` gets a higher
class first, and is marked when all its pages have been fetched again with it. From then on the source and its knowledge base
are never `public`, their class can only be raised, and MCP clients are shut out until a platform admin lets them in. The rules
hold until the source is deleted and its pages have been purged, 14 days after the delete.

Nothing is fetched from such a website until a platform admin approves it: its hosts, how Källa gets in, who can read it and
the owner's agreement. An approval lasts 12 months. Another host, or other readers, needs a new one; taking a host out doesn't.

- **It is reminded of on *Home*** 30 days before the end, to the department's admins and the platform admins. When it
  ends, or a platform admin ends it early, the crawl stops at once, also a run that is going, and nothing is deleted. The
  answers go on for 90 days, and for 90 days after the mark while nobody has approved the website at all. Then the
  website's content is out of every search, answer, MCP call and download link, but still stored: a new approval brings
  it back within seconds, without fetching it again. The source's page and *Home* say the day from the start.
- **For an owner who no longer agrees**, a platform admin can take the content out of the answers at once, when ending the
  approval or later. Only a new approval takes that back.
- **What is fetched for it is its own.** Other sources of the same information class share a page that several of them
  fetch: one request, one stored copy. A website that isn't open to everyone shares neither, not even with another such
  source of the same website. Its pages, their links and its list of addresses are kept apart from everyone else's.
- **When a source is marked,** what it already has stays where it is and goes on answering. When the website is approved,
  every page is fetched once more into the source's own part of the store. The old copies are removed after the blob purge
  delay (35 days), unless another source uses the same content.
- **Content that is out of the answers isn't shown in the admin UI either:** not its text, previews of it, test questions
  that were generated from it, or answers of test runs that could use it. The titles and addresses of the pages stay in the
  department's own lists of documents, runs and reports, so that somebody can decide what to do with them.
- **Deleting the source removes what was made from its pages too:** generated test questions and expected answers with the
  pages, 14 days after the delete, and the stored answers of test runs in the first nightly maintenance after that. The
  figures of the evaluations stay. What somebody asked an assistant in a chat has the assistant's own retention.
- **Its hosts are reserved.** Only closed sources that are approved for a host fetch it. Every other source in every
  department is refused, also its checks, previews, redirects, sitemaps and the parts that a page shows from that host. A
  host is its name with or without `www.`; a sub-domain counts only when the source names it. A source that already
  fetched the host is shown to the platform admin before the approval, those in a `public` knowledge base first. It then
  skips the host, keeps the pages it has, and says so on its page and on *Home*. Only the
  owning department's admins and the platform admins can preview the website, and each preview is in the audit log.
- **A host is free again** in the first nightly maintenance after no approval covers it and no document of it is left, the
  14 days before a deleted one is purged included. That is after the source is deleted, or the host taken out of it.
- **What the reservation can't see:** the same server under another name that nobody has named, and a copy of its pages
  that somebody else publishes. A name's reservation takes effect within seconds; while the database can't be reached, a
  crawler goes on with what it last read for at most 90 seconds.

- **Publishing.** A new knowledge base is only searchable in the test panel until it is published. Its test questions
  measure how well it finds the right documents, and the nightly evaluation warns when that gets worse.
- **Topics.** A source's path rules tag chunks with topics (for example `bygglov`). An assistant can link a knowledge
  base whole, or only for some topics.
- **Sharing.** A knowledge base is shared with *only our department* (the default), *selected departments* or *the
  whole municipality*. Another department may link it from its own assistants. It then sees the knowledge base's name,
  owner, class, contact and topics, never its sources, documents or settings.
- **Deleting.** A source can be deleted at any time: its documents leave the search at once and are removed for good
  after 14 days. A knowledge base can be deleted once no assistant (active or archived) links it and it has no
  sources left. Its name is free for a new one at once. Nothing deleted can be restored.

## Assistants

An assistant is what an app's users talk to. To an app it is a **model**: its model name (the slug, for example
`demo-assistent`) is what `GET /v1/models` lists and what `POST /v1/chat/completions` names.

- **What it answers with** lives in a **version**: the instructions, the chat model, and the knowledge bases it links
  (each whole or for some topics). You edit a **draft**, try it in the test panel and **publish** it. The published
  version is what apps get. An earlier version can be restored, which publishes a copy of it.
- **How it answers:** from the linked knowledge bases only, with numbered sources and each document's date. When the
  sources hold no answer, it says so and gives the assistant's contact links instead of guessing. General knowledge is
  off unless an admin turns it on for the assistant. Only addresses on allowed hosts and the addresses of the
  documents found are clickable in an answer; any other address shows as plain text.
- **Who can use it** is the list of apps it is offered to. An app sees only the assistants offered to it.
- **Its gateway key** decides whose budget its model calls are charged to (*Gateway keys and costs*, below).
- **Archive** hides it from every app and keeps everything, so it can come back. **Delete** removes it for good: no
  app lists or reaches it from that moment, and its name is free for a new assistant at once. Its conversations and
  statistics stay for their own retention time. An app that keeps its own chats or settings under the model name, such
  as Open WebUI, keeps them for a new assistant with the same name.

## Apps and keys

An **app** (a client) is a program that calls Källa's API. Platform admins add apps under *Apps and keys*:

| Kind | Use |
|---|---|
| **Open WebUI** | The chat for staff. Open WebUI calls Källa with one key and forwards who the user is. |
| **Integration** | Another system that calls the API with its own key, for example a website's search. |
| **Internal** | The platform's own tools, which may see every information class. |

The kinds *Website widget*, *Own client*, *Microsoft Teams*, *MCP client* and *Entra app* are shown as *Later* and
cannot be chosen there. An *MCP client* (an AI tool that searches the knowledge bases over MCP, below) is created
through the admin API instead (`POST /api/clients` with the kind `mcp-client`).

Each app has an information class ceiling and says whether it keeps chat history. An app that keeps history cannot be
`sensitive`.

**Keys** belong to an app:

- A key looks like `kalla-sk-` followed by 43 characters. It is shown once when it is created. Källa stores only a
  keyed hash of it, so a lost key cannot be read back from the database; platform admins can reveal it in the admin UI,
  and every reveal is in the audit log. The admin UI shows its first characters (`kalla-sk-AbC1`) to tell keys apart.
- A key can be limited to some assistants or knowledge bases, to IP ranges and to a number of requests per minute,
  and it can expire. A department admin manages the keys of their department's teams.
- **Rotate** makes a new key with the same limits, and the old one stops at once or after 24 hours. **Revoke** stops
  it within seconds.
- Gateway keys (`fors-sk-…`) and Källa keys are separate: neither system accepts the other's.

The app sends its key as `Authorization: Bearer <key>`, or in `x-api-key`. What a key reaches:

- **Chat** (`GET /v1/models`, `POST /v1/chat/completions`): the published, active assistants offered to the key's
  app, within the app's ceiling and the key's limits.
- **Search** (`POST /v1/retrieve`, `GET /v1/collections`, the document routes): only apps of the kind **Internal** by
  default (`Knowledge:OpenToClientKinds`).
- **Open WebUI** sends the user's identity in a signed header (`X-OpenWebUI-User-Jwt`), checked only for the
  deployment's own Open WebUI app. Without that header, the key lists models but cannot chat.

A request outside what the key may reach answers *not found* (`404`, or `model_not_found` for chat), whatever the
reason, so a caller cannot find out which assistants exist outside its reach. The real reason goes to the security
log ([security events](security-events.md)).

## Gateway keys and costs

Källa never calls a model directly. Each service calls the gateway with its own **credential key**. A knowledge base
or an assistant may also have a **gateway key** of its own, picked from the keys the gateway has assigned to Källa.
Its calls (embedding for a knowledge base, answering for an assistant) are then charged to that key, its team and its
department, and the gateway enforces their budgets. Without one, the calls are charged to the platform's own team.

When an assistant's gateway key is disabled or its budget is used up, the assistant answers that it is unavailable and
its page in the admin UI says why. [Costs](costs.md#gateway-keys-budgets-and-the-read-back) has every case and its fix,
and *Costs* in the admin UI shows what each assistant and knowledge base cost.

## Signing in to the admin UI

The admin UI signs in with OIDC: Keycloak (on its own, or the gateway's shared realm), Entra ID or AD FS. A new
installation sets the provider in the **setup wizard** ([sign-in](keycloak.md); the runbook's *Sign-in and the setup
wizard*). Chat users never sign in to Källa: they sign in to their app, such as Open WebUI, and the app vouches for
them.

What a person may do comes from their roles, taken from the provider's role claim or from groups mapped under
*Settings → Role groups*:

| Role | May |
|---|---|
| `rag-platform-admin` | Everything, in every department, and the platform's own settings, apps and models |
| `rag-department-admin` | Manage their departments: publish, share, delete, set who can use an assistant, keys of their teams, plus everything an editor may do |
| `rag-editor` | Create and edit knowledge bases, sources and assistant drafts, test, and publish assistants |
| `rag-pipeline-editor` | Edit processing pipelines |
| `rag-reviewer` | Review conversations and feedback (nothing to review while chat content is not stored) |
| `rag-viewer` | Read only |

A person's departments come from the `departmentCodes` claim, or from the groups they belong to that a department
lists as its member groups. Someone without any `rag-*` role sees a *no access* page.

## Skills and tools

- **A skill** is reviewed know-how, and optionally tools, that assistants use: for example how to answer questions on
  fees, or which booking page to name. It is written as a draft, published as a numbered version and **served**: every
  assistant that links it follows its served version until another one is served. A department's skill can be shared
  with other departments; the platform's skills may be used by every department. Editors work on *Skills* (under
  *Build*) and link a skill on an assistant's *Build* tab.
- **A tool** is a function an assistant's model may call while it answers, such as a fee calculation. Tools come from
  MCP servers that Källa hosts, registered on *Tool servers* (under *Build*). A tool only reads, and it is callable only
  once two people have approved its definition, a platform admin has allowed it and granted it to the assistant's
  department. An editor links it to an assistant directly or through a skill.
- **How an assistant uses them.** An assistant with a tool answers in steps: the model may call its tools, reads their
  results as data, and then answers, within the limits per question (tool calls, time and cost) on the assistant's
  *Build* tab. The model also reads the know-how of the skills the assistant links, and may call the tools they
  bring. An address that a tool returned for the question may also stand as a link in that answer.

Deploying a tool server, its approvals, grants and drift: [tools](tools.md).

## The admin assistant

The admin UI has an optional chat assistant for the people who run the platform. Ask it what needs attention, why a
sync had failed documents, what an assistant costs or why someone cannot use an assistant, and it looks the answer up
in Källa, as the signed-in person and with that person's rights, and links to the pages it read. It changes nothing
unless a platform admin lets it propose changes, and then only what the person confirms. It keeps no transcript, and
it is off until a platform admin switches it on. What it can look up, what it sends to the model, switching it on and
operating it: [the admin assistant](admin-assistant.md).

## Where the data is stored

Everything stays on the installation's own host: one PostgreSQL database and one file store. Källa sends nothing
anywhere else except model calls through the gateway (the text of the chunks to embed, a question with its sources to
answer) and, when configured, telemetry to your collector.

| Where | Docker volume | What |
|---|---|---|
| **PostgreSQL** (`kalla-postgres`, with pgvector) | `kalla-postgres-data` | Four schemas. `config`: knowledge bases, sources, assistants, skills, tool servers and their tools, apps and keys (as hashes), settings. `content`: each document's metadata, its chunks with their text, search vectors and embeddings, runs, the job queue and the test questions. `chat`: conversation records and statistics. `audit`: the audit log, and the tool-call audit (each tool call's metadata and a keyed hash of its arguments, never the arguments or the result). |
| **File store** (a directory, `/data/blobs/rag` in the containers) | `kalla-blobs` | `raw/`: pages and files as fetched; those of a website that isn't open to everyone are in a directory of its own. `parse/` and `stages/`: the parser's and the pipeline's outputs. `uploads/`: uploaded files. `quarantine/`: files the virus scan stopped. Short-lived previews and temporary files. |
| **Open WebUI** (optional) | `kalla-openwebui-data` | Open WebUI's own database, with its copies of the chats (below). |

**How it is protected.**
- The volumes must be on an encrypted disk ([production setup](production-setup.md)).
- In the file store, everything from `internal` sources is also encrypted on its own: each file has its own key,
  wrapped by the master key `rag-blob-internal`, which is kept with the other long-lived keys
  ([key escrow](backup-and-restore.md#key-escrow)). `public` files rely on the encrypted disk.
- Files are written once and never changed in place. Several documents of one information class with the same content share
  one file, but not with a website that isn't open to everyone, which has files of its own.
- In the database, only the services' own database roles reach the data, each with the rights it needs.

### What a crawl or upload keeps

For every page or file a source brings in, Källa keeps:
- the original as fetched or uploaded;
- the document's address or file name, title, dates (modified, fetched, last seen) and a hash of its content;
- the parsed text, split into chunks, with their embeddings;
- for website sources, the links found on each page;
- a report of each fetch: what was added, changed, removed or failed.

A personal-data check records only which types it found and how many, never the values.

The nightly maintenance removes what has passed its time. Once a week, on a night of its own for each information class,
it also lists the pages and attachments in the store and marks those that no document, no earlier version kept for a
rollback and no page address uses. For uploaded files it lists a source's files in the store, in the nights after a file
of the source was deleted or replaced 14 days ago and otherwise one night a week, and marks the files that nothing uses.
So an uploaded file is gone about seven weeks after it was deleted, or some days later when nights were missed, an
upload of the same source was waiting or the store failed. Copies outside the store have times of their own
([Upload copy](backup-and-restore.md#upload-copy)).

| Data | Kept |
|---|---|
| Documents and chunks | While the source exists. A page that disappears from its website leaves the search at the next fetch. |
| The previous version of a document's chunks | 14 days, so a publication can be rolled back |
| A deleted uploaded file | Out of the search with the fetch that the delete starts, and can be restored for 14 days; then its document is removed for good, and the stored file after the blob purge delay (35 days). A file that was refused or infected goes the same way. Its name stays in the list of removed files. |
| The earlier version of a replaced file | While it answers (until the new version is processed, or for as long as the new one is refused), then 14 days for a rollback; the stored file after the blob purge delay (35 days) |
| An e-mail's attachment that never became a document (infected, refused, nested too deeply) | Found within a week, whether or not the e-mail is still there; the stored file after the blob purge delay (35 days). A new processing of the e-mail reads it from the e-mail again. |
| An upload that was started and never finished | Two to three days: 24 hours after its last file it is closed in the night, and removed the night after |
| A deleted source's documents | Out of the search at once, removed for good after 14 days; their files after the blob purge delay (35 days, the backup retention) |
| Parser and pipeline outputs | As long as a document has the content, or a version kept for a rollback was made from it; then the stored files after the blob purge delay (35 days). What an interrupted processing left is found within a week, and goes the same way. |
| Quarantined files | 30 days; their stored copies after the blob purge delay (35 days) |
| Fetch reports | 13 months, and always the source's latest complete fetch; the per-document lines of a fetch 90 days |

**Backups.**
- The database is backed up every night with pgBackRest, and its write-ahead log continuously. The backups are
  encrypted before they leave the host and are kept 35 days on the backup target agreed with IT.
- Uploaded files are copied to the same target every 10 minutes.
- Fetched pages and parser outputs are not backed up: after a restore, the next fetch brings them back.

### What is kept of chats

Today Källa stores **no question and no answer text**. For each conversation and message it keeps:
- which assistant and app it was, and the user's id in that app (for Open WebUI, its user id);
- the times, the outcome (answered, not found, unavailable) and the ids of the documents it cited;
- the tokens and the cost.

A rating keeps the thumbs and the score, and the reason only as one of the fixed categories. These records are deleted
after the assistant's retention time (90 days by default). The daily statistics per assistant (counts, tokens, cost)
are kept 3 years.

**Open WebUI keeps its own copies.** It stores every chat in its own database. Källa does not delete those copies
and no backup script includes them, so Open WebUI's own settings decide how long they stay.

**The admin assistant keeps no text either**: its messages live in the browser tab's memory only. What the server
keeps of it is in [the admin assistant](admin-assistant.md#what-is-kept).

### Logs and the audit log

| What | Where | Kept |
|---|---|---|
| **Service logs** (kalla-api, kalla-admin, kalla-worker and the others) | JSON on each container's standard output: `docker compose logs <service>`. With `KALLA_OTEL_ENDPOINT` set (in a Portainer stack also the gateway's `FORS_OTEL_ENDPOINT`), also sent with metrics and traces to your OpenTelemetry collector ([optional components](optional-components.md), *Telemetry*); traces are sampled, a tenth of the requests by default. | As Docker's log driver keeps them on the host (set rotation in `/etc/docker/daemon.json`), or as the collector's backend keeps them |
| **Security events** (refused keys and sign-ins, access denials, malware and personal-data findings, admin changes) | Log records under the category `Kalla.Security`, which the collector sends on to the SIEM ([security events](security-events.md)) | As the SIEM keeps them |
| **Audit log** (every change made in the admin UI or the admin API, with who made it and the values before and after) | The database, schema `audit`; *Audit log* in the admin UI | 2 years by default (`Settings.AuditRetentionDays`, at least 90 days) |
| **Backup metrics** | Prometheus text files in `/var/lib/kalla/` on the host; with a telemetry endpoint, kalla-admin also sends the backup's ages to your collector ([runbook](runbook.md#alerting)) | Overwritten at each run |

No log, event or audit entry ever holds key material, tokens, passwords, questions, answers, document text, e-mail
addresses or display names. They name things by id instead: the key's id and prefix, the app's id, the user's id in
their app, and the admin's id at the sign-in provider.

## MCP

Källa serves its knowledge to AI tools over MCP (the Model Context Protocol): kalla-api's `/mcp` has two tools,
`search_knowledge` (ranked passages with citations from the knowledge bases the caller may search) and
`list_collections` (which knowledge bases those are). An MCP client signs in with a user's token from the deployment's
sign-in provider, never with a key, and must be registered in Källa as an app of the kind *MCP client*; a knowledge
base's owners then let it in under *Access over MCP* on the knowledge base's *Sharing* tab. A knowledge base with a website
that isn't open to everyone also needs a platform admin's *Allow MCP clients* there. Setting it up:
[sign-in](keycloak.md#mcp-clients-mcp) and [tools](tools.md#mcp-for-mcp-clients). Other programs use the knowledge API
(`POST /v1/retrieve`) or the chat API with a key.

The other direction, assistants calling MCP servers that Källa hosts, is *Skills and tools*, above.
