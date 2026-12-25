---
title: Settings
kind: page
route: platform-settings
policy: admin
topics: [settings, platform]
also: [platform settings, configuration, prompt texts, retention, deletion guard, role groups, personal data, false positives, data protection, admin assistant, inställningar, plattformsinställningar, konfiguration, prompttexter, gallring, lagringstid, raderingsskydd, rollgrupper, personuppgifter, falskt positiva, dataskydd, adminassistent, webbhämtning, sökning, någon annan har ändrat, modellen nekas, rolländringen når inte användaren, gallra]
since: 0.13.0
generated: false
---

# Settings

The *Settings* page holds the platform's settings, one section at a time: how assistants answer and search, how
websites are fetched and documents processed, how data is protected and kept, and who gets which role.

## What it is for

The *Settings* page is where a platform administrator changes what applies to the whole platform rather than to one
knowledge base or assistant. Most sections set a default that assistants and knowledge bases follow unless their own
settings say otherwise; a few, such as *Role groups* and *Network*, are the platform's alone. A change takes effect for
everyone the section concerns, usually from the next question, the next run or the next sign-in.

Each section is saved on its own, with its own *Save changes*: saving *Chat* does not touch *Search*. Every save is
in the audit log with the values before and after. The individual values, with their limits and defaults, are listed in
the reference [Platform settings](../reference/settings.md); the sections below say what each section is for, who
notices a change and what to be careful with.

## Who sees it

Only the *Platform administrator* role opens the *Settings* page and sees *Settings* under *Administration* in the side
menu. Each row of the table is one role and what it gets.

| Role | On the Settings page |
|---|---|
| *Platform administrator* | Sees and changes every section. |
| *Department administrator* | No menu entry; the page's address shows *No access*. |
| *Editor* | No menu entry; the page's address shows *No access*. |
| *Processing editor* | No menu entry; the page's address shows *No access*. |
| *Reviewer* | No menu entry; the page's address shows *No access*. |
| *Skill editor* | No menu entry; the page's address shows *No access*. |
| *Read access* | No menu entry; the page's address shows *No access*. |

*No access* says "Your role does not give access to this page. Contact the platform team if you need it." and offers
*Go to the overview*. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Settings* page shows the list of sections on the left, grouped under *Answers*, *Content*, *Data protection* and
*Platform*, and the chosen section on the right: its name, one sentence on what it governs, and its form or list. The
first sections below describe what every section shares; then each section has its own.

### Sections and the Section picker

The section list of the *Settings* page groups the sections by what they affect. *Answers* holds *Chat*, *Prompt
texts*, *Search* and *Assistant templates*. *Content* holds *Website fetching*, *Site profiles*, *Processing* and
*Evaluation*. *Data protection* holds *Data protection*, *Personal data*, *Retention* and *Deletion guard*. *Platform*
holds *Network*, *Role groups* and *Admin assistant*. The open section is highlighted.

On a phone the list is replaced by the drop-down *Section* above the form. The address names the open section, such as
`/plattform/settings/chat`, so a link opens it directly; the address without a section, or with a name that is not a
section, opens *Chat*. Opening another section, or leaving the page, while the open one has unsaved changes asks
"You have unsaved changes. Leave without saving them?" first.

### Save changes and Discard

The save bar of a *Settings* section appears at the bottom as soon as a field changes. It counts the unsaved changes and
has *Discard* and *Save changes*. *Discard* asks once and puts the form back to what is saved. *Save changes* saves that
section alone and shows a notice with its name, such as "Chat saved"; a value the admin API refuses shows its message
under the field or above the bar, and nothing is saved.

All sections are stored together, so when another platform administrator saved any section after you opened yours,
your save is refused with "Someone else changed this while you were working. Reload the page; your changes stay in the
form." ([concurrent_change](../reference/error-codes.md#concurrent_change)). Copy what you typed, reload, and make the
change again.

