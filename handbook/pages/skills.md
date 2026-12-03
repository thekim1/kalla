---
title: Skills
kind: page
route: skills
policy: read-skills
topics: [skills]
also: [skill, skills list, create a skill, new skill, know-how, platform skill, shared skill, färdighet, färdigheter, skapa färdighet, ny färdighet, plattformsfärdighet, delad färdighet, kunskapspaket]
since: 0.13.0
generated: false
---

# Skills

The *Skills* page lists the skills you can see and has *Create skill*, which makes a new one. A row opens the skill's own
page, with its *Draft*, *Versions* and *Sharing* tabs.

## What it is for

A skill is reviewed know-how that an assistant follows, such as how to answer questions on fees or which booking page to
name, and later also tools. The page's lead says it: "A skill is reviewed know-how, and optionally tools, that assistants
use. Every assistant that links it uses its served version." A skill is written as a draft, published as a numbered
version, and served: assistants that link the skill use the served version until another is served.

The *Skills* page is where a skill starts and where you find it again. It lists, in one table sorted by name:

- the skills of your own departments;
- the skills other departments share with yours, marked *Shared with us*;
- the platform's skills, with the owner *Platform*, which every department may use.

A platform administrator sees every skill of every department. The list shows at most 200 skills and has no search
field.

Assistants link a skill on their *Build* tab with *Add skill*; only a skill with a served version can be added. A skill
of another department can be linked only when that department shares it with the assistant's department, on the skill's
*Sharing* tab.

## Who sees it

Every role of the admin UI except *Processing editor* opens the *Skills* page. Each row of the table is one role and
what it can do on the page.

| Role | On the Skills page |
|---|---|
| *Platform administrator* | Sees every skill; creates skills in any department, or platform skills. |
| *Department administrator* | Sees the skills of their departments, the ones shared with them and the platform's; creates skills in their departments. |
| *Skill editor* | Sees the skills of their departments, the ones shared with them and the platform's; creates skills in their departments. |
| *Editor* | Sees the same skills; has no *Create skill*. Links served skills to assistants on the *Build* tab. |
| *Reviewer* | Sees the same skills; has no *Create skill*. |
| *Read access* | Sees the same skills; has no *Create skill*. |

A role without *Create skill* can still open each skill's page and read it. Only the roles that may create a skill can
change a skill of their own departments: its draft, its versions and its sharing. A skill marked *Shared with us* is
read-only for everyone in the receiving department, and a platform skill can be changed only by a
*Platform administrator*. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Skills* page shows the lead sentence, *Create skill* for the roles that may create, and the table of skills with
the columns *Name*, *Owner*, *Information class* and *Served*. With no skill to show, the page says "No skill yet."
*Create skill* opens a side panel with the fields *Name*, *Skill name for models*, *Department*, *Information class* and
*Description*. Each part has a section below.

### Shared with us

*Shared with us* is a badge in the *Owner* column of the *Skills* page, beside the name of the department that owns the
skill. It means the skill belongs to another department, which has shared it with one of yours: your assistants may link
it, and they use its served version.

A skill shared with you is read-only. Its page shows the badge *Shared with us* in the header and says "You see this
skill through a share: it is read only, and assistants use its served version." It has only the *Versions* tab: no
draft and no *Sharing*. To have it changed, ask the owning department. A platform skill has no badge: every department
may use it without a share.

### Create skill

*Create skill*, at the top right of the *Skills* page, opens the side panel *Create skill*. It is shown to the
*Platform administrator*, *Department administrator* and *Skill editor* roles; the other roles do not see it.

The panel asks for the *Name*, the *Skill name for models*, the *Department*, the *Information class* and a
*Description*. The *Name*, the *Information class* and the *Description* can change later; the *Skill name for models*
and the *Department* cannot. *Create skill* at the bottom of the panel creates the skill: the notice "The skill … has
been created." shows and the new skill's page opens on its *Draft* tab.

