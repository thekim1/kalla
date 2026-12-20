---
title: Home
kind: page
route: overview
policy: read
topics: [home, monitoring]
also: [overview, start page, dashboard, needs attention, get started, health, your access, översikt, startsida, hem, kräver uppmärksamhet, kom igång, hälsa, din behörighet, hämtningar, körningar, röd prick, gul prick, hälsan är röd, kräver uppmärksamhet saknas, checklistan kommer tillbaka, assistenten saknas]
since: 0.13.0
generated: false
---

# Home

*Home* is the admin UI's start page: what needs you, how far each knowledge base has come, how the assistants are used,
and whether fetching and the syncs work.

## What it is for

*Home* is the page the admin UI opens on. It greets you by your first name and says which departments and roles you
have, then shows, from the top, what needs a person before what merely runs:

1. For a *Platform administrator*, reminders before a sign-in secret expires and notices about the deployment.
2. *Needs attention*: the things someone has to look at, such as a removal waiting for a decision or fetches that keep
   failing, each with a link to the page where it is dealt with.
3. *Set up the platform*, on a new installation, and *Get started*: the steps from the first source to an assistant
   that people can use, one checklist per knowledge base that is not done yet.
4. *Assistants in use*: the published assistants and how much they were asked in the last 7 days.
5. *Health*: the fetches of the last 24 hours, the job queue, and the organisation and model syncs.

A part that has nothing to show is left out, so on a quiet day *Home* may show only *Assistants in use* and *Health*.
*Home* changes nothing by itself; the only things done on the page are hiding a checklist or a notice in your browser
and dealing with an unused assistant with *Keep* or *Archive*.

## Who sees it

Every role of the admin UI opens *Home*, and each person sees what concerns the departments they belong to; a
*Platform administrator* sees every department. Each row of the table is one role.

| Role | On Home |
|---|---|
| *Platform administrator* | Sees every department, the secret reminders, the deployment notices, *Set up the platform* and the platform's own *Needs attention* items; uses *Keep* and *Archive*. |
| *Department administrator* | Sees their departments; uses *Keep* and *Archive*. |
| *Editor* | Sees their departments; uses *Keep* and *Archive*, and *Create knowledge base* when there is none. |
| *Processing editor* | Sees their departments; no buttons but *Hide* and *Fold*. |
| *Reviewer* | Sees their departments; no buttons but *Hide* and *Fold*. |
| *Skill editor* | Sees their departments; no buttons but *Hide* and *Fold*. |
| *Read access* | Sees their departments; no buttons but *Hide* and *Fold*. |

*Create knowledge base* is shown to the *Platform administrator* and *Department administrator* too. A person who signs
in without any Källa role sees only the greeting and the line "You have no role in Källa yet. Contact the platform team
if you need access." [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

*Home* shows the greeting, then the notices, *Needs attention*, *Set up the platform* and *Get started*,
*Assistants in use* and *Health*, each described below.

### The greeting and Your access

The greeting at the top of *Home* says "Good morning", "Good afternoon" or "Good evening" by the time of day in Sweden,
with your first name. Under it are your departments, your roles and the link *Your access*, which opens a side panel
with your *Roles* and *Departments*. Each department shows its name, its code and where it came from: *From your
account* or *Through a member group*. A *Platform administrator* also reads "As a platform administrator you see all
departments." A department the platform does not know is shown as "Unknown department" with its code. Under *Versions*
the panel names the running Källa release and the AI gateway's, "AI gateway (Fors)" with its version, or "AI gateway
(Fors): not reached yet" until the gateway has answered.

### Reminders and deployment notices

The reminders and notices at the top of *Home* are shown only to a *Platform administrator*. A reminder appears from 30
days before a sign-in client secret stored in the setup wizard expires, for the admin UI or Open WebUI, and says the
date and how to renew it. A deployment notice says that the deployment still sets variables that this version no longer
reads; they have no effect, and the person who runs the deployment removes them. Each has *Hide*, which hides it in
this browser until the date or the variables change.

### Needs attention

*Needs attention*, with the number of items in brackets, is a card on *Home* that lists what someone has to look at,
one line each, with a link: *Review* for a removal waiting for a decision, *Show* for the rest. The link opens the page
where the item is dealt with, such as the run, the knowledge base's *Quality* tab or the assistant. A backup item has no
link, because it is dealt with on the server. An item disappears by itself as soon as its cause is gone; nothing is
stored or acknowledged. Every role gets the items of its own departments' knowledge bases, sources and assistants; the
syncs, the feedback import, the platform's model settings and the backups are for a *Platform administrator* only. The
number also shows beside *Home* in the menu. When there is nothing, the card is absent. Every kind of item, its text and
why it is raised is in [Needs attention kinds](../reference/needs-attention.md).

