---
title: Assistant, Usage tab
kind: page
route: assistant?tab=usage
policy: read
topics: [assistants, costs, usage]
also: [statistics, use, cost, questions, ratings, thumbs, användning, statistik, kostnad, kostnader, frågor, betyg, tumme upp, tumme ner, fel i användningskortet, kostnad men inga frågor, antalet frågor skiljer sig]
since: 0.13.0
generated: false
---

# Assistant, Usage tab

The *Usage* tab of an assistant's page shows how much the assistant is used and what its model calls cost, for a period
you choose.

## What it is for

The *Usage* tab answers two questions about an assistant: is it used, and what does it cost? The *Use* card shows when
the assistant was last used, and for the chosen period how many questions it was asked, how many of them it found
nothing for, and the thumbs up and down its answers got. The *Cost* card shows what the assistant's model calls cost in
the same kind of period, split by step, by app and by how the answers went, with the test panel's calls apart from real
use.

The figures help decide whether an assistant is worth keeping, whether its knowledge bases cover what people ask (a high
count under *Not found*), and whether a change to its settings made it dearer. The *Quality* tab's *Content gaps* card
shows which documents the unanswered questions came nearest to.

## Who sees it

Every role that opens an assistant's page sees its *Usage* tab and the *Cost* card. The figures of the *Use* card come
from the same data as the *Feedback* page and are shown to the roles that may see feedback. Each row of the table is one
role and what it sees on the tab.

| Role | On the Usage tab |
|---|---|
| *Platform administrator* | The *Use* card and the *Cost* card. |
| *Department administrator* | The *Use* card and the *Cost* card. |
| *Reviewer* | The *Use* card and the *Cost* card. |
| *Read access* | The *Use* card and the *Cost* card. |
| *Editor* | The *Cost* card, and a line in place of the *Use* card. |
| *Processing editor* | The *Cost* card, and a line in place of the *Use* card. |
| *Skill editor* | The *Cost* card, and a line in place of the *Use* card. |

Nothing on the tab can be changed: it only shows figures. [Roles and policies](../reference/roles-and-policies.md) lists
the policies behind each role.

## What is on it

The *Usage* tab has two cards: *Use* at the top and *Cost* under it. Each has its own *Period*, so the two can show
different periods.

### Use

*Use*, on the *Usage* tab, is the card of the assistant's use. Its first line says "Last used" with the date, or
*Not used yet.* Under it, for the chosen period: *Questions*, the number of questions the assistant was asked in its
apps; *Not found*, how many of them it found nothing for in its knowledge bases; and *Ratings*, the thumbs up and down
that people gave its answers, as "… up · … down". Questions asked in the test panel are not counted.

### Period

*Period*, on the *Use* and *Cost* cards of the *Usage* tab, chooses the days the card counts: *Last 30 days*, the
default, *Last 90 days* or *Last 12 months*. A change reloads the card at once.

### Cost

*Cost*, on the *Usage* tab, is the card of what the assistant's model calls cost in the chosen period. At the top is the
total, with the part *From the AI gateway* (the cost the gateway reported) and the part *Estimated* (calls priced from
the model list because the gateway gave no cost). *Per* chooses whether the figures are counted by *Day* or by *Month*.
With no model calls in the period it says "No model calls in this period."

### By step

*By step*, on the *Cost* card of the *Usage* tab, is a table of the cost per step of answering, such as *Answer*,
*Query embedding* or *Assistant test* (the test questions' answers), with the number of *Calls*, the *Tokens* and the
*Cost* of each. When the platform can read the AI gateway's own figures for the assistant's key, a *Gateway* column
shows the gateway's cost per step beside it, and a line under the tables gives the gateway's total for the key.

### By client

*By client*, on the *Cost* card of the *Usage* tab, is a table of the cost per app that the questions came from, with
the same columns as *By step*. The test panel's calls are on a row of their own, *Test panel*, so that testing is not
mistaken for use; the answers of the test questions and of the nightly answer evaluation are counted there too.

### By outcome

*By outcome*, on the *Cost* card of the *Usage* tab, is a table of the answers by how they went, such as *Answered*,
*Answered from general knowledge*, *Not found* or *Error*, with the number of *Turns*, the cost *From the AI gateway*,
the *Estimated* cost and the *Cost per turn*. *By outcome in the test panel* is the same table for the test panel's
questions. A table is shown only when there are such answers in the period.

### Notes under the cost

The notes under the tables on the *Cost* card of the *Usage* tab explain the figures. "Estimated: … calls had no cost
from the gateway and are priced from the model list." says how many calls were estimated. When other assistants or
knowledge bases share the assistant's gateway key, a note says that the gateway's figures include theirs. When the
gateway's own figures cannot be read, the link *See the key’s usage in the AI gateway* opens them in the gateway.

## What you can do here

The *Usage* tab has nothing to change; it is read, for one assistant, for a period you choose.

### See what an assistant cost last month

Reading an assistant's cost on the *Usage* tab shows where the money went, by step, by app and by outcome.

1. Open the assistant's page and select the *Usage* tab. The *Use* and *Cost* cards show the last 30 days.
2. In the *Cost* card, choose *Last 90 days* in *Period* if 30 days is too short. The card reloads.
3. Choose *Month* in *Per* to count by month instead of by day.
4. Read the total, then *By client* to see which app the cost came from and whether the *Test panel* row is a large part
   of it.
5. Read *By outcome* to see what each answered question cost, against what the questions that found nothing cost.

## When something looks wrong

The questions below are the ones people ask about the *Usage* tab.

### Why is there no Use card?

The *Use* card on the *Usage* tab reads the same figures as the *Feedback* page, and the admin API gives them only to
the *Platform administrator*, *Department administrator*, *Reviewer* and *Read access* roles. The *Editor*,
*Processing editor* and *Skill editor* roles see, in its place, "Questions, not found and ratings are shown to the roles
that read feedback."; the *Cost* card under it works for every role.

### Why does Questions differ from Questions, 7 days on the list?

*Questions* on the *Usage* tab counts the chosen period, such as the last 30 days, while *Questions, 7 days* on the
*Assistants* page counts the last seven days, today included. Neither counts the test panel's questions; the test
panel's cost is on the *Cost* card's *Test panel* row instead.

### Why is there cost but no questions?

The *Cost* card on the *Usage* tab counts every model call made for the assistant: real questions, the test panel, the
test questions that run after each publish and when someone runs them, and the nightly answer evaluation. An assistant
that is not offered in any app yet can therefore have cost but no questions. *By client* and *By step* show where the
calls came from.

## Related

- [Assistant, Quality tab](assistant-quality.md): the *Content gaps* card, about the questions that were not answered.
- [The assistant's test panel](assistant-test-panel.md): the test calls counted apart.
- [Assistants](assistants.md): the list, with *Questions, 7 days*.
- [Roles and policies](../reference/roles-and-policies.md).