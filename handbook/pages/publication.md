---
title: Publication
kind: page
route: publication
policy: read
topics: [processing, publishing, evaluation]
also: [processing change, publish processing, plan, reprocessing, roll back, restore a version, bearbetning, publicering, publicera bearbetning, plan, ombearbetning, återställa version, rulla tillbaka, ingen bekräfta-knapp, bearbetningen har ändrats, ingen återställningsknapp]
since: 0.13.0
generated: false
---

# Publication

The *Publication* page in the admin UI shows the plan of one change to a processing, where it is confirmed, and the
result after the sources have been processed again, with *Keep* and *Restore*.

## What it is for

A processing decides how a source's documents become searchable passages, for example how long a passage is and whether
scanned pages are read with text recognition. Changing it means processing the documents of every source that uses it
again, which takes time and can cost money. So a change is never applied at once: *Publish…* in the *Edit processing*
drawer of a source's page makes a plan and opens the *Publication* page.

The plan says how many documents are processed again, from which step, about how long it takes, and which sources are
affected. Nothing happens until someone selects *Confirm*. After that, each source is processed again, and the search
keeps using the old passages until each document is done; steps that have not changed are reused at no cost. When all
sources are done, the test questions of each affected knowledge base run, and the *Result* card shows the accuracy
before and after. If the result is worse, *Restore* publishes the version before the change again.

The page's header names the processing and the version number the change becomes. The page updates by itself while the
plan is worked out, the sources are processed and the test questions run, so it can be left open.

## Who sees it

Every role of the admin UI opens a *Publication* page of its departments, for example from a link a colleague sends.
Deciding on the change belongs to the roles that may edit processing. Each row of the table is one role and what it can
do on the page.

| Role | On the Publication page |
|---|---|
| *Platform administrator* | Confirms the plan, and keeps or restores the change afterwards. |
| *Department administrator* | Confirms the plan, and keeps or restores the change afterwards. |
| *Processing editor* | Confirms the plan, and keeps or restores the change afterwards. |
| *Editor* | Reads the plan and the result; no buttons. |
| *Reviewer* | Reads the plan and the result; no buttons. |
| *Skill editor* | Reads the plan and the result; no buttons. |
| *Read access* | Reads the plan and the result; no buttons. |

