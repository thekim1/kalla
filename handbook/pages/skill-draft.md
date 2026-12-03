---
title: Skills, Draft tab
kind: page
route: skill?tab=draft
policy: read-skills
topics: [skill]
also: [skill draft, edit skill, skill instructions, publish skill, validate skill, skill files, skill test questions, färdighet, färdigheter, utkast, redigera färdighet, instruktioner, publicera färdighet, validera, testfrågor, informationsklass, licens]
since: 0.13.0
generated: false
---

# Skills, Draft tab

The *Draft* tab of a skill's page holds the skill's draft, the one editable copy of the skill, and the header's
*Validate* and *Publish draft*.

## What it is for

The *Draft* tab is where a skill is written: a description that tells the model when to use the skill, the
instructions it follows, reference files it can read, the information class, and the test questions that show whether
it works. A skill is reviewed know-how that assistants use; every assistant that links the skill uses its served
version, so a change to the draft reaches no one when it is saved.

The way from a draft to the assistants has three steps. *Save changes* keeps the draft. *Publish draft* turns the saved
draft into a numbered version that can never change. *Serve*, on the *Versions* tab, gives that version to every
assistant that links the skill. Between saving and publishing, *Validate* checks the saved draft the way publishing
will, so a refusal can be fixed before anyone presses *Publish draft*.

A skill has one draft at a time. A new skill starts with an empty draft. After a publish the *Draft* tab shows the
latest version, and the first save starts a new draft from it.

## Who sees it

The *Draft* tab opens for the department that owns the skill; who may change the draft depends on the role. A skill
seen through a share, and a platform skill seen by anyone but a platform administrator, have no *Draft* tab: their page
opens on the *Versions* tab. Each row of the table is one role and what it can do on the *Draft* tab.

| Role | On the Draft tab |
|---|---|
| *Platform administrator* | Edits, validates and publishes the draft of every skill, platform skills included. |
| *Department administrator* | Edits, validates and publishes the drafts of the skills of their own departments. |
| *Skill editor* | Edits, validates and publishes the drafts of the skills of their own departments. |
| *Reviewer* | Reads the drafts of the skills of their own departments; the fields are greyed out. |
| *Read access* | Reads the drafts of the skills of their own departments; the fields are greyed out. |
| *Editor* | Reads the drafts of the skills of their own departments; the fields are greyed out. |

For a role that reads only, *Validate*, *Publish draft*, *Add file*, *Add test question* and the remove buttons are
hidden, and no save bar appears. An *Editor* links served skills to assistants on the assistant's *Build* tab but cannot
change a skill. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Draft* tab shows, from the top: a sentence on what saving does, the card *Fix this before you publish* when the
saved draft has problems, the result of *Validate* after it has run, and the fields *Description*, *Instructions*,
*Information class*, *Licence (optional)*, *Files*, *Tools* and *Test questions*. The save bar appears at the bottom
while there are unsaved changes. The header above the tabs carries the skill's name, its badges, and for those who may
edit, *Validate* and *Publish draft*.

### The draft's lead sentence

The sentence at the top of the *Draft* tab says what saving does now. Before the first version it reads "Saving keeps a
draft. Publish it as a version, then serve it to the assistants that link the skill." While a version is served and a
draft exists it reads "Version 1.0.0 stays served until you publish and serve another version.", with the served
version's number. Right after a publish there is no draft: the sentence reads "No draft: the form shows version 1.1.0.
Saving starts a draft from it.", and the form shows that version's text, which the first save copies into a new draft.

### Description

*Description*, on a skill's *Draft* tab, says what the skill does and when to use it. The models read it to decide
whether a question needs the skill, so name the subject and the kind of question, for example "Residents' parking
permits: who may apply, the fee and how to renew." It starts as the description given when the skill was created and
may be empty.

The counter under the field shows "… of 1,024 characters". A description is required and at most 1,024 characters;
saving an empty or longer one is refused with "The change was refused" and the line "Description: The skill breaks a
format rule: the description is required." ([skill_format](../reference/error-codes.md#skill_format)). Above 300
characters the field warns "Above 300 characters: an assistant with many skills pays for the description on every
question.", because the description goes with every question; the warning does not stop a save or a publish.

### Instructions

*Instructions*, on a skill's *Draft* tab, is what the model follows when it uses the skill: the know-how, the steps, and
what to refer elsewhere. It is written in Markdown and starts empty. The hint under the field shows the size as it is
typed, "About 54 tokens (estimated) · 161 of 20,000 characters", where a token is estimated as three characters.

