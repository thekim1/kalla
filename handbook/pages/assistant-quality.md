---
title: Assistant, Quality tab
kind: page
route: assistant?tab=quality
policy: read
topics: [assistants, quality, testing]
also: [test questions, answer evaluation, content gaps, regression test, testfrågor, kvalitet, svarskvalitet, utvärdering, innehållsluckor, saknat innehåll, testfrågan misslyckades, svaret ser rätt ut, inga siffror, kör testfrågor saknas]
since: 0.13.0
generated: false
---

# Assistant, Quality tab

The *Quality* tab of an assistant's page shows how well the assistant answers: its test questions and their latest
report, the nightly answer evaluation, and the content gaps its users ran into.

## What it is for

The *Quality* tab answers the question "does the assistant still answer well?" in three ways. Its test questions are
questions the assistant should answer in a certain way, written by the people who run it; they run after every publish,
and whenever someone runs them, and the latest report says how many answers were as expected and which got better or
worse than in the version before. After a publish that made answers worse, the report offers to restore the version
before.

The *Answer evaluation* card shows the nightly check of the published version: how much of what the answers claim is
supported by the sources they cite, and how often the cited sources support a claim. The *Content gaps* card shows the
share of real questions that the knowledge bases could not answer, and the documents those questions came nearest to,
which is where content is missing or unclear.

The results are advice: nothing is blocked by them, and no publish waits for them.

## Who sees it

Every role that opens an assistant's page sees its *Quality* tab and the three cards. Working on the test questions is
for the roles that may edit assistants. Each row of the table is one role and what it can do on the tab.

| Role | On the Quality tab |
|---|---|
| *Platform administrator* | Adds, edits, removes and runs test questions, and keeps or restores after a publish. |
| *Department administrator* | Adds, edits, removes and runs test questions, and keeps or restores after a publish. |
| *Editor* | Adds, edits, removes and runs test questions, and keeps or restores after a publish. |
| *Processing editor* | Reads the test questions, the report and the cards. |
| *Reviewer* | Reads the test questions, the report and the cards. |
| *Skill editor* | Reads the test questions, the report and the cards. |
| *Read access* | Reads the test questions, the report and the cards. |

