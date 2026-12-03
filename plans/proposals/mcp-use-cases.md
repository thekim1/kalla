# MCP in Källa: use cases

> **Status:** **proposal, not decided** (main session, 2026-12-03, at the user's request). It describes what Källa's
> MCP support as of `v0.13.0` can be used for, use case by use case, with what each one needs before it works. Nothing
> here binds: the designs (tools design, identity design §8, admin design §5.5.2) and `decisions.md` do. Where a use
> case needs something not built, it says so under *Before it works*.
> **Scope:** the two MCP directions: Källa as an MCP **server** (`/mcp`, B-95, with *Access over MCP* from #1190) and
> Källa as an MCP **client** (the tool hub, skills and the agent loop, B-84 to B-107, A-56). The admin assistant's
> tools are not MCP and are out of scope.

## What is built (`v0.13.0`)

### Källa as an MCP server: `/mcp`

- **Tools:** `search_knowledge` (`query`, optional `collections` slugs, `top_k` up to 20, `document_types`,
  `modified_after`) returns ranked passages with citations; `list_collections` lists the knowledge bases the caller may
  search. Read-only, stateless Streamable HTTP; a download link in a citation lasts an hour.
- **Who:** a person signed in at the deployment's identity provider, through an app the platform admin registered as
  an `mcp-client`, with the delegated scope `Mcp.Use`. An unknown client is refused (security event 5009).
- **Which knowledge bases:** none by default. The owning department opens a knowledge base under *Access over MCP* on
  its *Sharing* tab, for a **client** (every user of that app) or a **group** (a user whose token carries that value
  in its `groups` claim, through any registered client). The client's information-class ceiling caps what it reaches;
  an `mcp-client` is at most `internal`.
- **Limits:** 60 tool calls a minute per user (`Mcp:CallsPerMinutePerUser`); every save of the access list is audited
  (`collection.audience`).

### Källa as an MCP client: the tool hub

- **Servers:** hosted MCP servers on the deployment's internal `mcp` network, registered by a platform admin under
  *Tool servers*. The shipped one is `kalla-mcp-kommun` with a **mock** fee calculator (`list_fee_types`,
  `calculate_fee`; results say `sample_data: true`), started with the Compose profile `mcp`. Teams make their own with
  `dotnet new kalla-mcp-server`.
- **Trust:** every tool is approved by two different people (a platform admin and a system owner of the server),
  **read-only only** (`Tools:AllowWrite` stays false), granted per department, pinned by its definition's hash; a tool
  whose definition changes is switched off until it is approved again (drift).
- **Use:** an assistant links tools directly or through a **skill** (instructions, tool links and test questions,
  versioned; the skill gate runs the test questions before a version is served). The agent loop calls them within the
  assistant's limits (tool calls, seconds, cost) and keeps searching the knowledge bases as before.
- **Guarantees on every call:** the policy is checked again, the arguments are validated against the pinned schema,
  rate limits and a circuit breaker apply, results are cut, normalised and wrapped as untrusted, and the audit keeps
  the call's metadata and an HMAC of its arguments, never the arguments or the result.
- **Identity:** Källa calls the server as itself (`kalla-tools`, client credentials). Tools that act as the signed-in
  person are P3 (identity §9).

## Use cases: Källa's knowledge in other tools (`/mcp`)

### U1. A caseworker's desktop AI assistant cites the department's own sources

**Who:** caseworkers at Bygglov who use a desktop AI assistant (Claude Desktop, Microsoft Copilot or a similar
MCP-capable app) for drafting letters and answering colleagues.

**Today:** the assistant answers from its training data or the open web; a caseworker checks every rule by hand in
the municipality's documents, or copies passages in.

**With `/mcp`:** the assistant calls `search_knowledge` against the *Bygglov handläggning* knowledge base and answers
with the municipality's own text and a citation per claim: the page, the heading and a link to the document. The
caseworker stays in the tool they already use; Källa supplies the facts, the other tool's model writes the answer.

**Example:** *"Vad gäller för bygglov för en carport på 30 m² inom detaljplan?"* → the assistant calls
`search_knowledge` with `query` and `collections: ["bygglov-handlaggning"]`, gets five passages from the department's
guidance and the plan provisions, and answers with the three rules that apply and a link to each source.

**Set-up:**
1. A platform admin registers the desktop app as an `mcp-client` under *Apps and keys* with the ceiling `internal`
   and the app's OAuth client id (its token's `azp`).
2. A Bygglov department admin opens *Bygglov handläggning* → *Sharing* → *Access over MCP*, selects *Add client*, picks
   the app and saves.
3. Each caseworker adds Källa's MCP address to the app and signs in once with their municipal account.

**What protects it:** only that app, only that knowledge base, only up to `internal`; the user's own sign-in, so the
audit and the rate limit are per person; nothing is written anywhere.

**Before it works:** to-verify #187, a real MCP client against the deployment's realm (the upgrade guide says not to
register a client before it has run); the DPIA's answer on sending municipal passages to the desktop app's model
provider, which is outside Källa's residency ceiling once the passages leave `/mcp`.

