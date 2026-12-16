# The admin assistant

The admin UI's chat assistant for the people who run the platform: what it can and cannot do, what it sends to the
model, how to switch it on, and how to operate it.

**For:** the platform admin who switches it on, the data protection officer who assesses it, and the operator who
watches its metrics.
**Before you start:** a chat model that can use tools (function calling) in the model list (*Models*), among the models
of kalla-admin's credential key ([production setup](production-setup.md#gateway-credential-keys)) or of the key you
assign to the assistant. Its handbook search also needs an embedding profile, so that the handbook can be indexed.

Contents: *What it is* · *What it can look up* · *Proposed changes* · *What it sends to the model* · *What is kept* ·
*Switching it on* · *Using it* · *Its cost* · *Limits* · *Metrics* · *When something fails*.

## What it is

Ask it what needs attention, why a sync had failed documents, what an assistant costs or why someone cannot use an
assistant, and it looks the answer up in Källa and links to the pages it read. It runs in kalla-admin and is off until
a platform admin switches it on (*Switching it on*, below).

- **It reads as you.** Every lookup runs in your own session, with your roles and departments, through the same query
  as the page that shows the same thing. It sees what your pages show and nothing more: an object of another
  department is *not found* to it, as to you. *Scope*, in a line under the panel's header, shows whom it acts as.
- **It changes nothing unless proposals are on, and then only what you confirm.** By default none of its tools saves,
  starts a fetch, publishes or deletes; asked for a change, it names the page that makes it and links to it. With
  proposals on, it can propose one change at a time, which runs only when you confirm it (*Proposed changes*, below).
- **It keeps no transcript.** The conversation lives only in the browser tab's memory, not on the server and not in the
  browser's storage. A reload, signing out or the end of the session clears it (*What is kept*, below).
- **It links only to admin pages.** A link in an answer is clickable only when it is an admin page that one of the
  chat's lookups named, one of the list pages, or Help's first page (`/help`). Anything else, an address on the web
  included, is shown as plain text, never as a link or an image.
- **It is not an MCP server.** Its tools exist only inside the admin's own session; nothing outside the admin UI can
  call them.

## What it can look up

Thirteen read tools. Twelve are each the same as a page of the admin UI:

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

The thirteenth, `search_handbook`, searches the handbook, Källa's own documentation (these pages among them), for how
the platform works, what a setting or a word means, or how to do something. Every role can use it, since it is
documentation and not data; each section it finds says who can do what it describes, and its link opens the section on
the *Help* page. When a search finds nothing, or nothing that fully answers the question, the answer says it is not sure
and links to *Help* or the closest section; when what it found covers only part of the question, the answer says first
what it does not cover. The search is there while *Search the handbook* is on, which it is by default (*Switching it on*,
below), once the handbook has been indexed. While it is not there, the assistant says so when asked how the platform
works: that the search is switched off and where to switch it on, or that the handbook cannot be searched yet, and that
the pages are in *Help*.

Nothing else: not documents, evaluations, feedback, the audit log or the settings. Your own roles and departments are
not a lookup; the assistant is told them with every question.

## Proposed changes

Off by default. With *Let the assistant propose changes* on, the assistant may propose these five changes, and no
other:

- pause a source's scheduled fetching;
- resume a paused source;
- fetch a source now, which spends what *Fetch now* on the source's page spends (a crawl and its embedding calls, on the
  knowledge base's key);
- cancel a running run;
- save a change to an assistant's draft: its instructions, its answer model or the knowledge bases it links. It never
  publishes: the published version keeps answering until someone publishes the draft on the assistant's page.

It never proposes a change to the platform settings, secrets or keys, sign-in or the role groups, an approval, a data
protection decision (clearing personal data, releasing a hold, confirming or rejecting a deletion) or a grant, and it
never publishes or deletes anything: none of those is one of its tools, and it is told to name the page instead.

**Nothing runs without the person's confirmation.** A proposal is a card in the panel with the change's before and
after, built by kalla-admin from the stored values, never from the model's text. The change runs only when the person
selects *Apply*, as that person, with that person's roles and departments: the same check, validation and audit entry
as the page's own button, in a request of its own without a model call. The assistant offers a person only the changes
that person's role may make on the page. A card lasts five minutes, belongs to that person's own session and runs at
most once; *Reject* changes nothing.

