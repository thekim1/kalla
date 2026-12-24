---
title: Knowledge base, Quality tab
kind: page
route: collection?tab=quality
policy: read
topics: [knowledge-bases, evaluation, search]
also: [test questions, evaluation, recall, accuracy, search settings, tune the search, found nothing, age decay, testfrågor, utvärdering, träffsäkerhet, sökinställningar, finjustera sökningen, hittade inget, åldersavtagande, sökkvalitet, hittade inget för ofta, för många svar att den hittade inget, höja gränsen, sänka gränsen, träffsäkerheten sjönk, sämre träffsäkerhet, fälten är gråa]
since: 0.13.0
generated: false
---

# Knowledge base, Quality tab

The *Quality* tab of a knowledge base's page holds the knowledge base's test questions and evaluations, and the search
settings under *Tune the search*.

## What it is for

The *Quality* tab answers how well the search finds the right documents in the knowledge base. Test questions are put to
the search, and the evaluation checks whether each question's expected documents come among the first 10 results. The
share that does is the accuracy, a number from 0 to 1, shown here, on the *Overview* tab and in the list of knowledge
bases. The evaluation gives advice and blocks nothing.

Test questions come in two layers: *Generated* ones, which a language model writes from the documents after the first
fetch, and *From your organisation*, written or edited by people. The tab shows the latest evaluation with what got better
or worse, the trend of the latest evaluations, and every question.

*Tune the search*, at the bottom, holds the knowledge base's own search settings: how meaning search and keyword search
are weighed, how many passages are used, when the assistant should answer that it found nothing, and whether older
documents rank lower. A saved change applies at once and starts an evaluation, so its effect shows on the same tab;
*Try without saving* runs an evaluation with the values without saving them.

A dot before *Quality* in the tab row means the knowledge base has documents but no finished evaluation, or that the
latest one is 5 points or more worse than the one before.

## Who sees it

Every role of the admin UI opens the *Quality* tab of the knowledge bases of its departments; a knowledge base shared by
another department has no *Quality* tab. Each row of the table is one role and what it can do on the tab.

| Role | On the Quality tab |
|---|---|
| *Platform administrator* | Creates and changes test questions, runs the evaluation, and changes and tries the search settings. |
| *Department administrator* | Creates and changes test questions, runs the evaluation, and changes and tries the search settings. |
| *Editor* | Creates and changes test questions, runs the evaluation, and changes and tries the search settings. |
| *Processing editor* | Reads the questions, the evaluations and the settings; the fields are greyed out. |
| *Reviewer* | Reads the questions, the evaluations and the settings; the fields are greyed out. |
| *Skill editor* | Reads the questions, the evaluations and the settings; the fields are greyed out. |
| *Read access* | Reads the questions, the evaluations and the settings; the fields are greyed out. |