### U2. Group-gated internal knowledge: the staff handbook for HR only

**Who:** HR staff in any department, identified by the group `hr-staff` in the identity provider.

**With `/mcp`:** HR opens *Personalhandbok* to the **group** `hr-staff` instead of to one app. A member of the group
finds it through any registered MCP client; anyone else's `list_collections` does not show it and a search of its
slug finds nothing. Moving a person in or out of the group in Entra ID or Keycloak changes their access at their next
sign-in, without touching Källa.

**Example:** an HR officer asks in their IDE or desktop assistant *"Hur många dagars föräldraledighet med lön gäller
enligt vårt lokala avtal?"*; the answer cites the handbook's section. A colleague outside HR asks the same and gets an
answer that says the handbook was not searchable for them.

**Set-up:** the identity provider sends `groups` in the token (Keycloak: a group mapper; Entra ID: group claims, by
name or id); the HR department admin adds the group under *Access over MCP*.

**What protects it:** the group is checked on every call; with an identity provider that cannot say a user's groups,
the call fails closed (`membership_unavailable`), never open.

**Before it works:** as U1; and an agreed group naming (Entra sends object ids by default, which the department admin
must then type).

### U3. Runbooks in the IDE for DoIT's developers and operators

**Who:** DoIT's developers and operators, who work in VS Code or a terminal agent (Claude Code and similar).

**With `/mcp`:** the runbooks, the platform documentation and the incident notes are a knowledge base opened to the
group `doit-drift`. While debugging, the agent searches it (`document_types: ["page", "text"]`,
`modified_after` to prefer recent notes) and quotes the procedure with its link, instead of guessing from training
data.

**Example:** *"How do we rotate the Postgres backup credentials on the test host?"* → the agent finds the runbook's
section, quotes the four steps and links it; the operator follows the link to read the whole page before acting.

**What protects it:** search only; the agent cannot change a runbook or run anything through Källa.

**Before it works:** as U1; the runbooks ingested as a knowledge base (an upload source or a crawl of the internal
wiki).

### U4. An internal system drafts replies from the support knowledge base

**Who:** the IT service desk's ticket system, through a small integration (an agent or a workflow) registered as an
`mcp-client`.

**With `/mcp`:** for a new ticket the integration calls `search_knowledge` on the support knowledge base with the
ticket's text and attaches the three best passages, with links, as a suggested reply for the agent at the desk. The
person at the desk decides; nothing is sent to the citizen or the colleague automatically.

**Set-up:** the integration is registered as an `mcp-client`; the desk's department opens the support knowledge base
to that **client** (every user of the integration). If the integration runs without a signed-in user, it needs an
app-only path that `/mcp` does not have today (see *Before it works*).

**What protects it:** the client's ceiling, the one knowledge base, and the rate limit.

**Before it works:** `/mcp` serves signed-in people (delegated `Mcp.Use`); an app-only client is the client-key
fallback designed for M1 (identity §8), not built. Until then the integration acts for a signed-in desk agent.

## Use cases: tools in Källa's own assistants (the tool hub)

### U5. Exact fees from the taxa instead of a guessed sum

**Who:** citizens asking the municipality's public chatbot, and the staff who answer the phone.

**Today:** an assistant answers fee questions from the published taxa's text; a model that adds up components or
applies a size band can get the sum wrong, and the answer is only as current as the last crawl of the PDF.

**With the tool hub:** the *Plan och bygg* assistant links `kalla-mcp-kommun`'s `list_fee_types` and `calculate_fee`.
A question about a cost makes the agent loop call `calculate_fee` with the fee type, the quantity and the chosen
options; the answer gives the parts, the sum in whole kronor, the taxa it applied and the date it is valid from,
next to the explanatory text the knowledge base search found.

