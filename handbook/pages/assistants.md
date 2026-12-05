---
title: Assistants
kind: page
route: assistants
policy: read
topics: [assistants]
also: [assistant list, chatbot, create an assistant, new assistant, assistent, assistenter, chattbot, AI-assistent, skapa assistent, ny assistent, ingen knapp för att skapa assistent, assistenten saknas i listan, bara utkast, syns inte i appen]
since: 0.13.0
generated: false
---

# Assistants

The *Assistants* page in the admin UI lists the assistants of your departments and is where a new assistant is created.

## What it is for

The *Assistants* page is the list of the assistants your departments own. An assistant answers people's questions from
one or more knowledge bases, in the apps that offer it, such as the organisation's chat service. The list shows, for
each assistant, its information class, the knowledge bases it answers from, the language model that writes its answers,
whether it is published, and how many questions it was asked in the last seven days.

Each row is a link: select an assistant's row to open its page, where its draft is built and tested on the *Build* tab,
its test questions and answer quality are on *Quality*, its published versions on *Versions*, the apps that offer it on
*Access* and its use and cost on *Usage*. Archived assistants come last in the list, marked *Archived*; the others are
in the order of their names.

*Create assistant*, at the top of the page, starts a new assistant. A new assistant is only a draft: no app can use it
until it has been published from its *Build* tab.

## Who sees it

Every role of the admin UI opens the *Assistants* page, and each person sees the assistants of the departments they
belong to. A *Platform administrator* sees the assistants of every department. Each row of the table is one role and
what it can do on the page.

| Role | On the Assistants page |
|---|---|
| *Platform administrator* | Sees every department's assistants and can create an assistant. |
| *Department administrator* | Sees the assistants of their departments and can create an assistant. |
| *Editor* | Sees the assistants of their departments and can create an assistant. |
| *Processing editor* | Sees the assistants of their departments; cannot create one. |
| *Reviewer* | Sees the assistants of their departments; cannot create one. |
| *Skill editor* | Sees the assistants of their departments; cannot create one. |
| *Read access* | Sees the assistants of their departments; cannot create one. |

Which policies each role holds is in [Roles and policies](../reference/roles-and-policies.md).

## What is on it

The *Assistants* page has the list of assistants, with one column for each fact below, and the *Create assistant* button
with the drawer it opens. When there is no assistant yet, the page says "No assistant yet. Create one when you have a
knowledge base."

### Name and model name

The *Name* column of the *Assistants* list shows each assistant's name, with its model name in smaller type under it.
The model name is the name the apps choose the assistant by, for example in a chat service's list of models. It is made
from the name when the assistant is created, and renaming the assistant later does not change it. The assistant's
*Access* tab shows the model name again, with a button that copies it.

### Information class

The *Information class* column of the *Assistants* list shows each assistant's information class: *Public*, *Internal*
or *Sensitive*. The class decides which knowledge bases the assistant may answer from, which apps may offer it and how
its conversations may be stored. It is chosen when the assistant is created and changed later with
*Edit name and contact* on the assistant's page. The [glossary](../reference/glossary.md#information-classes) says what
each class means.

### Knowledge bases

The *Knowledge bases* column of the *Assistants* list names the knowledge bases each assistant answers from: those of
its published version, or of its draft while it has never been published. *None* means that no knowledge base is linked
yet. An assistant cannot be published without at least one knowledge base; they are added on its *Build* tab.

### Model

The *Model* column of the *Assistants* list shows the language model that writes each assistant's answers, taken from
its published version, or from its draft while it has never been published. *Not chosen* means that the draft has no
model yet. The model is chosen on the assistant's *Build* tab, under
*Advanced: model, follow-up questions, history, length*, and an assistant needs one both to be tested and to be
published.

### Published

The *Published* column of the *Assistants* list says where each assistant stands:

- *Version* and a number, with the date of publishing: the version the apps use now. *draft has changes* after it means
  that someone has saved a draft that is not published yet.
- *Draft only*: the assistant has never been published, so no app can use it.
- *Archived*: the assistant is hidden from every app. It keeps its versions and can be brought back.
- *General knowledge*, beside the version: the published version may also answer from the language model's general
  knowledge, not only from its knowledge bases.

### Questions, 7 days

The *Questions, 7 days* column of the *Assistants* list counts the questions each assistant was asked in its apps in the
last seven days, today included, with the days counted in Swedish time. Questions asked in the assistant's test panel
are not counted. The assistant's *Usage* tab shows the questions for a longer period, with what was not found and the
ratings.

### Create assistant

*Create assistant*, at the top of the *Assistants* page, opens the drawer of the same name with the fields of a new
assistant, described one by one below. It is shown to the *Platform administrator*, *Department administrator* and
*Editor* roles. *Create assistant* at the bottom of the drawer creates the assistant, and *Cancel* closes the drawer
without creating anything.

### Start from