The lists *Assistant templates*, *Site profiles* and *Data protection* have no save bar: each row is saved from its
side panel.

### Advanced: edit as JSON

*Advanced: edit as JSON* is a folded part at the end of the *Chat*, *Search* and *Processing* sections, and at the top of
*Website fetching*. Select it to open it. It holds, as JSON text, the section's settings that have no field of their own
yet; the settings with fields above are not repeated there. In *Chat* it holds, for example, the platform's default
instructions that a new assistant starts from, and in *Website fetching* everything except the host politeness, such as
the ports the crawler may use.

The admin API checks the content when the section is saved. Text that is not JSON is refused before the save with "This
is not valid JSON." under the field, and the fold opens to show it. Change JSON only when you know the setting's
name and meaning; a misspelt name is kept but does nothing.

### Lists in a section

*Assistant templates*, *Site profiles* and *Data protection* are lists, not forms. Selecting a row opens it in a side
panel with its fields, *Save* and *Cancel*, and a *Close* button (×); a row that has an ID shows it under *ID* with
*Copy*. *Create*, above the list of *Assistant templates* and *Site profiles*, opens an empty panel titled "New assistant
template" or "New site profile", and its *Create* button saves the new row. An empty field the row needs is refused
before the save with "Fill in this field." under it. A saved row shows "Saved". A value the admin API refuses
shows its message under the field, such as the message of [invalid_value](../reference/error-codes.md#invalid_value).

### Chat

*Chat*, under *Answers*, governs what applies to every assistant's conversations: *Condense model*, the language model
that rewrites a follow-up question so that it can be searched on its own (none: follow-ups are searched as written, and
no follow-up suggestions are made); *Reasoning effort when condensing*; *Longest answer, all assistants*, a ceiling on
every answer, assistants' own settings included (empty: each model's limit; otherwise 256 to 1,000,000 tokens);
*Messages per minute per user*; and *Hosts answers may link to*, one host per line. An answer may always link to the
documents it was given; links to any other host than those listed are removed. Under *Advanced: edit as JSON* are the
platform's default instructions for new assistants and the default texts for when the search finds nothing.

