---
title: Source
kind: page
route: source
policy: read
topics: [sources, knowledge-bases, processing]
also: [source page, website, address list, upload source, fetch now, pause a source, schedule, crawl, processing, källa, källor, webbplats, adresslista, hämta nu, pausa källa, schema, webbkrypning, bearbetning, körning, karantän, ingen hämta nu-knapp, hämtningen misslyckades, väntar på beslut om borttagning, bekräfta påverkan, starta källan igen, återuppta källan, ändra källa med filer, ändra informationsklass på filer]
since: 0.13.0
generated: false
---

# Source

The *Source* page in the admin UI shows one source of a knowledge base: what it fetches and when, how its documents are
processed, its runs and files, and what is held back.

## What it is for

A source is where a knowledge base's documents come from: a *Website* followed from its start addresses, an
*Address list* of exact pages, or *Files* that people upload. A source's page opens from its row on the knowledge base's
*Content* or *Overview* tab, and its breadcrumb leads back to the knowledge base.

The page reads from the top down. The header has the source's actions: *Fetch now* and *Pause* for a website or an
address list, *Upload files* and *Edit* for an upload source, and *Delete…* in the ⋯ menu. *Settings* says what a website or an
address list fetches and when it is fetched again. *Processing* names how the documents are turned into searchable
passages, with *Edit processing*. *Runs* lists every fetch, newest first, each a link to the run's page with its
documents and failures. An upload source then has its *Files* card. *Personal data* reports the documents the
personal-data check flagged, and *Held and quarantined* lists documents kept from removal and files in which the virus
scan found malware.

While a run is going, a line under the header shows its progress, as a link to the run, and the *Runs* list updates by
itself.

## Who sees it

Every role of the admin UI opens the *Source* page of the sources of its departments; the sources of a knowledge base
shared by another department are not opened. Each row of the table is one role and what it can do on the page.

| Role | On the Source page |
|---|---|
| *Platform administrator* | Fetches, pauses, edits and deletes the source, edits its processing, uploads files, decides on personal data, releases kept documents, restores removed files. |
| *Department administrator* | Fetches, pauses, edits and deletes the source, edits its processing, uploads files, decides on personal data, releases kept documents. |
| *Editor* | Fetches, pauses, continues, cancels runs, edits the source and uploads files; cannot delete, edit processing or decide on personal data. |
| *Processing editor* | Edits the processing; otherwise reads the page. |
| *Reviewer* | Reads the page. |
| *Skill editor* | Reads the page. |
| *Read access* | Reads the page. |

The *Platform administrator* and *Department administrator* roles also continue and cancel runs.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Source* page shows the header with its badges and buttons, the paused banner when it applies, and the cards
*Settings* (not for an upload source), *Processing*, *Runs*, *Files* (only for an upload source), *Personal data* and
*Held and quarantined*. Each part has a section below; the drawers and dialogs the page opens follow their buttons.

### Badges in the header

The header of a *Source* page shows the source's name and badges with its type (*Website*, *Address list* or *Files*) and
its information class, such as *Public*. A source's class is never higher than its knowledge base's. *Paused* is added
while the source's scheduled fetches are stopped, and *Not open to everyone* when its website isn't open to everyone.

### Paused

