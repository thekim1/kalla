---
title: Models, Models tab
kind: page
route: platform-models?tab=list
policy: admin
topics: [models, gateway]
also: [gateway models, model list, language models, context window, model limits, test models, AI gateway, modell, modeller, språkmodell, språkmodeller, modellista, kontextfönster, AI-gateway, testmodeller, modellen saknas i listan, kan inte ändra modellens gränser, streck i stället för gränser]
since: 0.13.0
generated: false
---

# Models, Models tab

The *Models* tab of the *Models* page lists the models the AI gateway offers the platform, with the limits each model
has, under a small card about the AI gateway itself.

## What it is for

The *Models* tab shows which language models, embedding models and rerank models the platform can use, as the AI gateway
lists them. The platform reads the gateway's model list on its own every few minutes (every five minutes unless the
deployment says otherwise) and keeps a copy of it; the tab shows that copy. The same copy is what the model pickers
everywhere else offer: an assistant's *Language model*, the models of the *Chat*, *Search* and *Evaluation* sections of
*Settings*, the admin assistant's model, and the model of an embedding profile.

The tab is also where a platform administrator gives a model its limits while the AI gateway does not send them: the
longest text the model reads in one call and the longest answer it can write. Assistants that follow the model's limit
use these numbers, so a missing or wrong limit shows up in the length of their answers.

Models are not added, renamed or removed here. They come from the AI gateway, and a change to them is made there by the
team that runs the gateway. The *Embedding* tab beside *Models* holds the embedding profiles and the embedding canary;
[its own page](platform-models-embedding.md) describes it.

## Who sees it

Only the *Platform administrator* role opens the *Models* page and sees *Models* under *Administration* in the side
menu. Each row of the table is one role and what it gets.

| Role | On the Models tab |
|---|---|
| *Platform administrator* | Sees every model and the AI gateway card, and sets a model's limits while the gateway sends none. |
| *Department administrator* | No menu entry; the page's address shows *No access*. |
| *Editor* | No menu entry; the page's address shows *No access*. |
| *Processing editor* | No menu entry; the page's address shows *No access*. |
| *Reviewer* | No menu entry; the page's address shows *No access*. |
| *Skill editor* | No menu entry; the page's address shows *No access*. |
| *Read access* | No menu entry; the page's address shows *No access*. |

*No access* says "Your role does not give access to this page. Contact the platform team if you need it." and offers
*Go to the overview*. The other roles still see the models in the pickers of their own pages, such as an assistant's
*Language model*. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Models* page shows, from the top: its title and description, the *AI gateway* card, the two tabs *Models* and
*Embedding*, and on the *Models* tab the *Show test models* checkbox (only on a test gateway) and the list of models.
Selecting a row opens the model in a side panel. Each part has a section below.

### AI gateway card

The *AI gateway* card at the top of the *Models* page shows what the platform last learned about the AI gateway,
without calling it when the page opens. *Version* is the gateway's version, or *Unknown*. *Features* lists what the
gateway says it supports, or *None*. *Cost and budgets from the AI gateway* says whether the platform can read the
gateway's own cost figures and budgets for the *Costs* page and the cost cards. It reads "Off: …" when the gateway
names no address for them, so the cards show only the platform's own figures; "On: no refusal since the admin service
started."; or "Not read at …" with the time and the reason, and what each reason means is on the operations
page [Costs](../../docs/costs.md). The card is left out when the platform has not yet read anything from the gateway.

### Models and Embedding tabs

The *Models* and *Embedding* tabs, under the *AI gateway* card, split the *Models* page in two. *Models* is the tab
the page opens on and lists the gateway's models. *Embedding* holds the embedding profiles and the embedding canary.
The address names the tab when it is *Embedding* (`?tab=embedding`), so a link or a bookmark opens the right one.

### Show test models

*Show test models*, above the list on the *Models* tab, is a checkbox that appears only when the AI gateway is the test
gateway used in development and testing. Its hint counts the test models, such as "15 of the AI gateway’s models are
the test gateway’s (fake-…).": models whose names start with `fake-` and which make the gateway fail on purpose. The
checkbox is off whenever the page opens, so those rows are hidden; ticking it shows them in the list. It changes only
what the list shows: the model pickers on other pages still offer the test models, and nothing is saved. A production
gateway has no such models, and the checkbox is not shown.

### Name

