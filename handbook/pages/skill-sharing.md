---
title: Skills, Sharing tab
kind: page
route: skill?tab=sharing
policy: read-skills
topics: [skill]
also: [share a skill, share list, skill sharing, other departments, stop sharing, dela färdighet, delning, delningslista, andra förvaltningar, sluta dela]
since: 0.13.0
generated: false
---

# Skills, Sharing tab

The *Sharing* tab of a skill's page lists the other departments as tick boxes: the ones ticked may link the skill to
their assistants.

## What it is for

A department skill belongs to one department, and at first only that department's assistants may link it. The
*Sharing* tab lets the people who change the skill share it with other departments, one by one. The tab's lead says what
a share does: "Assistants of the departments you choose may link the skill. Sharing never gives them its tools: each
department needs its own grant."

A share gives the other department the skill's served version and nothing more. Its people see the skill on their
*Skills* page with the badge *Shared with us*, read-only, and can add it to their assistants with *Add skill* on the
*Build* tab. A share never gives them the skill's tools, which need the department's own grant from the platform team,
and never gives them knowledge: a skill carries no knowledge bases, so their assistants still search only their own
knowledge bases and the ones shared with them.

A platform skill has no *Sharing* tab, because every department may already use it. A change is made by ticking or
unticking departments and saved with the save bar at the bottom of the page. Switching to another tab with unsaved
changes asks first: "You have unsaved changes on this tab. Switch anyway? They stay here until you save or discard
them."

## Who sees it

The *Sharing* tab is shown only to the people who may change the share list, and only on a department skill they own.
Each row of the table is one role and what it can do on the tab.

| Role | On the Sharing tab |
|---|---|
| *Platform administrator* | Sees the tab on every department's skills and changes the share list. |
| *Department administrator* | Sees the tab on their departments' skills and changes the share list. |
| *Skill editor* | Sees the tab on their departments' skills and changes the share list. |
| *Editor* | Has no *Sharing* tab. |
| *Reviewer* | Has no *Sharing* tab. |
| *Read access* | Has no *Sharing* tab. |

No role sees the tab on a platform skill or on a skill marked *Shared with us*. A link to the tab, by a role or on a
skill without it, opens the *Versions* tab instead. [Roles and policies](../reference/roles-and-policies.md) lists the
policies behind each role.

## What is on it

The *Sharing* tab shows the lead sentence, a tick box for each other department, the line *Shared by* under each
department the skill is shared with, and the save bar while there are unsaved changes. Each part has a section below.

### Sharing

*Sharing*, the tab of a skill's page, lists every other active department of the platform as a tick box, by name; the
owning department is left out, since it always has the skill. A ticked department's assistants may link the skill. The
default for a new skill is none ticked: only the owning department.

Ticking a department widens the share list and is never refused for the department's sake. Unticking one is refused
while an assistant of that department links the skill, in its published version or its draft, archived assistants
included: the message "Assistants of the departments you remove use the skill. Remove the skill from them first." names
each one with its department in brackets
([skill_shared_in_use](../reference/error-codes.md#skill_shared_in_use)). With no other department on the platform the
tab says "There is no other department to share with."

### Shared by

*Shared by*, under a ticked department on the *Sharing* tab, says who shared the skill with that department and on what
day, as in "Shared by … on 3 Dec 2026". The person is shown by their user ID, not by name. The line belongs to the saved
share: a department ticked but not saved yet has none, and a department that is unticked and saved loses it. Sharing
again later shows the new person and day.

### Save changes

The save bar at the bottom of the *Sharing* tab appears as soon as the share list has an unsaved change. It counts the
changes and has *Discard*, which puts the tick boxes back to what is saved, and *Save changes*, which saves the share
list and shows "The share list has been saved."

A refusal shows at the top of the skill's page, above the tabs, under *The change was refused*, and the tick boxes keep
the unsaved change. "Someone else changed this while you were working. Reload the page; your changes stay in the form." means another
person changed the skill after you opened the page
([concurrent_change](../reference/error-codes.md#concurrent_change)): reload the page and make the change again.

## What you can do here

Changing the share list needs the *Platform administrator*, *Department administrator* or *Skill editor* role, for a
skill of the owning department.

### Share a skill with another department

1. Open the skill's page from the *Skills* page and select the *Sharing* tab.
2. Tick each department whose assistants may link the skill. The save bar appears with the number of changes.
3. Select *Save changes* in the save bar. The notice "The share list has been saved." shows, and *Shared by* appears
   under each department you ticked.

The other department now sees the skill on its *Skills* page with the badge *Shared with us*. Its assistants can add the
skill with *Add skill* once a version is served.

### Stop sharing with a department

1. Ask the department that is to lose the skill to remove it from every assistant that links it, on each assistant's
   *Build* tab, and to save each draft.
2. Untick the department on the *Sharing* tab. The save bar appears.
3. Select *Save changes*. The notice "The share list has been saved." shows. If the message "Assistants of the
   departments you remove use the skill. Remove the skill from them first." shows instead, the assistants named in it
   still link the skill: go back to step 1 for them.

## When something looks wrong

The questions below are the ones people ask about the *Sharing* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Sharing tab?

The *Sharing* tab of a skill's page is missing in three cases. Your role cannot change the skill: only the
*Platform administrator*, *Department administrator* and *Skill editor* roles see the tab. The skill is a platform
skill, marked *Platform skill* in the header, which every department may use without a share. Or the skill belongs to
another department and is marked *Shared with us*: only the owning department changes its share list. A link to the tab
then opens the *Versions* tab.

### Why does saving say assistants use the skill?

"Assistants of the departments you remove use the skill. Remove the skill from them first." shows at the top of the
skill's page when a department you unticked still has an assistant that links the skill. The names in brackets are those
assistants, each with its department. A link in an unpublished draft counts, and so does an archived assistant: the
department must remove the skill from each assistant on its *Build* tab and save the draft, or delete the assistant.
Then untick the department and save again. Adding departments is never refused this way.

### Why can another department not use our skill?

A shared skill can be added to another department's assistant only when the share list includes that department and is
saved, and when a version of the skill is served: *Add skill* offers only served skills. The assistant's information
class must also be at least the skill's, or the assistant shows a warning on its *Build* tab and cannot be published. A
shared skill's tools work only where the other department has its own grant for them.

## Related

- [Skills](skills.md): the list, with *Shared with us*.
- [Skills, Versions tab](skill-versions.md): serving the version that shared departments use.
- [Skills, Draft tab](skill-draft.md): the skill's instructions, level and tools.
- [Assistant, Build tab](assistant-build.md): adding a shared skill to an assistant.
- [Cross-rules: V4](../reference/v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level)
  and [V19](../reference/v-rules.md#v19-skill-tool-grants).
- [Error codes and messages](../reference/error-codes.md).
