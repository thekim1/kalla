---
title: The assistant's test panel
kind: page
route: assistant?tab=build
policy: read
topics: [assistants, testing]
also: [test panel, try the draft, test question, preview, testa assistent, testpanel, prova utkastet, förhandsgranska, testfråga, testet svarar utan mina ändringar, testet hittade inget, testet nekas, found nothing, nothing found]
since: 0.13.0
generated: false
---

# The assistant's test panel

The test panel, on an assistant's *Build* tab, asks the assistant's saved draft one question and shows the answer, the
sources it found and what the answer cost, without anyone else seeing it.

## What it is for

The test panel is for trying an assistant before it is published, or after a change to its draft: you ask a question as
a user would, and see the answer the apps would give, which sources the search found, which of them the answer cited,
the language model, the time it took and the cost. The panel answers with the same steps as the apps do, so a weak
answer here is a weak answer in the apps.

The panel tests the saved draft, or the published version when the assistant has no draft. Knowledge bases that are not
published yet are searched too, so a new knowledge base can be tried before it is published. The apps that offer the
assistant play no part: the panel works before any app is chosen on the *Access* tab.

Nothing of the test is kept as a conversation, and the question is not counted in the assistant's questions. Its model
calls are counted as cost, on the *Usage* tab's *Cost* card under the test panel. A good question can be kept with
*Save as test question*, so that it is asked again after every publish.

## Who sees it

Every role that opens an assistant's *Build* tab sees the test panel, but only some roles may ask it a question; for the
others the admin API refuses the question. Each row of the table is one role and what it can do in the panel.

| Role | In the test panel |
|---|---|
| *Platform administrator* | Asks questions and saves a question as a test question. |
| *Department administrator* | Asks questions and saves a question as a test question. |
| *Editor* | Asks questions and saves a question as a test question. |
| *Skill editor* | Asks questions; cannot save a test question. |
| *Processing editor* | Sees the panel with its form and *Test* greyed out. |
| *Reviewer* | Sees the panel with its form and *Test* greyed out. |
| *Read access* | Sees the panel with its form and *Test* greyed out. |

Each person may ask at most 20 test questions a minute. [Roles and policies](../reference/roles-and-policies.md) lists
the policies behind each role.

## What is on it

The test panel has a form at the top, with the question and the general-knowledge level to test, and under it, once a
question has been answered, the answer with its details and the sources of the search. Where the panel sits depends on
the width of the screen.

### Where the test panel is

The test panel sits beside the draft on the *Build* tab, titled *Test*, when the window has room for both (about 1,280
pixels, less a docked admin assistant panel). On a narrower window it folds under the draft as *Try the draft*; select
it to open it. On a phone, *Try the draft* is a button in the save bar at the bottom, and it opens the panel as a sheet
over the whole screen while the unsaved draft stays in the form behind it. The question and its answer stay when the
panel moves between these places.

### Tests the saved draft

The line *Tests the saved draft. Save to try your changes.* appears at the top of the test panel while the draft form on
the *Build* tab has unsaved changes. The panel always asks the saved draft, so an answer at that moment does not show
the changes in the form yet. Select *Save changes* in the save bar, then ask again.

### Question