[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Publication* page shows the header with its state badge, the *Plan* card and, once the change is published, the
*Result* card. Each part has a section below. A publication that does not exist, or that belongs to another department,
shows "It no longer exists, or you do not have access to it. Reload the page." with *Try again*.

### Published

*Published*, a green badge in the header of the *Publication* page, means the change was confirmed: its version is the
one the sources are processed with, and the *Result* card follows the reprocessing and the test questions. Before
*Confirm* the header has no badge.

### Restored

*Restored*, a yellow badge in the header of the *Publication* page, means the change was published and later restored
with *Restore*: an earlier version applies again. The *Result* card then says "The change has been restored. A newer
version now applies."

### Replaced by a newer plan

*Replaced by a newer plan*, a yellow badge in the header of the *Publication* page, means a newer plan was made for the
same processing before this one was confirmed, so this one can no longer be confirmed. The *Plan* card says "There is a
newer plan for the same processing. Open that one instead." Make the change again from the source's *Edit processing*,
or open the newer plan from where it was made.

### Plan

*Plan*, the first card of the *Publication* page, shows "Working out what needs processing again" while the plan is made,
then a table, "Documents processed again, by the step they start from", and *Affected sources*: each source as a link to
its page, with its number of documents. A plan that could not be made shows the reason instead; make the change again.

The table has one row for each step the documents start from, under *Starts from*: a change to how passages are cut,
for example, starts from *Passages*, and the steps before it are reused. Its columns are *Documents*, *Pages to read*,
*Embedding tokens*, *LLM tokens* and *Time*, and the last line, *Total*, adds them up. A zero shows as a dash, and a
column that is zero in every row is left out, so *LLM tokens* shows only for a step that calls a language model.

Under the table: *Estimated cost*, "… documents need no new work." when some documents only get the new version number,
and "The search uses the old passages until each document is done. Steps that have not changed are reused at no cost."
When no document needs new work, the card shows only that sentence, or "No document needs new work.", and *Confirm* is
still there: confirming then gives the documents the new version without processing them again.

### Time

*Time*, a column of the table in the *Plan* card of the *Publication* page, is about how long the reprocessing of each
row takes, such as "~25 min" or "~1 h 25 min", and the *Total* line's is the whole change. It is a cautious estimate from
the number of documents, the pages to read and the amount of text to turn into search vectors; reused steps make it go
faster.

### Estimated cost

*Estimated cost*, in the *Plan* card of the *Publication* page, is meant to be what the reprocessing's model calls cost, in
US dollars. The plan does not price the reprocessing yet, so it shows 0,00 US$ whatever the change; judge the size of a
change by the table's *Documents*, *Pages to read* and *Time* instead. What the reprocessing really cost shows
afterwards in the *Cost* card on the knowledge base's *Overview* tab.

### Pages to read

*Pages to read*, a column of the table in the *Plan* card of the *Publication* page, counts the pages of the affected
documents that go through the document reader, such as the pages of PDF and Office files, in the rows that start from
*Read* or earlier. It shows only when there are some, since reading pages takes the longest.

### Confirm

*Confirm*, in the *Plan* card of the *Publication* page, opens the dialog *Publish the change?*: "The sources are processed
again with the new settings. Afterwards the test questions run and the result is shown here." *Confirm* in the dialog
publishes the change, and the notice "The change is published. The sources are being processed again." shows. It is
shown to the *Platform administrator*, *Department administrator* and *Processing editor* roles while the plan is ready
and not replaced. "The processing has changed since the plan was made. Make a new plan."
([publication_stale](../reference/error-codes.md#publication_stale)) and "The plan is not ready. Wait a moment or make a
new plan." ([publication_not_ready](../reference/error-codes.md#publication_not_ready)) show in the dialog.

### Show run

*Show run*, beside an affected source in the *Plan* card once the change is published, opens the run that processes that
source again. A badge before it shows the run's state, such as *Running* or *Done*, or "Waiting" until the run has
started.

### Result

*Result*, a card of the *Publication* page once the change is published, first says "The sources have been processing
again since …. The result is shown when they are done." When all affected sources are done, it shows for each affected
knowledge base "Accuracy" with the test questions' accuracy and their number, and under it "Before:" with the accuracy of
the run compared with and how many questions got better and worse. "The test questions are running." means the result is
not in yet. A knowledge base without test questions shows no accuracy.

### Keep

*Keep*, in the *Result* card of the *Publication* page, says that the change stays, and the card then shows "The change is
kept." The change was already published, so *Keep* saves nothing: it only puts the decision away on the page you have
open, and *Keep* and *Restore* show again when the page is opened anew. It is shown to the *Platform administrator*,
*Department administrator* and *Processing editor* roles.

### Restore

*Restore*, in the *Result* card of the *Publication* page, opens the dialog "Restore version …?" with the number of the
version before the change: "Version … is published again and the sources are processed again. Within 14 days the earlier
passages are taken back without reading the documents again." Confirming shows "Version … is published again." and the
header shows *Restored*. It is shown to the *Platform administrator*, *Department administrator* and *Processing editor*
roles when an earlier published version exists
([version_not_rollbackable](../reference/error-codes.md#version_not_rollbackable)).

## What you can do here

The tasks below need the *Platform administrator*, *Department administrator* or *Processing editor* role.

### Confirm a processing change

1. On a source's page, select *Edit processing*, change the settings and select *Publish…*. The *Publication* page
   opens with "Working out what needs processing again".
2. When the plan shows, read the table's *Total* line (*Documents*, *Pages to read*, *Time*) and *Affected sources*.
3. Select *Confirm*. The dialog *Publish the change?* opens.
4. Select *Confirm* in the dialog. The notice "The change is published. The sources are being processed again." shows,
   and each affected source shows its run's state.
5. Wait for the *Result* card to show the accuracy before and after.

### Restore the version before a change

1. On the *Publication* page of the change, read the *Result* card.
2. Select *Restore*. The dialog "Restore version …?" opens.
3. Select *Restore* in the dialog. The notice "Version … is published again." shows, and the sources are processed again.

## When something looks wrong

The questions below are the ones people ask about the *Publication* page. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Confirm button?

*Confirm* is shown only to the *Platform administrator*, *Department administrator* and *Processing editor* roles, only
when the plan is ready, and not when the plan has been replaced by a newer one or is already published. While the card
says "Working out what needs processing again", wait: the page updates by itself.

### Why does confirming say the processing has changed?

"The processing has changed since the plan was made. Make a new plan." means someone published another change to the same
processing after this plan was made, for example a topic change on the knowledge base's *Topics* tab. The plan no longer
fits. Open the source's *Edit processing* again, make the change on top of the current version and confirm the new plan.

### Why is there no Restore button?

*Restore* is shown only to the roles that may edit processing, only after the change is published, and only when an
earlier published version exists to go back to. After a restore, or after *Keep*, the buttons give way to a line saying
so.

## Related

- [Source](source.md): the *Processing* card and *Edit processing*.
- [Knowledge base, Topics tab](collection-topics.md): topic changes, which are processing changes confirmed in a dialog.
- [Knowledge base, Quality tab](collection-quality.md): the test questions behind the result.
- [Run states](../reference/run-states.md).
- [Cross-rules: V24](../reference/v-rules.md#v24-pipeline-parameters-and-template).
- [Error codes and messages](../reference/error-codes.md).