Everyone who chats with an assistant notices a change from the next question. The model picker offers the AI gateway's
language models; one the platform's key may not use is greyed out with *Not available to this platform’s key*. A model
that is no language model the gateway offers in the EU or on the organisation's own servers is refused on save
([settings_model_residency](../reference/error-codes.md#settings_model_residency)), and so is one the gateway does not
list right now ([model_not_listed](../reference/error-codes.md#model_not_listed)). The fields are listed in
[Platform settings](../reference/settings.md#chat-settings).

### Prompt texts

*Prompt texts*, under *Answers*, shows every text the platform sends to the AI model around each assistant's own
instructions, in the order they are sent, grouped: *Frame with sources*,
*Without sources (general knowledge: fallback and open)*, *Conversational messages*, *Sources block*,
*Rewriting a follow-up question*, *Rewriting a long question*,
*Follow-up suggestions*, *Hand-off summary for second-line support* and *Notices above an answer*. Each editable text
starts from its saved value or its default, with a hint that gives its longest length and the placeholder it may hold:
`{assistant}` for the assistant's name, `{N}` for the number of suggestions. The defaults say `kommunen`, the
municipality, without its name: write yours in *First line*, so that every assistant knows whom it works for.

The card says in bold: "Saving changes the answers of every assistant at once, from the next question." Test a change
on an assistant's test panel right after saving it. A text that breaks a rule is refused with the message of
[prompt_text_invalid](../reference/error-codes.md#prompt_text_invalid). An emptied text goes back to its default when
saved. *Prompt texts* is stored with *Chat*, so a save of *Chat* by someone else in between makes the save refused with
[concurrent_change](../reference/error-codes.md#concurrent_change).

### Locked

*Locked*, a grey badge in *Prompt texts*, marks a line that cannot be changed. The locked lines keep citations and
links working and defend the answers against instructions hidden in documents and web pages, so they are shown in full
but have no field. Most are in Swedish, as they are sent.

### Changed

*Changed*, a badge under a text in *Prompt texts*, shows that the text in the field differs from the platform's
default, whether it was saved that way or has just been typed. A text at its default has no badge.

### Reset to default

*Reset to default*, beside the *Changed* badge in *Prompt texts*, puts the platform's default text back in the field.
It changes only the form: select *Save changes* to make every assistant use the default again, or *Discard* to keep the
saved text.

### Search

*Search*, under *Answers*, governs how knowledge bases are searched and the results ranked, for every assistant and
knowledge base that does not set its own values: how many results the meaning search and the keyword search each give,
how many passages one document may give, the weight of each search, when a knowledge base counts as covering the
question, how much surrounding text a passage may bring, and when the search is exact rather than through the index.
*Rerank model (chat)* and *Rerank model (gateway)* choose the models an assistant may use to sort the results again;
both may stay *(none)*, which is the normal setup, and *Rerank model (gateway)* offers only the gateway's rerank models.

Every assistant's answers can change from the next question, so change one value at a time and compare answers before
and after. Each field's hint gives its default and range; a value outside the range is refused with the message under
the field. The models are checked as in *Chat*. The fields are listed in
[Platform settings](../reference/settings.md#search-settings).

### Assistant templates

*Assistant templates*, under *Answers*, lists the starting points offered when an assistant is created, with *Name*,
*Description* and *Active*. A template's panel has *Name* (at most 200 characters), *Description* (at most 500),
*Instructions* (at most 20,000), *When nothing is found* and *Query steps* as JSON, the switch *Offered when an
assistant is created*, and *Information class*: the class *Create assistant* chooses with the template, which the admin
can change there (empty: none). A new installation has three templates: Citizen service (*Public*), Staff policy
questions and Case handling support (both *Internal*). An assistant created from a template keeps its own copy, so
changing or deleting a template changes no assistant; only people creating an assistant afterwards notice it.

### Delete

*Delete*, in the side panel of an assistant template, removes the template after the browser asks "Delete" with the
template's name, followed by "Assistants created from it keep their copy." The list then shows the notice "Deleted".
Turn off *Offered when an assistant is created* instead to hide a template without losing it.

### Website fetching

*Website fetching*, under *Content*, governs how the crawler fetches websites. *Host politeness* is a table of the
websites that have their own rules, with *Host*, *Preset*, *Differs from the preset* and *robots.txt ignored because*; a
host without a row gets the defaults the table's lead names. *Add host*, or selecting a row, opens a side panel with
*Host*, *Preset* and each politeness setting, where *Apply* puts the row in the table and *Remove host* takes it out.
Rows change only the form: "Changes in the table are saved with the section." The other settings of the section are
under *Advanced: edit as JSON*.

A mistake here changes how hard the platform fetches from someone else's website, from the next fetch. Ignoring
robots.txt needs a reason. Values above the deployment's limits are refused with
[crawl_politeness_invalid](../reference/error-codes.md#crawl_politeness_invalid). The
[runbook](../../docs/runbook.md) explains politeness per host.

### Site profiles

*Site profiles*, under *Content*, lists how the pages of particular websites are read: which part of a page is content,
what is noise and what identifies a page, with *Host*, *Preset*, *Version*, *Made by* (*Learned*, *Edited by hand* or
*Preset*), *Applies since* and *Proposal*. A new profile's panel asks for *Host*, *Information class*, *Preset* and
*Profile*, the profile as JSON. Saving a changed profile makes a new version. A change affects the next fetch of every
source on that website. A profile the admin API cannot read is refused with
[site_profile_invalid](../reference/error-codes.md#site_profile_invalid).

Källa learns a website's profile from a sample of its pages, and learns it again when a fetch shows that the pages read
worse than before, for example after the website is redesigned. Learning needs at least ten different pages of the
website read within its time limit of two minutes; with fewer nothing is learned and the next try waits a week. A small
website stays below that, and so does one whose robots.txt asks for a long wait between pages. It is then listed with
"None yet: learning did not succeed" under *Made by*; set its profile by hand in the row's panel, which gives it its
first version.

A profile learned again is used at once only when no sample page loses more than 10 % of its text, no page ends up
empty, the share of noise does not rise, the profile in use was not edited by hand, and pages are told apart as before.
Otherwise it waits as a proposal: *Proposal* says "Version 3 waits", and *Home*'s *Needs attention* shows
[site_profile_proposal](../reference/needs-attention.md#site_profile_proposal) to platform admins. The row's panel then
shows the proposal, headed with its version number, with *Learned*, *Why it waits*, *Check*, *Most text a page loses*,
*Pages that end empty* and *Boilerplate share* (before → after), *What changes* (each profile field as it is and as the
proposal has it), and *Sample pages* (each page's words before → after, the page that loses the most first). *Approve
proposal* asks "Use version 3 for www.example.se? The host’s pages are processed again with it." and puts the proposal
to use; *Reject proposal* asks "Reject version 3? The version in use stays." A rejected profile is not proposed again
when the website is learned again with the same result, as long as the version in use is the one it was checked against.
Once another version is in use, it can be proposed again. To use a rejected profile after all, put it back by its number
with *Restore to version*.
A version that is no longer a proposal is refused with
[site_profile_not_proposed](../reference/error-codes.md#site_profile_not_proposed).

### Site profile history

*Restore the previous version*, in the panel of a site profile, puts back the version that was in use before the current
one. It asks first and names both versions, such as "Restore version 2 for www.example.se? It takes the place of
version 3, and the host’s pages are processed again with it." Used twice it goes there and back again. A proposal that
waits is withdrawn. The button is shown when the previous version is known; a profile that has not changed since the
platform was upgraded to the release with the button does not have it. *Restore to version* puts back any version by its
number.

*History*, in the panel of a site profile, lists its versions, the newest first: *In use*, *Not in use*, *Proposal* or
*Rejected*, how and when each was made and by whom, and when it was last put to use. A learned version also shows the
run it was learned after, with a link while the run can still be opened, its check against the version then in use, and,
when it was not used at once, why. The five newest are shown, and a button under them shows the rest.

A change to a site profile is carried out by the worker, usually within seconds: the page says "The change has been
sent", and then, with the website's name, when it has taken effect. If someone else changed the profile meanwhile,
nothing is replaced and a message above the list says so; another says when the outcome is not known because the server
did not answer. A panel that is open then shows the profile as it is now, or keeps what you have entered and says that
the profile has changed. While one change of a profile is being carried out, another is refused with
[site_profile_change_pending](../reference/error-codes.md#site_profile_change_pending).

### Processing

*Processing*, under *Content*, governs runs: *Failure share for degraded*, the share of failed documents above which a
run counts as degraded (default 0.05); *Spread of scheduled runs (minutes)*, which keeps scheduled runs from starting at
once (default 90); and when sources without their own schedule are fetched: *Schedule for URL lists* and *Schedule for
website crawls*, as cron expressions. *Other schedules*, under *Advanced: edit as JSON*, holds the schedules of any other
source type. A schedule that is not a valid cron expression is refused under its field. The people who own sources
notice a change at the next scheduled run. The fields are listed in
[Platform settings](../reference/settings.md#processing-settings).

### Evaluation

*Evaluation*, under *Content*, governs test questions and their grading: *Model for test questions*, *Judge model*,
*Most generated test questions per knowledge base* (1 to 10,000, default 100; questions people add do not count), and
*Run the nightly answer evaluation*. *Model for test questions* must run on the organisation's own servers or in the EU;
while it is empty, no test questions are generated (people can still add their own). *Judge model* grades the test
questions and the nightly answers; empty uses the model for test questions. While the switch is on, *Questions per
assistant and night* (1 to 100) says how many test questions each published assistant whose knowledge bases have test
questions answers each night, each checked by the judge model; both calls are charged to the assistant's AI gateway key.
Off, no assistant gets a nightly run; on again starts at 100. The models are checked as in *Chat*. Departments notice a
change on their assistants' *Quality* tab and in their costs.

### Data protection

*Data protection*, under *Data protection*, lists the three information classes (*Public*, *Internal*, *Sensitive*) with
their chat history (*Not saved*), retention in days and whether encryption is required. A class's panel, titled with the
class's name, holds *Allowed history modes*, *Default history mode*, *Default retention (days)* and *Longest retention
(days)* (1 to 90 days), *Encryption required*, *Review needs a second approver*, *Only apps without history* (only apps
that store no chat history may offer its assistants) and *File encryption key name*. A change applies to every assistant
of that class and the people who chat with them.

The rules are checked on *Save*: the only history mode today is `none`; the default mode must be one of the allowed
ones; encryption is required above public; the default retention may not exceed the longest; and a class above public
needs a key name such as `rag-blob-internal`, while public has none. A combination that breaks a rule is refused with
the message of [policy_rule](../reference/error-codes.md#policy_rule), which names the rule.

### Personal data

*Personal data*, under *Data protection*, governs when a processed document is flagged for personal data. *Our own
e-mail domains* (one per line, at most 50) separates internal from external addresses. A new installation has none:
enter yours before the first fetch, or every page with one of your own addresses is flagged. *Lowest certainty for a
name* is 0 to 1, default 0.8. *When a document is flagged* has one row per kind with *Always*, *From a number* or
*Never*; by default identity and coordination numbers always flag, an external e-mail address from 1, and the rest
never. *Flag lists of people* flags many names with phone numbers or e-mail addresses, by default 5 and 5.

A flagged document waits for a person before it is searchable in a public knowledge base, so a stricter rule means more
documents to review. It applies to documents processed after the save: one that waits because a domain was missing still
needs [a decision](collection-documents.md#decide-on-a-document-flagged-for-personal-data). A count must be a whole
number of at least 1.

Below the form, *False positives, last 90 days* shows how the rules have worked out: for each kind of personal data,
how many documents a person marked as a false positive in the last 90 days with that kind among the wrong ones, and the
newest 50 of them. Each document links to its page in its knowledge base, with its knowledge base and source and the
day it was decided. A document counts by its latest decision only: when it was approved, rejected or flagged again
since, it is no longer in the list. A deleted document, or one of a deleted source or knowledge base, is left out. A
kind that keeps coming back here is a reason to raise its *From a number* or to set it to *Never*. The list is a report
only: it changes no rule, and nothing on it can be edited. How a document is marked as a false positive is in
[Decide on a document flagged for personal data](collection-documents.md#decide-on-a-document-flagged-for-personal-data).

### Retention

*Retention*, under *Data protection*, governs how long records are kept. *Deleted files kept (days)* is how long a
deleted file waits before it is purged (default 35 days, the length of the database backups); shortening it purges older
files at the next clean-up, which cannot be undone. For an uploaded file that was removed or replaced, the days count
from when it can no longer be restored, 14 days after the removal
([When is a removed or replaced file gone for good?](collection-content.md#when-is-a-removed-or-replaced-file-gone-for-good)). *Audit log kept (days)* (90 to 3,650 days, default 730; empty keeps
it for ever) is how long audit log entries are kept: older ones are removed each night. *Quarantined files kept (days)*
(default 30 days) is how long a file held back by the malware scan is kept: it sets each file's removal date when the
file is held back, so a change applies to files held back after it, and those already held keep their date. The next
nightly clean-up then takes the file off the list, and its stored copy waits *Deleted files kept (days)* before it is
purged, as a deleted file does. The fields are listed in
[Platform settings](../reference/settings.md#retention-settings).

### Deletion guard

*Deletion guard*, under *Data protection*, governs when a run that would remove documents stops and waits for a person:
when at least *Fewest documents* (default 5) and more than *Share of the documents (%)* (default 20) of a source's
documents would go, or more than *Most documents* (default 500). *Most documents* may not be below *Fewest documents*.
The owners of sources notice it as runs that wait for a decision. The fields are listed in
[Platform settings](../reference/settings.md#deletion-guard-settings).

### Network

*Network*, under *Platform*, holds *Trusted proxies*: the addresses or networks of the reverse proxies in front of the
admin service, one per line, at most 100. Only a request through one of them has its forwarded address believed, and
that address is the one the audit log records. A network that covers every address is refused. A wrong entry makes the
audit log record wrong addresses; it applies within half a minute.

### Role groups

*Role groups*, under *Platform*, says which sign-in groups give which role: one list per role, from *Platform
administrators* to *Skill editors*, one group per line, at most 50 per role. A group is a name that starts with `rag-`
or an Entra object id; anything else is refused under the field. A role in the sign-in token counts too, and the
deployment's break-glass group for platform administrators always applies. A change applies at each user's next
sign-in, so removing a group takes a role away only when its members sign in again.

### Admin assistant

*Admin assistant*, under *Platform*, switches on the chat assistant in the top bar, which answers questions about the
platform as the signed-in user. It is off until a platform administrator saves both a *Model* and a *Ceiling*, and the
section then reads "The assistant is off until a model and a ceiling are chosen." *Model* offers the language models
that can use tools; one that cannot be used is greyed out, marked with the key the AI gateway checked: the chosen one,
or the platform's when none is chosen or the AI gateway does not check chosen keys. *Ceiling* is *EU* or *On-prem*,
with no default; the section warns that the assistant sends names, crawled text and usage figures to the model. *Switch
off*, shown while either is chosen, clears both. *AI gateway key* picks the key the calls run as, or none; *Limits per
question* are *Tool calls* (default 8, at most 20), *Time until the answer starts* (default 60 seconds, at most 120)
and *Estimated model cost* (default 0.05 USD, at most 0.25).

The save bar says what the save does: "The Assistant button appears in the top bar" or "The assistant switches off for
everyone". A model without tool support, or not offered at the ceiling, is refused
([model_no_tools](../reference/error-codes.md#model_no_tools),
[settings_model_residency](../reference/error-codes.md#settings_model_residency)), and so is an unusable key
([gateway_key_invalid](../reference/error-codes.md#gateway_key_invalid)). Its cost is charged to the key in the AI
gateway, not on the *Costs* page.

### Let the assistant propose changes

*Let the assistant propose changes*, under *Changes* in the *Admin assistant* section of *Settings*, is one switch for
the whole platform. It is shown only while a *Model* and a *Ceiling* are chosen, and it is off by default: with it off
the assistant reads and changes nothing. Leave it off until your organisation has decided, with its data protection
officer, that the assistant may change things. With it on, the assistant can propose a change, and the note beside the
switch says how: "The assistant can then propose changes; each one is shown first and runs only when the person
confirms it, as that person." Nothing runs without that confirmation, a person can only confirm what their own role
allows, and each change is in the *Audit log* marked *via the assistant*. *Switch off*, or clearing the model or the
ceiling, saves the switch off too. The save bar says "The assistant can propose changes from the next question" or
"The assistant stops proposing changes".

### Search the handbook

*Search the handbook*, under *Handbook* in the *Admin assistant* section of *Settings*, is one switch for the whole
platform, on by default and shown whether the assistant is on or not. With it on, the assistant searches the handbook
before it explains how the platform works, and Help has a search box; the note beside the switch says so. With it off,
the assistant does not search the handbook and Help's search box is gone, but the Help pages stay; asked how the
platform works, the assistant then says the search is switched off, that it is switched on here, and that the pages are
in Help. Until the handbook has been indexed the assistant says it cannot search it yet. The switch hides the
search only: the built-in Källa handbook knowledge base is still brought up to date with each release, and platform
administrators still see it, read-only, under *Knowledge bases*. The save bar says "The assistant and Help can search
the handbook" or "The assistant and Help stop searching the handbook".

## What you can do here

The tasks below are done on the *Settings* page and need the *Platform administrator* role.

### Change a setting

Changing a setting on the *Settings* page changes it for everyone the section concerns.

1. Open *Settings* under *Administration* in the side menu. The *Chat* section opens.
2. Select the section in the list, or in *Section* on a phone. Its form opens on the right.
3. Change the field. The save bar appears with the number of unsaved changes.
4. Select *Save changes*. The notice names the section, such as "Search saved".
5. If a message appears under a field instead, correct the value and select *Save changes* again.

### Change a prompt text

Changing a prompt text changes the answers of every assistant from the next question.

1. Open *Settings*, then *Prompt texts*.
2. Edit the text in its field. The badge *Changed* and *Reset to default* appear under it.
3. Select *Save changes*. The notice "Prompt texts saved" shows.
4. Ask an assistant a question on its test panel to see the effect.
5. To undo, select *Reset to default* under the text, then *Save changes*.

### Switch the admin assistant on or off

Switching the admin assistant on gives every user of the admin UI the *Assistant* button in the top bar.

1. Open *Settings*, then *Admin assistant*.
2. Choose a *Model* and a *Ceiling*. The save bar says "The Assistant button appears in the top bar".
3. Select *Save changes*. The notice "Admin assistant saved" shows.
4. To switch it off, select *Switch off*, then *Save changes*. The save bar says "The assistant switches off for
   everyone".

## When something looks wrong

The questions below are the ones people ask about the *Settings* page.

### Why does saving say someone else changed this?

"Someone else changed this while you were working." on the *Settings* page means another platform administrator saved
a section, any section, after you opened yours
([concurrent_change](../reference/error-codes.md#concurrent_change)). All sections are stored together, so even a save
of another section counts. Your changes stay in the form: copy them, reload the page, and make them again.

### Why is a model refused when a settings section is saved?

A model is refused on the *Settings* page when it is not a model of the right kind that the AI gateway offers in the EU
or on the organisation's own servers
([settings_model_residency](../reference/error-codes.md#settings_model_residency)), when the gateway does not list it
right now ([model_not_listed](../reference/error-codes.md#model_not_listed)), or when the gateway cannot be reached to
check it ([gateway_unavailable](../reference/error-codes.md#gateway_unavailable)). Check the model on the *Models* page,
choose another, or try again later.

### Why did a role change not reach a user?

A change in *Role groups* on the *Settings* page applies when the user signs in next; a user who is signed in keeps the
roles they had. Ask the user to sign out and in again. If the role still does not come, check the group's name in the
list: it must start with `rag-` or be an Entra object id, and match the group the user is a member of.

## Related

- [Platform settings](../reference/settings.md): every setting with its limits and default.
- [Models, Models tab](platform-models-list.md): the models the model settings choose from.
- [Models, Embedding tab](platform-models-embedding.md): embedding profiles.
- [Assistant, Build tab](assistant-build.md): an assistant's own settings, which override the platform's.
- [Audit log](audit.md): every saved setting with its values before and after.
- [Error codes and messages](../reference/error-codes.md) and [Cross-rules](../reference/v-rules.md).
- [Runbook](../../docs/runbook.md): host politeness.
- [The admin assistant](../../docs/admin-assistant.md): what it sends to the model, its limits and metrics, and what
  to check when questions fail.
