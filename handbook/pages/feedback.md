---
title: Feedback
kind: page
route: feedback
policy: feedback
topics: [feedback, assistants]
also: [ratings, rating, thumbs, thumbs up, thumbs down, reason, review, handled, Open WebUI import, user feedback, återkoppling, feedback, betyg, omdöme, synpunkter, tumme upp, tumme ner, tummen upp, tummen ner, hanterad, markera som hanterad, uppföljning, inga betyg, inga tummar, betygen kommer inte, ingen markera som hanterad, siffrorna stämmer inte, kommentaren syns inte]
since: 0.13.0
generated: false
---

# Feedback

The *Feedback* page, under *Follow-up* in the side menu, lists the thumbs up and down that people gave the answers of
your departments' assistants, with what is known about each answer, and lets the people who follow them up mark each
one handled.

## What it is for

The *Feedback* page is where the ratings of the assistants' answers are followed up. People who use an assistant in an
app such as Open WebUI can give an answer a thumbs up or a thumbs down, often with a reason such as "Not factually
correct". Each rating shows up on the page with the assistant and its version, the app, how the answer ended, and the
documents the answer cited, so that a pattern can be found: one assistant, one document, or questions it finds nothing
for.

The page shows no conversation content. Questions, answers and comments are not stored with the ratings, so a rating
shows only what was measured about the answer, never what was asked or said; the line under the filters says so. The cited documents point
to what may need fixing in a knowledge base, and the knowledge base's *Feedback on documents* card on its *Overview*
tab counts the downvotes per document.

A rating starts as *Open*. Someone who follows up the ratings marks it handled when it has been looked at, so the list
of open ratings is what is left to do. The two tiles at the top count the answers and the ratings of the period.

## Who sees it

The *Feedback* page opens for four roles; only two of them can mark a rating handled. Each row of the table is one role
and what it can do.

| Role | On the Feedback page |
|---|---|
| *Platform administrator* | Reads the ratings of every department's assistants; cannot mark them handled. |
| *Department administrator* | Reads the ratings of its departments' assistants and marks them handled or open again. |
| *Reviewer* | Reads the ratings of its departments' assistants and marks them handled or open again. |
| *Read access* | Reads the ratings of its departments' assistants; cannot mark them handled. |
| *Editor* | No *Feedback* entry in the menu; the page's address shows *No access*. |
| *Processing editor* | No *Feedback* entry in the menu; the page's address shows *No access*. |
| *Skill editor* | No *Feedback* entry in the menu; the page's address shows *No access*. |

On a phone, *Feedback* is in the bar at the bottom of the screen for the four roles that open the page. For the roles
that cannot mark, the column with *Mark as handled* is not shown. [Roles and policies](../reference/roles-and-policies.md)
lists the policies behind each role: marking is its own policy, which the *Platform administrator* role does not hold.

## What is on it

The *Feedback* page shows, from the top: the tiles *Answers* and *Ratings*, the card *Import from Open WebUI* when the
platform imports from Open WebUI, one row of filters with the number of ratings at its end, a line about what is not
stored, and the table of ratings, newest first. Each part has a section below.

### Answers

*Answers*, the first tile on the *Feedback* page, counts the answers your departments' assistants gave in their apps in
the chosen period. The line under it says how many of them found nothing in the knowledge bases, such as
"12 not found (6 %)". Questions asked in an assistant's test panel are not counted.

The tile follows only the *Period* and *Assistant* filters; the other filters narrow the table, not the tile. The
answers are counted on the day they were given, in Swedish time. The same figures are on each assistant's *Usage* tab.

### Ratings

*Ratings*, the second tile on the *Feedback* page, counts the thumbs up and down given to the answers of the chosen
period, with the line "… up, … down" under it. Like *Answers*, it follows only the *Period* and *Assistant* filters, so
it counts every rating whatever its state, also those marked handled. A person who changes a rating changes the count,
and is not counted twice.

### Import from Open WebUI

*Import from Open WebUI* is a card beside the tiles on the *Feedback* page, shown only when the platform is connected to
Open WebUI, which keeps its ratings itself and has them copied in. The card lists each Open WebUI app that offers one of
your departments' assistants, every one for a *Platform administrator*. Each line has the app's name, a badge *OK*,
*Failed* or *Not run*, and "Last run … · … could not be matched": the time of the last import and how many ratings
could not be matched to an answer.

After four failed imports in a row the line reads, in red, "The last 4 imports failed, so no ratings arrive. Check the
Open WebUI address and admin key.", and *Home* lists it under *Needs attention*. Before the first import the card says
"No import has run yet." Without Open WebUI the card is not shown, and ratings arrive only from apps that send them.