*Start from*, in the *Create assistant* drawer, chooses the template whose instructions and not-found texts are copied
into the new assistant's first draft. It is shown only while the platform has templates. A template named Citizen
service is chosen at first when the platform has one, else the first template. A template with an information class
also chooses *Information class* when it is chosen; the class can still be changed, and a template without one, or
*No template: the platform’s default instructions*, leaves the choice as it is.
*No template: the platform’s default instructions* starts the draft from the platform's own instructions instead.
Nothing stays linked: a later change to the template does not change the assistant, and everything copied can be changed
in the draft.

### Name

*Name*, in the *Create assistant* drawer, is the assistant's name as the admin UI and the apps show it. It is required
(the drawer says "Enter a name." when it is empty) and can be at most 200 characters. The assistant's model name is made
from it. When another assistant already has that model name, creating is refused with the message of
[already_exists](../reference/error-codes.md#already_exists); choose another name.

### Department

*Department*, in the *Create assistant* drawer, is the department that owns the new assistant. Only that department's
people, and platform administrators, see and work on it. It is chosen for you when you belong to a single department;
otherwise choose one from *Choose a department*. A *Platform administrator* can choose any department. A department that
is not one of yours is refused with the message of [not_in_scope](../reference/error-codes.md#not_in_scope). A
*Platform administrator* can move an assistant to another department later with *Change department*.

### Information class of a new assistant

*Information class*, in the *Create assistant* drawer, sets the new assistant's class: *Public*, *Internal* or
*Sensitive*, each with a line on what it allows. The template chosen in *Start from* may have chosen it already;
otherwise there is no default, and the drawer says "Choose an information class." when none is chosen. The class must be
at least as high as the class of every knowledge base the assistant will use, so choose the highest class among them.

### Description

*Description*, in the *Create assistant* drawer, says what the assistant helps with; it is shown to the people who use
the assistant. It can be at most 500 characters. It may be left empty when creating, but an assistant cannot be
published without a description and a contact; publishing then says "Add a description and a contact before you
publish." ([assistant_contact_missing](../reference/error-codes.md#assistant_contact_missing)).

### Contact person and email

*Contact person* and *Contact person’s email*, in the *Create assistant* drawer, name who answers for the assistant. The
name can be at most 200 characters; the email can be at most 254 characters and must be an email address; otherwise
creating is refused and the drawer says "The request was refused. Check what you have filled in." Both may wait until
later, but publishing needs both, and the description, set. They are changed later with *Edit name and contact* on the
assistant's page.

## What you can do here

The *Assistants* page is where an assistant is created; everything else is done on the assistant's own page, opened by
selecting its row.

### Create an assistant

Creating an assistant on the *Assistants* page needs the *Platform administrator*, *Department administrator* or
*Editor* role. It is easiest once the knowledge base the assistant will answer from exists.

1. Select *Create assistant* at the top of the page. The *Create assistant* drawer opens.
2. If the drawer shows *Start from*, choose a template, or *No template: the platform’s default instructions*.
3. Type the assistant's *Name*.
4. If you belong to several departments, choose the *Department* that will own the assistant.
5. Choose the *Information class*, or check the one the template chose.
6. Fill in *Description*, *Contact person* and *Contact person’s email*. They can wait, but publishing needs all three.
7. Select *Create assistant* at the bottom of the drawer. The drawer closes, the notice "The assistant … has been
   created." shows, and the new assistant's page opens on its *Build* tab, with a draft.

The new assistant is not available in any app yet. On its *Build* tab, link its knowledge bases, choose a language
model, try it in the test panel and publish it; then choose the apps that offer it on its *Access* tab.

## When something looks wrong

The questions below are the ones people ask about the *Assistants* page. An error message's own section is in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Create assistant button?

*Create assistant* is shown only to the roles that may create and edit assistants: *Platform administrator*,
*Department administrator* and *Editor*. The *Processing editor*, *Reviewer*, *Skill editor* and *Read access* roles see
the list without the button. Ask a department administrator of your department to create the assistant, or to have your
role changed through the organisation's usual way of granting access to the admin UI.

### Why is an assistant missing from the list?

The *Assistants* page lists only the assistants of the departments you belong to, so an assistant of another department
is not there unless you are a *Platform administrator*. A deleted assistant is no longer listed. An archived assistant
is still listed, last, with *Archived* in the *Published* column; it can be brought back from its own page.

### Why does an assistant show Draft only?

*Draft only* in the *Published* column of the *Assistants* list means the assistant has never been published, so no app
can use it. Open the assistant and publish it from its *Build* tab with *Publish draft*. Publishing needs a description
and a contact person with an email, a language model and at least one knowledge base;
[Assistant, Build tab](assistant-build.md) says what else can stop it.

## Related

- [Assistant, Build tab](assistant-build.md): the draft, publishing and the header's actions.
- [The assistant's test panel](assistant-test-panel.md): trying the draft before publishing.
- [Assistant, Quality tab](assistant-quality.md), [Versions tab](assistant-versions.md),
  [Access tab](assistant-access.md) and [Usage tab](assistant-usage.md).
- [Glossary: information classes](../reference/glossary.md#information-classes).
- [Roles and policies](../reference/roles-and-policies.md).
- [Error codes and messages](../reference/error-codes.md).