*Question*, in the test panel, is the question to ask the assistant, as a user would write it. Its hint says "The test
uses the draft and is not saved." A question can be at most 2,000 characters; a longer one is refused with the message
of [invalid_value](../reference/error-codes.md#invalid_value). The question stays in the field after the answer, so it
can be changed and asked again.

### General knowledge in this test

*General knowledge in this test*, in the test panel, chooses the general-knowledge level the question is answered at.
*The assistant’s level*, with the level in brackets, is the default and tests the assistant as it is set on the *Build*
tab. The other choices are the levels that are stricter than the assistant's own, down to
*Off: only the knowledge bases*: an app may ask for a stricter level in a chat, never a looser one, and this tests what
such an app would get. To test a looser level, change *General knowledge* in the draft and save.

### Test

*Test*, in the test panel, sends the question and waits for the answer. It is greyed out while *Question* is empty, and
for a role that may not test, with the line "Only a role that may edit assistants or skills can ask a test question."
under it. The
answer then appears under the form; for people who use a screen reader the panel also announces "The answer is ready",
with the outcome.

### Answer

*Answer*, in the test panel, is the answer as the people using an app would see it, with a badge for how it went:
*Answered*, *Answered from general knowledge*, *Found nothing* or *The search was not available*. Under it come the
general-knowledge level the answer used, the language model with where it runs and the time in milliseconds, the answer
length that was sent to the model, and the cost, for example "Cost: 0,0003 USD", with "(estimated)" after it when part
of it is an estimate. A cost below 0,0001 USD shows as less than that, never as nothing. When the answer was cut off,
the line *The answer stopped at the length limit.* shows; a longer limit is set under the draft's advanced settings.

### Answer from the model before filtering

*Answer from the model before filtering*, under the answer in the test panel, is a folded part with the model's own text
before the platform checked it, for example before links to sites that are not allowed became plain text. A backslash
inside an address in the answer, as in `https\://`, is what keeps apps from making it a link; the apps do not show it. An
address that a tool returned for the question stays a link when the model copied it unchanged. The part is shown only
when there is such a text, and it shows what the platform changed in the answer before the users saw it.

### Save as test question

*Save as test question*, under the answer in the test panel, opens the *Add test question* panel with the question
filled in, so that the question is asked again after every publish and judged against what a good answer does. Write
*What a good answer does*, add a document or a phrase if you like, and select *Save*. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles; [the Quality tab](assistant-quality.md)
describes the test questions.

### Sources in the search

*Sources in the search*, in the test panel, lists what the search found in the assistant's knowledge bases for the
question, best first. Each source shows its number, the document's title, *Cited* when the answer used it, where in the
document the passage is, and the passage itself (up to 600 characters). An answer that misses something can be checked
against the list: was the right passage found, and was it cited?

## What you can do here

The test panel is used on an assistant's *Build* tab. Asking a question needs the *Platform administrator*,
*Department administrator*, *Editor* or *Skill editor* role.

### Ask the draft a question

Asking the draft a question in the test panel shows the answer the apps would give once the draft is published.

1. If the draft form shows the save bar, select *Save changes*. The line
   *Tests the saved draft. Save to try your changes.* goes away.
2. Type the question in *Question*, as a user would write it.
3. If you want to test a stricter general-knowledge level, choose it in *General knowledge in this test*.
4. Select *Test*. The answer appears under the form with its badge, model, time and cost.
5. Read *Sources in the search* to see which documents the search found and which the answer cited.
6. If the question is worth asking after every publish, select *Save as test question*. The *Add test question* panel
   opens with the question filled in.

### Try a change to the instructions

Trying a change to an assistant's instructions in the test panel compares the answers before and after the change.

1. Ask a question in the test panel and read the answer. The answer stays in the panel.
2. Change the *Instructions* on the *Build* tab. The save bar appears.
3. Select *Save changes* in the save bar. The notice "The draft has been saved." shows.
4. Select *Test* again in the panel. The new answer replaces the old one and comes from the changed draft.
5. When the answer is right, publish the draft with *Publish draft*; until then the apps keep the published version.

## When something looks wrong

The questions below are the ones people ask about the test panel. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why does the test panel answer without my latest changes?

The test panel asks the saved draft, not what is in the form. While the form on the *Build* tab has unsaved changes, the
panel says *Tests the saved draft. Save to try your changes.* Select *Save changes* in the save bar and ask again. When
the assistant has no draft at all, the panel tests the published version.

### Why does the test say Found nothing?

*Found nothing*, on the answer in the test panel, means the search found nothing in the assistant's knowledge bases that
was close enough to the question, so the assistant said so instead of answering. Check that the right knowledge bases
are linked on the *Build* tab, that a link is not limited to topics that leave the answer out, and that the knowledge
base holds a document about the question. With *General knowledge* set to *Fallback* or *Open*, such a question is
answered from general knowledge instead.

### Why is the test refused?

A test question is refused when the assistant cannot answer at all. Without a language model the draft cannot be tested:
choose one under the advanced settings on the *Build* tab. The messages of
[test_assistant_unavailable](../reference/error-codes.md#test_assistant_unavailable) and
[test_budget_exceeded](../reference/error-codes.md#test_budget_exceeded) give the reason, such as a gateway key that
cannot be used or a budget that is used up; [test_answer_failed](../reference/error-codes.md#test_answer_failed) means
the model could not answer, and trying again may work. The *Processing editor*, *Reviewer* and *Read access* roles may
not ask the panel at all, so its form is greyed out for them.

## Related

- [Assistant, Build tab](assistant-build.md): the draft the panel tests, and publishing it.
- [Assistant, Quality tab](assistant-quality.md): test questions that run after every publish.
- [Assistant, Usage tab](assistant-usage.md): the test panel's cost, apart from real use.
- [Error codes and messages](../reference/error-codes.md).