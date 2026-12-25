---
title: Knowledge base, Overview tab
kind: page
route: collection?tab=overview
policy: read
topics: [knowledge-bases, sources, costs]
also: [knowledge base overview, publish a knowledge base, add a source, add a website, crawl, delete a knowledge base, move a knowledge base, gateway key, kunskapsbas, publicera kunskapsbas, lägg till källa, webbplats, adresslista, ta bort kunskapsbas, byta förvaltning, kontaktperson, AI-nyckel, kostnad, kom igång, ingen publiceringsknapp, kan inte ta bort kunskapsbasen, inte sparad, flytta kunskapsbas, flytta till annan förvaltning]
since: 0.13.0
generated: false
---

# Knowledge base, Overview tab

The *Overview* tab of a knowledge base's page sums up the knowledge base, and the page header above it holds the
knowledge base's actions: *Publish* or *Add content*, and the ⋯ menu.

## What it is for

The *Overview* tab is where a knowledge base's page opens. Four tiles show at a glance how many documents can be
searched, when the sources were last fetched, the latest search quality and which assistants use the knowledge base.
Under them come the contact, the *Get started* checklist while there are steps left, the sources, the AI gateway key
the knowledge base's processing runs as, what the processing has cost in the last 30 days, and the documents most often
cited in answers that people rated.

The header above the tabs belongs to every tab of the knowledge base's page, and its actions are described here: the
badges, *Publish*, *Add content* with the *Add source* drawer it opens, and the ⋯ menu with *Edit name and contact*,
*Change department* and *Delete…*. The other tabs are *Content*, *Documents*, *Topics*, *Quality* and *Sharing*, each
with a page of its own in the handbook. A dot before a tab's name marks something to do there: a source whose last fetch
failed on *Content*, a missing or worse evaluation on *Quality*.

A knowledge base of another department that is shared with yours opens in a short form: the *Overview* and *Topics* tabs
only, read-only, with the owner, contact, information class and number of documents.

## Who sees it

Every role of the admin UI opens the *Overview* tab of the knowledge bases of its departments, and of those shared with
them; what each role may do differs. Each row of the table is one role and what it can do on the tab and in the header.

| Role | On the Overview tab |
|---|---|
| *Platform administrator* | Publishes, adds content, and uses the whole ⋯ menu, including *Change department* and *Delete…*. |
| *Department administrator* | Publishes, adds content, and uses *Edit name and contact* and *Delete…* in the ⋯ menu. |
| *Editor* | Adds content and uses *Edit name and contact*; cannot publish or delete. |
| *Processing editor* | Reads the tab; no header actions and no ⋯ menu. |
| *Reviewer* | Reads the tab; no header actions and no ⋯ menu. |
| *Skill editor* | Reads the tab; no header actions and no ⋯ menu. |
| *Read access* | Reads the tab; no header actions and no ⋯ menu. |

*Open the Costs page* is shown only to the *Platform administrator* and *Department administrator* roles, and
*Show the ratings* only to the roles that see the *Feedback* page. [Roles and policies](../reference/roles-and-policies.md)
lists the policies behind each role.

## What is on it

The *Overview* tab shows, from the top: the line "Not published: only visible in Test." while the knowledge base is not
published, the four tiles, the contact, *Get started*, the *Sources* table and the cards *AI gateway key*, *Cost* and
*Feedback on documents*. Each part has a section below, after the header's badges and buttons. The drawers that the
header opens follow at the end.

### Badges in the header

The header of a knowledge base's page shows its name, a badge with its information class, such as *Public*, and a badge
*Published* or *Not published*. A knowledge base that is not published works only in an assistant's test panel; the
published assistants in the apps do not search it. A knowledge base of another department shows the owning
department's name under its own and the badge *Shared* instead of the published state. *Not open to everyone* is added when one of its
sources is a website that isn't open to everyone.

### Publish