### Period

*Period*, the first filter on the *Feedback* page, chooses the days the page shows: *Last 30 days*, the default,
*Last 7 days*, *This month* or *Custom…*, which adds the date fields *From* and *To*, both days included. With a field
left empty, that end of the range is open. The table shows the ratings given in the period; the tiles count by the day
of the answer. The filters are kept in the page's address, so a link opens the page with the same filters.

### Assistant

*Assistant*, a filter on the *Feedback* page, narrows the tiles and the table to one assistant. The default is
*All assistants*. The choices are the assistants of your departments, every department's for a
*Platform administrator*. The table's *Assistant* column names the assistant of each rating, with the version that gave
the answer, such as "version 3", and the app the question came from on the line under it.

### Rating

*Rating*, a filter on the *Feedback* page, shows only the thumbs up or only the thumbs down: *All ratings*, the default,
*Thumbs up* or *Thumbs down*. The table's *Rating* column shows each rating as a badge, *Thumbs up* or *Thumbs down*.
When the app sent a score as well, it shows beside the badge as a number out of 10. The reason the person chose shows
under it, such as *Not factually correct*, *Incomplete*, *Wrong sources*, *Too long* or *Accurate information*; a
reason the platform does not know shows as *Other*.

### Answer

*Answer*, a filter and a column on the *Feedback* page, is how the rated answer ended. The filter offers *All answers*,
the default, *Answered*, *Found nothing*, *Unavailable*, *Refused*, *Error* and *Cancelled*; there is no choice for
answers from general knowledge. The column shows the same words, and under them how well the knowledge bases covered
the question: *Covered*, *Low coverage*, *Coverage unknown*, or *No search* when the answer was given without searching.
A thumbs down on *Found nothing* usually means the knowledge bases lack the subject.

### Comment

*Comment*, a filter on the *Feedback* page, chooses ratings by whether a comment is stored with them: *With or without*,
the default, *Has a comment* or *No comment*. The platform does not store comments today, so *Has a comment* shows no
ratings and *No comment* shows them all. A comment someone writes in Open WebUI stays in Open WebUI. The page never
shows what a comment says.

### State

*State*, a filter and a column on the *Feedback* page, is how far a rating has been followed up. The filter shows
*Open* ratings by default; it also offers *All states*, *Handled* and *Dismissed*. The column shows each rating's state
as a badge. A new rating is *Open*; *Mark as handled* makes it *Handled* and *Open again* makes it *Open*. The page
itself has no button that sets *Dismissed*.

### Clear filters

*Clear filters*, at the end of the filter row on the *Feedback* page, appears only while a filter differs from its
default, the document filter included. It sets every filter back: *Last 30 days*, *All assistants*, *All ratings*,
*All answers*, *With or without* and *Open*, and drops the document filter. The page shows those ratings at once, the
button disappears, and the first filter has the focus. Every role that opens the page may use it.

### The number of ratings

The text at the end of the filter row on the *Feedback* page counts the ratings the table shows, such as "12 ratings".
The table loads 50 ratings at a time; while more match the filters, the text reads "50 ratings shown, more below" and
*Show more* under the table loads the next ones.

### Show all documents

*Show all documents* appears on the *Feedback* page under the filter row when the page shows only the ratings of answers
that cited one document. That happens when *Show the ratings* is selected on a knowledge base's *Feedback on documents*
card, and the line beside the button says "Only ratings of answers that cited" with the document's title. Select
*Show all documents* to drop that filter: the other filters stay, and the table shows the ratings whatever they cited.
The tiles never follow the document filter.

### Time

*Time*, the first column of the table on the *Feedback* page, is when the rating was given, with the date and time in
Swedish time. The table is sorted by it, the newest rating first.

### Cited documents

*Cited documents*, a column of the table on the *Feedback* page, lists the titles of the documents the rated answer
cited, one per line. A document without a title shows as *Untitled document*. A dash means the answer cited no
document, as for an answer that found nothing. A title says which document to check first after a thumbs down; the
rating may still be about the answer rather than the document.

### Mark as handled

*Mark as handled*, the last column of a rating's row on the *Feedback* page, marks an *Open* rating as followed up. It
is shown only to the *Department administrator* and *Reviewer* roles. The rating's state changes to *Handled* at once,
and the button changes to *Open again*. The row stays in the list until the page reloads, also when the *State* filter
shows only *Open* ratings. The change is recorded in the *Audit log* as "Feedback review changed". When it fails, the
error's message shows above the table, such as that of [not_found](../reference/error-codes.md#not_found) when the
rating is no longer within your departments.