A new skill has an empty draft and no version. Nothing is served, so no assistant can link it yet: write its
instructions and test questions on the *Draft* tab, publish the draft as a version, and serve it on the *Versions* tab.

### Name

*Name*, the first column of the *Skills* page, shows each skill's name and, under it in a fixed-width font, its
*Skill name for models*. Select a row to open the skill's page.

In the *Create skill* panel, *Name* is the name people see in the admin UI. It is required: an empty name gives "Enter a
name." under the field. It can be at most 200 characters; a longer one is refused with the message of
[invalid_value](../reference/error-codes.md#invalid_value). Two skills may have the same name, as long as their
*Skill name for models* differs.

### Owner

*Owner*, a column of the *Skills* page, shows who owns each skill. A department's name means a department skill: that
department's administrators and skill editors change it, and its assistants may link it. *Platform* means a platform
skill, which every department's assistants may use and only a *Platform administrator* changes. The badge
*Shared with us* beside a department's name marks a skill of another department that is shared with yours.

### Information class

*Information class*, a column of the *Skills* page, shows each skill's class: *Public*, *Internal* or *Sensitive*. It
is the class of what the skill's instructions say and of what its tools return. Once a version is served, the column
shows the served version's class.

An assistant may link a skill only when the assistant's own information class is at least the skill's. A *Public*
assistant that links an *Internal* skill shows the warning "The assistant’s level is below a linked skill" on its
*Build* tab and cannot be published
([assistant_below_skill](../reference/error-codes.md#assistant_below_skill)).

### Information class, in Create skill

*Information class*, in the *Create skill* panel, has three choices, each with a line of help: *Public* (anyone may read
it, also people outside the organisation), *Internal* (only people in the organisation) and *Sensitive* (only those who
need it for their work). No choice is made at first, and one is required: creating without it gives "Choose an
information class." Choose the class of the most protected thing the instructions will say. It can be changed later in
the skill's draft, and the served version's class becomes the skill's.

### Served

*Served*, the last column of the *Skills* page, shows which version of each skill the assistants use. A green badge with
a number, such as 1.0.0, is the served version. *Not served* means no version is served yet, so no assistant can add
the skill. The words *draft has changes* after it mean the skill has a saved draft that is not published yet; a new skill
shows it from the start, since it is created with an empty draft. The date under it is the skill's last change.

### Skill name for models

*Skill name for models*, in the *Create skill* panel, is the skill's name in the Agent Skills format, which language
models read. The hint says: "Lowercase letters, digits and single hyphens. Made from the name when empty; it cannot
change later." Left empty, it is made from the *Name*: lower case, with å and ä written as a, ö as o, and a hyphen for
each run of spaces or other signs. It shows under the name in the list.

It must be 1 to 64 lower case letters and digits in words joined by single hyphens. Another form gives "The skill breaks
a format rule: the name must be 1–64 lowercase ASCII letters and digits in words joined by single hyphens."
([skill_format](../reference/error-codes.md#skill_format)); one typed longer than 64 characters gives the message of
[invalid_value](../reference/error-codes.md#invalid_value). Every skill of the platform has its own: one already in use,
in any department, gives "Something with the same name or key already exists. Choose another one."
([already_exists](../reference/error-codes.md#already_exists)).

### Department

*Department*, in the *Create skill* panel, chooses the department that owns the skill. It cannot be changed later. The
list holds your own departments; with only one, it is chosen at first. Otherwise it shows *Choose a department*, and
creating without a choice gives "Choose a department" under the field.

A *Platform administrator* sees every department and one more choice, *The platform (every department may use it)*,
which makes a platform skill: every department's assistants may use it and only a platform administrator changes it. A
platform skill has no share list. Other roles cannot make one: the admin API refuses it with
[admin_only](../reference/error-codes.md#admin_only), and a department outside your own gives
[not_in_scope](../reference/error-codes.md#not_in_scope).

### Description

*Description*, in the *Create skill* panel, says what the skill does and when to use it, with the hint "What the skill
does and when to use it. You can change it in the draft." It is optional here and can be at most 1,024 characters. It
becomes the description of the skill's first draft, which models read to decide when to use the skill; on the *Draft*
tab a counter shows its length, and a note asks for a shorter one above 300 characters.

### Cancel

*Cancel*, at the bottom of the *Create skill* panel, closes the panel without creating anything; the close button at the
top does the same. What was typed is not kept: the panel opens empty the next time.

## What you can do here

Creating a skill needs the *Platform administrator*, *Department administrator* or *Skill editor* role. Opening a skill
needs any role that sees the *Skills* page.

### Create a skill

1. Select *Create skill* at the top of the *Skills* page. The panel *Create skill* opens.
2. Type the *Name*. Leave *Skill name for models* empty to have it made from the name, or type one of lower case letters,
   digits and single hyphens.
3. If you have more than one department, choose the *Department* that will own the skill. A platform administrator may
   choose *The platform (every department may use it)*.
4. Choose the *Information class*.
5. Optionally, write a *Description* of what the skill does and when to use it.
6. Select *Create skill* at the bottom of the panel. The notice "The skill … has been created." shows and the skill's
   page opens on the *Draft* tab.
7. Write the instructions and test questions on the *Draft* tab, then publish and serve the skill; until a version is
   served, assistants cannot add it.

### Open a skill

1. Find the skill on the *Skills* page by its name, its owner or the badge *Shared with us*.
2. Select its row. A skill of your own department opens on the *Draft* tab, read-only for the roles that cannot change
   it. A skill shared with you, or a platform skill for anyone but a platform administrator, opens on *Versions*.

## When something looks wrong

The questions below are the ones people ask about the *Skills* page. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Create skill button?

*Create skill* on the *Skills* page is shown only to the *Platform administrator*, *Department administrator* and
*Skill editor* roles. The *Editor*, *Reviewer* and *Read access* roles read the list but cannot create a skill. An
editor links the skills that exist to assistants, on the assistant's *Build* tab with *Add skill*. Ask a department
administrator or a skill editor of your department to create the skill, or to give you the *Skill editor* role.

### Why does Create skill say the name already exists?

"Something with the same name or key already exists. Choose another one." under *Skill name for models*, in the
*Create skill* panel, means another skill already has that *Skill name for models*, in your department, another one or
the platform's. It shows also when the field was left empty, because the name for models is then made from the *Name*.
Type a different *Skill name for models*, such as one with the department's or the topic's word in it, and select
*Create skill* again. The *Name* itself may repeat.

### Why can I not change a skill in the list?

A skill marked *Shared with us* belongs to another department and is read-only for yours: ask that department for a
change. A skill with the owner *Platform* can be changed only by a *Platform administrator*. A skill of your own
department can be changed by the *Department administrator* and *Skill editor* roles; the *Editor*, *Reviewer* and
*Read access* roles see its draft with every field greyed out, and no save bar.

### Why can our assistant not add a skill from the list?

*Add skill* on an assistant's *Build* tab offers only skills with a served version, so a skill showing *Not served* in
the *Served* column is not offered: publish its draft and serve a version first. A skill of another department must be
shared with the assistant's department, and the assistant's information class must be at least the skill's.

## Related

- [Skills, Draft tab](skill-draft.md): writing, validating and publishing a skill.
- [Skills, Versions tab](skill-versions.md): serving, rolling back and retiring versions.
- [Skills, Sharing tab](skill-sharing.md): sharing a skill with other departments.
- [Assistant, Build tab](assistant-build.md): linking a skill to an assistant.
- [Cross-rules: V4](../reference/v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level)
  and [V18](../reference/v-rules.md#v18-skill-versions-and-serving).
- [Roles and policies](../reference/roles-and-policies.md).
- [Error codes and messages](../reference/error-codes.md).
