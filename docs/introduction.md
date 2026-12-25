# Introduction

What Källa is, what it does as of the latest release, which services a deployment runs, where the project stands and
which page to read next.

**For:** the operator who is about to install or run Källa, and anyone who wants to know what it is and how far it has
come.

Källa is a RAG, crawling and chat platform for municipalities and other organisations: it collects the organisation's
knowledge from websites and documents, keeps it current, and answers questions about it in chat with a cited source for
every claim. It is built as small .NET 10 services on top of [Fors](https://github.com/thekim1/fors), the AI gateway,
which every model call goes through, with a Python parser and PostgreSQL with pgvector.

## What it does

- **Ingestion.** Crawls (robots.txt, sitemaps, freshness and removal checks; a URL shared by several sources is
  fetched once, but for a website that isn't open to everyone, which is fetched for its own source alone), URL lists and
  uploads go through parse, clean, chunk, personal-data detection, embedding and the index writer. The parser reads
  PDF, Office and ODF files, images and scans (with OCR), and e-mail (`.eml`, `.msg`), whose attachments become
  documents of their own. Uploads are scanned for malware by ClamAV where the deployment runs it.
- **Pages built with JavaScript.** A source can fetch its pages through a headless browser, the **renderer**, which
  reaches nothing but the worker that drives it.
- **Site profiles.** How the pages of a website are read (which part of a page is content, what is noise, what
  identifies a page) is its site profile. For a website without one, the first crawl learns it from a sample of the
  site's pages; a platform admin can change it under *Settings → Site profiles*.
- **Publishing.** A knowledge base is previewed, evaluated against its test questions and then published; a published
  version can be rolled back within 14 days. Nightly evaluation runs alert when fewer test questions find their source
  among the top ten results.
- **Retrieval.** Hybrid search: Swedish keyword search and vector search with their ranks fused, and an optional
  reranker. The knowledge API (`POST /v1/retrieve`) offers it without an answer.
- **Chat.** An OpenAI-compatible chat API (`POST /v1/chat/completions`) for Open WebUI and other clients. An assistant
  is a model; its answers cite numbered sources with each document's date and when it was last checked. When the
  sources have no answer, it says so and gives the assistant's contact links.
- **Skills and tools.** A **skill** is reviewed know-how that assistants follow, published in versions. A **tool** is a
  function an assistant may call while it answers, such as a fee calculation, offered by an MCP server that Källa
  hosts (MCP is the Model Context Protocol). A tool only reads, and none is callable until two people have approved
  it and a platform admin has granted it to a department.
- **MCP for AI tools.** AI tools that speak MCP can search the knowledge bases they are let into over kalla-api's
  `/mcp`, signed in as the user.
- **Administration.** An admin UI for knowledge bases, sources, assistants, skills, tool servers, apps and keys, costs
  and settings, with a setup wizard for sign-in. Departments own their knowledge bases and assistants.
- **The admin assistant.** An optional chat assistant in the admin UI answers questions about the platform as the
  signed-in person, with that person's rights. It is off until a platform admin switches it on, and by default it only
  reads: proposing changes is a switch of its own, off as shipped.
- **Help.** The admin UI's handbook ships in the image and is read under *Help*, these operator pages included. The
  admin assistant searches it too, unless a platform admin switches the handbook search off.

## How it runs

A deployment with Docker Compose on one Linux host, or as one Portainer stack together with the gateway, runs these
services. On Kubernetes the application services run from the manifests, with a migration Job instead of the one-shot
containers, your ingress instead of the TLS proxy, and no Open WebUI ([Kubernetes](kubernetes.md)):

| Service | What it does |
|---|---|
| `kalla-postgres` | PostgreSQL with pgvector, and pgBackRest for the backups: every table and the search index |
| `kalla-api` | The chat API, the knowledge API and `/mcp` |
| `kalla-admin` | The admin UI and its API, with Help and the admin assistant |
| `kalla-worker` | Ingestion: crawls, URL lists, uploads, embedding, publishing and evaluation runs |
| `kalla-parser` | Turns documents into text (Docling, OCR) for the worker |
| `kalla-bootstrap`, `kalla-roles`, `kalla-migrate` | Run once on every start, before the services: secrets and certificates, the vector extension, the schema migrations |
| `kalla-clamav` | The malware scan of uploads (profile `clamav`) |
| `kalla-renderer` | The headless browser for pages built with JavaScript (profile `render`) |
| `kalla-openwebui` | Open WebUI, a chat interface, with its one-shot `kalla-openwebui-setup` (profile `openwebui`) |
| `kalla-proxy` | A TLS proxy in front of the services, with your certificate (profile `proxy`) |
| `kalla-mcp-kommun` | The hosted MCP server with the first tools (profile `mcp`) |
| `kalla-mcp-evenemang` | The hosted MCP server over the municipality's holiday calendar (profile `mcp-evenemang`) |

A **profile** is a group of services a deployment switches on or leaves out
([optional components](optional-components.md), [tools](tools.md)).

- Every model call goes through the gateway with an explicit residency ceiling (on-prem or EU), so the gateway refuses
  any route further out.
- Sign-in is OIDC: Keycloak, Entra ID or AD FS.
- Security events go to the municipality's SIEM under one logger category ([security events](security-events.md)).

## Where the project stands

The pilot is built and released: the latest release is 0.15.1 (2026-12-23), on Fors 0.16.0. The releases
before it brought skills and tools, `/mcp`, the admin assistant and Help, e-mail ingestion and site-profile
learning. Running the pilot against the real gateway, the shared sign-in, the crawl of the pilot's website and its test
questions is ahead. Every release is in the changelog (CHANGELOG.md in the repository, *Changelog* on the website), and
the plan ahead in the roadmap (plans/roadmap.md in the repository).

## Where to go next

- **To install it:** the [quick start with Compose](compose-quick-start.md), then the
  [production setup](production-setup.md) for every option; or [Portainer](portainer.md) or [Kubernetes](kubernetes.md).
  Beside them: [sign-in](keycloak.md), [optional components](optional-components.md) and
  [network and ports](network-and-ports.md).
- **To run it:** the [runbook](runbook.md), [backup and restore](backup-and-restore.md),
  [secrets and certificates](secrets-and-certificates.md) and the [upgrade guide](upgrade-guide.md).
- **To administer or audit it:** [how it fits together](how-it-works.md), then
  [the admin assistant](admin-assistant.md), [tools](tools.md), [costs](costs.md),
  [public-records requests](public-records.md) and [security events](security-events.md).
- **To develop it:** the repository's README.md and its docs/develop/ folder (local development, the CI runner).