### Open again

*Open again*, in the last column of a *Handled* or *Dismissed* rating's row on the *Feedback* page, sets the rating back
to *Open*, for one that needs another look. It is shown only to the *Department administrator* and *Reviewer* roles.
The state changes at once and the button changes to *Mark as handled*. The change is recorded in the *Audit log* as
"Feedback review changed".

### Show more

*Show more*, under the table on the *Feedback* page, loads the next 50 older ratings that match the filters. It is
shown only while there are more, and the count at the end of the filter row then ends in "shown, more below".

### No feedback yet

"No feedback yet." is the start of what the *Feedback* page shows instead of the table when no rating matches the
filters. With Open WebUI connected it goes on "It arrives when users give a thumbs up or down in Open WebUI." Without
it, it reads "It arrives when an app sends a thumbs up or down.", and *Details* under it says that apps send ratings to
the chat API's feedback endpoint with the id of the answer. When the ratings cannot be read, the page shows the error's
message with *Try again* instead.

## What you can do here

The tasks below are done on the *Feedback* page.

### Go through this week's thumbs down

Going through the thumbs down on the *Feedback* page needs the *Department administrator* or *Reviewer* role to mark
them; the other roles can read them.

1. Select *Feedback* under *Follow-up* in the side menu. The page shows the open ratings of the last 30 days.
2. Choose *Last 7 days* in *Period*. The tiles and the table show the last seven days.
3. Choose *Thumbs down* in *Rating*. The table lists the open thumbs down, newest first.
4. Read the reason, the *Answer* column and the *Cited documents* of a row to see what went wrong.
5. Select *Mark as handled* on the row when it has been looked at. Its state shows *Handled*.
6. Select *Show more* under the table, if it is there, to load older ratings.

### See the ratings of answers that cited a document

The ratings that cited one document are reached from the knowledge base, and need a role that opens the *Feedback*
page.

1. Open the knowledge base and its *Overview* tab. The *Feedback on documents* card lists the most downvoted documents.
2. Select *Show the ratings* under a document's title. The *Feedback* page opens with only the ratings of answers that
   cited that document.
3. Select *Show all documents* to see every rating again.

## When something looks wrong

The questions below are the ones people ask about the *Feedback* page.

### Why is there no Mark as handled button?

*Mark as handled* on the *Feedback* page is shown only to the *Department administrator* and *Reviewer* roles. The
*Platform administrator* and *Read access* roles read the ratings but cannot mark them: following up feedback is kept
with the departments, and the platform administrator's role does not include it. Ask a department administrator or a
reviewer of the assistant's department to mark the ratings, or to have the role given to you.

### Why do the tiles not match the table?

The tiles *Answers* and *Ratings* on the *Feedback* page follow only the *Period* and *Assistant* filters, while the
table follows every filter. The table also shows only *Open* ratings by default, while *Ratings* counts every rating,
handled ones included. The tiles count by the day of the answer, the table by the time of the rating, so a rating given
a day after the answer can fall in another period. Choose *All states* in *State* to compare.

### Why do no ratings arrive?

When the *Feedback* page stays empty although people use the assistants, check the card *Import from Open WebUI*. A red
line "The last 4 imports failed, so no ratings arrive." means the platform cannot fetch the ratings from Open WebUI: the
platform team checks the Open WebUI address and admin key. A high count under "could not be matched" means ratings
arrived that could not be tied to an answer. Without Open WebUI, ratings come only from apps that send them.

### Why does Has a comment show nothing?

*Has a comment* in the *Comment* filter of the *Feedback* page shows no ratings because the platform does not store
comments today. A rating arrives with its thumbs, its score and its reason, and a comment written with it is not kept. A
comment written in Open WebUI stays in Open WebUI, where the people who run Open WebUI can read it. The filter is there
for when comments are stored.

## Related

- [Assistant, Usage tab](assistant-usage.md): one assistant's questions, not found and ratings.
- [Assistant, Quality tab](assistant-quality.md): the questions an assistant found nothing for.
- [Knowledge base, Overview tab](collection-overview.md): the *Feedback on documents* card and *Show the ratings*.
- [Audit log](audit.md): who marked a rating handled.
- [Costs](costs.md): what the assistants cost.
- [Needs attention](../reference/needs-attention.md): the item for a failing feedback import.
- [Roles and policies](../reference/roles-and-policies.md).