*Publish*, in the header of a knowledge base's page, makes the knowledge base available to the published assistants that
use it. It is shown to the *Platform administrator* and *Department administrator* roles while the knowledge base is not
published. It publishes at once, without a dialog, and the notice "… is published." shows; the badge turns to
*Published* and the button gives way to *Add content*. Nothing is checked first, so publish when the knowledge base holds
what the assistants need. A published knowledge base cannot be unpublished from the admin UI. A refusal, such as
"Someone else changed this while you were working."
([concurrent_change](../reference/error-codes.md#concurrent_change)), shows under the header.

### Add content

*Add content*, in the header of a knowledge base's page, opens the *Add source* drawer, where a website, a list of
addresses or an upload source for files is added. It is the header's main button once the knowledge base is published,
for the *Platform administrator*, *Department administrator* and *Editor* roles. An *Editor* also sees it on a knowledge
base that is not published, since the *Editor* role cannot publish. While *Publish* shows, *Add source* on the *Content*
tab opens the same drawer.

### Edit name and contact

*Edit name and contact*, in the ⋯ menu of a knowledge base's page, opens the drawer *Edit knowledge base* with the
knowledge base's own fields: *Name* (required, at most 200 characters), *Contact person* (at most 200 characters),
*Contact email* (at most 254 characters, an email address), *Information class* and *AI gateway key*. *Save* changes them
at once and shows "Saved."; *Cancel* closes the drawer. It is offered to the *Platform administrator*,
*Department administrator* and *Editor* roles.

A changed information class is checked against the sources, the knowledge bases and the assistants it affects, as the
hint under the field says. What stops it is listed under *Not saved* with the objects by name: a source with a higher
class ([collection_level_conflict](../reference/error-codes.md#collection_level_conflict)) or an assistant with a lower
class ([assistant_below_collection](../reference/error-codes.md#assistant_below_collection)). A knowledge base with a
website that isn't open to everyone only gets a higher class: the lower ones are greyed out
([closed_level_lowered](../reference/error-codes.md#closed_level_lowered)).

A higher class for the knowledge base does not change its sources: websites, address lists and files keep the class they
have. Raise each of them afterwards with *Edit* on its page ([Source](source.md)).

### Contact person

*Contact person*, in the *Edit knowledge base* drawer, is the name of the person or functional mailbox that answers for
the knowledge base, shown to the departments that may use it. It may be empty and can be at most 200 characters.

### Contact email

*Contact email*, in the *Edit knowledge base* drawer, is the contact's email address. It may be empty, can be at most 254
characters and must be an email address; otherwise *Save* is refused with the reason under the field.

### Save

*Save*, at the bottom of the *Edit knowledge base* drawer, saves the knowledge base's own fields at once and shows
"Saved."; nothing has to be published. When something stops the change, the drawer stays open and lists it under
*Not saved* with the objects by name. "Someone else changed this while you were working." means another person saved the
knowledge base after you opened the drawer ([concurrent_change](../reference/error-codes.md#concurrent_change)).
### AI gateway key

*AI gateway key*, in the *Edit knowledge base* drawer, chooses the key in the AI gateway that the knowledge base's
indexing and evaluation run as, so their cost lands on the key's team. The choices are the keys of the knowledge base's
department and *No key (charged to the platform’s owner team)*, which shows "Without a key, the calls are charged to the
platform’s owner team." A key that cannot be used is listed with "cannot be chosen" and its reason. The chosen key's
settings show read-only, with *Open the keys in the AI gateway*. A key that does not suit the knowledge base is refused
on *Save*, for example one of another department or one that is not active
([gateway_key_invalid](../reference/error-codes.md#gateway_key_invalid)) or one that does not allow the information
class or the embedding model ([gateway_key_residency](../reference/error-codes.md#gateway_key_residency),
[gateway_key_embedding_residency](../reference/error-codes.md#gateway_key_embedding_residency)).

### Change department

*Change department*, in the ⋯ menu of a knowledge base's page, moves the knowledge base to another department, for one
created under the wrong department; only a *Platform administrator* sees it. The drawer
*Move the knowledge base to another department* says that the history stays: costs and the audit log keep the department
they were recorded under.

### New department

*New department*, in the drawer *Move the knowledge base to another department*, lists the active departments other than
the current one; it reads "Choose a department" until one is chosen. Changing it, the owner team or the key drops a check
already made, so what is moved is what was checked.

### Owner team

*Owner team*, in the drawer *Move the knowledge base to another department*, lists the new department's teams once it is
chosen. Its only team is chosen for you, several teams must be chosen from ("Choose an owner team"), and a department
without teams gives "No owner team (the department has no teams)". Under it, *AI gateway key* offers the new department's
keys or none, with the hint "A key of the new department, or none. A published assistant needs one."

### Check what the move does

*Check what the move does*, at the bottom of the drawer *Move the knowledge base to another department*, works out the
move without making it. It is greyed out until a new department, and an owner team where there are several, is chosen.
The answer lists the sharing the move adds so that every assistant keeps working ("To keep every link working, the move
shares:"), or says "No sharing changes: every link keeps working as it is."; it also lists links that do not work today
and keys of other departments limited to the knowledge base. Sources that use a processing of the old department stop
the move until they are given another processing
([move_pipeline_department](../reference/error-codes.md#move_pipeline_department)).

### Move

*Move* replaces *Check what the move does* once the check has an answer, in the drawer
*Move the knowledge base to another department*. It moves the knowledge base, closes the drawer and shows "Moved to …"
with the new department's name. A move that was not checked first is refused
([move_not_confirmed](../reference/error-codes.md#move_not_confirmed)); what stops it is listed under *Not moved:*.

### Delete

*Delete…*, last in the ⋯ menu of a knowledge base's page, deletes the knowledge base; it is offered to the
*Platform administrator* and *Department administrator* roles. While an assistant uses the knowledge base, archived ones
included, or it has a source, the dialog *The knowledge base is still in use* opens instead, with "Used by: … Delete or
unlink them first." and "It has … source. Delete its sources first.", and only *Close*. Otherwise the dialog
*Delete the knowledge base?* opens.

### Delete the knowledge base?

*Delete the knowledge base?*, the dialog *Delete…* opens, says that the knowledge base's documents leave the search at
once and are then removed for good, that this cannot be undone, and that its name is free for a new knowledge base.
*Delete* in the dialog is greyed out until the knowledge base's name is typed in the field the dialog asks for. After
it, the notice "The knowledge base … has been deleted." shows and the *Knowledge bases* page opens. A refusal names what
still uses it ([collection_in_use](../reference/error-codes.md#collection_in_use)); *Cancel* closes the dialog.
### Close

*Close*, in the dialog *The knowledge base is still in use*, closes the dialog without deleting anything. The dialog
appears instead of the delete dialog while an assistant uses the knowledge base or it has a source: remove the knowledge
base from those assistants' drafts and publish them, delete the sources on their own pages, and try *Delete…* again.

### Documents

*Documents*, the first tile of the *Overview* tab, counts the knowledge base's searchable documents: not deleted, and
processed into the search. Under the number it says "searchable", or "none searchable yet" while the count is 0, for
example during the first fetch. The *Documents* tab lists every document, also those not searchable.

### Last fetch

*Last fetch*, the second tile of the *Overview* tab, shows when the latest run of any of the knowledge base's sources
ended (or started, while it runs) and its state, such as *Done* or *Failed*, with *Open the run* to its page. *Never*
means no source has been fetched yet, and "Could not be read." that the sources could not be loaded. When that run
failed, the tile has a coloured border and says "Needs attention: the last fetch failed."
[Run states](../reference/run-states.md) lists the states.

### Quality

*Quality*, the third tile of the *Overview* tab, titled “Quality (recall@10)”, shows the latest finished evaluation's
accuracy, from 0 to 1, and when it ran. *Not measured* means that no evaluation has finished; the *Platform administrator*,
*Department administrator* and *Editor* roles then get a link to the *Quality* tab, *Create test questions* or, when
test questions exist, *Run the evaluation*. When the latest run is 5 points or more below the run it was compared with,
the tile says "Needs attention: worse than the run before."

### Used by

*Used by*, the fourth tile of the *Overview* tab, counts the assistants that use the knowledge base and their
departments, and names each with a link to its page. An assistant that is not published yet is marked "(draft)", an
archived one "(archived)", and one of another department carries its department's name. With none it says "No assistant
uses the knowledge base yet." An archived assistant still counts, since it can be brought back.

### Contact

*Contact*, under the tiles of the *Overview* tab, names who answers for the knowledge base: the contact person and
email, shown to the departments that may use it. "No contact yet" means none is set.

### Add contact

*Add contact*, beside "No contact yet" on the *Overview* tab, opens the *Edit knowledge base* drawer, where
*Contact person* and *Contact email* are filled in and saved with *Save*. It is shown to the *Platform administrator*,
*Department administrator* and *Editor* roles.

### Get started

*Get started*, a card on the *Overview* tab, lists the steps from a new knowledge base to an assistant people can use,
each a link to where it is done and ticked when done: add a source, the first fetch, test questions, the evaluation,
publishing the knowledge base, creating an assistant, publishing it, and making it available in an app. The card shows
until every step is done, and the steps are worked out from what exists, so nothing is ticked by hand.

### Sources

*Sources*, a table on the *Overview* tab, lists the knowledge base's sources, one row each, linked to the source's page.
It shows only when the knowledge base has a source; the *Content* tab has the same table with *Add source*.

### Name

The *Name* column of the *Sources* table on the *Overview* tab shows each source's name; select the row to open the
source's page.

### Type

The *Type* column of the *Sources* table on the *Overview* tab shows each source's kind: *Website*, *Address list* or
*Files*.

### Last run

The *Last run* column of the *Sources* table on the *Overview* tab shows when the source's latest run ended, or started
while it runs, and its state, such as *Done* or *Failed*; "Not run yet" before its first run. The *Documents* column
beside it counts the source's searchable documents.

### State

The *State* column of the *Sources* table on the *Overview* tab is *Active*, or *Paused* for a source whose scheduled
fetches are stopped; a paused source is resumed with *Resume* on its page.

### AI gateway key card

*AI gateway key*, a card on the *Overview* tab, names the key in the AI gateway that the knowledge base's indexing and
evaluation run as. Without a key it says "Without a key, the calls are charged to the platform’s owner team." With one it
shows the key's name, its settings read-only, its budgets in the AI gateway when the gateway reports them, and
*Open the keys in the AI gateway*. A key that cannot be used shows the red badge *Unavailable* with the reason, and the
knowledge base's processing cannot call the gateway until the key is fixed or another is chosen with
*Edit name and contact*.

### Cost

*Cost*, a card on the *Overview* tab, shows what the knowledge base's model calls cost in the last 30 days, a fixed
period: the total in US dollars, then the parts *From the AI gateway* and *Estimated*, then *Indexing* and *Evaluation*.
With no calls it says "No model calls in this period." Only the owning department sees the card; *Open the Costs page*
shows the department's costs.

### From the AI gateway

*From the AI gateway*, under the total of the *Cost* card on the *Overview* tab, is the part of the cost that the AI
gateway reported for the calls. It is the figure used for internal charging.

### Estimated

*Estimated*, under the total of the *Cost* card on the *Overview* tab, is the part of the cost of calls that came back
without a cost from the AI gateway, priced from the model list instead. A line under the card counts those calls when
there are any.

### By step

*By step*, a table in the *Cost* card of the *Overview* tab, lists the cost per kind of model call, such as *Indexing* or
*Test question generation*, with *Calls*, *Tokens* and *Cost*. Without figures from the AI gateway for the key,
*See the key’s usage in the AI gateway* links to the gateway.

### Gateway

*Gateway*, a column of the *By step* table in the *Cost* card, shows the AI gateway's own cost per step for the knowledge
base's key. It appears only when the gateway reports figures for the key; a line under the table then gives the
gateway's total for the key, and says when other assistants or knowledge bases share the key, so that the figures
include theirs.

### Open the Costs page

*Open the Costs page*, under the *Cost* card of the *Overview* tab, opens the *Costs* page filtered on the knowledge
base's department, with every assistant and knowledge base of the department and their steps. It is shown to the
*Platform administrator* and *Department administrator* roles, the roles that see the *Costs* page.

### Feedback on documents

*Feedback on documents*, a card on the *Overview* tab, lists the knowledge base's documents that were cited in answers
people rated, most downvotes first, over every assistant that cites them. "A document counts each time an answer that
cited it was rated. A downvote may be about the answer, not the document." The card shows no question, answer or
comment. With no rated answer it says "No rated answer cited this knowledge base in this period." It shows the first ten
documents; *Show all* lists them all, at most 200, and *Download CSV* downloads the list.

### Period

*Period*, at the top of the *Feedback on documents* card on the *Overview* tab, chooses the days the card counts:
*Last 30 days*, the default, *Last 90 days* or *Last 12 months*. The *Cost* card beside it always shows the last 30 days.

### Document

*Document*, a column of the *Feedback on documents* card, is the cited document's title, linked to the *Documents* tab; a
deleted document shows "(deleted)".

### Downvotes

*Downvotes*, a column of the *Feedback on documents* card, counts the thumbs-down ratings of the answers that cited the
document in the chosen period. The list is sorted by it, most first.

### Upvotes

*Upvotes*, a column of the *Feedback on documents* card, counts the thumbs-up ratings of the answers that cited the
document in the chosen period.

### Show the ratings

*Show the ratings*, under a document's title in the *Feedback on documents* card, opens the *Feedback* page filtered on
that document and the card's period, where each rating can be read. It is shown to the roles that see the *Feedback*
page: *Platform administrator*, *Department administrator*, *Reviewer* and *Read access*.

### Owner

*Owner*, on the *Overview* tab of a knowledge base that another department shares with yours, names the owning
department. The tab then has one card, which says "… shares this knowledge base with your department. Your assistants
can use it; its sources and settings belong to …", and "Not published: only visible in Test." while it is not published.
Nothing can be changed there; ask the owning department's contact.

### Information class

*Information class*, on the *Overview* tab of a knowledge base shared with your department, shows its class. An
assistant that uses it needs at least that class. *Contact* beside it names the owning department's contact ("No contact
yet" when none), and *Documents* counts its searchable documents.

### Shared

*Shared*, a badge in the header of a knowledge base's page, means the knowledge base belongs to another department and is
shared with yours. Its page has only the *Overview* and *Topics* tabs and no ⋯ menu, and your department's assistants
may link it. The owning department decides on its *Sharing* tab who may use it.

### What do you want to fetch?

*What do you want to fetch?*, at the top of the *Add source* drawer, chooses the new source's type: *Website* (the
default: "A whole website or a part of it. Links are followed from the start addresses."), *Address list* ("Specific
pages. Only the addresses in the list are fetched; no links are followed.") or *Files* ("Files that you upload, for
example PDF or Word."). The fields below change with the type. A *Files* source holds uploaded files; "You upload files on
the source’s page once it has been created." Its button is *Save* instead of *Save and fetch*.

### Name of the source

*Name of the source*, in the *Add source* drawer, is the source's name in the admin UI. It is required ("Enter a name for
the source.") and can be at most 200 characters.

### Information class of a source

*Information class*, in the *Add source* drawer, is the source's class. It starts as the knowledge base's class and
offers only that class and the lower ones, as its hint says: "At most the same as the knowledge base." A higher class is
refused ([source_above_collection](../reference/error-codes.md#source_above_collection)).

### Start addresses and Addresses

*Start addresses*, in the *Add source* drawer for a *Website*, are where fetching starts: one per line, and links within
the same website are followed from them; at most 100. *Addresses*, for an *Address list*, are exactly the pages fetched,
one per line, at most 5,000. Each must start with http:// or https:// and be at most 2,048 characters; otherwise the
drawer says "Enter at least one address that starts with http:// or https://." and the admin API refuses the rest
([source_settings_invalid](../reference/error-codes.md#source_settings_invalid)).

### Is the website open to everyone?

*Is the website open to everyone?*, in the *Add source* drawer for a website or an address list, has two answers.
*Yes, anyone can open it* is chosen from the start, and then nothing more is asked. *No, not everyone can open it* is for
a website that needs a sign-in or lets in only some networks or servers, also when it lets Källa's server in. Källa has no
rights for each page, so everyone who can use the knowledge base gets answers from all of them. The answer therefore
brings rules: the source and its knowledge base can never be *Public*, their information class can only be raised, and
MCP clients can't search the knowledge base until a platform administrator allows it. It can't be taken back. Only the
*Platform administrator* and *Department administrator* roles can choose it
([closed_manage_only](../reference/error-codes.md#closed_manage_only)); an *Editor* adds open websites as before.

Such a website isn't checked, previewed or fetched from the drawer: *Save* adds the source, and it waits until a platform
administrator approves it on the source's page. An address on a website that is approved for another source can't be added
as an open one ([host_reserved](../reference/error-codes.md#host_reserved)).

### Who can read these pages today?

*Who can read these pages today?*, in the *Add source* drawer, is asked about a website that isn't open to everyone. Only
*Everyone who works here* can be saved. *Some departments or groups* is refused, because Källa can't limit an assistant to
some departments yet ([closed_readers_some](../reference/error-codes.md#closed_readers_some)). *It differs from page to
page, or I don’t know* is refused, because Källa can't follow different access rights for different pages
([closed_readers_mixed](../reference/error-codes.md#closed_readers_mixed)). Choose pages that everyone who works here can
read, and limit the source to them with *Only include*.

### Confirm, once

*Confirm, once*, in the *Add source* drawer, has the two things to confirm about a website that isn't open to everyone:
that everyone who can use the knowledge base gets answers from every page Källa's server can open, and that the website's
owner has agreed. *Agreed by* is the person or team that answers for the website, and *Date* the day they agreed, today
or earlier. Both boxes must be ticked ([closed_not_confirmed](../reference/error-codes.md#closed_not_confirmed)). The
answers are saved with who gave them and when, shown on the source's page and in the audit log, and not asked again.

### Fetch pages with

*Fetch pages with*, in the *Add source* drawer for a website or an address list, chooses *HTTP*, the default and faster,
or *A browser (JavaScript)* for a website that builds its pages with JavaScript. A browser adds two fields:
*Content is ready when this element has text*, an optional CSS selector of at most 500 characters ("Enter at most 500
characters."), and *Scroll to load more content*, for pages that load more as you scroll, which is slower.

### Fetch again

*Fetch again*, in the *Add source* drawer for a website or an address list, sets when the source is fetched again to pick
up changes, in Swedish time: *The platform default for this type* (the default), *Every night at 02:00*,
*Every Saturday night at 01:00* or *At a time of my own (cron)*. Each source starts a fixed while after the time, up to
90 minutes by default, so they do not all start at once. A time of your own opens *Cron expression*: five fields (minute,
hour, day of the month, month, day of the week), such as 30 3 * * * for every night at 03:30; another shape gives
"Enter five fields separated by spaces, for example 30 3 * * *."

### More options

*More options*, a folded part of the *Add source* drawer for a *Website*, holds *Sitemaps*, *Only include*, *Skip*,
*Maximum number of pages* and *Maximum number of link steps from a start address*. Select it to open it; it opens by
itself when one of its fields has an error.

### Sitemaps

*Sitemaps*, under *More options* in the *Add source* drawer, takes optional sitemap addresses, one per line, such as
https://www.example.org/sitemap.xml or a compressed sitemap.xml.gz. The website's robots.txt and /sitemap.xml are always
tried, so add one only when *Check* finds no sitemap. At most 20, each starting with http:// or https://; otherwise
"Each sitemap address must start with http:// or https://. At most 20."

### Only include

*Only include*, under *More options* in the *Add source* drawer, limits a website to the pages that match its patterns,
one per line. www.example.org/building* matches that page, also when its address goes on, and
www.example.org/building/** every page under it: * stays within one part of the path and ** crosses parts. A leading
https:// is ignored. Empty, the default, means the whole website. At most 200 patterns of at most 500 characters.

### Skip

*Skip*, under *More options* in the *Add source* drawer, leaves out the pages that match its patterns, written like
*Only include*; *Skip* wins over *Only include*. It starts with six patterns that leave out search results, sorted and
printable copies of pages, and login and logout pages; remove a line only when those pages are wanted. At most 200
patterns of at most 500 characters.

### Maximum number of pages

*Maximum number of pages*, under *More options* in the *Add source* drawer, is how many pages one fetch of the website
may take in. The drawer starts at 500, a modest first fetch; it takes a whole number from 1 to 1,000,000 ("Enter a whole
number."). A fetch that reaches the limit stops adding pages, and its run says so. The limit is raised later with *Edit*
on the source's page.

### Maximum number of link steps from a start address

*Maximum number of link steps from a start address*, under *More options* in the *Add source* drawer, is how many links
away from a start address a page may be; 10 by default, a whole number from 0 to 50. 0 fetches only the start addresses.

### If a document may contain personal data

*If a document may contain personal data*, in the *Add source* drawer, appears only in a *Public* knowledge base and
says what happens to a document the personal-data check flags. *Keep it out of the search until someone has looked at
it*, the default, keeps the flagged version out of the search until a department administrator clears it.
*Make it searchable and show it in the report (personal identity numbers are always kept out)* makes it searchable and
lists it in the source's *Personal data* card; a document with a personal identity number or a coordination number is
still kept out.

### Check

*Check*, in the *Add source* drawer for a website or an address list, checks the addresses before anything is saved: that
they answer, what robots.txt allows, whether a sitemap is found and, for a website, about how many pages it has. Each
line is marked *OK*, *Note*, *Blocks* or *Info*, with the address it is about. "The check found something you must fix
before you save." means a line blocks, and *Save and fetch* is greyed out until it is fixed. A change to the addresses or
the scope clears the result. The lines' codes are explained in [Failure reasons](../reference/failure-reasons.md).

"Sign-in page found" means that the website asked for a sign-in instead of showing the page; the line names the host the
sign-in page is on. Källa does not sign in, so for a website the line blocks. For an address list it is a note, unless
no address can be read. Ask the website's owner to let the crawler in, or choose addresses that open without a sign-in.

### Fetch pages with a browser

*Fetch pages with a browser* appears in the result of *Check* in the *Add source* drawer when a page holds under half its
text without JavaScript, with "This site seems to need JavaScript." and the word counts without and with JavaScript.
Select it to set *Fetch pages with* to *A browser (JavaScript)*. It is a hint and never blocks saving.

### Preview

*Preview*, in the *Add source* drawer for a website or an address list, fetches up to 5 of the addresses and shows what is
left of each page after processing, step by step; "Nothing is saved." With more addresses it says "Only the first 5
addresses are previewed." A preview is kept for 24 hours. For a website it also shows how Källa tells the content from
menus and other repeated parts: *Before / After* has each page's text without and with the website's site profile, and a
line above says where the profile comes from. For a website Källa has no profile for, the preview reads up to about 60
more of its pages, at the source's level, and learns one, which can take up to two minutes: "Learned from 40 sampled pages; saved when the source first
fetches". The preview itself saves nothing. When it could not learn a profile it shows a built-in preset and says why,
for example that fewer than ten of the pages could be read. An address that shows a sign-in page stops at the first step
with "Sign-in page found" and the host that asks. "There is no processing for this source type yet. Contact the
platform team." means the platform lacks the processing the source would get.

### Save and fetch

*Save and fetch*, at the bottom of the *Add source* drawer, saves the website or address list and starts its first fetch;
the source's page opens with "The source … has been saved and fetching has started." When the fetch could not be started
the notice says only that the source has been saved, and *Fetch now* on its page starts it. For a *Files* source the
button is *Save*, and the files are added on the source's page. A refused setting shows under its field
([source_settings_invalid](../reference/error-codes.md#source_settings_invalid)).

### Cancel

*Cancel*, at the bottom of the *Add source*, *Edit knowledge base* and *Move the knowledge base to another department*
drawers, closes the drawer without saving. Nothing typed is kept: the drawer starts afresh the next time.

## What you can do here

The tasks below are done from the header of a knowledge base's page or on its *Overview* tab.

### Publish a knowledge base

Publishing needs the *Platform administrator* or *Department administrator* role and makes the knowledge base available
to the published assistants that use it.

1. Check on the *Overview* tab that *Documents* shows the documents the assistants need.
2. Select *Publish* in the header. The notice "… is published." shows, the badge reads *Published*, and *Add content*
   takes the button's place.

### Add a website or an address list

Adding a source needs the *Platform administrator*, *Department administrator* or *Editor* role.

1. Select *Add content* in the header, or *Add source* on the *Content* tab. The *Add source* drawer opens.
2. Choose *Website* or *Address list*, and type the *Name of the source*.
3. Type the *Start addresses* or *Addresses*, one per line.
4. For a website, open *More options* and adjust *Only include*, *Skip* and *Maximum number of pages* if needed.
5. Select *Check*. The lines of the result appear; if one says *Blocks*, fix the addresses or the scope and check again.
6. If the result says "This site seems to need JavaScript.", select *Fetch pages with a browser*.
7. Select *Save and fetch*. The source's page opens and its first run shows under *Runs*.

### Change the name, contact, class or key

1. Select the ⋯ button in the header, then *Edit name and contact*. The *Edit knowledge base* drawer opens.
2. Change *Name*, *Contact person*, *Contact email*, *Information class* or *AI gateway key*.
3. Select *Save*. The notice "Saved." shows; if *Not saved* lists objects instead, fix those first.

### Move a knowledge base to another department

Moving needs the *Platform administrator* role.

1. Select the ⋯ button in the header, then *Change department*. The drawer opens.
2. Choose the *New department*, and the *Owner team* if the department has several.
3. Choose the *AI gateway key*, or none.
4. Select *Check what the move does*. The sharing the move adds, or "No sharing changes", appears.
5. Select *Move*. The notice "Moved to …" shows.

### Delete a knowledge base

Deleting needs the *Platform administrator* or *Department administrator* role, and cannot be undone.

1. Remove the knowledge base from every assistant that uses it, and delete its sources on their pages.
2. Select the ⋯ button in the header, then *Delete…*. The dialog *Delete the knowledge base?* opens.
3. Type the knowledge base's name in the field. *Delete* is no longer greyed out.
4. Select *Delete*. The notice "The knowledge base … has been deleted." shows and the *Knowledge bases* page opens.

## When something looks wrong

The questions below are the ones people ask about a knowledge base's header and *Overview* tab. Each error message also
has its own section in [Error codes and messages](../reference/error-codes.md).

### Why is there no Publish button?

*Publish* is shown only while the knowledge base is not published, and only to the *Platform administrator* and
*Department administrator* roles. After a publish the header shows *Add content* instead. An *Editor* sees *Add content*
also on a knowledge base that is not published: ask a department administrator to publish it.

### Why can I not delete the knowledge base?

*Delete…* opens *The knowledge base is still in use* while an assistant uses the knowledge base, archived assistants
included, or while it has a source. The dialog names them. Remove the knowledge base from each assistant's draft on its
*Build* tab and publish the assistant, or delete the assistant; delete each source with *Delete…* on its page; then
delete the knowledge base. *Delete…* is not in the menu at all for the *Editor* and the read-only roles.

### Why does saving say Not saved?

*Not saved* in the *Edit knowledge base* drawer lists what stops the change, each with the object it is about. Lowering
the information class is refused while a source has a higher class: lower the source's class with *Edit* on its page
first. Raising it is refused while an assistant with a lower class uses the knowledge base: raise the assistant's class
or remove the knowledge base from it. A key that does not suit the knowledge base is refused with the reason; choose
another key.

### Why does the Quality tab have a dot?

A dot before *Quality* on a knowledge base's page means the knowledge base has documents but no finished evaluation, or
that its latest evaluation is 5 points or more worse than the one before. Open the *Quality* tab, create test questions
if there are none, and run the evaluation. A dot before *Content* means that the last run of one of the sources failed;
open the run from the source's row.

## Related

- [Knowledge bases](collections.md): the list and creating a knowledge base.
- [Knowledge base, Content tab](collection-content.md): the sources and the uploaded files.
- [Knowledge base, Quality tab](collection-quality.md): test questions, the evaluation and the search settings.
- [Knowledge base, Sharing tab](collection-sharing.md): which departments may use the knowledge base.
- [Source](source.md): a source's settings, runs and files.
- [Run states](../reference/run-states.md) and [Failure reasons](../reference/failure-reasons.md).
- [Cross-rules](../reference/v-rules.md), in particular [V1](../reference/v-rules.md#v1-source-level--its-collections-level),
  [V2](../reference/v-rules.md#v2-lowering-a-collections-level) and [V39](../reference/v-rules.md#v39-gateway-key).
- [Error codes and messages](../reference/error-codes.md).