### Keep

*Keep*, on a *Needs attention* line about an assistant with no questions in 90 days, says the assistant is still wanted.
The line goes, and the notice says *Home* won't raise it as unused for 90 days. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles.

### Archive

*Archive*, on a *Needs attention* line about an assistant with no questions in 90 days, hides the assistant from every
app after the confirmation *Archive the assistant?*: "The assistant disappears from all clients. Versions, audience and
statistics are kept, and you can bring it back." The notice then says it has been archived. It is shown to the
*Platform administrator*, *Department administrator* and *Editor* roles; *Bring back* is on the assistant's page.

### Set up the platform

*Set up the platform* is a card on *Home* for a *Platform administrator* on a new installation, shown until the
platform has an active default embedding profile. It reads "Create the embedding profile first: it is the model that
indexes the content, and no knowledge base can be created without it."

### Create the embedding profile

*Create the embedding profile*, in the card *Set up the platform*, opens the *Models* page on its *Embedding* tab, where
the embedding profiles are. Only a *Platform administrator* sees it. Once a profile is active, the card is gone.

### Get started

*Get started* on *Home* takes two forms. While your departments have no knowledge base, it is one card that reads "You
have no knowledge bases yet. Start by creating one." Otherwise it is one checklist for each knowledge base whose steps
are not all done, among your departments' 50 most recently changed knowledge bases. The steps are *Add source*,
*First fetch*, *Test questions*, *Evaluation*, *Publish the knowledge base*, *Create assistant*, *Publish the assistant*, and
*Make available in Open WebUI*, or *Connect an app with a key under Apps and keys* where the platform has no Open WebUI.
Each step is a link to the page that does it and is marked done, in progress or not done; the platform works out the
steps from what exists, so nothing is ticked by hand. A checklist leaves *Home* once a published assistant that uses the
knowledge base is offered in an app.

### Create knowledge base

*Create knowledge base*, in the *Get started* card shown while your departments have no knowledge base, opens the
*Knowledge bases* page, where a knowledge base is created. It is shown to the *Platform administrator*,
*Department administrator* and *Editor* roles.

### Fold

*Fold*, on a *Get started* checklist of a knowledge base that is already published, folds the checklist to one line,
such as "Personalhandbok: 5 of 8 steps done". Such a checklist starts folded; select the line to unfold it again.

### Hide

*Hide*, on a *Get started* checklist, hides that checklist in this browser. A button such as "Show 2 hidden" under the
checklists brings every hidden one back. Hiding is remembered in this browser only: another browser, or cleared browser
data, shows them again.

### Assistants in use

*Assistants in use*, with *Last 7 days* beside it, is a table on *Home* with one row for each published assistant of
your departments that is not archived, the most asked first. The 7 days are counted in Swedish time, today included. A
row opens the assistant's *Usage* tab. Zeros are grey, and when no assistant was asked anything the card says "No
questions in the last 7 days" but keeps the rows. The card is absent while no assistant is published. On a phone the
rows are cards.

### Assistant

*Assistant*, the first column of *Assistants in use*, is the assistant's name.

### Questions

*Questions*, a column of *Assistants in use*, counts the questions the assistant was asked in its apps in the last 7
days. Questions asked in the assistant's test panel are not counted.

### Not found

*Not found*, a column of *Assistants in use*, counts the questions of the last 7 days that the assistant could not
answer from its knowledge bases. A high number suggests content is missing.

### Thumbs up

*Thumbs up*, a column of *Assistants in use*, counts the answers of the last 7 days that people rated with a thumbs up.

### Thumbs down

*Thumbs down*, a column of *Assistants in use*, counts the answers of the last 7 days that people rated with a thumbs
down. The *Feedback* page shows each rating with its reason and the documents the answer cited.

### Cost

*Cost*, a column of *Assistants in use*, is what the assistant's model calls cost in the last 7 days, in US dollars:
the AI gateway's cost, plus an estimate where the gateway has not reported one yet. Calls from the test panel count, so
an assistant can have a cost without questions.

### Health