[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Quality* tab shows, from the top, the cards *Test questions*, *Latest evaluation*, *Accuracy over time* (once there
are two evaluations), *Questions* and *Tune the search*, and the save bar while the search settings have unsaved changes.
Each card and field has a section below.

### Test questions

*Test questions*, the first card of the *Quality* tab, counts the knowledge base's test questions in each layer, *From
your organisation* and *Generated*, as "86 active · 3 out of date · 1 removed". Before there are any it says "Test
questions are created automatically when the first fetch is done (about 10–20 minutes)." For the roles that may change
them, the card has *Create test questions*, or *Create more* once generated questions exist, and *Run evaluation* once
there are questions.

### Create test questions

*Create test questions*, or *Create more*, in the *Test questions* card, opens the dialog *Create test questions?*, or
*Create more test questions?* once generated questions exist.
It says how many new questions are needed to reach the target and about how many calls to the language model that takes,
with the estimated tokens and cost (or that the model's price is unknown) and the model. When there are enough it says
nothing needs to be created, and the dialog's button is greyed out. Confirming shows "The test questions are being
created. It may take a while." A missing model gives
[evaluation_model_unset](../reference/error-codes.md#evaluation_model_unset).

### Cancel

*Cancel*, in the dialog *Create test questions?* (or *Create more test questions?*) and in the question dialogs of the *Quality* tab, closes the dialog
without creating or saving anything.

### Run evaluation

*Run evaluation*, in the *Test questions* card, puts every active test question to the search now. The button reads "The
evaluation is running …" until it ends, and then "The evaluation is done." shows with the new report under *Latest
evaluation*. When one is already running, the notice says the result shows when it is done. It needs test questions
([no_evaluation_set](../reference/error-codes.md#no_evaluation_set)). An evaluation also runs after each publish of the
knowledge base's processing, after a saved change to the search settings, and every night.

### Latest evaluation

*Latest evaluation*, a card of the *Quality* tab, shows the newest finished evaluation, or "No evaluation has been run
yet." Its title names the kind (a publication, a nightly run or a run on request), when it ran and the run it is compared
with. For each layer it shows *Accuracy (recall@10)*, before and after, and for the generated layer *MRR*, which also
weighs how high the expected document came. Lists of the questions that got worse and better, each with its place before
and after, and *About the evaluation* follow. *Show all questions* lists every question with *Place now*, *Place last
time* and *Coverage*.

### Proposed limits for found nothing

*Proposed limits for “found nothing”*, in the *Latest evaluation* card, appears when the questions from your organisation
include some that have no answer. It proposes the *Largest distance* and *Lowest keyword score* that best separate the
questions that have an answer from those that do not, with how many questions would end up wrong. *Use in Tune the
search* fills the values into *Tune the search* for you to save; it is shown to the roles that may change the settings.

### Accuracy over time

*Accuracy over time*, a card of the *Quality* tab, draws the accuracy and MRR of the latest 30 evaluations, the questions
from your organisation first. The table under the chart, *Earlier evaluations*, has the same figures with when each ran
and its kind; an evaluation with trial settings is marked "trial settings". The card shows once there are two
evaluations.

### Questions

*Questions*, a card of the *Quality* tab, lists the test questions with *Question* (and its expected answer in smaller
type), *Layer*, *Expected documents* (a count, or "no answer expected") and *State*: *Active*, *Out of date* or *Removed*.
*Search questions*, *Layer* and *State* above it narrow the list, and *Show more* loads more. A question whose expected
document was deleted says so and is left out of the evaluation until another document is chosen or it is removed; a
notice above the list counts them, with *Show them*.

A question whose document comes from a website that isn't open to everyone, and is out of the answers now, is also left out
of the evaluation. Its expected answer is not shown and it can't be changed, and a generated question isn't shown at all,
since it was made from the document. All of it is back when a platform administrator approves the website again. When
such a page has been deleted for good, its expected answers and generated questions are too: the row stays, without its text.

### Add question

*Add question*, in the *Questions* card, opens the dialog *New test question*. *Question* is required ("Enter a
question.") and can be at most 500 characters; *Expected answer (optional)* at most 1,000. *Expected documents* are the
documents the search should find, found with *Search documents by title*, at most 10; choose none if the knowledge base
has no answer to the question. *Save* shows "The question is being saved. It shows in the list in a moment." It is shown
to the *Platform administrator*, *Department administrator* and *Editor* roles.

### Edit and Remove a question

*Edit*, on a question's row in the *Questions* card, opens *Edit test question* with the same fields as a new one; a
generated question that is edited becomes a question from your organisation. *Remove*, on a question from your
organisation, asks *Remove the question?*: "The question is not used in coming evaluations. Earlier results are kept."
Both are shown to the *Platform administrator*, *Department administrator* and *Editor* roles.

### Tune the search

*Tune the search*, the last card of the *Quality* tab, holds the knowledge base's own search settings. Each field left
empty uses the platform's default, which its hint names, as in "Empty field: the platform’s default (100)." A saved change
applies at once: "The search settings have been saved. An evaluation is running." A value outside its range shows under
its field, and one the admin API still refuses gives
[retrieval_settings_invalid](../reference/error-codes.md#retrieval_settings_invalid).

### Weighting

*Weighting*, in *Tune the search*, has five fields. *Weight of meaning search* and *Weight of keyword search* take a
number from 0 to 5 (default 1,0 each): how much each kind of search counts. *Candidates per result list* is a whole number
from 20 to 200 (default 100). *Maximum number of passages per document* is from 1 to 10 (default 3).
*Maximum number of tokens when a passage is expanded* is from 0 to 4,000 (default 1,500).

### Coverage threshold for found nothing

*Coverage threshold for “found nothing”*, in *Tune the search*, decides when the assistant answers that it found nothing:
"If the best result is further away than the limit, the assistant answers that it found nothing." *Largest distance* is a
number from 0,05 to 1 (default 0,50); a higher limit lets weaker results through. *Lowest keyword score* is a number above
0, or empty, when only the distance decides.

### Use age decay

*Use age decay*, under *Age decay* in *Tune the search*, makes older documents of the chosen types rank lower. It is off
by default; ticked, it opens *Half-life in days*, *Weight* and *Document types*. Unticking it turns age decay off for the
knowledge base when the change is saved.

### Half-life in days

*Half-life in days*, under *Use age decay* in *Tune the search*, sets how fast the decay works, in days: the shorter the
half-life, the sooner a document counts as old. It starts at 730 and takes a number from 30 to 3,650.

### Weight

*Weight*, under *Use age decay* in *Tune the search*, is how much age counts in the ranking. It starts at 0,15 and takes a
number from 0 to 0,5; a higher weight lets age count for more.

### Document types

*Document types*, under *Use age decay* in *Tune the search*, names the kinds of documents the decay applies to,
separated by commas, for example pdf, page; it starts as pdf. Each must be lower-case letters, digits or hyphens, and at
least one is needed: "Enter at least one document type in lower-case letters, digits or hyphens."

### Try without saving

*Try without saving*, under the fields of *Tune the search*, runs an evaluation with the values in the form without saving
them: "A comparing evaluation is running with the new values. The result shows above, with the test questions." The page
scrolls back to the evaluation, which shows the run when it ends, marked as trial settings. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Save changes

The save bar at the bottom of the *Quality* tab appears as soon as *Tune the search* has an unsaved change, for the roles
that may change it, also after *Use in Tune the search* has filled in a proposal ("The proposal from the evaluation has
been filled in. Save to use it."). *Discard* puts the form back to what is saved, and *Save changes* saves it. Leaving the
tab or the page with unsaved changes asks first.

## What you can do here

The tasks below need the *Platform administrator*, *Department administrator* or *Editor* role.

### Create test questions and run the evaluation

1. Select *Create test questions* in the *Test questions* card. The dialog shows how many questions are needed and what
   creating them costs.
2. Select *Create test questions* in the dialog. The notice says they are being created.
3. When the card counts the questions, select *Run evaluation*. The button says the evaluation is running.
4. Wait for "The evaluation is done." The report shows under *Latest evaluation*.

### Add a question of your own

1. Select *Add question* in the *Questions* card. The dialog *New test question* opens.
2. Type the *Question*, and an *Expected answer (optional)* if you like.
3. Search for the expected documents with *Search documents by title* and add them, or add none for a question the
   knowledge base cannot answer.
4. Select *Save*. The question shows in the list in a moment.

### Change the search settings

1. Change the fields under *Tune the search*. The save bar appears.
2. To see the effect first, select *Try without saving* and read the evaluation when it ends.
3. Select *Save changes*. The notice says the settings are saved and an evaluation is running.

## When something looks wrong

The questions below are the ones people ask about the *Quality* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why are there no test questions?

Generated test questions are created automatically about 10 to 20 minutes after a knowledge base's first fetch is done.
Before that, and in a knowledge base without searchable documents, the *Test questions* card says so. Select *Create test
questions* to create them now; "No model is chosen for creating test questions." means a platform administrator must
first choose that model under *Settings*.

### Why did the accuracy drop?

A lower accuracy in *Latest evaluation* means fewer expected documents came among the first 10 results than in the run it
is compared with. The questions that got worse are listed with their places before and after. Common causes are changed
search settings, a changed processing, or documents that were removed or changed. Differences of a few percentage points
may be chance. Restore the earlier settings, or for a processing change use *Restore* on its publication.

### Why does the assistant answer that it found nothing too often?

Too many answers that the assistant found nothing means the knowledge base's *Coverage threshold for “found nothing”* is
too strict: **raise** *Largest distance*, or **lower** *Lowest keyword score*, in *Tune the search*. A question counts as
covered when its best result is no further away than *Largest distance* or, when a *Lowest keyword score* is set, when its
best keyword score reaches that score; only a question that is covered by neither gets the found-nothing answer. The
opposite symptom, answers built on results that do not really fit the question, means the threshold is too loose: lower
*Largest distance* or raise *Lowest keyword score*.

Don't guess the numbers. When the test questions include some that have no answer, *Proposed limits for “found nothing”*
in the *Latest evaluation* card proposes the two values that best separate the questions with an answer from those
without, and *Use in Tune the search* fills them in. Check the effect with *Try without saving* before *Save changes*,
then run the evaluation again. A found-nothing answer can also mean that the documents the question needs are not in the
knowledge base at all: look at the *Content gaps* card on the assistant's [Quality tab](assistant-quality.md#content-gaps)
before changing the threshold.

### Why are the fields greyed out?

The fields of *Tune the search* and the question buttons are greyed out or hidden for the *Processing editor*,
*Reviewer*, *Skill editor* and *Read access* roles. Ask an editor or a department administrator of the department to make
the change.

## Related

- [Knowledge base, Overview tab](collection-overview.md): the *Quality* tile.
- [Publication](publication.md): the evaluation after a change of processing, and *Restore*.
- [Assistant, Quality tab](assistant-quality.md): an assistant's own test questions.
- [Cross-rules: V16](../reference/v-rules.md#v16-retrieval-settings-ranges).
- [Needs attention](../reference/needs-attention.md#evaluation_worse): the *Home* items for worse quality.
- [Error codes and messages](../reference/error-codes.md).
