---
title: Run
kind: page
route: run
policy: read
topics: [runs, sources]
also: [fetch, sync, crawl, crawl report, deletion decision, removal, cancel a run, continue a run, körning, hämtning, synk, genomsökning, crawlrapport, borttagning, beslut om borttagning, avbryt körning, fortsätt körning, dokumenten tas inte bort, borttagna sidor finns kvar, ingen fortsätt-knapp, körningen finns inte längre, behåll dokumenten]
since: 0.13.0
generated: false
---

# Run

The *Run* page in the admin UI shows one run of a source: what it found, what it changed, and why something failed.

## What it is for

The *Run* page shows one run of a source: one fetch of a website, an address list or uploaded files into a knowledge
base. Its title is *Run* followed by the date and time the run started, and a badge beside the title gives the run's
state, such as *Done* or *Failed*. The page answers three questions: how many documents the run added, changed,
removed or failed on; why a document failed or a website was not gone through completely; and, when the deletion guard
stopped a large removal, which documents are waiting for a decision.

While the run is going, the page updates by itself: the progress line and the counts change as pages are handled.
When the run has ended, the page is its report and does not change any more.

A run page is opened from the *Runs* list on the source's page, or from a line in *Needs attention* on *Home*, such as
a removal waiting for a decision or fetches that failed. The breadcrumb above the title leads back: *Knowledge bases*,
then the source by name. The page itself starts no fetch: a new run is started with *Fetch now* on the source's page,
and the only runs started from the *Run* page are those of *Continue*.

## Who sees it

Every role of the admin UI opens the *Run* page for the runs of the sources in its own departments' knowledge bases; a
*Platform administrator* opens every run. A run of a knowledge base that another department only shares with you does
not open. What each role can do differs, and each row of the table is one role.

| Role | On the Run page |
|---|---|
| *Platform administrator* | Reads every run, uses *Cancel run* and *Continue*, and decides a removal with *Keep the documents* or *Remove*. |
| *Department administrator* | Reads the runs of their departments, uses *Cancel run* and *Continue*, and decides a removal. |
| *Editor* | Reads the runs of their departments and uses *Cancel run* and *Continue*; cannot decide a removal. |
| *Processing editor* | Reads the runs of their departments; no buttons. |
| *Reviewer* | Reads the runs of their departments; no buttons. |
| *Skill editor* | Reads the runs of their departments; no buttons. |
| *Read access* | Reads the runs of their departments; no buttons. |

Every role can see the documents waiting for a removal decision and download them with *Download all (CSV)*.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Run* page shows, from the top: the breadcrumb, the title with the state badge and the buttons, the card of a
continued run, the *Progress* card while the run is going, the five counts, the removal waiting for a decision, the
website report, the cards about failures, traps, deletions, the websites' site profiles, pages fetched with a browser and
the websites' politeness, and *Documents in the run*.
A card appears only when the run has something to put in it. Each part has a section below.

### The state badge

The badge beside the title of the *Run* page gives the run's state in words: *Running*, *Done*, *Done with remarks*,
*Failed*, *Waiting for a deletion decision* or *Cancelled*. A run starts as *Running* and ends in one of the others.
*Done with remarks* means the run finished but something is worth a look, and the reason is shown in amber in the
website report. *Waiting for a deletion decision* means the run stopped before removing documents because the deletion
guard held the removal back; the card *Removal waiting for a decision* shows what is waiting. Each state is described
in [Run states](../reference/run-states.md).

### Progress

*Progress*, a card on the *Run* page, is shown only while the run is *Running*. Its line names the phase,
*Finding pages*, *Fetching and processing pages* or *Finishing up*, and then how many pages are handled, how many are waiting and
how many the crawl has found, with the page limit in brackets when the source has one. The line
*The page limit was reached; no more pages are added.* means the crawl found more pages than the source's limit. A line such as "1 of 3
start addresses did not answer" means some start addresses failed. The card ends with *Updates while the run is going.*:
the page reads the run again by itself until it ends.

### New

*New*, the first of the five counts on the *Run* page, is the number of documents the run added to the knowledge base:
pages or files it had not seen before. While the run is going, the count grows as pages are handled.

### Changed

*Changed*, a count on the *Run* page, is the number of documents whose content had changed since the last run, so the
run processed them again and replaced their old text.

### Unchanged

*Unchanged*, a count on the *Run* page, is the number of documents the run found again with the same content. They were
left as they were.

### Removed