*Health*, at the bottom of *Home*, is one line of four states, each with a dot that is green while it is fine, amber or
red when it is not, and grey when there is nothing yet; the words say the same as the colour. The four are
*Fetches, 24 h*, *Queue*, *Organisation sync* and *Model sync*. *Queue* counts the jobs waiting to run, with how long the oldest has
waited. *Organisation sync* and *Model sync* show "Last success:" and when, or "No successful sync yet", and a red badge
such as "2 failures in a row". *Organisation sync* links to the *Organisation* page; *Model sync* links to *Models* for a
*Platform administrator* only.

### Fetches, 24 h

*Fetches, 24 h*, the first state of *Health* on *Home*, sums the runs of your departments' sources that started in the
last 24 hours: how many are done, with remarks, failed or running, or "none". A run waiting for a deletion decision
counts as with remarks; cancelled runs are not counted. The dot is red when a run failed, amber when one has remarks.
The link opens the *Knowledge bases* page.

### By department

*By department*, under the *Health* line on *Home*, unfolds the counts behind *Fetches, 24 h*: one line for each
department with runs in the last 24 hours, with a badge for each outcome, such as "1 done". It is shown only when some
department has runs in the window.

## What you can do here

The tasks below start on *Home*. Each says which roles can do it.

### Deal with an item in Needs attention

Any role can follow an item; what can be done on the page it opens depends on the role.

1. Read the line in *Needs attention*. It names the object and the figures behind the item.
2. Select *Review* or *Show* on the line. The page where the item is dealt with opens, such as the run of a removal
   waiting for a decision.
3. Deal with the cause there. Back on *Home*, the line is gone once the cause is gone.

### Keep or archive an unused assistant

This needs the *Platform administrator*, *Department administrator* or *Editor* role.

1. Find the line "No questions in 90 days:" with the assistant's name in *Needs attention*.
2. To keep the assistant, select *Keep*. The line goes and is not raised again for 90 days.
3. To take it out of every app, select *Archive*, then *Archive* in the dialog *Archive the assistant?*. The line goes
   and the assistant is archived.

### Follow a knowledge base to a working assistant

Any role can read the checklists; the steps themselves need the roles their pages ask for.

1. Find the knowledge base's checklist under *Get started*. If it is folded, select its line to unfold it.
2. Select the first step not done. Its page opens, such as the knowledge base's *Content* tab for *Add source*.
3. Do the step and come back to *Home*. The step is marked done.

## When something looks wrong

The questions below are the ones people ask about *Home*.

### Why is Needs attention missing?

*Needs attention* is absent from *Home* when nothing needs attention in your departments: the card is shown only while it
has at least one item. Items about other departments' knowledge bases, including those shared with you, go to their
own department. The syncs, the feedback import, the platform's model settings and the backups are shown only to a
*Platform administrator*.

### Why is a Health dot amber or red?

A dot on the *Health* line turns amber or red when that part is not fine. For *Fetches, 24 h* it is red when a run
failed and amber when one finished with remarks or waits for a deletion decision: unfold *By department*, open the
knowledge base, and the source's runs say why. For *Organisation sync* or *Model sync* it is red after a failed sync;
after 3 in a row, a *Platform administrator* also sees an item in *Needs attention*. Tell the platform team when a sync
keeps failing.

### Why does a checklist come back?

A *Get started* checklist hidden with *Hide* comes back in another browser, after the browser's data is cleared, or
after "Show" with the number of hidden checklists is selected, because hiding is remembered only in the browser where it
was done. A checklist leaves *Home* for good only when all its steps are done.

### Why does an assistant I use not show under Assistants in use?

*Assistants in use* shows only published assistants of your own departments that are not archived. An assistant that
has never been published, one that is archived, or one of another department is not listed. The questions are counted
in the 7 days up to today, so yesterday's questions are there but questions asked in the test panel are not.

## Related

- [Needs attention kinds](../reference/needs-attention.md): every item, its text and why it is raised.
- [Run](run.md): the run a removal or a failing fetch links to.
- [Knowledge bases](collections.md): the list behind *Fetches, 24 h* and *Create knowledge base*.
- [Assistant, Usage tab](assistant-usage.md): where a row of *Assistants in use* leads.
- [Models, Embedding tab](platform-models-embedding.md): creating the embedding profile.
- [Organisation](organisation.md): departments, teams and the organisation sync.
- [Map](map.md): which knowledge bases feed which assistants and channels.
- [Roles and policies](../reference/roles-and-policies.md).