[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Quality* tab shows, from the top: a line on what the test questions are, the *Latest report* card, the controls
that run the test questions, the list of test questions, the *Answer evaluation* card and the *Content gaps* card.

### Latest report

*Latest report*, on the *Quality* tab, is the card with the result of the test questions' latest run. Before any run it
says *No run yet.* While a run is going it reads "Running…" with how many questions are done, and it updates by itself
until the run ends. A finished run shows how many test questions were asked and how many were as expected, the result of
the version before in brackets, how many got worse and better, and the version and time of the run.
*Questions that changed* lists the questions that got *Better than before* or *Worse than before*, with the judge's
reason. *All questions* lists every question with *As expected* or *Not as expected*, whether the document and phrase
were found, the judge's verdict and the *Answer* itself. An answer is not shown when the run could use the pages of a website
that isn't open to everyone, and those pages are out of the answers now or have been deleted. *About the test questions* explains how the result is reached.

### Restore after a publish

*Restore version*, with the number of the version before, appears in the *Latest report* card on the *Quality* tab when
the latest run is of a version just published and has a version before it to compare with. Read the changed questions
first. Doing nothing keeps the published version. *Restore version* asks once ("Version … is published again as a new
version. Your draft is kept.") and then publishes the version before again, as a new version. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Run test questions

*Run test questions*, on the *Quality* tab, asks every test question now, with *Run on* choosing *The draft* or
*The published version* (only those the assistant has). The line under it says how many model calls that takes: two per
question, one answer and one judgement. It is greyed out while a run is going, and shown only to the roles that may
edit, when there are test questions. A run is refused while another is going
([test_run_running](../reference/error-codes.md#test_run_running)), when you already have three runs waiting or running
([test_runs_waiting](../reference/error-codes.md#test_runs_waiting)) and when the tested version has no language model.
The test questions also run by themselves after every publish and restore.

### The list of test questions

The list of test questions, on the *Quality* tab, shows each question with what a good answer does, the expected
document and the expected phrase, when they are set. A line beside the document warns when
*The expected document has been deleted.* or *The expected document is not in a knowledge base the assistant uses.* The
count above the list reads "… of 30 test questions": an assistant has at most 30
([test_question_invalid](../reference/error-codes.md#test_question_invalid)). *Add test question* adds one and is hidden
at 30. On each question, *Edit test question* opens it and *Remove* takes it away after one confirmation
(*Remove the test question?*); earlier runs keep it as it was asked. When there are none, the tab says "No test
questions yet. Add a few questions people really ask, and say what a good answer does."

### Question and what a good answer does

*Question* and *What a good answer does* are the two required fields of the *Add test question* and *Edit test question*
panels on the *Quality* tab. *Question* is asked as a user would ask it. *What a good answer does* is written in your
own words, such as "Refers to the contact centre and gives no fee."; an AI judge compares the answer with it. Each can
be at most 2,000 characters. An empty field says "Enter the question." or "Say what a good answer does."

### A document the answer should cite

*A document the answer should cite (optional)*, in the test question panels on the *Quality* tab, names a document the
answer should use as a source. Choose the *Knowledge base* among those the draft links, type at least two letters of the
title in *Search by title*, and select *Choose* beside the document; *Remove the document* takes it away again. A
document outside the assistant's knowledge bases is refused
([test_question_document_unlinked](../reference/error-codes.md#test_question_document_unlinked)).

### A phrase the answer should contain

*A phrase the answer should contain (optional)*, in the test question panels on the *Quality* tab, is a word or phrase
the answer must include; upper and lower case do not matter. It can be at most 200 characters. The phrase and the
document are checked exactly, unlike the judge's comparison with what a good answer does.

### Answer evaluation

*Answer evaluation*, on the *Quality* tab, is a card with the latest nightly check of the published version: each night
it answers test questions of its knowledge bases, and a judge checks the answers against the sources they cite. It shows
the date and version of the last run, *Faithfulness* (claims in the answers that the cited sources support),
*Citation precision* (cited sources that support a claim), each with the run before for comparison, the number of
*Questions*, how many had their *Expected source cited*, and how many answers got better or worse than in the run
before. *Answers without a citation in chat* is the share of real answers of the last days that cited nothing. While the
nightly run is switched off on the *Settings* page, the card says so and keeps the last run's figures.

### Content gaps

*Content gaps*, on the *Quality* tab, is a card with the share of the period's questions that were not answered from the
knowledge bases: those that ended not found and those answered from general knowledge. Its table lists the
*Nearest document* those questions came to, with its *Knowledge base* and the counts under *Not found* and
*General knowledge*, most first. *No hit* is the row of questions whose search found nothing. *Period* chooses
*Last 30 days*, *Last 90 days* or *Last 12 months*. The table shows 20 rows until *Show all*; *Download CSV* downloads
the whole list. It holds counts only: no question, answer or user.

## What you can do here

The tasks below are done on an assistant's *Quality* tab. Each needs the *Platform administrator*,
*Department administrator* or *Editor* role.

### Add a test question

Adding a test question on the *Quality* tab makes the assistant answer it after every publish.

1. Select *Add test question*. The *Add test question* panel opens.
2. Type the *Question* as a user would ask it.
3. Write *What a good answer does* in your own words.
4. If the answer should cite a particular document, choose its *Knowledge base*, type part of its title in
   *Search by title* and select *Choose* beside it.
5. If the answer should contain a phrase, type it in *A phrase the answer should contain (optional)*.
6. Select *Save*. The panel closes, the notice "The test question has been saved." shows and the question is in the
   list.

### Run the test questions now

Running the test questions on the *Quality* tab checks the draft, or the published version, before or after a change.

1. If the draft form on the *Build* tab has unsaved changes, save them there first: a run asks the saved draft.
2. Choose *The draft* or *The published version* in *Run on*.
3. Select *Run test questions*. The notice "The test questions are running. The report shows here when they are done."
   shows, and *Latest report* counts the questions as they are done.
4. When the run ends, read *Questions that changed* in *Latest report*, then *All questions* for the details.

## When something looks wrong

The questions below are the ones people ask about the *Quality* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why did a test question fail when the answer looks right?

A test question on the *Quality* tab is *As expected* only when every check it has passes: the AI judge's verdict is "as
expected", the expected document, where set, is cited, and the expected phrase, where set, is in the answer. A judge
that is unsure counts as not as expected. The judge can be wrong: open the *Answer* under the question in
*All questions*, read the judge's reason, and sharpen *What a good answer does* when it was read in a way you did not
mean. The document and phrase checks are exact, so a phrase written differently in the answer counts as missing.

### Why is there no Run test questions button?

*Run test questions* is shown only to the *Platform administrator*, *Department administrator* and *Editor* roles, and
only while the assistant has at least one test question and a draft or a published version to run on. Add a test
question first with *Add test question*.

### Why does the Answer evaluation card show no figures?

*Answer evaluation* shows figures only after a nightly run: it says "No answer evaluation yet." until the published
version's knowledge bases have test questions to answer. When the nightly run is switched off on the *Settings* page,
the card says so; a *Platform administrator* switches it on there.

## Related

- [Assistant, Build tab](assistant-build.md): the draft, and publishing it.
- [The assistant's test panel](assistant-test-panel.md): one question at a time, and *Save as test question*.
- [Assistant, Versions tab](assistant-versions.md): restoring an earlier version.
- [Cross-rules: V33, assistant test questions](../reference/v-rules.md#v33-assistant-test-questions).
- [Error codes and messages](../reference/error-codes.md).