*Paused*, a yellow badge in the header of a *Source* page, means the source is not fetched on schedule. A banner under
the header says "The source is paused: it is not fetched on schedule until you resume it. A fetch that is already running
finishes." While paused, *Fetch now* and *Continue* are not offered, since the admin API refuses both
([source_paused](../reference/error-codes.md#source_paused)), and *Resume* is the header's main button. The source's
documents stay searchable.

### Resume

*Resume*, in the header of a paused *Source* page, puts the source back on its schedule; the notice "The source runs on
schedule again." shows. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles. When
someone else changed the source meanwhile, the page reloads it and says "Someone else changed the source. It has been
reloaded; try again."

### Fetch now

*Fetch now*, in the header of a website's or an address list's *Source* page, starts a fetch at once, whatever the
schedule; the notice "Fetching has started." shows and the run appears under *Runs*. "A fetch is already running." means
one was going; no second one starts. It is shown to the *Platform administrator*, *Department administrator* and
*Editor* roles while the source is not paused.

### Pause

*Pause*, beside *Fetch now* in the header of a *Source* page, stops the source's scheduled fetches, at once and without a
dialog; the notice "The source is paused." shows. A fetch already running finishes. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles for a website or an address list; an upload
source has no schedule and cannot be paused
([source_not_pausable](../reference/error-codes.md#source_not_pausable)).

### Upload files

*Upload files*, in the header of an upload source's *Source* page, opens the file picker of the *Files* card, the same
as *Choose files* there. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles.
The chosen files are listed in the card and sent with its *Upload* button.

### Continue

*Continue*, in the header of a website's *Source* page, goes on with the latest run from the pages it left open or failed,
and follows their links, without starting again from the start addresses. It shows only when that run ended with pages
left, for example at the page limit, when no run is going and the source is not paused. "The run is being continued."
confirms it ([run_not_continuable](../reference/error-codes.md#run_not_continuable)). It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Cancel run

*Cancel run*, in the header of a *Source* page while a run is going or waits for a deletion decision, stops that run. The
dialog *Cancel this run?* says that its queued and running jobs are cancelled, that a document in progress is not saved,
that what it already saved stays, and that the next scheduled run or *Fetch now* starts a new one. *Keep running* closes
the dialog. After *Cancel run* the button reads "Cancelling the run…" and then "The run was cancelled." shows. A run that
has ended meanwhile gives [run_not_active](../reference/error-codes.md#run_not_active). It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Not open to everyone…

*Not open to everyone…*, in the ⋯ menu of a website's or an address list's *Source* page, marks a source that was added as
an open website. It is for a website that needs a sign-in, or lets in only some networks or servers. The drawer
*The website isn’t open to everyone* asks *Who can read these pages today?* and the two confirmations, as the *Add source*
drawer does for a new source; *Mark as not open to everyone* saves them. The mark can't be taken back, and the menu item is
gone afterwards. It is shown to the *Platform administrator* and *Department administrator* roles.

A source with pages that are stored as *Public*, or are on their way to be, can't be marked
([closed_fetched_lower](../reference/error-codes.md#closed_fetched_lower)). Raise the information class of its
knowledge base, and then of the source, to *Internal* or higher: every page is then fetched and stored again with the
new class, and meanwhile the mark is refused with
[closed_fetching_again](../reference/error-codes.md#closed_fetching_again). When the source's page no longer says that
documents are stored with the old class, the source can be marked. Pages that the website no longer has are removed in
that fetch and gone for good 14 days later, and until then they still count.

The pages that a source has when it is marked stay, and go on answering. When a platform administrator has approved the
website, every page is fetched once more, because such a website shares nothing that it has fetched with other sources.
That fetch starts within a minute. A website that is only fetched at night waits for the night.

### Another website in a source that isn't open to everyone

Changing a source that is marked *Not open to everyone* with *Edit* works as for any source, as long as it stays on its
website. A new website in *Start addresses*, *Addresses* or *Only include* is a new decision: the readers and the owner's
agreement were given for the old one. It needs the *Platform administrator* or *Department administrator* role
([closed_host_manage_only](../reference/error-codes.md#closed_host_manage_only)), the drawer says so before it is saved, and
MCP clients can't search the knowledge base until a platform administrator allows it again. Nothing is fetched for the
source until a platform administrator has approved it again, also not from the websites it had. Taking a website out needs
nothing extra.

### Approval

*Approval*, a card on the *Source* page of a website that isn't open to everyone, says whether Källa may fetch it. A
platform administrator approves the source's websites, how Källa gets in, who can read the pages and the owner's agreement,
for 12 months. Its badge has five values:

| Badge | What it means |
|---|---|
| *Waits for approval* | Nobody has approved the website. Nothing is fetched, checked or previewed. Pages it already has go on answering for 90 days after the source was marked. |
| *Waits for a new approval* | A website has been added since the approval. Nothing is fetched until it is approved again. |
| *Approved* | The website is fetched as any source. *Ends soon* shows for the last 30 days, and *Home* reminds the administrators. |
| *Approval ended* | The twelve months are over, or a platform administrator ended it. Nothing is fetched, also not in a run that was going, and nothing is removed. The pages answer for 90 days more. |
| *Out of the answers* | The 90 days have passed, or a platform administrator took the pages out. No search, assistant, MCP client or link gives the pages, and the admin UI doesn't show their text. They are kept, and a new approval brings them back at once. |

The card says the day the pages leave the answers. It also names who approved it, whether that was the same person who marked the source, who ended it, and who took the pages out of the answers. While the
website isn't approved, *Fetch now* and *Continue* are not shown
([closed_not_approved](../reference/error-codes.md#closed_not_approved)).

### Approve…

*Approve…*, or *Renew the approval…* when there has been one, on the *Approval* card, opens the drawer
*Approve the website*. It is shown to the *Platform administrator* role only. The drawer lists the websites, how Källa gets
in and who can read the pages. The owner's agreement is given again: who agreed, and when. Tick *I have checked the
websites, who can read the pages, and that the owner agrees* and select *Approve for 12 months*.

No other source can fetch an approved website, in any department. When other sources fetch it today, the drawer names
them under *Other sources fetch the website today*, and pages that are already public above that. Those sources stop
fetching it, and keep the pages they have. Tick *These sources stop fetching the website.* to go on. When another source has
come meanwhile, nothing is saved and the list is read again
([host_in_use](../reference/error-codes.md#host_in_use)).

### End the approval

*End the approval*, on the *Approval* card of an approved website, is for when the website's owner no longer agrees, for
example. It is shown to the *Platform administrator* role only. The fetching stops at once, also a run that is going. The
pages answer for 90 days more, unless *Take the pages out of the answers at once* is ticked in the dialog. Tick it when the
website's owner has withdrawn the consent. The pages are then out of every answer within seconds. They are kept, and only a
new approval brings them back. Deleting the source removes them for good.

### Take the pages out of the answers…

*Take the pages out of the answers…*, on the *Approval* card, does the same afterwards: when the approval has ended or run
out and the pages still answer, or when nobody has approved the website yet. It is shown to the *Platform administrator* role
only ([closed_approval_in_force](../reference/error-codes.md#closed_approval_in_force)). The card then says who did it and
when. Titles and addresses of the pages stay in the lists of documents and runs, but not their text
([closed_withheld](../reference/error-codes.md#closed_withheld)).

### Preview pages

*Preview pages*, on the *Approval* card of an approved website, shows what Källa reads on one to five of its addresses. It
is shown to the *Platform administrator* and *Department administrator* roles. Nobody else can preview the website or
read a preview of it ([closed_preview_manage_only](../reference/error-codes.md#closed_preview_manage_only)), and each
preview is in the audit log.

### A website that belongs to another source

The yellow line "… belongs to a website that isn’t open to everyone, so this source no longer fetches it" on a *Source*
page means that the website has been approved for another source. The pages this source has from it stay, and go on
answering. Nobody else decides what happens to them: take the website out of the source's addresses with *Edit* to
remove them, or ask a platform administrator about the other source. A new source, or a change of one, can't add the
website ([host_reserved](../reference/error-codes.md#host_reserved)).

### Who can read the pages

*Who can read the pages*, *The website’s owner agreed* and *Confirmed by*, in the *Settings* card of a *Source* page, show
the answers that marked a website as not open to everyone: its readers, who agreed that Källa reads it and when, and who
confirmed it in Källa and when. An open website doesn't have these lines. The answers can't be changed. A website whose
readers have changed since, so that not everyone who works here can read it any more, must be taken out with *Delete…*.

### Delete

*Delete…*, in the ⋯ menu of a *Source* page, deletes the source; the ⋯ menu is shown only to the *Platform administrator*
and *Department administrator* roles, and the source can be deleted at any time.

### Delete the source?

*Delete the source?* is the dialog *Delete…* opens on a *Source* page. It says that the source's documents leave the
search at once and are then removed for good, with their number, and that this cannot be undone. *Delete* is greyed out
until the source's name is typed in the field the dialog asks for. After it, the notice "The source … has been deleted."
shows and the knowledge base's page opens. *Cancel* closes the dialog.

### Settings

*Settings*, the first card of a website's or an address list's *Source* page, shows what the source fetches:
*Start addresses* (a website) or *Addresses* (an address list), and the fields described below. An upload source has nothing to fetch and no
*Settings* card; its *Edit* is in the header. *Edit*, at the bottom of the card, opens the *Edit source* drawer for the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Sitemaps

*Sitemaps*, in the *Settings* card of a website's *Source* page, lists the sitemap addresses added to the source. It
shows only when there are some; the website's robots.txt and /sitemap.xml are always tried as well.

### Fetch pages with

*Fetch pages with*, in the *Settings* card of a *Source* page, shows *HTTP* or *A browser (JavaScript)*. A browser is
slower and is for websites that build their pages with JavaScript.

### Maximum number of pages

*Maximum number of pages*, in the *Settings* card of a website's *Source* page, is how many pages one fetch may take in;
a fetch that reaches it stops adding pages, and *Continue* can go on from there. It is changed with *Edit*, as a whole
number from 1 to 1,000,000.

### Fetched again

*Fetched again*, in the *Settings* card of a *Source* page, says when the source is fetched on schedule, in Swedish time,
such as *Every night at 02:00*. "(the platform default)" after it means the source follows the platform's default for its
type, which a platform administrator sets, also when that changes later.

### Next scheduled fetch

*Next scheduled fetch*, in the *Settings* card of a *Source* page, gives the date and time of the next scheduled fetch;
each source starts a fixed while after the scheduled time. "Due now" means it is about to start, and "None: the source is
paused" that no fetch is scheduled.

### Demoted

*Demoted*, in the *Settings* card of a website's *Source* page, lists the patterns whose pages rank lower in the search,
each with its factor, as in www.example.org/archive/** ×0,5. It shows only when there are some, and they are set with
*Demote* in the *Edit source* drawer.

### Edit

*Edit*, at the bottom of the *Settings* card of a *Source* page, opens the *Edit source* drawer with the source's name,
information class, addresses, *Fetch pages with*, *Fetch again* and, for a website, *Sitemaps*, *Only include*, *Skip*,
*Demote*, *Maximum number of pages* and *Maximum number of link steps from a start address*. Each takes the same values
as when the source was added. It is shown to the *Platform administrator*, *Department administrator* and *Editor*
roles.

### Edit an upload source

*Edit*, beside *Upload files* in the header of an upload source's *Source* page, opens the *Edit source* drawer with what
a source with files has: its name, its information class and, in a *Public* knowledge base, *If a document may contain
personal data*. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles. To replace or
delete a file, use the *Files* card. The handbook's own source can't be edited.

To raise the information class of a knowledge base with files, raise the knowledge base first, with *Edit name and
contact* on its page, and then the files with *Edit* here. The files keep their old class until you do.

### Name of the source

*Name of the source*, in the *Edit source* drawer, is the source's name; it is required ("Enter a name for the source.")
and can be at most 200 characters.

### Information class

*Information class*, in the *Edit source* drawer, offers the knowledge base's class and the lower ones: "At most the same
as the knowledge base." A higher class is refused
([source_above_collection](../reference/error-codes.md#source_above_collection)).

The class decides how the documents are stored, so with another class, higher or lower, every document is stored again,
and saving says so first. It starts within a minute, and a run that is going is stopped. Answers use a document's old
copy until the new one is ready, and what was stored with the old class is then removed, after the same delay as other
deleted content.

- **Files** are processed again, and nobody needs to upload them again. That takes about as long as when they were
  uploaded and uses the embedding model as much.
- **A website or an address list** is fetched and processed again, which takes about as long as the first fetch and uses
  the embedding model as much. A website that is only fetched at night waits for the night, and a paused source until it
  is resumed. The settings for reading the website's pages come along; a parse rule belongs to one class, so a rule made
  for the old one is made again for the new one.

### Documents with the old information class

"12 documents are still stored with the information class the source had before", under the header of a *Source* page,
counts the documents that the source's new class has not reached yet. The number goes down as they are fetched again,
or for files processed again, and the line is gone when none is left. A page that the website no longer has is removed
instead. A page that couldn't be fetched stays in the number until a later fetch succeeds; *Fetch now* tries again at
once. A file whose processing failed is tried again once a night. One that can no longer be read from the store stays in
the number, and goes on answering, until it is replaced or deleted.

### Only include

*Only include*, in the *Edit source* drawer of a website, limits the website to the pages that match its patterns, one
per line; empty means the whole website. A changed pattern changes which documents the source holds, so saving shows its
impact first.

### Skip

*Skip*, in the *Edit source* drawer of a website, leaves out the pages that match its patterns, one per line; *Skip* wins
over *Only include*. Like *Only include*, a change shows its impact before it is saved.

### Demote

*Demote*, in the *Edit source* drawer of a website, makes the pages that match a pattern rank lower in the search without
removing them. Write one pattern per line, such as www.example.org/building/**/archive/**, and after a space a factor
between 0 and 1; without a factor 0,5 applies. A wrong line gives "Enter one pattern per line, optionally followed by a
factor between 0 and 1, for example 0,5." A change only affects ranking, so it needs no impact confirmation.

### Maximum number of link steps from a start address

*Maximum number of link steps from a start address*, in the *Edit source* drawer of a website, is how many links away
from a start address a page may be, a whole number from 0 to 50; 10 by default.

### If a document may contain personal data

*If a document may contain personal data*, in the *Edit source* drawer, appears only for a source in a *Public*
knowledge base. *Keep it out of the search until someone has looked at it* holds a flagged document back until it is
cleared; *Make it searchable and show it in the report (personal identity numbers are always kept out)* lets it into the
search and lists it in the *Personal data* card. A change applies as each document is next processed.

### Save and Save anyway

*Save*, at the bottom of the *Edit source* drawer, first works out what the change does. A change to the addresses or
the scope shows *The change affects what is fetched*: how many documents the source has, of which those that end up
outside are removed at the next fetch, whether addresses are recognised in a new way, whether every page is fetched
again, and which assistants are affected. Another information class is shown in the same way, for files under *The change
affects the files*. The button then reads *Save anyway*, which saves. Otherwise the change is saved at once. The notice
"The source has been saved. The change applies from the next fetch." shows, or for files "The source has been saved."
After another information class it says that the documents are stored again. A scope
change saved without its impact is refused ([impact_not_confirmed](../reference/error-codes.md#impact_not_confirmed)); a
refused value shows under its field ([source_settings_invalid](../reference/error-codes.md#source_settings_invalid)).

### Cancel

*Cancel*, at the bottom of the *Edit source* and *Edit processing* drawers, closes the drawer without saving anything.

### Processing

*Processing*, a card of the *Source* page, names the processing the source's documents go through and its
*Published version*. *Draft: version* and a number after it means a change is planned but not confirmed. The card lists
the processing's settings, such as *Passage length (tokens)*, *Overlap between passages (percent)*,
*Text recognition in scanned documents* and *Tables*. A processing can be shared by several sources, and a change applies
to all of them.

### Published version

*Published version*, in the *Processing* card of a *Source* page, is the number of the processing's version that the
documents are processed with now. Each confirmed change publishes a new version; an earlier one can be restored from the
change's *Publication* page.

### Topics

*Topics*, in the *Processing* card of a *Source* page, lists the processing's topic rules in words, each after its
topics, or "No topics". It is read-only: *Edit on the Topics tab* opens the knowledge base's *Topics* tab, where topics are
added and removed.

### Edit processing

*Edit processing*, in the *Processing* card of a *Source* page, opens a drawer with the processing's settings: "The change
applies to every source that uses the processing. You see the plan before anything is processed again." Number fields
give their range, such as "From 200 to 800." for *Passage length (tokens)* and "From 0 to 30." for the overlap; other
fields are choices, such as *Automatic*, *Always* or *Off*. When the processing is the platform's shared one and you are
not a platform administrator, publishing gives the knowledge base its own copy. It is shown to the
*Platform administrator*, *Department administrator* and *Processing editor* roles.

### Publish

*Publish…*, at the bottom of the *Edit processing* drawer, works out a plan for the change and opens its *Publication*
page, where the plan shows how many documents are processed again, what it takes and costs, and where it is confirmed.
Nothing is processed before *Confirm* there. A value that does not fit gives "Enter a whole number." or the reason
([pipeline_params_invalid](../reference/error-codes.md#pipeline_params_invalid)).

### Runs

*Runs*, a card of the *Source* page, lists the source's runs, newest first, each a link to its run page. Before the first
it says "No run yet. Choose Fetch now." *Show more* loads older runs.

### Started

The *Started* column of the *Runs* card on a *Source* page shows when each run started.

### State

The *State* column of the *Runs* card on a *Source* page shows each run's state: *Running*, *Done*, *Done with remarks*,
*Failed*, *Waiting for a deletion decision* or *Cancelled*. [Run states](../reference/run-states.md) explains each; a run
waiting for a deletion decision is decided on its run page.

### Result

The *Result* column of the *Runs* card on a *Source* page counts what each run did, as "13 added, 0 changed, 0 removed",
and in red how many documents failed, as a link to the run's page, where each failure has its reason.

### Files

*Files*, a card of an upload source's *Source* page, is the source's file list, the same card as on the knowledge base's
*Content* tab: the upload area, the summary, and the list with search, sort, filters and the row menus.

### Search by name or folder

*Search by name or folder*, in the *Files* card of an upload source's page, narrows the list to the files whose name or
folder contains the text. "No files match." means none does.

### Sort by

*Sort by*, in the *Files* card of an upload source's page, orders the files by *Name* (grouped under their folders, the
default) or *Newest*.

### Select all

*Select all*, in the *Files* card of an upload source's page, ticks every file loaded so far, so that they can be removed
together. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles.

### Retry failed

*Retry failed*, in the *Files* card of an upload source's page, processes every failed file again and shows "The failed
files are being processed again." It is shown to the roles that may upload while a file has failed.

### Show removed

*Show removed*, in the *Files* card of an upload source's page, switches the list to the removed files and back; with no
removed file it says "No removed files." Every role sees it; only a *Platform administrator* can restore.

### Restore

*Restore*, on a removed file's row in the *Files* card, brings the file back within 14 days of its removal, after the
dialog "Restore …?"; a fetch starts and the document returns to the search. Only a *Platform administrator* sees it
([file_not_restorable](../reference/error-codes.md#file_not_restorable)).

### Show more

*Show more*, under a list of the *Source* page (runs, files, kept documents or quarantined files), loads the next part of
that list. It is shown while the list has more.

### Personal data

*Personal data*, a card of the *Source* page, is the web editors' list of the source's documents with personal data, for
every source in a *Public* knowledge base, whichever choice its setting *If a document may contain personal data* has.
Outside a public knowledge base it says "Applies only to public knowledge bases.". It lists the documents held back,
flagged, waiting for the name check or rejected, then the searchable documents that are flagged, each with its decision. With
nothing to list it says "No documents with personal data." With documents it is folded, titled with the counts, as in
"Personal data (50 documents, 4 not reviewed)", the documents not reviewed first.

### Only not reviewed

*Only not reviewed*, a filter at the top of the *Personal data* card on a *Source* page, keeps the flagged documents that
have no decision: the ones the web editors still have to work through. It is the same rule as the personal-data item of
*Needs attention* on *Home*, so the two count the same documents. A document held while its names are checked is left
out: it waits for Källa, not for a person. With the filter on and nothing left, the card says "Every flagged document has
a decision."

### Document

The *Document* column of the *Personal data* card on a *Source* page shows each reported document's title, or its file
name or address. There is no document page, so the names are plain text.

### Flagged for

The *Flagged for* column of the *Personal data* card on a *Source* page names the kinds of personal data that made the
document flagged, such as *Personal identity numbers* or *Phone numbers*. It is empty for a document listed without a
flag, such as one held while its names are checked.

### Personal data found

The *Personal data found* column of the *Personal data* card on a *Source* page counts each kind of personal data found
in the document, as "Phone numbers: 2". It never shows the data itself; *Show highlights* does, for the roles that may
decide.

### Decision

The *Decision* column of the *Personal data* card on a *Source* page shows each document's decision: *Approved*, *False
positive* or *Rejected*, with who decided and when, and for a false positive the kinds that were wrong, as "Wrong: Phone numbers". A
flagged document with no decision shows *Not reviewed*; one held while its names are checked shows "Waiting for the name
check". A later version flagged with more personal data than the version decided on removes the decision, and the
document is *Not reviewed* again; a *Rejected* document stays rejected whatever a later version holds. The *State* column
beside it shows *Searchable*, or *Kept out of the search* for a document held back.

### Approve and False positive

*Show highlights*, *Approve*, *False positive* and *Reject*, on a row of the *Personal data* card that is *Not
reviewed*, work as on the knowledge base's *Documents* tab: the first shows the text with each finding marked; *Approve*
says the personal data is real and may be shown; *False positive* says what was found is not personal data, with the
wrong kinds ticked; *Reject* keeps the document out of the search in every knowledge base until someone approves it or
marks it as a false positive, and for a page of a website source offers to stop fetching it. A *Rejected* row offers
*Show highlights*, *Approve* and *False positive* as the undo, and an *Approved* or *False positive* row offers *Show
highlights* and *Reject*, to correct a wrong decision. Each decision needs a reason of at least 10 characters ("Write at
least 10 characters.", [reason_too_short](../reference/error-codes.md#reason_too_short)), recorded in the audit log.
They are shown to the *Platform administrator* and *Department administrator* roles.

### Show highlights

*Show highlights*, on a row of the *Personal data* card, opens a side panel with the document's text and each finding
marked with its kind. Opening it is recorded in the audit log.

### Held and quarantined

*Held and quarantined*, the last card of the *Source* page, has two parts. *Kept documents* lists documents that were
kept when a removal was stopped: "They are not removed even if they are not found." Each shows when and by whom it was
kept and when it was last seen; "No kept documents." when there are none. *Quarantine* lists files in which the virus
scan found malware, never downloadable, with the *Finding*, when it was *Detected* and the date it is *Deleted on*: it
leaves the list at the nightly clean-up on that date or the night after (30 days after it was found, unless the
platform's *Retention* settings say otherwise). "No files in quarantine." when there are none.

### Release all

*Release all*, under *Kept documents* on a *Source* page, releases every kept document. The dialog
*Release the kept documents?* says that documents that are not found are proposed for removal again at the next run;
after *Release all* the notice "The documents have been released and are checked again at the next run." shows. It is
shown to the *Platform administrator* and *Department administrator* roles while there are kept documents.

## What you can do here

The tasks below are done on a source's page. Fetching, pausing and editing need the *Platform administrator*,
*Department administrator* or *Editor* role.

### Fetch a website now

1. Select *Fetch now* in the header. The notice "Fetching has started." shows.
2. Follow the progress line under the header, or select the new row under *Runs*. The run page opens.

### Pause and resume a source

1. Select *Pause* in the header. The notice "The source is paused." shows, with the badge *Paused* and the banner.
2. To start the schedule again, select *Resume*. The notice "The source runs on schedule again." shows.

### Change what a website fetches

1. Select *Edit* in the *Settings* card. The *Edit source* drawer opens.
2. Change the addresses, *Only include*, *Skip* or the limits.
3. Select *Save*. If *The change affects what is fetched* appears, read how many documents may be removed and which
   assistants are affected.
4. Select *Save anyway*. The notice "The source has been saved. The change applies from the next fetch." shows.

### Change the processing

Changing the processing needs the *Platform administrator*, *Department administrator* or *Processing editor* role.

1. Select *Edit processing* in the *Processing* card. The drawer opens.
2. Change the settings.
3. Select *Publish…*. The *Publication* page opens with the plan; confirm it there.

### Delete a source

Deleting needs the *Platform administrator* or *Department administrator* role, and cannot be undone.

1. Select the ⋯ button in the header, then *Delete…*. The dialog *Delete the source?* opens.
2. Type the source's name in the field. *Delete* is no longer greyed out.
3. Select *Delete*. The notice "The source … has been deleted." shows and the knowledge base's page opens.

## When something looks wrong

The questions below are the ones people ask about a source's page. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Fetch now button?

*Fetch now* is shown only to the *Platform administrator*, *Department administrator* and *Editor* roles, only for a
website or an address list, and not while the source is paused: select *Resume* first. An upload source is fetched each
time files are uploaded, and has *Upload files* instead. A website that isn't open to everyone has no *Fetch now* while it
isn't approved: the *Approval* card says what it waits for.

### Why did the last fetch fail?

A run marked *Failed* under *Runs* has its reasons on its run page: select the row. Common reasons are a website that
does not answer, addresses outside the source's scope, and pages that robots.txt does not allow. Each reason is explained
in [Failure reasons](../reference/failure-reasons.md). Three failed runs in a row also raise an item on *Home*.

### What happens when a website starts to ask for a sign-in?

Källa does not sign in, and it does not take the sign-in page for content. A page that shows a sign-in form, or sends
the visitor to one, is listed in the run as *Failed* with the reason "Sign-in page found", or as *Skipped* because "The
address redirects for now to a page outside the source". The document keeps the text from the last good fetch, so the
answers still use it, and the pages reached from that page are kept too. When the website opens again, the next run goes
on as before.

The text does get old while the page is closed. A page that could not be read in four runs in a row, over at least 14
days, is removed like any other page that keeps failing; when many are, the run waits for a decision. Before that, ask
the website's owner to let the crawler in, or take the closed part out under *Skip*. A sign-in page is recognised by its
password field on a page with little other text. A page with a sign-in box beside its content is read as usual, but a
sign-in that asks only for a user name at first, or shows only buttons such as BankID, can be missed: check a document
that suddenly holds a sign-in text.

If the website shows its sign-in page also where its robots.txt should be, nothing is fetched from it until it answers
with its rules or says that there are none, and nothing is removed.

### Why does a run wait for a deletion decision?

A run in the state *Waiting for a deletion decision* found that many of the source's documents are gone, more than the
platform removes without asking. Nothing is removed until someone decides on the run's page: keep the documents, which
then show under *Kept documents*, or remove them. The decision needs the *Platform administrator* or
*Department administrator* role.

### Why does saving ask me to confirm the impact?

*The change affects what is fetched* appears when a change to the addresses, *Only include*, *Skip* or the limits changes
which documents the source holds, or the way pages are fetched. Documents that end up outside are removed at the next
fetch, and the assistants listed lose them. Select *Save anyway* to save, or *Cancel* to keep the source as it is.

## Related

- [Knowledge base, Content tab](collection-content.md): the sources and the uploaded files.
- [Knowledge base, Overview tab](collection-overview.md): adding a source and its fields.
- [Knowledge base, Documents tab](collection-documents.md): every document and its personal-data state.
- [Publication](publication.md): the plan and confirmation of a processing change.
- [Run states](../reference/run-states.md) and [Failure reasons](../reference/failure-reasons.md).
- [Cross-rules: V25](../reference/v-rules.md#v25-source-settings) and
  [V28](../reference/v-rules.md#v28-deletion-decisions).
- [Error codes and messages](../reference/error-codes.md).