*Removed*, a count on the *Run* page, is the number of documents the run took out of the knowledge base because their
page or file was gone. When a removal is larger than the deletion guard allows, the run does not remove the documents
but waits for a decision, and they are not counted here.

### Failed

*Failed*, a count on the *Run* page, is the number of documents the run could not fetch or process. Tick *Only failed*
above the documents table to see which they are and the reason for each.

### Files not scanned for malware

*Files in this run were not scanned for malware* is a line in amber on the *Run* page, shown when the platform's virus
scanning was switched off while the run processed its files. The files were added without a malware check. Ask the
person who runs the deployment whether the scanning is meant to be off.

### The website report

The website report is a card on the *Run* page for a run of a *Website* source. It says either
*The whole website was gone through.* or *The website was not gone through completely*, followed by the reasons, such as "The website has more
pages than the limit; only the first ones are fetched." A line such as "3 of 3 start addresses answered" follows. A run
that was not complete removes nothing, because a page it did not reach may still exist. Lines in amber under it say why
the run failed or finished with remarks. Each reason's text is listed in [Failure reasons](../reference/failure-reasons.md).
A line such as "Pages not requested because the sitemap said they had not changed since they were last fetched: 120"
counts the pages the run did not need to fetch again.

### Rendered

*Rendered*, in the card *Pages fetched with a browser* on the *Run* page, is the number of pages the run opened in a
browser, so that text written by the page's JavaScript was read. The card is shown only for a source set to fetch its
pages with a browser.

### Rendered with no main text

*Rendered with no main text*, in the card *Pages fetched with a browser* on the *Run* page, counts the pages that opened
in the browser but had no main text to keep, such as a page that is only a menu or whose content did not appear.

### Render failures

*Render failures*, in the card *Pages fetched with a browser* on the *Run* page, counts the pages the browser could not
open and read. A count of zero is shown in grey, as in every count of the card.

### Kept from their last good content

*Kept from their last good content*, in the card *Pages fetched with a browser* on the *Run* page, counts the pages that
could not be read this time and kept the content they had after their last good fetch, so the search still finds them.

### Websites fetched with their own politeness

*Websites fetched with their own politeness*, a card on the *Run* page, lists each website that was fetched at another
pace than the platform's default, one line each: the website's address, its speed setting, how it differs, and, when
robots.txt was ignored for it, the reason given. The speeds are set by a platform administrator under *Settings*.

### Continued from the earlier run

The card that starts *Continued from* is shown on the *Run* page of a run started with *Continue*. Its link
*the earlier run* opens the run it went on from. The card says how many pages it took over, those left open and those that failed.
A line may add that some pages were left out because they are no longer within the source's scope or depth limit, and a
line in amber that only some of them were fetched before the page limit.

### Failures by reason

*Failures by reason*, a card on the *Run* page of a *Website* source, lists why the run's pages failed: one line per
reason, in words, with how many pages it hit. Each page counts once, by what last happened to it in the run, so a page
that failed and then succeeded is not counted. *Examples* opens up to ten of the addresses. *Show the items with this
reason* filters *Documents in the run* to that reason. The card is shown only when something failed.

### Broken links

*Broken links: linked addresses that never had a page (404)*, a line in *Failures by reason*, counts the links the run
followed to addresses that answered "not found" and never had a page in the knowledge base, with up to ten examples
under *Examples*. They are not counted again among the reasons above them. A page that was in the knowledge base and is
now gone is counted as a failure and proposed for removal instead.

### Traps

*Traps*, a card on the *Run* page of a *Website* source, lists the kinds of addresses the run did not follow because
they would go on without end, such as a calendar with a page for every day: the kind, how many links were left out,
and one example address. The card is shown only when the run met one.

### Deletions

*Deletions*, a card on the *Run* page, counts the run's proposed removals per reason: *Waiting* for a decision,
*Removed*, *Kept by decision*, *Dropped* (when the removal was confirmed, the page had been found again or was already
gone) and *Replaced by a later run* (a newer run reached its end while the decision still waited). A count of zero is
shown in grey. The card is shown only when the run proposed a removal.

### Site profile

*Site profile*, a card on the *Run* page of a *Website* source, shows how well the pages of each website read in the
run, compared with the pages read earlier under the same site profile. The profile says which part of a page is
content. Three lines give the value before the run → the value in the run: *Pages where the main content was not found*,
*Boilerplate share* (how much of the text is menus, footers and the like) and *Text on a typical page*. *Change* says in
words what got worse, if anything did, or that there were too few pages to compare; at least 5 are needed both before the
run and in it. The card is shown only when the run compared a website that has a site profile.