**Example:** *"Vad kostar bygglov för ett garage på 30 m²?"* → `list_fee_types` (`area: "plan-och-bygg"`) to find the
fee type, then `calculate_fee` (`fee_type`, `quantity: 30`, `options: []`) → "The fee is 12 345 kr according to the
taxa valid from 2026-01-01: …", with the citation of the taxa's page from the knowledge base. (The numbers come from
the tariff file, never from the model.)

**Set-up:** the server runs with the profile `mcp`; a platform admin registers it, discovers its two tools and
approves them, the server's system owner approves them too; the tools are allowed and granted to Plan och bygg's
department; the assistant's *Build* tab links them (or a skill *Answer fee questions* that links them), with the
agent loop's limits; the assistant is published after its test questions.

**What protects it:** read-only, closed-world tools whose results say what they are based on; the call is audited
without its arguments; a changed tool definition switches the tool off until it is approved again.

**Before it works:** the tariffs in `Data/tariffs/` are **sample data** (`sample_data: true` in every result): real
tariffs, owned and kept current by the department, replace them first; to-verify #52 (the status line in a real Open
WebUI) for the chat's look.

### U6. A department's own read-only system behind a tool

**Who:** a department with a system people ask about: a booking system for premises, the queue for preschool places,
the status of a permit application by its case number.

**With the tool hub:** the department's developers (or a supplier) make a server with `dotnet new kalla-mcp-server`:
`/mcp`, an app-only token check for `Tools.Invoke`, the golden `tools/list`, contract tests and a pinned, non-root
image. Each tool is one read-only question: `get_opening_hours(facility)`, `get_queue_position_estimate(area)`,
`get_case_status(case_number)`. Källa's hub reaches it only on the internal `mcp` network, and only the department's
assistants get the grant.

**Example:** an internal assistant for the culture department answers *"Är Väven sal 3 ledig på torsdag kväll?"* by
calling `get_bookings(room, date)` and saying which hours are free, with a link to the booking page; it never books.

**What protects it:** the four-eyes approval with the system owner, the department grant, `ReadOnly` checked by the
template's tests, the hub's validation and limits; a new release of the server is pre-registered by its system owner
and approved before it is served, so an update never reaches an assistant unseen.

**Before it works:** a server per system, hosted on the deployment's `mcp` network (tools design §8); per-user data
(*my* case, *my* booking) waits for per-user tools in P3, so in P2 a tool answers only what is the same for everyone
or takes an identifier the user gives (and must not reveal personal data to someone who only guesses a number).

### U7. A skill as packaged know-how shared between assistants

**Who:** several assistants that answer the same kind of question: fee questions in Plan och bygg's public assistant,
its internal staff assistant and the switchboard's assistant.

**With skills:** one skill, *Answer fee questions*, holds the instructions (ask for the size when it is missing, say
which taxa applies, never round a fee), links `list_fee_types` and `calculate_fee`, and carries test questions in
`evals/evals.json`. Each assistant links the skill; a new skill version runs the skill gate (the test questions on
each linked assistant's model) and is served only when its report is acceptable; *Roll back* returns to the previous
version for every assistant at once.

**What protects it:** the gate's report (retrieval, tool use, restraint, what got worse) before serving; a skill
cannot link a tool the assistant's department is not granted; publish refuses an assistant whose skills together
need more than the token budget.

**Before it works:** as U5 for the tools; a skill editor (`rag-skill-editor`) in the owning department.

## What none of these cases do

- **Write anything.** No tool through `/mcp` or the hub changes data; write tools are refused at approval.
- **Act as the user towards another system.** The hub calls as Källa; per-user tools are P3.
- **Reach the open internet.** Hosted servers are on the internal `mcp` network; a server's own egress is limited to
  its sign-in provider and telemetry.
- **Keep questions or answers.** `/mcp` keeps no transcript; tool calls are audited without arguments or results.

## Before any of this is offered

1. To-verify #187: a real MCP client (Claude) against the deployment's realm through `/mcp`.
2. The data protection officer's answer for passages that leave Källa through `/mcp` into an outside model (U1 to U4).
3. Real data behind any tool that is shown to citizens (U5), owned by the department that publishes it.
4. A decision on which use case to pilot first. Recommended: **U3** (DoIT's runbooks), where the users are the
   platform's own team, the content is internal and the feedback loop is shortest; then **U1** with one department.