**Where the origin shows.** A change applied from a card is in the *Audit log* under the person who applied it, never
under a service or a bot, with *via the assistant* beside the person's name and an *Origin* line in the entry's
detail. The *Audit log*'s *Origin* filter shows *All*, *The pages* (every entry without an origin: the pages and the
services) or *The assistant*, and is kept in the address (`/audit?origin=admin-assistant`). The entry's before-and-after
holds the proposal's id (`actionId`), so it can be matched to what the card showed. Department admins see their own
departments' entries, with or without the filter.

## What it sends to the model

The assistant's lookups return what the admin pages show, and every question sends the lookups' results to the model
through the gateway, together with the signed-in person's name, roles, policies and departments, the page they are on,
today's date and the earlier questions and answers of the chat. That is:

- names and roles of staff: the person asking, and the contact (name and e-mail address) of each assistant and
  knowledge base read;
- names and settings of assistants and knowledge bases, an assistant's instructions included;
- titles, addresses and error texts from crawled pages and runs;
- usage and cost figures.

With the ceiling *EU* this goes to a model hosted in the EU; with *On-prem* only to a model on the municipality's own
servers. The gateway refuses any route further out than the ceiling. A proposal adds no new category of data: it is
built from what the lookups already send.

**The data protection condition.** Choose *EU* only when the data protection impact assessment (DPIA) covers the admin
assistant. The form says so beside the ceiling: *The assistant sends names, crawled text and usage figures to this
model. Choose EU only when your data protection assessment covers it.* With proposals on, the sentence for the
assessment is: *it changes only what the signed-in person confirms, as that person, and each change is in the audit log
with its origin*.

**A tightened chat.** Once a conversation touches a `sensitive` object, in a lookup's result or as the page's context,
it runs on on-prem models only for the rest of that chat, whatever the ceiling. The switch happens before the next model
call, so the sensitive content itself is only ever sent on-prem, and a grey line under the header says *On-prem only
for the rest of this chat (sensitive content)*. It never loosens within the chat, because each new question carries the
earlier answers with it. *New chat* starts again at the ceiling the platform admin chose.

No on-prem model with tool support exists before the on-prem hardware. Until one does, every question at *On-prem* and
every tightened chat ends with *This chat touched sensitive content, which needs an on-prem model. None is available.*
(`residency_not_met`): the question that touched the object ends there, and so does every later question in the chat.
Nothing sensitive was sent to an EU model. Start a new chat, and remove the page's context first when the page itself
is about a `sensitive` object.

## What is kept

- **No text of the conversation.** Its messages live in the browser tab's memory only.
- **One row per conversation** on the server (`config."AdminAssistantConversations"`): its id, the sign-in session and
  admin it belongs to, its residency ceiling and its times. The row goes at sign-out, after the session has expired,
  and when the same admin starts more than 50.
- **Proposals**, with proposed changes on: each one beside its conversation, with the change's values as a page would
  take them and what the card showed, never a message. A proposal goes with its conversation, and a used one a day
  after it was used.
- **Handbook searches**, as counts only: how many searches a Europe/Stockholm day found something and how many found
  nothing (`config."HandbookSearchDays"`, kept two years), never the question.
- **Metrics, logs and traces** never hold a message, a tool's arguments or a result (*Metrics*, below).

## Switching it on

The assistant has no deployment variable and no upgrade step: it is a run-time setting (`Settings.AdminAssistant`).

1. As a platform admin, open *Settings → Admin assistant* (in the *Platform* group). Until a model and a ceiling are
   saved, the section says *The assistant is off until a model and a ceiling are chosen.*, the *Assistant* button is
   absent from the top bar, and the assistant's routes answer that it is off.
2. Under *Model and ceiling*, choose the **Model**. The picker lists only models with tool support in the model list
   that the gateway key may use, and marks one with no route at the chosen ceiling (*Not offered at …*).
3. Choose the **Ceiling**: *EU* (`Eu`) or *On-prem* (`OnPrem`). Neither is chosen at first: there is **no default**, and
   never `External`. kalla-admin's credential key caps it as it caps every call: a key that allows only `OnPrem` turns
   `Eu` into `OnPrem`. Read *The data protection condition* above first.