*Learned again*, a line of the card *Site profile*, says whether the run asked for the profile to be learned again and
what came of it: a new version was put to use, it was saved as a proposal for a platform administrator, the result was
the same as before, the result was one that a platform administrator had already rejected (the line then names the
rejected version, and nothing was proposed), or it did not succeed. A website is learned at most once a week, so the
line can say until when the learning was put off. "No result is recorded for this run." means that the learning has not
ended, or that another run had already asked for the same website; the result is then shown on that run. A platform
administrator has a link to the website's profile, with its history, under
[Settings](platform-settings.md#site-profile-history).

### Documents in the run

*Documents in the run* is the table at the bottom of the *Run* page: one row for each page or file the run handled, 50
at a time. While the run is going, the table updates with the counts. When the run has no rows, or none that failed
while *Only failed* is ticked, the card says "No documents to show."

### Document

*Document*, a column of *Documents in the run*, shows what the row is about: the page's web address, or for an uploaded
file its name, with the folder it was uploaded in; an e-mail's attachment shows the e-mail's file name followed by
", attachment" and its number.

### Outcome

*Outcome*, a column of *Documents in the run*, says what the run did with the document: *New*, *Changed*, *Unchanged*,
*Removed*, *Failed* or *Skipped*. *Skipped* means the run left the document out, for example an address that is the
same page as another one. A page the run did not fetch because the sitemap said it had not changed is *Unchanged*,
with that reason.

### Reason

*Reason*, a column of *Documents in the run*, is empty when nothing went wrong. For a failed or skipped document it
says why in words, such as "The website asked to wait before more pages are fetched." Every reason is listed in
[Failure reasons](../reference/failure-reasons.md).

### Only failed

*Only failed*, a checkbox above *Documents in the run*, shows only the documents that failed. It is not ticked when the
page opens; unticking it shows every row again.

### Reason filter

The reason filter, a box above *Documents in the run* that starts *Reason:*, is shown after *Show the items with this
reason* in *Failures by reason*. The table then shows only the rows with that reason, every attempt and removal
included, so it can hold more rows than the card counts. Its × button removes the filter.

### Show more

*Show more*, under *Documents in the run*, adds the next 50 rows. It is shown while there are more rows. While the run is
going, the table stops updating once *Show more* has been used, so the rows you are reading stay put; reload the page to
see the newest.

### Cancel run

*Cancel run*, in the header of the *Run* page, stops a run that is *Running* or *Waiting for a deletion decision*. It is
shown to the *Platform administrator*, *Department administrator* and *Editor* roles, and only in those two states. The
dialog *Cancel this run?* says that the run's queued and running jobs are cancelled, that a document in progress is not
saved, and that what the run has already saved stays. *Keep running* closes the dialog. While the cancel goes through,
the button reads "Cancelling the run…", and then "The run was cancelled." shows and the badge reads *Cancelled*. A run
that ended meanwhile gives [run_not_active](../reference/error-codes.md#run_not_active).

### Continue

*Continue*, in the header of the *Run* page, starts a new run that fetches the pages this run left open or failed, and
follows their links, without starting again from the start addresses. It is shown to the *Platform administrator*,
*Department administrator* and *Editor* roles, only on the latest run of a *Website* source, once that run has ended and
left pages open or failed, and not while the source is paused. The source's page then opens with the notice "The run is
being continued.", or "A run of this source is already running or queued." when one was. A run that can no longer be
continued gives [run_not_continuable](../reference/error-codes.md#run_not_continuable).

### Removal waiting for a decision

*Removal waiting for a decision* is a card on the *Run* page, shown while the run is *Waiting for a deletion decision*.
It says how many documents the run did not find and has not removed, and why the deletion guard waits: by default, a
removal of more than 20 % of the source's documents (from 5 documents) or more than 500 documents
([Deletion guard settings](../reference/settings.md#deletion-guard-settings)). Under *Examples* each document shows its
title, address, *Reason* and *Last seen* date, 50 at a time with *Show more*; one marked *removed anyway* is removed
whatever the decision. *Download all (CSV)* downloads the whole list. Check whether the pages really are gone before
deciding.

### Keep the documents

*Keep the documents*, in the card *Removal waiting for a decision*, keeps every proposed document in the search. The
dialog *Keep the documents?* says that they stay and are listed under *Kept documents* on the source's page, where
*Release all* lets a later run propose them for removal again. After *Keep the documents* the notice "The documents are
kept." shows. Beside it, *Remove* with the number, such as "Remove 212 documents", removes them after a confirmation; a
page that comes back within 14 days returns with the next fetch. Both are shown to the *Platform administrator* and
*Department administrator* roles. When a newer run has replaced the proposal, the decision gives
[deletion_superseded](../reference/error-codes.md#deletion_superseded).

## What you can do here

The tasks below are done on the *Run* page. Each says which roles can do it.

### Find out why documents failed

Any role can read why the documents of a run failed.

1. Look at *Failed* among the counts. A number above zero means some documents could not be fetched or processed.
2. Look at *Failures by reason*. It counts the failures per reason; select *Show the items with this reason* to see
   the rows of one reason, or tick *Only failed* above *Documents in the run* to see every failed document.
3. Read the *Reason* of each row. The meaning of each reason is in [Failure reasons](../reference/failure-reasons.md).
4. If there are more rows, select *Show more* under the table. The next 50 rows are added.

### Decide on a removal that waits

Deciding needs the *Platform administrator* or *Department administrator* role, and the run must be
*Waiting for a deletion decision*.

1. Read the card *Removal waiting for a decision*: how many documents were not found, and the examples with their
   reasons.
2. If you need the whole list, select *Download all (CSV)*. The browser downloads a file with every proposed document.
3. Open a few of the addresses in a browser to check whether the pages really are gone.
4. If the pages still exist, select *Keep the documents*, then *Keep the documents* in the dialog. The notice "The
   documents are kept." shows.
5. If the pages are gone, select *Remove* with the number of documents, then confirm it in the dialog. The notice "The
   documents are being removed." shows.

### Cancel a run

Cancelling needs the *Platform administrator*, *Department administrator* or *Editor* role.

1. Select *Cancel run* in the header. The dialog *Cancel this run?* opens.
2. Select *Cancel run* in the dialog. The button reads "Cancelling the run…" until the run has stopped.
3. When "The run was cancelled." shows, the badge reads *Cancelled*. Documents the run had already saved stay.

### Continue a website run that stopped early

Continuing needs the *Platform administrator*, *Department administrator* or *Editor* role, and is offered only on
the latest run of a *Website* source that left pages open or failed.

1. Select *Continue* in the header. The source's page opens with "The run is being continued."
2. Open the new run from the source's *Runs* list. Its card *Continued from* says how many pages it took over.

## When something looks wrong

The questions below are the ones people ask about a run.

### Why are no documents removed even though pages are gone?

Documents of a gone page are not removed in three cases. The run of a *Website* source did not go through the whole
website: the website report says *The website was not gone through completely* and why, and an incomplete run removes
nothing, because a page it did not reach may still exist. The run fetched only changed pages or continued an earlier
one, so removed pages are found at the next full pass. Or the removal was larger than the deletion guard allows, and the
run is *Waiting for a deletion decision*: a *Platform administrator* or *Department administrator* decides it in the
card *Removal waiting for a decision*. When the last crawls in a row were incomplete, *Home* raises it in
*Needs attention*.

### Why is there no Continue button?

*Continue* is shown only on the latest run of a *Website* source, after it has ended, and only when it left pages open
or failed. It is not shown for an address list or uploaded files, on an older run once the source has run again, while
the run is *Running* or *Waiting for a deletion decision*, or to the *Processing editor*, *Reviewer*, *Skill editor* and
*Read access* roles. Use *Fetch now* on the source's page to start a whole new run instead. While the source is paused,
*Continue* is not shown either: resume the source on its page first.

### Why does the run page say it no longer exists?

"It no longer exists, or you do not have access to it. Reload the page." on the *Run* page means the run's source has
been deleted, or the run belongs to a knowledge base outside your departments
([not_found](../reference/error-codes.md#not_found)). A knowledge base another department shares with you does not give
access to its runs. *Try again* reads the run once more.

### Why do I not see Keep the documents?

*Keep the documents* and *Remove* are shown only to the *Platform administrator* and *Department administrator* roles.
Other roles see the documents waiting, and can download them with *Download all (CSV)*, but must ask a department
administrator of the knowledge base's department to decide.

## Related

- [Source](source.md): the source's settings, *Fetch now*, its *Runs* list and the kept documents.
- [Home](overview.md): *Needs attention*, which links to runs that need a decision or keep failing.
- [Run states](../reference/run-states.md).
- [Failure reasons](../reference/failure-reasons.md).
- [Deletion guard settings](../reference/settings.md#deletion-guard-settings).
- [Error codes and messages](../reference/error-codes.md).