The *Name* column of the *Models* tab shows the model's name as the AI gateway lists it, such as `fors/chat-eu`. This is
the name an assistant, a settings section or an embedding profile stores when the model is chosen. The list is in the
order of the names. When the gateway stops listing a name, its row goes from the list at the next read, and an assistant
that still uses it is refused at its next publish with
[model_not_listed](../reference/error-codes.md#model_not_listed).

### Type

The *Type* column of the *Models* tab shows *Model* for a single model and *Route* for a name the AI gateway routes to
more than one model, for example one model on the organisation's own servers and a fallback in the EU. A route can be
used wherever a model can. The column does not say whether a row is a language model, an embedding model or a rerank
model: each picker offers only the kind it needs.

### Where it runs

The *Where it runs* column of the *Models* tab lists where the model's calls may be answered: *Own servers* (the
organisation's own servers), *EU* (data centres in the EU) or *Outside the EU*. A route lists every place its models
run, such as "Own servers, EU". The platform's model settings and embedding profiles may use only a model that runs on the organisation's
own servers or in the EU; a model that runs only outside the EU is marked *Not available to this platform’s key* in
their pickers. An assistant's information class sets how far its own calls may go.

### Source

The *Source* column of the *Models* tab says where the row came from: *AI gateway* for a row that comes from the
AI gateway's model list, or *Manual* for a row the platform keeps for a name the gateway does not list. A manual row never
hides the gateway's: as soon as the gateway lists a model of the same name, the next read makes the row the gateway's,
with the gateway's type, places, tool support and prices, and the column shows *AI gateway*. A manual row the gateway
does not list stays as it is. A row from the gateway that the gateway stops listing is removed, while a manual row is
kept. The page
cannot create a manual row.

### Context window and Longest output

*Context window, in tokens* and *Longest output, in tokens*, columns of the *Models* tab, are the model's limits: the
most text the model reads in one call, and the longest answer it can write. A dash means the limit is not known. An
assistant that follows the model's limit asks for the longest output (less the instructions and the question); with no
known context window assistants plan for 16,384 tokens, and with no known longest output the provider's default
applies. The *Chat* section of *Settings* can set a lower ceiling for every assistant's answer.

### Limits from

*Limits from*, the last column of the *Models* tab, says who sets the row's two limits. *AI gateway* means the gateway's
model list sends them: they are kept up to date at each read and cannot be changed on the page. *Manual* means the
gateway sends none yet, so a platform administrator may set them by selecting the row. Once the gateway starts sending a
limit for the model, its values replace the manual ones and the row shows *AI gateway*.

### The model's side panel

Selecting a row of the *Models* tab opens a side panel with the model's name as its title and a *Close* button (×) in
its top corner. For a row whose limits come from the AI gateway, the panel shows *Limits* with the two numbers and the
line "The AI gateway sends this model’s limits, so they cannot be changed here."; there is nothing to save. For a row
with manual limits, the panel holds the form described in the next section.

### Setting a model's limits

The limits form, in the side panel of a row whose *Limits from* is *Manual*, has *Context window, in tokens* and
*Longest output, in tokens*, each with a hint that says where to find the number (the model's documentation) and what an
empty field means. Each takes a whole number from 1 to 10,000,000, and the longest output may not be above the context
window; a value outside that shows the message of [invalid_value](../reference/error-codes.md#invalid_value) under the
field. An empty field clears the limit. *Save* stores both and shows "Saved"; the gateway's next read keeps them. If the
gateway started sending the limits in the meantime, *Save* is refused with "The AI gateway now sends this model’s
limits, so they can no longer be set here. Reload the page to see them."
([platform_rule](../reference/error-codes.md#platform_rule)). *Cancel* closes the panel without saving. Every change is
in the audit log.

## What you can do here

The tasks below are done on the *Models* tab and need the *Platform administrator* role.

### Set the limits of a model the gateway sends none for

Setting a model's limits on the *Models* tab helps assistants that use the model's limit plan the length of their
answers.

1. Open *Models* under *Administration* in the side menu. The page opens on the *Models* tab.
2. Find the model's row. If its *Limits from* is *AI gateway*, the limits cannot be set here; stop.
3. Select the row. The side panel opens with *Context window, in tokens* and *Longest output, in tokens*.
4. Type the two numbers from the model's documentation, or leave one empty when it is not known.
5. Select *Save*. The panel closes, the notice "Saved" shows, and the row shows the new numbers.

### See the test gateway's models

Seeing the test models on the *Models* tab is useful only in a development or test installation.

1. Open *Models* under *Administration*. The list shows the real models only.
2. Tick *Show test models*. The rows whose names start with `fake-` appear in the list.
3. Untick it, or reload the page, to hide them again.

## When something looks wrong

The questions below are the ones people ask about the *Models* tab.

### Why is a model missing from the list?

A model is missing from the *Models* tab when the AI gateway does not list it for the platform, or when the model is
not of a kind the platform keeps: only language, embedding and rerank models are listed, and only those for which the
gateway names where they run. A model just added to the gateway appears after the platform's next read, within a few
minutes; the page has no button to read the list sooner. On a test installation, tick *Show test models* before looking
for a `fake-` model. If a model stays missing, ask the team that runs the AI gateway whether the platform's key may use
it.

### Why can I not change a model's limits?

A model's limits cannot be changed on the *Models* tab when its *Limits from* column shows *AI gateway*: the gateway's
model list sends them, and they are updated at every read. Selecting such a row shows the numbers and the line "The AI
gateway sends this model’s limits, so they cannot be changed here." A wrong value there is fixed in the AI gateway, by
the team that runs it.

### Why does a model show a dash for its limits?

A dash in *Context window, in tokens* or *Longest output, in tokens* on the *Models* tab means the limit is not known:
the AI gateway sends none and no platform administrator has set one. Assistants then plan for 16,384 tokens of context
and leave the answer length to the provider. Set the limits from the model's documentation as in the task above.

## Related

- [Models, Embedding tab](platform-models-embedding.md): embedding profiles and the embedding canary.
- [Settings](platform-settings.md): the model settings of *Chat*, *Search*, *Evaluation* and the admin assistant.
- [Assistant, Build tab](assistant-build.md): an assistant's *Language model* and answer length.
- [Error codes and messages](../reference/error-codes.md).
- [Roles and policies](../reference/roles-and-policies.md).
- [Costs, the operations page](../../docs/costs.md): the read-back of cost and budgets from the AI gateway.
