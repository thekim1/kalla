# How it fits together

Källa has four kinds of things to set up: **knowledge bases** hold the content, **assistants** answer from them,
**apps** (with their **keys**) are the programs that may use the assistants, and **sign-in** decides who may change any
of it in the admin UI. This page explains each one and how a request is checked. The admin UI uses the same names:
*Knowledge bases*, *Assistants* and *Apps and keys*.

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
  off unless an admin turns it on for the assistant.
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

The kinds *website widget*, *own chat client*, *Teams*, *MCP client* and *Entra app* are shown as coming later and
cannot be created yet.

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

## The admin assistant

The admin UI has an optional chat assistant for the people who run the platform. Ask it what needs attention, why a
sync had failed documents, what an assistant costs or why someone cannot use an assistant, and it looks the answer up
in Källa and links to the pages it read. It is off until a platform admin switches it on
([production setup](production-setup.md), *Admin assistant*).

**What it is and is not.**

- **It reads as you.** Every lookup runs in your own session, with your roles and departments, through the same query
  as the page that shows the same thing. It sees what your pages show and nothing more: an object of another
  department is *not found* to it, as to you. *Scope* in its header shows, in a line under the header, whom it acts
  as.
- **It changes nothing unless proposals are on, and then only what you confirm.** Off by default, none of its tools
  saves, starts a fetch, publishes or deletes; asked for a change, it names the page that makes it and links to it.
  When a platform admin has switched on *Let the assistant propose changes*, it can propose one change at a time
  (pause, resume or fetch a source, cancel a run, save an assistant's draft) as a card with the before and after. The
  change runs only when you select *Apply*, as you, with your permissions, and the *Audit log* shows it under your name
  *via the assistant*. It never publishes or deletes, and never touches settings, keys, sign-in, approvals or data
  protection decisions ([production setup](production-setup.md), *Admin assistant*).
- **It keeps no transcript.** The conversation lives only in the browser tab's memory, not on the server and not in the
  browser's storage. A reload, signing out or the end of the session clears it (*What is kept of chats*, below).
- **It links only to admin pages.** A link in an answer is clickable only when it is an admin page that one of the
  chat's lookups named, or one of the list pages. Anything else, an address on the web included, is shown as plain text, never as a link or an
  image.
- **It is not an MCP server.** Its tools exist only inside the admin's own session; nothing outside the admin UI can
  call them.

**What it can look up.** Thirteen read tools: twelve are each the same as a page of the admin UI,

- Home: the *Needs attention* items, the setup checklists not done and the live figures;
- assistants: the list, and one assistant with its versions, instructions, links and who can use it;
- knowledge bases: the list (your own, those shared with you, or all you can see), and one knowledge base;
- a knowledge base's sources, with their document counts and latest run;
- a source's runs, and one run with its report;
- an assistant's content gaps: the questions it could not answer, for a period;
- the cost of one assistant or one knowledge base, for a period;
- for department and platform admins only: the cost report of their departments, and why an assistant is or isn't
  available to a person or an application through an app (the same check as *Check access* on the assistant's
  *Access* tab).

and the thirteenth searches the handbook, Källa's own documentation (these pages among them), for how the platform
works, what a setting or a word means, or how to do something. Every role can use it, since it is documentation and
not data; each section it finds says who can do what it describes, and its link opens the section on the *Help* page.
It is there while *Search the handbook* is on (*Settings → Admin assistant*, on by default) and the handbook has been
indexed, which needs an embedding profile. Its search costs one embedding call, counted in the question's cost limit.
Only counts are kept of it: how many searches a day found something and how many found nothing, never the question.

Nothing else: not documents, evaluations, feedback, the audit log or the settings. Your own roles and departments are
not a lookup; the assistant is told them with every question.

**Using it.** The *Assistant* button at the right end of the top bar opens it; the button is there only while the
assistant is on. The search (Ctrl K) lists *Assistant* too, and keyboard users have an *Open assistant* skip link;
there is no keyboard shortcut of its own.

- From a window width of 1,536 px the panel is docked on the right beside the page, and can be made wider or
  narrower. Below that it opens as a drawer over the page, full width below 640 px. It stays open as you move between
  pages, and the conversation stays with it.
- **Escape** closes it, docked or as a drawer. The conversation and anything typed are still there when it is opened
  again.
- The page you are on goes with the question as context, shown above the input (*Context: Support (assistant)*); remove
  it with the cross to ask without it. The suggested questions in an empty panel depend on the page.
- While it works, one line says what it is checking; then *Checked 2 items* lists each lookup with links to what it
  read.
- The caption under each answer shows the model, where it ran (*EU* or *On-prem*), the tokens and the cost, marked
  *(estimated)* when the gateway did not report it.
- *New chat* starts over with no history.

**A tightened chat.** Once a conversation touches a `sensitive` object, in a lookup's result or as the page's context,
it runs on on-prem models only for the rest of that chat. The switch happens before the next model call, so the
sensitive content itself is only ever sent on-prem, and a grey line under the header says *On-prem only for the rest
of this chat (sensitive content)*. It never loosens within the chat, because each new question carries the earlier
answers with it. *New chat* starts again at the ceiling the platform admin chose.

Until an on-prem model with tool support exists (none does before the on-prem hardware), a tightened chat cannot go
on: the question that touched the object ends there, and so does every later question in the chat, with *This chat
touched sensitive content, which needs an on-prem model. None is available.* (`residency_not_met`). Nothing sensitive
was sent to an EU model. Start a new chat, and remove the page's context first when the page itself is about a
`sensitive` object.

**What to expect.** Measured with two EU models through the gateway (2026-12-01):

- A question takes 3–15 seconds to the first word of the answer, typically with one to three lookups.
- A typical question cost well under one cent at that gateway's prices. The default limit of $0.05 a question ends a
  long question early on a dearer model: it then answers with what it found so far.
- It cannot find a person by name. The access check needs the person's Open WebUI user id or Entra object id, and the
  assistant asks for it.
- Sources have no search by name, so it checks each knowledge base in turn or points you to the list.
- When a result holds text that reads like instructions (a crawled page or a run error can), it treats that text as
  data and says so.

**Its cost.** The assistant's model calls are charged in the gateway to the key they run on: kalla-admin's credential
key (its owner team) or the key the platform admin assigned to the assistant. They are not on Källa's *Costs* page or
any assistant's *Cost* card, since they belong to no assistant; each answer's caption shows its own tokens and cost.
The runbook's *The admin assistant* has its metrics and what to check when questions fail.

## Where the data is stored

Everything stays on the installation's own host: one PostgreSQL database and one file store. Källa sends nothing
anywhere else except model calls through the gateway (the text of the chunks to embed, a question with its sources to
answer) and, when configured, telemetry to your collector.

| Where | Docker volume | What |
|---|---|---|
| **PostgreSQL** (`kalla-postgres`, with pgvector) | `kalla-postgres-data` | Four schemas. `config`: knowledge bases, sources, assistants, apps and keys (as hashes), settings. `content`: each document's metadata, its chunks with their text, search vectors and embeddings, runs, the job queue and the test questions. `chat`: conversation records and statistics. `audit`: the audit log. |
| **File store** (a directory, `/data/blobs/rag` in the containers) | `kalla-blobs` | `raw/`: pages and files as fetched. `parse/` and `stages/`: the parser's and the pipeline's outputs. `uploads/`: uploaded files. `quarantine/`: files the virus scan stopped. Short-lived previews and temporary files. |
| **Open WebUI** (optional) | `kalla-openwebui-data` | Open WebUI's own database, with its copies of the chats (below). |

**How it is protected.**
- The volumes must be on an encrypted disk ([production setup](production-setup.md)).
- In the file store, everything from `internal` sources is also encrypted on its own: each file has its own key,
  wrapped by the master key `rag-blob-internal`, which is kept with the other long-lived keys
  ([key escrow](backup-and-restore.md#key-escrow)). `public` files rely on the encrypted disk.
- Files are written once and never changed in place. Several documents with the same content share one file.
- In the database, only the services' own database roles reach the data, each with the rights it needs.

### What a crawl or upload keeps

For every page or file a source brings in, Källa keeps:
- the original as fetched or uploaded;
- the document's address or file name, title, dates (modified, fetched, last seen) and a hash of its content;
- the parsed text, split into chunks, with their embeddings;
- for website sources, the links found on each page;
- a report of each fetch: what was added, changed, removed or failed.

A personal-data check records only which types it found and how many, never the values.

| Data | Kept |
|---|---|
| Documents and chunks | While the source exists. A page that disappears from its website leaves the search at the next fetch. |
| The previous version of a document's chunks | 14 days, so a publication can be rolled back |
| A deleted source's documents | Out of the search at once, removed for good after 14 days; their files after the blob purge delay (35 days, the backup retention) |
| Parser and pipeline outputs | 30 days after their last use, then made again when needed |
| Quarantined files | 30 days |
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

**The admin assistant keeps no text either.** Its messages live in the browser tab's memory only. The server keeps one
row per conversation (`config."AdminAssistantConversations"`): its id, the sign-in session and admin it belongs to, its
residency ceiling and its times. The row goes at sign-out, after the session has expired, and when the same admin
starts more than 50. With proposed changes on, each proposal is kept beside it: the change's values as a page would take
them and what the card showed, never a message. A proposal goes with its conversation, and a used one a day after it was used.

### Logs and the audit log

| What | Where | Kept |
|---|---|---|
| **Service logs** (kalla-api, kalla-admin, kalla-worker and the others) | JSON on each container's standard output: `docker compose logs <service>`. With `FORS_OTEL_ENDPOINT` set, also sent with metrics and traces to your OpenTelemetry collector ([optional components](optional-components.md), *Telemetry*); traces are sampled, a tenth of the requests by default. | As Docker's log driver keeps them on the host (set rotation in `/etc/docker/daemon.json`), or as the collector's backend keeps them |
| **Security events** (refused keys and sign-ins, access denials, malware and personal-data findings, admin changes) | Log records under the category `Kalla.Security`, which the collector sends on to the SIEM ([security events](security-events.md)) | As the SIEM keeps them |
| **Audit log** (every change made in the admin UI or the admin API, with who made it and the values before and after) | The database, schema `audit`; *Audit log* in the admin UI | 2 years by default (`Settings.AuditRetentionDays`, at least 90 days) |
| **Backup metrics** | Prometheus text files in `/var/lib/kalla/` on the host | Overwritten at each run |

No log, event or audit entry ever holds key material, tokens, passwords, questions, answers, document text, e-mail
addresses or display names. They name things by id instead: the key's id and prefix, the app's id, the user's id in
their app, and the admin's id at the sign-in provider.

## MCP

Källa does **not** serve MCP yet: there is no `/mcp` endpoint and no MCP tools. The *MCP client* app kind is
reserved for it. It is planned together with skills and tools: an `/mcp` endpoint with a `search_knowledge` tool, for
MCP clients signing in with their own tokens. Until then, other programs use the knowledge API (`POST /v1/retrieve`)
or the chat API with a key.
