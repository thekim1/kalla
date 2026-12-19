---
title: Glossary
kind: reference
policy: read
topics: [glossary]
also: [terms, words, ordlista, begrepp, vad betyder, ord, termer]
since: 0.13.0
generated: true
sources: [src/admin-ui/src/utils/labels.ts]
---

# Glossary

The admin UI's words for roles, information classes, residencies, source types, sharing levels, run states and pages, with the codes the API and the logs use.

## Roles

A role is what a person may do in the admin UI, given at sign-in. Each row is one role, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs |
|---|---|
| *Platform administrator* | `rag-platform-admin` |
| *Department administrator* | `rag-department-admin` |
| *Processing editor* | `rag-pipeline-editor` |
| *Reviewer* | `rag-reviewer` |
| *Skill editor* | `rag-skill-editor` |
| *Editor* | `rag-editor` |
| *Read access* | `rag-viewer` |

## Information classes

An information class says who may read a knowledge base's content and which apps and models may handle it. Each row is one information class, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs | Meaning |
|---|---|---|
| *Public* | `public` | Anyone may read it, also people outside the organisation. For example pages on a public website. |
| *Internal* | `internal` | Only people in the organisation may read it. |
| *Sensitive* | `sensitive` | Only those who need it for their work may read it. Needs extra protection. |

## Where models run

A residency says where an AI model runs; an information class allows models up to a residency. Each row is one residency, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs |
|---|---|
| *Own servers* | `OnPrem` |
| *EU* | `Eu` |
| *Outside the EU* | `External` |

## Source types

A source type says where a knowledge base's documents come from. Each row is one source type, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs |
|---|---|
| *Address list* | `url-list` |
| *Website* | `crawl` |
| *Files* | `upload` |
| *SharePoint* | `sharepoint` |

## Sharing levels

A sharing level says which departments may use a knowledge base. Each row is one sharing level, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs |
|---|---|
| *Only our department* | `department` |
| *Selected departments* | `selected` |
| *Whole organisation* | `municipality` |

## Run states

A run state says how a fetch or reprocessing of a source went. Each row is one run state, in the admin UI's words and as the API and the logs write it.

| The admin UI says | In the API and logs |
|---|---|
| *Running* | `running` |
| *Done* | `succeeded` |
| *Done with remarks* | `degraded` |
| *Failed* | `failed` |
| *Waiting for a deletion decision* | `awaiting-deletion-confirmation` |
| *Cancelled* | `cancelled` |

## Pages

The admin UI's pages are in its side menu. Each row is one page, by the name the menu gives it.

| Page | What it is for |
|---|---|
| *Home* | Your access and what needs doing |
| *Map* | Which knowledge bases feed which assistants and channels, and who is responsible |
| *Organisation* | Departments and teams from the AI gateway |
| *Knowledge bases* | The content the assistants search |
| *Apps and keys* | The apps that use the platform, their keys and the assistants they offer |
| *Models* | The AI gateway’s models, their limits and the embedding profiles |
| *Health* | Each part of the platform, whether it works and which version it runs |
| *Settings* | How the platform answers, fetches and keeps content |
| *Assistants* | The assistants that answer in the apps that use the platform |
| *Skills* | Know-how and tools that assistants use, versioned and served |
| *Tool servers* | MCP servers, their tools, approvals and the departments they are granted to |
| *Audit log* | Who changed what, and when |
| *Feedback* | Thumbs up and down on the answers of your assistants |
| *Costs* | What assistants and knowledge bases cost, per department and step |
| *Help* | The handbook: what each page is for, what is on it and what to do when something looks wrong |