The instructions can be at most 20,000 characters; a longer text is refused on save with "Instructions: The skill breaks
a format rule: the body is longer than 20000 characters." ([skill_format](../reference/error-codes.md#skill_format)).
Above 12,000 characters the field warns that the skill no longer fits the budget for including every skill's
instructions, so the assistant loads skills one at a time; that is advice, not a refusal. The instructions must not
contain the tags the platform uses to frame skills and sources, such as `<skill_content>`, `<tool_result>` or
`<source>`; a text with one is refused with a line that names the tag.

### Information class

*Information class*, on a skill's *Draft* tab, is the class of what the skill carries: *Public*, *Internal* or
*Sensitive*. The hint says "At least the class of what the instructions say and of what a linked tool returns." A new
skill's draft starts with the class chosen when the skill was created.

The class decides which assistants may use the skill: an assistant's information class must be at least the class of
each skill it links ([assistant_below_skill](../reference/error-codes.md#assistant_below_skill)). The class saved in the
draft becomes the skill's class, the badge in the header, only when a version with it is served; until then the badge
shows the served version's class. A skill that links a tool must have at least the class that the tool's server returns
([skill_below_link](../reference/error-codes.md#skill_below_link)); the draft then shows the problem in
*Fix this before you publish*, and publishing is refused until the class is raised or the tool removed.

### Licence (optional)

*Licence (optional)*, on a skill's *Draft* tab, records the licence of the skill's text, for example `CC-BY-4.0` when the
know-how was taken from material published under it. It is empty by default and is free text; leading and trailing
spaces are removed on save, and an empty field stores no licence. The licence is part of the version when the draft is
published, and a change to it alone is enough to publish a new version.

### Files

*Files*, on a skill's *Draft* tab, are reference texts the model reads on demand, such as a fee table, so the
instructions can stay short. The hint says "Reference texts a model reads on demand: .md, .txt, .csv or .json under
references/ or assets/, at most 20." With none the field says *No files.*

*Add file* adds a file, opened with its *Path*, which starts as `references/`, and its *Content*. A closed file shows
its path and size in characters; select it to open it, and use the remove button under it to take it out of the draft.
The path is `references/` or `assets/` and a file name of lower case letters, digits, dots, underscores and hyphens, at
most 200 characters, ending in `.md`, `.txt`, `.csv` or `.json`; a path under `scripts/` is refused, because a skill
carries no code. A file is at most 32,000 characters and all files together at most 200,000. Each broken rule refuses the
save with a line such as "File 1: The skill breaks a format rule: …"
([skill_format](../reference/error-codes.md#skill_format)).

### Tools

*Tools*, on a skill's *Draft* tab, lists the tools the skill links, which assistants that link the skill then answer
with. With none it says "No tools. The skill is know-how only: assistants that link it keep answering from their
knowledge bases."; with some it says how many are linked. Tools cannot be added on the *Draft* tab yet: the line under
the field says "Tools are linked once tool servers are registered on the Tool servers page." Tools already linked to a
draft are kept as they are when it is saved.

A skill links at most 15 tools. Each linked tool must be granted to the skill's department, and a platform skill may
link only tools granted to every department
([tool_grant_missing](../reference/error-codes.md#tool_grant_missing)); the skill's class must be at least what each
tool returns ([skill_below_link](../reference/error-codes.md#skill_below_link)).

### Not served

*Not served*, a badge in the header of a skill's page, means no version of the skill is served, so assistants that link
the skill get nothing from it. A new skill is *Not served* until a version is published and then served on the
*Versions* tab. An assistant that links a skill without a served version cannot be published. When a version is served,
the badge reads *Served: version* and the version's number instead.

### Draft changed

*Draft changed*, a badge in the header of a skill's page, means the skill has a saved draft that is not published yet.
A new skill shows it at once, because it is created with an empty draft. After a publish the badge goes away until the
next save. *Validate* and *Publish draft* are shown only while the badge is, and only to the roles that may edit the
skill.

### Platform skill

*Platform skill*, a badge in the header of a skill's page, means the skill belongs to the platform rather than to a
department, and every department's assistants may link its served version. Only a *Platform administrator* creates a
platform skill, by choosing "The platform (every department may use it)" as its department, and only a platform
administrator sees its *Draft* tab and changes it. Everyone else opens a platform skill on its *Versions* tab and reads
it. A platform skill has no *Sharing* tab, since every department may already use it.

### Shared with us

*Shared with us*, a badge in the header of a skill's page, means the skill belongs to another department that has
shared it with one of yours, so your assistants may link its served version. The line under the header says "You see
this skill through a share: it is read only, and assistants use its served version." A shared skill has no *Draft* tab:
its page opens on the *Versions* tab. Sharing never gives the skill's tools to your assistants; each department needs its
own grant for a tool.

### Fix this before you publish

*Fix this before you publish* is a card at the top of a skill's *Draft* tab that lists what is wrong with the saved
draft, each line the message of an error code with the objects it names in brackets. It shows when the page opens or
after a save, for example "The skill breaks a format rule: the description is required." on a new skill. It also lists
advice that stops nothing, such as a description above 300 characters. The draft can be saved while the card shows.
The card does not count the test questions: too few of them shows only in *Validate* and on publish. Each message's
meaning is in [Error codes and messages](../reference/error-codes.md).

### Validate

*Validate*, in the header of a skill's page, checks the saved draft the way *Publish draft* will, without publishing it.
It is shown with *Publish draft* to the roles that may edit the skill while the skill has a draft, and it is greyed out
while the form has unsaved changes, because it checks what is saved.

The result is a card titled *Validate* on the *Draft* tab. "The draft passes every check. You can publish it." means a
publish would go through. Otherwise the card says "Publish would refuse the draft:" and lists each problem, such as
"Add at least 5 test questions before publishing, one of them a question the skill should not answer."
([skill_tests_too_few](../reference/error-codes.md#skill_tests_too_few)). *Worth a look* lists advice that does not stop
a publish. *Validate* checks the format and limits of every field, the reserved tags, that each linked tool is granted to
the skill's department ([tool_grant_missing](../reference/error-codes.md#tool_grant_missing)), that the class is at least
each tool's ([skill_below_link](../reference/error-codes.md#skill_below_link)), and the number of test questions.

### Publish draft

*Publish draft*, in the header of a skill's page, opens the dialog *Publish the draft as a version*, which makes the saved
draft a version with a number. It is shown with *Validate* to the roles that may edit the skill while the skill has a
draft. While the form has unsaved changes it is greyed out with the line "Save or discard the draft's changes before you
publish." under it.

The dialog says "The version cannot be changed afterwards. Assistants keep the served version until you serve the new
one." and asks for the *Version*. A publish is refused, in the dialog, for the same reasons as *Validate* reports. After a
publish the notice "Version 1.0.0 has been published. Serve it when you have read the test questions." shows, the
*Draft changed* badge goes away, and the *Versions* tab lists the new version as *Published*. Publishing does not serve
the version: assistants keep the served version until someone selects *Serve* on the *Versions* tab.

### Version

*Version*, the field in the dialog *Publish the draft as a version*, is the new version's number, written
`MAJOR.MINOR.PATCH` as three whole numbers, such as `1.2.0`. It is filled in with a proposal: `1.0.0` for the first
version, and after that the greatest existing number with its last part one higher, such as `1.1.1` after `1.1.0`. A
larger change can take a larger number, such as `2.0.0`.

The hint names the greatest existing number: "MAJOR.MINOR.PATCH, greater than 1.1.0." A number that is not three numbers
shows "Enter the version as three numbers, for example 1.2.0." under the field. A number that is not greater than every
existing one, retired versions included, is refused with "The version must be greater than every existing version
(1.1.0)." ([version_not_increasing](../reference/error-codes.md#version_not_increasing)), so a number is never used
twice.

### Cancel

*Cancel*, in the dialog *Publish the draft as a version* and in the dialogs of the *Versions* tab, closes the dialog
without doing anything. The draft stays as it was saved, nothing is published or served, and a refusal shown in the
dialog goes away with it. Unsaved changes in the form are not touched by the dialog; they stay until they are saved with
*Save changes* or dropped with *Discard* on the save bar.

### Test questions

*Test questions*, on a skill's *Draft* tab, are questions that show whether the skill works: questions it should answer,
and at least one it should not. The hint says "Publishing needs at least 5, one of them a question the skill should not
answer. The test report uses them." The count under it, such as "2 questions, 0 it should not answer", turns amber while
there are too few. With none the field says *No test questions yet.*

Each question has a numbered box, "Question 1: Question", of 1 to 4,000 characters, the field
*Expected answer (optional)* and the checkbox *The skill should not answer this question*; the remove button under it
takes the question out. A draft can hold at most 100 questions. Publishing a draft with fewer than 5, or without one the
skill should not answer, is refused
([skill_tests_too_few](../reference/error-codes.md#skill_tests_too_few)); saving it is not.

### Expected answer (optional)

*Expected answer (optional)*, on a test question of a skill's *Draft* tab, is the answer the question should get, in
short, such as "400 kronor a month". It is empty by default, and an empty field stores nothing. It is a guide for the
people who read the test questions before they serve a version. The field is greyed out on a question marked
*The skill should not answer this question*, because such a question has no expected answer.

### The skill should not answer this question

*The skill should not answer this question*, a checkbox on a test question of a skill's *Draft* tab, marks a question
that lies outside the skill, such as a question about the weather for a skill about parking permits. Such a question
checks that the skill stays out of what it is not for. It is not ticked on a new question. Publishing needs at least one
ticked question among at least five ([skill_tests_too_few](../reference/error-codes.md#skill_tests_too_few)), and
ticking one greys out its *Expected answer (optional)*.

### Add test question

*Add test question*, under the test questions on a skill's *Draft* tab, adds an empty question at the end of the list,
with the next number, an empty *Expected answer (optional)*, and *The skill should not answer this question* not ticked.
It is shown to the roles that may edit the skill. The new question is part of the unsaved changes until
*Save changes* is pressed; a question left empty refuses the save with a line naming its number, such as
"Question 3: The skill breaks a format rule: prompt must be a text of 1–4000 characters."

### The save bar

The save bar at the bottom of a skill's *Draft* tab appears while the form has unsaved changes, for the roles that may
edit the skill. It shows the number of changes and the consequence, "Saving keeps a draft; publish and serve it to use
it" before the first served version or "Version 1.0.0 stays served until you publish and serve another one" after.
*Save changes* saves the draft and shows "The draft has been saved."; *Discard* asks once and then puts the form back as
it was saved. A refused save shows "The change was refused" above the tabs, with one line per broken rule naming its
field, and nothing is saved.

## What you can do here

The tasks below are done on a skill's *Draft* tab and need the *Platform administrator*, *Department administrator* or
*Skill editor* role for a skill of their own department, and the *Platform administrator* role for a platform skill.

### Write and save the draft

Saving the draft on the *Draft* tab keeps the work without changing anything for the assistants.

1. Open the skill from *Skills*. The page opens on the *Draft* tab.
2. Fill in *Description* and *Instructions*, and choose the *Information class*. The counters under the fields follow
   what you type, and the save bar appears.
3. If the instructions refer to a table or a longer text, select *Add file*, type the *Path*, such as
   `references/fees.md`, and paste the text into *Content*.
4. Select *Add test question* five times and write the questions; tick
   *The skill should not answer this question* on at least one. The count reads "5 questions, 1 it should not answer".
5. Select *Save changes*. The notice "The draft has been saved." shows; a refused save shows
   "The change was refused" with the lines to fix.

### Validate and publish the draft

Publishing on the *Draft* tab makes the saved draft a version that can then be served.

1. Save the draft first: *Validate* and *Publish draft* are greyed out while there are unsaved changes.
2. Select *Validate*. The card reads "The draft passes every check. You can publish it.", or lists what to fix.
3. Select *Publish draft*. The dialog *Publish the draft as a version* opens with a proposed *Version*.
4. Keep the proposed number or type a greater one, and select *Publish draft* in the dialog.
5. The notice "Version 1.0.0 has been published. Serve it when you have read the test questions." shows, with your
   number. Open the *Versions* tab to serve the version.

## When something looks wrong

The questions below are the ones people ask about a skill's *Draft* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Draft tab?

A skill's page has no *Draft* tab when the draft is not yours to see. A skill that another department shares with you,
marked *Shared with us*, shows only its served and published versions; the owning department edits it. A
*Platform skill* has its *Draft* tab only for a *Platform administrator*. A link to `?tab=draft` on such a skill opens
the *Versions* tab instead. Ask the owning department, or the platform team for a platform skill, to make a change.

### Why are Validate and Publish draft missing or greyed out?

*Validate* and *Publish draft* are missing when the skill has no draft, which is the case right after a publish: change
a field and select *Save changes* to start one, and the *Draft changed* badge appears with the buttons. They are also
missing for the *Reviewer*, *Read access* and *Editor* roles, which read the draft only. They are greyed out while the
form has unsaved changes, with the line "Save or discard the draft's changes before you publish.": save or discard first,
because both work on what is saved.

### Why does the publish say the version must be greater?

A publish is refused with "The version must be greater than every existing version (1.1.0)." when the number typed in
*Version* is not above every number the skill has used, retired versions included
([version_not_increasing](../reference/error-codes.md#version_not_increasing)). A number is never used twice, so that a
version number always means the same text. Type a greater number, such as the one the hint names with its last part one
higher, and select *Publish draft* again.

## Related

- [Skills, Versions tab](skill-versions.md): serve, roll back and retire the published versions.
- [Skills, Sharing tab](skill-sharing.md): the departments whose assistants may link the skill.
- [Skills](skills.md): the list of skills and *Create skill*.
- [Assistant, Build tab](assistant-build.md): linking a skill to an assistant.
- [Cross-rules: V4, levels](../reference/v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level),
  [V18, versions and serving](../reference/v-rules.md#v18-skill-versions-and-serving) and
  [V19, tool grants](../reference/v-rules.md#v19-skill-tool-grants).
- [Error codes and messages](../reference/error-codes.md).
