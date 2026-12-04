# 03. The admin tools

The tools of the admin assistant, by phase. Policies are those of
[`contracts/admin/v1/permissions.json`](../../../../contracts/admin/v1/permissions.json) (admin design §3.4). **Each tool
takes the policy of the REST route it mirrors**; the policy columns below are the first draft's reading of the routes
and are checked against the code when the items are written ([`02`](02-backend-mcp-architecture.md) §2).

## 1. Conventions

- **Names:** `<verb>_<resource>` in snake case (`list_assistants`, `get_run`).
- **Arguments:** an object is named by `id` or by `slug` where the slug is unique. List tools take `q`, `department`,
  `limit` (20 by default, 50 at most) and `offset`.
- **Results:** compact JSON. Every object carries `{ id, slug, name, route }`; `route` is the admin UI's path.
- **Scope:** every tool reads through `admin.Departments()`. An id outside the user's scope is `not_found`.
- **Secrets never appear** in a result: no key secret, no client secret, no token.

## 2. Phase 1: eleven read tools

Picked to answer the questions an admin asks most: what needs attention, why did a sync fail, what is this assistant
built from, what does it miss, what does it cost, why can't this person use it.

| Tool | Policy | What it returns |
|---|---|---|
| `get_overview` | `Read` | Home's summary: the *Needs attention* items, deployment notices, the number of active assistants |
| `list_assistants` | `Read` | Assistants in scope: name, slug, department, classification, state, model, linked knowledge bases, last used |
| `get_assistant` | `Read` | One assistant: the published and the draft version, linked knowledge bases and topics, skills, audiences, limits |
| `list_collections` | `Read` | Knowledge bases in scope, and shared ones with the metadata a sharing department may see (admin §3.2) |
| `get_collection` | `Read` | One knowledge base: document counts, publish state, sharing, embedding profile, topics |
| `list_sources` | `Read` | A knowledge base's sources: kind, schedule, paused, the last run's status |
| `list_runs` | `Read` | Ingestion runs of a source or a knowledge base |
| `get_run` | `Read` | One run: fetched, parsed and failed documents, error reasons, timings |
| `get_content_gaps` | `Read` | An assistant's content-gap report: the turns without an answer and their nearest documents |
| `get_cost_report` | `Manage` | Cost and usage per department, assistant or knowledge base, per outcome and step |
| `explain_access` | `Manage` | Why an assistant is or isn't available to a client and a user or group |

The user's own roles, policies and departments are not a tool: they go into the system frame of every turn, so the
assistant can say what the user may do without a call.

## 3. Later reads

Added when phase 1 is in use, in the order the questions come up. None needs a decision.

| Tool | Policy | Note |
|---|---|---|
| `diff_assistant_versions` | `Read` | Draft against published, or any two versions |
| `list_documents` | `Read` | Document metadata: title, URL, state, topics, personal-data flag, hold |
| `get_downvoted_documents` | `Read` | The most downvoted cited documents of a knowledge base |
| `get_evaluation_report` | `Read` | Retrieval evaluation and the nightly answer run's trends |
| `get_feedback_summary` | `Feedback` | Counts and trends; no comment text |
| `list_departments`, `list_gateway_models`, `list_clients` | `Read` | Organisation and gateway metadata; no secrets |
| `list_skills`, `get_skill`, `list_tool_servers` | as their routes | After B-97 and B-98 |
| `get_topic_suggestions`, `preview_topic_rules` | `Read` | The topics editor's two reads |
| `list_audit_log` | `Manage` | Raises 6007, as `GET /api/audit` |
| `list_site_profiles` | `Admin` | After B-101 |
| `test_assistant` | `EditOrEditSkills` | **Spends model budget.** Its cost counts against the turn's cost limit, and the assistant asks before running it more than once in a turn. |
| `test_retrieval` | `Edit` | **Spends an embedding call.** As above. |

## 4. Writes (phases 2 and 3; need a decision, [`02`](02-backend-mcp-architecture.md) §6)

Every write is previewed and runs only on the user's confirmation. `W` = write, `D` = delete with the typed name.

**Phase 2**, the assistant's draft and the source's day-to-day actions: pages where a mistake is a draft or a paused
schedule, not lost content.

| Tool | Policy | Tier | The preview shows |
|---|---|---|---|
| `update_assistant_draft` | `Edit` | W | Before and after per field, and every `ConfigRules` finding |
| `publish_assistant_draft` | `Edit` | W | The diff against the published version, affected clients, the publish checks |
| `create_assistant`, `copy_assistant` | `Edit` | W | Name, slug, department, classification, template or source |
| `manage_assistant_test_questions` | `Edit` | W | The question diff |
| `run_assistant_tests` | `Edit` | W | The number of questions and the estimated cost |
| `pause_source`, `resume_source` | `Edit` | W | The source and its schedule |
| `trigger_source_sync` | `Edit` | W | The source, its last run, the scope |
| `cancel_run` | `Edit` | W | The run and its progress |

**Phase 3**, after phase 2 has been used:

| Tool | Policy | Tier | The preview shows |
|---|---|---|---|
| `create_collection`, `update_collection` | `Edit` | W | The fields and the rule findings |
| `create_source`, `update_source` | `Edit` | W | The diff, and the scope and address checks of the source's impact route |
| `update_topic_rules` | `EditPipelines` | W | Matched documents per topic, the re-chunk count and its cost |
| `update_collection_sharing` | `Manage` | W | Departments added and removed; assistants that block a narrowing (V35) |
| `restore_assistant_version`, `archive_assistant`, `unarchive_assistant` | `Edit` | W | The version diff; recent use and affected apps |
| `update_assistant_audiences` | `Manage` | W | Clients added and removed, the resulting ceiling |
| `create_skill`, `update_skill_draft`, `publish_skill`, `serve_skill`, `rollback_skill`, `share_skill` | `EditSkills` | W | The diff, the validation, the linking assistants |
| `run_collection_evaluation` | `Edit` | W | The number of questions and the estimated cost |
| `delete_assistant`, `delete_source`, `delete_collection` | `Manage` | D | What the delete dialog shows today; the name is typed |

## 5. In the UI only

These are never tools. Asked for one, the assistant says so and links to the page.

1. **Setup and sign-in settings** (`SetupEndpoints`, `SignInSettings`, `OpenWebUiSignInSettings`): Decisions "Setup
   wizard".
2. **Secrets:** creating, rotating or revealing a key, and Data Protection keys. A secret must not enter a prompt or a
   transcript.
3. **Who holds which role** (`Settings.Identity.RoleGroups`).
4. **Platform settings** (`Settings.*`, prompt texts, retention). They include the assistant's own model, ceiling and
   limits; a model must not be able to propose its own configuration.
5. **Tool approvals and grants** (`approve_tool_definition`, grants): the four-eyes approval is two people reading a
   definition, not one person confirming a summary of it.
6. **Compliance decisions on content:** clearing a personal-data flag, confirming or releasing a deletion hold.
7. **Publishing a knowledge base** and confirming a publication plan: the plan's table is the review.
8. **Moving an assistant or a knowledge base to another department.**
9. **Site-profile proposals** (approve, reject) and the organisation sync.
10. **Conversation review and feedback comments** (`Review`, `FeedbackComments`): an audited reason and personal data
    (admin §8).
11. **File upload:** bytes don't go through a tool call; the assistant links to the knowledge base's *Content* page.