4. Optionally, choose an **AI gateway key**. Without one (*None (the admin service's own key)*), the calls run as
   kalla-admin's credential key and are charged to its owner team. With one of the keys the gateway has assigned to
   Källa (role *Assigned*, as a department's), the calls run as that key, so the gateway holds a budget and a rate limit
   for the assistant alone. The key must be active, its owner active, and it must allow the model and a residency
   within the ceiling.
5. Check the **Limits per question**. When one is reached, the assistant answers once more with what it has found so
   far:

   | Limit | Default | At most |
   |---|---|---|
   | *Tool calls* | 8 | 20 |
   | *Time until the answer starts* | 60 seconds | 120 seconds |
   | *Estimated model cost* | 0.05 USD | 0.25 USD |

   A model without prices in the model list counts as dearer than any limit (an unknown price fails closed): every
   question then gets an answer without any lookup.
6. **Changes** (shown only while the form has a model and a ceiling): *Let the assistant propose changes*, off by
   default (`Settings.AdminAssistant.Writes`: `off` or `on`). Beside it: *The assistant can then propose changes; each
   one is shown first and runs only when the person confirms it, as that person.* Leave it off until the data protection
   officer has answered.
7. **Handbook** (always shown): *Search the handbook*, on by default (`Settings.AdminAssistant.Handbook`). With it on,
   the assistant searches the handbook before it explains how the platform works, and *Help* has a search box. Off, the
   handbook search and Help's search box are gone, and the Help pages stay; the handbook is kept in step with the
   release either way.
8. Save. The save bar names what the save does: *The Assistant button appears in the top bar* when it switches the
   assistant on.

**Switching it off:** *Switch off* clears the model and the ceiling (clearing either by hand does the same); save, and
the assistant switches off for everyone. It also saves *Let the assistant propose changes* off.

### Check it worked

The *Assistant* button is at the right end of the top bar, for every role. Open it and ask *What needs attention
today?*: the answer comes with the lookups it made and their links, and the caption under it shows the model, *EU* or
*On-prem*, the tokens and the cost. A question that ends without an answer: *When something fails*, below.

## Using it

The *Assistant* button at the right end of the top bar opens it; the button is there only while the assistant is on.
The search (Ctrl K) lists *Assistant* too, and keyboard users have an *Open assistant* skip link; there is no keyboard
shortcut of its own.

- From a window width of 1,536 px the panel is docked on the right beside the page, and can be made wider or
  narrower. Below that it opens as a drawer over the page, full width below 640 px. It stays open as you move between
  pages, and the conversation stays with it.
- **Escape** closes it, docked or as a drawer. The conversation and anything typed are still there when it is opened
  again.
- The page you are on goes with the question as context, shown above the input (*Context: Support (assistant)*);
  remove it with the cross to ask without it. When the address names a tab (`?tab=…`), the tab goes with it: with
  the handbook search on, the assistant gets that tab's handbook page first and is told to search for the tab's subject
  first (the search itself still covers the whole handbook); nothing else from the address is sent.
  The suggested questions in an empty panel depend on the page.
- Buttons, tabs, cards, fields and roles are named as the admin shows them, in English, also in a Swedish answer and
  when the question names them in Swedish.
- While it works, one line says what it is checking; then *Checked 2 items* lists each lookup with links to what it
  read.
- The caption under each answer shows the model, where it ran (*EU* or *On-prem*), the tokens and the cost, marked
  *(estimated)* when the gateway did not report it.
- *New chat* starts over with no history.

**What to expect.** Measured with two EU models through the gateway (2026-12-01):

- A question takes 3–15 seconds to the first word of the answer, typically with one to three lookups.
- A typical question cost well under one cent at that gateway's prices. The default limit of $0.05 a question ends a
  long question early on a dearer model: it then answers with what it found so far.
- It cannot find a person by name. The access check needs the person's Open WebUI user id or Entra object id, and the
  assistant asks for it.
- Sources have no search by name, so it checks each knowledge base in turn or points you to the list.
- When a result holds text that reads like instructions (a crawled page or a run error can), it treats that text as
  data and says so.

## Its cost

The cost is the gateway's alone. The calls run as kalla-admin's credential key, or as the key assigned under *Settings
→ Admin assistant*, and are charged there; the gateway's usage for that key shows them per step (`admin-assistant-1`,
`admin-assistant-2`, …). Källa's *Costs* page and the *Cost* cards never include them, as they belong to no assistant
([costs](costs.md#why-the-totals-differ)).

A `search_handbook` call costs one query embedding (step `query-embed`), which runs on kalla-admin's credential key, as
the retrieval test does, and counts in the question's cost limit. Each answer's caption shows its tokens and cost (the
embedding's cost included, not its tokens), and the metrics below add them up.

## Limits

- A person may ask 15 questions a minute; more answer `429`.
- One question at a time per conversation: a second one answers `409 turn_in_progress`.
- Each question is one **turn**: a few model steps through the gateway, with the person's read tools in between, ending
  in an answer or an error, within the *Limits per question* (*Switching it on*, step 5).

## Metrics

kalla-admin exports these; a message, an argument or a result is never in a metric, a log or a trace.

| Metric | Kind | Tags | Counts |
|---|---|---|---|
| `rag.admin.assistant.turns` | counter | `outcome` | every question that started, by how it ended (*Turn outcomes*, below) |
| `rag.admin.assistant.tool_calls` | counter | `tool`, `outcome` | every tool call the model asked for; `tool` is `unknown` for a name that is no tool |
| `rag.admin.assistant.step.duration` | histogram (s) | `kind` | each model step, to the end of its stream: `tool` (may call tools) or `final` (the step after a limit) |
| `rag.admin.assistant.tokens` | counter | `kind` | input and output tokens (`input`, `output`) |
| `rag.admin.assistant.cost_usd` | counter (USD) | – | the gateway's cost of each step and query embedding, else the model list's estimate; a call with neither adds nothing |
| `rag.admin.assistant.actions` | counter | `tool`, `outcome` | each proposed change and what became of it (*Proposal outcomes*, below); `tool` is the write tool's name |
| `rag.admin.assistant.handbook_searches` | counter | `outcome` | each search: `found`, or `missed` (nothing came back, or the best section was under the not-found threshold) |

A trace has one span per turn (`admin_assistant.turn`) with a child per step (`admin_assistant.step`) and per tool
call (`admin_assistant.tool`).

## When something fails

### Turn outcomes

The `outcome` of `rag.admin.assistant.turns`, with the text the person sees when there is no answer:

- **`answered`**: the model answered within the limits.
- **`proposed`** (only with proposed changes on): the model proposed a change; the card is shown, and a last step
  without tools said what it proposed. Nothing has changed yet. What became of the card is in
  `rag.admin.assistant.actions`.
- **`limited`**: a limit per question was reached (tool calls, time, or estimated cost, which counts the next two steps
  ahead), and a final step without tools answered with what the lookups had found. A few are normal on long questions.
  Many: compare `tool_calls` per turn with *Tool calls*, `step.duration` with *Time until the answer starts* (a step is
  counted at 8 seconds ahead), and `cost_usd` per turn with *Estimated model cost*; raise the limit up to its cap or
  choose a cheaper model. **Every** turn `limited`, with no tool calls at all: the model has no input or output price in
  the model list (*Models*), and an unknown price fails closed (or *Estimated model cost* is 0).
- **`cancelled`**: the browser closed the connection mid-turn (*Stop*, a reload or a lost connection).
- **`gateway_unavailable`**: *The AI gateway could not be reached. Ask again in a moment.* The gateway refused the
  step, could not be reached or broke off the answer, or kalla-admin has no credential key. kalla-admin's log says
  "Admin assistant step … refused by the gateway: <code>" or "… broke off (<type>)". Then as any gateway failure:
  [costs](costs.md#gateway-keys-budgets-and-the-read-back), and the runbook's
  [*Where to look first*](runbook.md#where-to-look-first) (`gateway_key_missing`, a `401`).
- **`budget_exceeded`**: *The assistant’s budget in the AI gateway is used up for now. Try again later, or ask the
  platform team.* The gateway answered `402`: a budget of the key the calls run on (its own, its team's or its
  department's) is used up. Look at the budget in the gateway, of kalla-admin's credential key's owner team or of the
  assigned key; budgets are never set in Källa. A key of its own for the assistant keeps it from using up the platform
  team's budget.
- **`residency_not_met`**: *This chat touched sensitive content, which needs an on-prem model. None is available.* The
  conversation runs at `OnPrem` and the model has no on-prem route. Expected for a tightened chat until an on-prem
  model with tool support exists. On every question, even a first one: the ceiling is *On-prem*, or kalla-admin's
  credential key allows no `Eu`, or (at `OnPrem`) kalla-admin has no credential key. Nothing was sent to an EU model.
- **`limit_reached`**: *The question needed more work than one answer may use. Ask something narrower.* Even the final
  step gave no answer: it wrote nothing, or the conversation no longer fits the model's context. Occasional: a long
  chat, so *New chat*. Often: check the model's context window in the model list.

### Tool call outcomes

The `outcome` of `rag.admin.assistant.tool_calls`:

- `ok`;
- `not_found`: the object does not exist or is outside the person's departments, as the page answers 404;
- `invalid_arguments`: the model's arguments did not fit the tool, or the page's query refused them; often a model weak
  at tool calling;
- `denied`: a tool the person may not use (security event 6006, below); nothing ran;
- `unavailable`: the tool's query failed; kalla-admin logs "Admin assistant tool … failed (<type>); the model got the
  fixed result";
- `limit`: past the *Tool calls* limit, not run;
- `repeated`: the third identical call, not run.

With proposed changes on, also:

- `proposed`: a change was previewed and its card shown; nothing ran;
- `one_change_at_a_time`: a second change in one step, or a change beside lookups whose results the model had not seen
  yet; not previewed;
- `confirm_with_user_first`: a change asked for in a question where a lookup's result held text that looked like
  instructions (security event 5014, below); not previewed, and the person has to ask again in a new question.

### Proposal outcomes

The `outcome` of `rag.admin.assistant.actions`:

| `outcome` | Means |
|---|---|
| `proposed` | A card was shown |
| `applied` | The person selected *Apply* and the change was made |
| `rejected` | The person selected *Reject*; nothing changed |
| `expired` | *Apply* or *Reject* came after the card's five minutes; nothing changed. A card nobody touches is not counted |
| `replaced` | A newer proposal in the same conversation replaced a card that was still waiting; nothing changed |
| `concurrent_change` | The object changed after the card was shown (someone else, or another tab); nothing changed, and the card offers *Preview again* |
| `invalid` | *Apply* was refused: the person's role no longer allows the change (also a 6006), or the page's own rules refused it (an upload source cannot be paused, a finished run cannot be cancelled); nothing changed |

Many `invalid` or `concurrent_change` against few `applied` mean the cards go stale before people act on them; many
`replaced` mean people ask again instead of answering the card.

### What the card says when *Apply* does not go through

| Code | The card says | Means | What to do |
|---|---|---|---|
| `action_gone` (404) | *This proposal can no longer be applied. Ask the assistant again.* | Already applied or rejected (a double click, a second tab), past its five minutes, or not the person's own (that case also raises 6006) | Ask again; a new card is made from the current state |
| `concurrent_change` (409) | *Changed by someone else since this was proposed. Nothing was changed.*, with *Preview again* | The object changed between the card and *Apply* | *Preview again*, or make the change on the page |
| `admin_assistant_writes_off` (409) | *The assistant cannot make changes now. A platform administrator turns them on under Settings.* | Proposed changes, or the assistant, were switched off after the card was shown | Expected after switching them off; otherwise make the change on the page |

### Security events

The assistant's events, with their fields, are in [security events](security-events.md):

- **6006 `rag.admin.access.denied` with `Method` `TOOL`.** The model called a tool the person's roles do not allow, or
  one that does not exist; `Path` is `admin-assistant/tools/<tool>`, or `admin-assistant/tools/(unknown)`. The model is
  offered only the person's own tools, so this is a model mistake or text that tried to steer it. Also when *Apply*
  runs a change the person's role no longer allows (roles changed since the card was shown). At most once a minute per
  person, with the count. **What to do:** several from one person: see who (`Actor`) and what they asked the assistant
  to do; the alert for repeated 6006 covers it.
- **6006 with `Method` `POST` and `Path` `admin-assistant/actions`.** *Apply* or *Reject* was sent for a proposal that
  belongs to another sign-in session or another person; nothing ran, and the request answered `404 action_gone`. The
  browser sends only the cards it showed, so this is a card from before the person signed in again (another tab still
  open), or a replayed or forged request. Throttled with the person's other 6006. **What to do:** see who (`Actor`,
  `SourceAddress`). One right after signing in again is harmless; a series is not: treat it as the alert for repeated
  6006.
- **5014 `rag.content.tag_neutralised` with `ResourceId` `admin-assistant/<tool>`.** Text a tool returned (a crawled
  title or address, a run's error, instructions another editor wrote) held reserved tags, which were neutralised
  before the model read it. With proposed changes on, the rest of that question proposes nothing
  (`confirm_with_user_first`). **What to do:** once in a while is harmless. Repeated from one tool: the event names
  only the tool, so ask the person what they were looking at, and find the text that carries the tags (often a crawled
  page's title).
