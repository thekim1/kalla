---
title: Assistant, Build tab
kind: page
route: assistant?tab=build
policy: read
topics: [assistants, publishing]
also: [assistant draft, instructions, system prompt, prompt, publish, general knowledge, tools, add tool, agent loop, tool call limits, assistent, utkast, instruktioner, systemprompt, kunskapsbas, kunskapsbaser, publicera, allmän kunskap, språkmodell, arkivera, ta bort assistent, verktyg, lägg till verktyg, agentloop, gränser för verktygsanrop, publicera är gråmarkerad, går inte att publicera, ingen publiceringsknapp, åtgärda innan publicering, äldre version, någon annan har ändrat]
since: 0.13.0
generated: false
---

# Assistant, Build tab

The *Build* tab of an assistant's page holds the assistant's draft, the test panel beside it, and the page header's
actions: *Publish draft* and the ⋯ menu.

## What it is for

The *Build* tab is where an assistant is made: its instructions, the knowledge bases it answers from, how much it may
use general knowledge, and its language model and answer settings. These make up the assistant's draft. Saving the draft
changes nothing for the people who use the assistant: the apps go on using the published version until someone publishes
the draft with *Publish draft*, and every publish becomes a new version on the *Versions* tab.

The test panel sits beside the draft, so a change can be saved and tried at once, before anyone else sees it. On a
narrower screen the panel folds under the draft as *Try the draft*, and on a phone *Try the draft* opens it as a sheet
over the whole screen; [the test panel's own page](assistant-test-panel.md) describes it.

The header above the tabs belongs to every tab of the assistant's page, and its actions are described here: the badges,
*Publish draft*, *Compare with published*, and the ⋯ menu with *Edit name and contact*, *Copy*, *Change department*,
*Archive* and *Delete…*. The *Build* tab is the tab the assistant's page opens on.

## Who sees it

Every role of the admin UI opens the *Build* tab of the assistants of its departments; what each role may change
differs. Each row of the table is one role and what it can do on the tab.

| Role | On the Build tab |
|---|---|
| *Platform administrator* | Saves and publishes the draft, uses the whole ⋯ menu including *Change department* and *Delete…*, and asks the test panel. |
| *Department administrator* | Saves and publishes the draft, uses the ⋯ menu including *Delete…* (not *Change department*), and asks the test panel. |
| *Editor* | Saves and publishes the draft, uses *Edit name and contact*, *Copy* and *Archive* in the ⋯ menu, and asks the test panel. |
| *Skill editor* | Reads the draft and asks the test panel; cannot save, publish or use the ⋯ menu. |
| *Processing editor* | Reads the draft; cannot save, publish, use the ⋯ menu or ask the test panel. |
| *Reviewer* | Reads the draft; cannot save, publish, use the ⋯ menu or ask the test panel. |
| *Read access* | Reads the draft; cannot save, publish, use the ⋯ menu or ask the test panel. |

For a role that cannot save, every field of the draft is greyed out, the general-knowledge choice and the advanced
settings included, the knowledge base buttons are hidden, and no save bar appears. [Roles and policies](../reference/roles-and-policies.md)
lists the policies behind each role.

## What is on it

The *Build* tab shows, from the top: a sentence on what saving does, the warnings of the draft, the draft's fields, the
folded *Advanced: model, follow-up questions, history, length* settings, and the save bar while there are unsaved
changes. Each part has a section below, after the header's badges and buttons.

### Badges in the header

The header of an assistant's page shows the assistant's name and badges. The first badge is its information class, such
as *Internal*. *Published: version* with a number names the version the apps use now; it is missing while the assistant
has never been published. *Archived* means the assistant is hidden from every app. *General knowledge* means the
published version may answer from the language model's general knowledge. *Unavailable*, in red, with a reason beside
it, means the assistant's AI gateway key cannot be used right now, so the apps get no answers from the assistant. While
the assistant is published and not archived, an *Open in* button for each app that offers it and has a web address opens
the assistant in that app. Before the first publish the header shows the information class and *Draft*.

### Publish draft

*Publish draft*, in the header of an assistant's page, opens the dialog that publishes the saved draft as the new
version the apps use. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles, and
only while the assistant has a draft: after a publish it is gone until the next saved change. It is greyed out while the
draft form has unsaved changes, with the line *Save or discard the draft's changes before you publish.* under it,
because the dialog publishes what is saved. Publishing can be refused: the dialog lists what it already knows will stop
the publish, and a refusal found only when *Publish* is pressed shows as an error in the dialog.

### Compare with published

*Compare with published*, in the header of an assistant's page, opens a side panel that shows how the saved draft
differs from the published version: the settings that changed, each with its value before and after, the knowledge bases
added or removed, and the instructions line by line. It is shown to every role while the assistant has both a published
version and a draft. On a phone it moves into the ⋯ menu.

### The draft's lead sentence

The sentence at the top of the *Build* tab says what saving the draft does now. Before the first publish it reads
"Saving keeps a draft; publish it to make the assistant available." When the assistant is published and has no draft it
reads "Saving starts a draft from version 3; version 3 stays live until you publish.", with the published version's
number. While a draft exists it reads "Draft changed since version 3."

### Fix this before you publish

*Fix this before you publish* is a card on the *Build* tab that lists what in the saved draft would stop or affect a
publish, such as a missing model, a knowledge base above the assistant's information class, or a model that the
assistant's AI gateway key would not reach, checked with the AI gateway as a publish checks it. When the gateway does not
answer that check, the card says so ([gateway_unavailable](../reference/error-codes.md#gateway_unavailable)). Each line is the message
of an error code, with the names of the knowledge bases or apps it is about in brackets. The card appears after a save
or when the page opens with such a draft, and the draft can still be saved while it shows. Each message's meaning is in
[Error codes and messages](../reference/error-codes.md), and the rules behind them in
[Cross-rules](../reference/v-rules.md).

### Instructions

*Instructions*, on the *Build* tab, tells the assistant how to answer: its tone, what it should not answer and anything
else it must keep to. The field's hint says "How the assistant should answer, for example tone and what it should not
answer." A new assistant's instructions start from the chosen template or from the platform's default instructions, and
every word can be changed. The instructions can be at most 20,000 characters; a longer text is refused on save with the
message of [invalid_value](../reference/error-codes.md#invalid_value). A change is part of the draft, so it reaches the
apps only when the draft is published.

### Knowledge bases

*Knowledge bases*, on the *Build* tab, lists the knowledge bases the assistant searches for its answers, one row each. A
row shows the knowledge base's name, its owning department followed by "shared" when it belongs to another department,
*not published* when the knowledge base itself is not published yet, and *all topics* or the number of topics the link
is limited to. The hint says "Knowledge bases that are not published only work in Test." Each row has *Limit to topics*
and a ⋯ menu with *Remove*, which takes the knowledge base out of the draft.

An assistant can use at most 20 knowledge bases
([too_many_collections](../reference/error-codes.md#too_many_collections)). A knowledge base of another department must
be shared with the assistant's department ([collection_not_shared](../reference/error-codes.md#collection_not_shared)),
and the assistant's information class must be at least each knowledge base's
([assistant_below_collection](../reference/error-codes.md#assistant_below_collection)). A deleted knowledge base gives
[version_link_missing](../reference/error-codes.md#version_link_missing). These show as warnings on save and stop a
publish; publishing also needs at least one knowledge base.

### Limit to topics

*Limit to topics*, on a knowledge base's row on the *Build* tab, opens the field *Limit to topics (empty: all topics)*,
which narrows the assistant's search in that knowledge base to the parts tagged with the topics you add. Type a topic,
or pick one of the knowledge base's topics that the field suggests, and select *Add topic*; each topic then shows under
the row with a button that removes it. With no topic the assistant searches the whole knowledge base. A link can have at
most 20 topics, each of lower case letters, digits and hyphens, at most 50 characters; others give
[topic_invalid](../reference/error-codes.md#topic_invalid).

### Add knowledge base

*Add knowledge base*, on the *Build* tab, opens the side panel *Add a knowledge base*, with three tabs: *Ours* (the
knowledge bases of the assistant's own department, not yours), *Shared with us* (knowledge bases that other departments
share with the assistant's department) and *All*. A knowledge base of another department that is not shared with the
assistant's department is not offered; one linked earlier whose sharing has since ended gives the warning of
[collection_not_shared](../reference/error-codes.md#collection_not_shared).
Each knowledge base shows its owning department, information class, number of documents and topics, and *not published*
when it is not published yet. *Add knowledge base* on a row adds it to the draft with all its topics. A knowledge base
already in the draft is not offered.

### Tools

*Tools*, on the *Build* tab, lists the tools the assistant may call directly, without a skill, with the line "Tools the
assistant may call directly, without a skill. Any tool switches the assistant to answering with tools (the agent loop)."
With none it says "No tool is linked directly." Each row shows the tool as the server's prefix and the tool's name, such
as `kommun/calculate_fee`, its title, the badge *Uses tools* and *Remove*; a count such as "1 of 20" is under the list.

*Add tool* opens the panel *Add a tool*: "Active, allowed tools granted to the assistant’s department.", each with its
title and kind, and *Add tool* to link it. With none to offer it says "No tool to add. Ask the platform team for a
grant." An assistant links at most 20 tools ([too_many_tools](../reference/error-codes.md#too_many_tools)). A linked tool
that is not active, not allowed or not granted shows "not usable: not active, not allowed or not granted", and publishing
is refused ([tool_not_granted](../reference/error-codes.md#tool_not_granted)). An assistant that uses tools needs a model
that can call tools and has a known price ([model_no_tools](../reference/error-codes.md#model_no_tools),
[price_unknown](../reference/error-codes.md#price_unknown)), a class the tool server accepts
([tool_clearance](../reference/error-codes.md#tool_clearance),
[tool_result_level](../reference/error-codes.md#tool_result_level)), and passes the
[lethal_trifecta](../reference/error-codes.md#lethal_trifecta) rule. The tools are saved with the draft and reach the
apps on the next publish. Only the roles that save the draft see *Add tool* and *Remove*.

An answer may show an address that a tool returned for that question, such as an event's page, exactly as the tool gave
it. Other addresses stay clickable only when they go to one of the allowed hosts or are the address of a document found
for the question.

### Limits of the agent loop

*Limits of the agent loop*, on the *Build* tab, bounds what one question may spend on tools. It shows once the assistant
links a tool or a skill, or its draft has limits saved. Its line says: "Each question stops calling tools at the first limit reached, then answers."
The four fields, each with its default and highest value in the hint, such as "Default 8, at most 8":

- *Tool calls per question*: every tool call, the built-in search included; default 8.
- *Seconds per question*: from the question until the answer starts; default 60.
- *Cost per question (USD)*: the estimated model cost of every step, the answer included; default 0.05.
- *Calls at the same time*: default 4.

Anyone who saves the draft may lower them. Only a *Platform administrator* raises them, up to the platform's caps of 20
calls, 120 seconds and 0.25 USD; for them the line ends "Above the defaults is allowed up to the platform’s caps." A
value outside the range gives "Enter a number from 1 to 8." or similar under the field, and the admin API refuses one
above the default ([limit_above_default](../reference/error-codes.md#limit_above_default)) or the cap
([limit_above_cap](../reference/error-codes.md#limit_above_cap)). The limits are saved with the draft and reach the apps
on the next publish.

### General knowledge

*General knowledge*, on the *Build* tab, says whether the assistant may answer from the language model's own knowledge
as well as from its knowledge bases. It is a scale of four, with a line of help under the chosen one:

- *Off*, the default: answers only from the knowledge bases; when they have nothing, it says so and shows the contact
  links.
- *Supplement*: may use general knowledge to explain terms in an answer from the knowledge bases.
- *Fallback*: as *Supplement*, and when the knowledge bases have nothing it answers from general knowledge, marked as
  such.
- *Open*: uses the knowledge bases and general knowledge freely; answers from general knowledge are marked.

On a *Public* assistant any choice but *Off* shows the warning "Not recommended for a public assistant: the public may
get general answers that are wrong for your organisation.", and publishing then needs one extra confirmation
([general_knowledge_public_unconfirmed](../reference/error-codes.md#general_knowledge_public_unconfirmed)).

### Advanced settings

*Advanced: model, follow-up questions, history, length* is a folded part of the *Build* tab with the language model and
the settings for searching and answering. Select it to open it. Its hint says "Leave a field empty to use the platform
default.": an empty field stores nothing, so the assistant follows the platform's setting, also when that changes later.
A number outside its range shows "Enter a number from … to …, or leave it empty." under the field, and the draft is not
saved until it is fixed. A value the admin API still refuses comes back as the warning
[query_steps_invalid](../reference/error-codes.md#query_steps_invalid).

### Language model

*Language model*, under *Advanced: model, follow-up questions, history, length* on the *Build* tab, chooses the model
that writes the assistant's answers, among the chat models the AI gateway offers. *Choose a model* means none is chosen,
and an assistant without a model can neither be tested nor published
([version_link_missing](../reference/error-codes.md#version_link_missing)). A model that cannot be used at the
assistant's information class is greyed out. *Not available to the assistant’s AI gateway key* means that the AI gateway
checked the assistant's own key, so another key can give other models. *Not available to this platform’s key* means that
it checked the platform's key: the assistant has no key of its own, or the AI gateway does not check the assistants' keys,
and then changing the assistant's key makes no difference. When the gateway could not be asked, every model can be chosen
and the hint says so; publishing then checks the model
([model_residency](../reference/error-codes.md#model_residency),
[model_not_listed](../reference/error-codes.md#model_not_listed)).

### Number of passages the search gives the model

*Number of passages the search gives the model*, under the *Build* tab's advanced settings, is how many pieces of text
from the knowledge bases the assistant hands the language model with each question. It takes a whole number from 1 to
50, or nothing for the platform default.

### Rerank the search results

*Rerank the search results*, under the *Build* tab's advanced settings, lets a model sort the search results again
before the answer is written. *Off* is the default. *With a language model* and *With the AI gateway's rerank model*
turn it on; each question then takes longer and costs one more model call. A choice is greyed out while the platform has
no model for it, and when the platform has no rerank model at all the field is greyed out with a hint that this is the
normal setup.

### Rewrite follow-up questions

*Rewrite follow-up questions so that they can be searched on their own*, under the *Build* tab's advanced settings, is a
checkbox, ticked by default. While it is ticked, a follow-up such as "and what does it cost?" is rewritten with what the
conversation is about before the knowledge bases are searched. Unticked, the follow-up is searched as it was written.

### Earlier messages the model sees

*Earlier messages the model sees*, under the *Build* tab's advanced settings, is how many earlier messages of the
conversation the language model gets with a new question. It takes a whole number from 0 to 20, or nothing for the
platform default; 0 means each question is answered on its own.

### Longest answer and context size

*Longest answer, in tokens* and *Context size, in tokens*, under the *Build* tab's advanced settings, limit how long an
answer may be and how much text the model may be given. Each has a checkbox *Use the model’s limit*, ticked by default,
with the model's limit beside it; while it is ticked the assistant follows the chosen model's limit, also after a change
of model. When a platform administrator has set a lower ceiling for every answer, a line under the field names it.
Unticked, a number field opens: the longest answer is from 64 tokens to the model's limit or the platform's ceiling,
whichever is lower; the context size is from 4,096 tokens to the model's context window. When the model's limit is not
known, the line says so and a wide upper bound applies.

### Temperature

*Temperature (0 to 1; lower gives more predictable answers)*, under the *Build* tab's advanced settings, sets how much
the language model's wording may vary. It takes a number from 0 to 1, with a decimal point or a decimal comma, or
nothing for the platform default. A lower number gives more predictable answers.

### Answer language

*Answer language*, under the *Build* tab's advanced settings, chooses the language of the answers: *Platform default*,
*The language of the question* or *Always Swedish*.

### The save bar

The save bar appears at the bottom of the *Build* tab as soon as the draft has an unsaved change, for the roles that may
save. It counts the changes, says what saving does ("Version 3 stays published until you publish the draft", or before
the first publish "Saving keeps a draft; publish it to make the assistant available") and has *Discard* and
*Save changes*. *Discard* asks once and puts the form back to what is saved. *Save changes* saves the draft and shows
"The draft has been saved."; the published version is not changed. Leaving the page, or another tab, with unsaved
changes asks first.

### Edit name and contact

*Edit name and contact*, in the ⋯ menu of an assistant's page, opens the side panel *Edit assistant* with the
assistant's own fields: *Name*, *Information class*, *Description*, *Contact person*, *Contact person’s email* and
*AI gateway key*. These are not part of the draft: *Save* changes them at once, without a publish, and shows "Saved.".
The limits are those of a new assistant: a name of at most 200 characters, a description of at most 500 and a valid
email. A changed information class of a published assistant is checked against its published version, its knowledge
bases and its apps; what stops it is listed under *Not saved*. Changing a published assistant to *Public* while it uses
general knowledge asks for a confirmation first. It is offered to the *Platform administrator*,
*Department administrator* and *Editor* roles.

### AI gateway key

*AI gateway key*, in the *Edit assistant* panel, chooses the key in the AI gateway that the assistant's calls run as, so
their cost lands on the key's team. The choices are the keys of the assistant's department and
*No key (charged to the platform’s owner team)*, which shows the warning "Without a key, the calls are charged to the
platform’s owner team." A key that cannot be used is shown with "cannot be chosen" and its reason. The chosen key's
settings show read-only, with a link to the keys in the AI gateway. A key that does not allow the assistant's
information class or models is refused on *Save*
([gateway_key_invalid](../reference/error-codes.md#gateway_key_invalid),
[gateway_key_residency](../reference/error-codes.md#gateway_key_residency),
[gateway_key_model](../reference/error-codes.md#gateway_key_model)). When the platform requires keys, a published
assistant cannot be left without one ([gateway_key_required](../reference/error-codes.md#gateway_key_required)).

### Copy

*Copy*, in the ⋯ menu of an assistant's page, opens *Copy the assistant*: a new assistant whose draft is this one's
published version, or its draft when it was never published. The panel asks for the copy's *Name*, which starts as the
name followed by "(copy)", and *Department of the copy*, which starts as the assistant's own. The apps that offer the
assistant, its key and its history are not copied. A knowledge base the copy's department may not use is left out, and
the notice after *Copy* says how many were. The copy's page then opens on its draft. It is offered to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Change department

*Change department*, in the ⋯ menu of an assistant's page, moves the assistant to another department, for an assistant
created under the wrong one; only a *Platform administrator* sees it. The side panel
*Move the assistant to another department* asks for the *New department*, then its *Owner team* and *AI gateway key*.
*Check what the move does* lists the knowledge bases the move shares with the new department so that every link keeps
working, and the links that do not work today. *Move* then moves the assistant. Its history stays: costs and the audit
log keep the department they were recorded under.

### Archive and Bring back

*Archive*, in the ⋯ menu of an assistant's page, hides the assistant from every app after one confirmation,
*Archive the assistant?*: "The assistant disappears from all clients. Versions, audience and statistics are kept, and
you can bring it back." The header then shows *Archived*, and the ⋯ menu offers *Bring back* instead, which offers the
assistant again with the same published version, without a confirmation. Both are offered to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Delete

*Delete…*, last in the ⋯ menu of an assistant's page, deletes the assistant from any state. The dialog
*Delete the assistant?* names the apps that offer it and its questions of the last seven days, and says that this cannot
be undone, that its name is free for a new assistant at once, and that its conversations and statistics stay for their
own time. *Delete* is greyed out until the assistant's name is typed in the field the dialog asks for. It is offered to
the *Platform administrator* and *Department administrator* roles.

## What you can do here

The tasks below are done on the *Build* tab or from the header of an assistant's page. Each needs the
*Platform administrator*, *Department administrator* or *Editor* role unless it says otherwise.

### Change the assistant and save the draft

Changing an assistant on the *Build* tab starts with the draft; the apps keep the published version until a publish.

1. Change the *Instructions*, the *Knowledge bases*, *General knowledge* or a setting under
   *Advanced: model, follow-up questions, history, length*. The save bar appears at the bottom with the number of
   unsaved changes.
2. Select *Save changes* in the save bar. The notice "The draft has been saved." shows and the lead sentence reads
   "Draft changed since version …" when the assistant is published.
3. If the card *Fix this before you publish* appears, fix what it lists and save again.
4. Ask a question in the test panel beside the draft, or under *Try the draft*. The answer comes from the saved draft.

### Publish the draft

Publishing on the *Build* tab makes the saved draft the version the apps use. The draft must be saved first.

1. If the save bar shows unsaved changes, select *Save changes*, or *Discard* to drop them.
2. Select *Publish draft* in the header. The dialog *Publish the assistant?* opens for a first publish; otherwise
   *Publish the draft over version* followed by the number, with *What changes against version* and the differences.
3. If the dialog lists *Fix these before you publish*, select *Cancel*, fix those points on the *Build* tab or with
   *Edit name and contact*, save, and start again from step 2.
4. If the dialog shows *Publish with general knowledge on this public assistant*, tick it to confirm.
5. Select *Publish*. The dialog closes and the notice "Version … is published." shows. The badge *Published: version*
   shows the new number. When the assistant has test questions, they run on the new version and their report appears on
   the *Quality* tab.

### Archive or bring back an assistant

Archiving, from the ⋯ menu of an assistant's page, takes the assistant out of every app without deleting anything.

1. Select the ⋯ button in the header. The menu opens.
2. Select *Archive*. The dialog *Archive the assistant?* opens.
3. Select *Archive* in the dialog. The notice "The assistant has been archived." shows and the header shows *Archived*.
4. To offer it again later, select *Bring back* in the same menu. The notice "The assistant is offered again with the
   same published version." shows.

### Delete an assistant

Deleting, from the ⋯ menu of an assistant's page, needs the *Platform administrator* or *Department administrator* role,
and cannot be undone. Archive the assistant instead when it may come back.

1. Select the ⋯ button in the header, then *Delete…*. The dialog *Delete the assistant?* opens and names the apps that
   offer the assistant and its questions of the last seven days.
2. Type the assistant's name in the field the dialog asks for. *Delete* is no longer greyed out.
3. Select *Delete*. The notice "The assistant … has been deleted." shows and the *Assistants* page opens.

## When something looks wrong

The questions below are the ones people ask about the *Build* tab and publishing. Each error message also has its own
section in [Error codes and messages](../reference/error-codes.md).

### Why is Publish draft greyed out?

*Publish draft* in the header of an assistant's page is greyed out while the draft form on the *Build* tab has unsaved
changes, with the line *Save or discard the draft's changes before you publish.* under it. The publish dialog shows and
publishes the saved draft, so select *Save changes* (or *Discard*) in the save bar first; *Publish draft* can then be
selected.

### Why is there no Publish draft button?

*Publish draft* is shown only while the assistant has a saved draft. Right after a publish there is none: the next saved
change on the *Build* tab starts a new draft from the published version, and the button comes back. It is never shown to
the *Processing editor*, *Reviewer*, *Skill editor* and *Read access* roles.

### Why does publishing say Fix these before you publish?

*Fix these before you publish*, in the publish dialog, lists what the admin API refuses to publish, and *Publish* stays
greyed out until the list is empty. The most common reasons are a missing description or contact
([assistant_contact_missing](../reference/error-codes.md#assistant_contact_missing)), no language model or no knowledge
base ([version_link_missing](../reference/error-codes.md#version_link_missing)), a knowledge base above the assistant's
information class ([assistant_below_collection](../reference/error-codes.md#assistant_below_collection)), and an app
that may not show the assistant ([audience_above_ceiling](../reference/error-codes.md#audience_above_ceiling)). The
description and the contact are changed with *Edit name and contact*; the rest on the *Build* tab and the *Access* tab.
Lines under *Worth knowing* are notes that do not stop the publish. A gateway key that does not allow the knowledge
base's embedding model ([gateway_key_embedding_residency](../reference/error-codes.md#gateway_key_embedding_residency))
shows on the *Build* tab's card before the publish too; the fix is another key under *Edit name and contact*.

### Why does publishing ask about a draft based on an older version?

*Publish a draft based on an older version?* appears when someone restored an earlier version on the *Versions* tab
after the draft was started. The draft still holds the changes made before the restore, so publishing it replaces the
restored version with them; the dialog lists those changes. Select *Publish anyway* to publish the draft as it is, or
*Cancel* and check the draft against the published version with *Compare with published* first.

### Why does saving say someone else changed this?

"Someone else changed this while you were working." means another person saved the same assistant after you opened it
([concurrent_change](../reference/error-codes.md#concurrent_change)). Your changes stay in the form. Copy what you need,
reload the page to see the other person's changes, and make yours again.

## Related

- [The assistant's test panel](assistant-test-panel.md): asking the draft a question.
- [Assistant, Versions tab](assistant-versions.md): earlier versions, comparing and restoring.
- [Assistant, Access tab](assistant-access.md): the apps that offer the published assistant.
- [Assistant, Quality tab](assistant-quality.md): the test questions that run after each publish.
- [Assistants](assistants.md): the list and creating an assistant.
- [Tool server](tool-server.md): the tools an assistant can link, their approvals and grants.
- [Cross-rules](../reference/v-rules.md), in particular [V34](../reference/v-rules.md#v34-publish-and-restore-resolve)
  and [V36](../reference/v-rules.md#v36-general-knowledge-on-a-public-assistant).
- [Error codes and messages](../reference/error-codes.md).