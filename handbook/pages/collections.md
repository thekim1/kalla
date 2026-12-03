---
title: Knowledge bases
kind: page
route: collections
policy: read
topics: [knowledge-bases]
also: [knowledge base list, collection, create a knowledge base, new knowledge base, kunskapsbas, kunskapsbaser, kunskapsbank, samling, skapa kunskapsbas, ny kunskapsbas, delad kunskapsbas, informationsklass, ingen knapp för att skapa kunskapsbas, kunskapsbasen saknas i listan, noll dokument, filkällan skapades inte]
since: 0.13.0
generated: false
---

# Knowledge bases

The *Knowledge bases* page in the admin UI lists the knowledge bases of your departments, and those other departments
share with yours, and is where a new knowledge base is created.

## What it is for

The *Knowledge bases* page is the list of the content the assistants search. A knowledge base gathers one or more
sources, such as a website, a list of web addresses or uploaded files, and the assistants answer from it. The list shows,
for each knowledge base, its owning department, its information class, who it is shared with, how many documents can be
searched, when it was last fetched, its latest search quality and whether it is published.

Three tabs above the list choose which knowledge bases are shown: *Ours* (the knowledge bases of your departments, the
tab the page opens on), *Shared with us* (knowledge bases that other departments share with yours) and *All* (both). The
search field on the same row, *Search by name*, narrows the list as you type, a moment after the last key; it matches
the name and the knowledge base's short name. The tab and the search are kept in the page's address, so a link or a
reload shows the same list.

Each row is a link: select a knowledge base's row to open its page, with the tabs *Overview*, *Content*, *Documents*,
*Topics*, *Quality* and *Sharing*. The list is in the order of the names. *Create knowledge base*, at the top of the
page, starts a new one.

## Who sees it

Every role of the admin UI opens the *Knowledge bases* page, and each person sees the knowledge bases of the departments
they belong to and those shared with these departments. A *Platform administrator* sees the knowledge bases of every
department under *Ours*, and also the built-in Källa handbook, marked *Built in*: the handbook's own knowledge base,
which comes with each release, belongs to no department and cannot be changed, shared or linked. Each row of the table is
one role and what it can do on the page.

| Role | On the Knowledge bases page |
|---|---|
| *Platform administrator* | Sees every department's knowledge bases and can create a knowledge base. |
| *Department administrator* | Sees the knowledge bases of their departments and those shared with them, and can create one. |
| *Editor* | Sees the knowledge bases of their departments and those shared with them, and can create one. |
| *Processing editor* | Sees the knowledge bases of their departments and those shared with them; cannot create one. |
| *Reviewer* | Sees the knowledge bases of their departments and those shared with them; cannot create one. |
| *Skill editor* | Sees the knowledge bases of their departments and those shared with them; cannot create one. |
| *Read access* | Sees the knowledge bases of their departments and those shared with them; cannot create one. |

Which policies each role holds is in [Roles and policies](../reference/roles-and-policies.md).

## What is on it

The *Knowledge bases* page has the tabs *Ours*, *Shared with us* and *All*, the search field, the list with one column
for each fact below, and the *Create knowledge base* button with the drawer it opens. When a tab has nothing to show it
says so instead: under *Ours* "Here you build knowledge bases and assistants for your department.", under
*Shared with us* "No other department shares a knowledge base with yours yet." and under *All* "There are no knowledge
bases yet."

### Name

The *Name* column of the *Knowledge bases* list shows each knowledge base's name. A knowledge base that belongs to
another department and is shared with yours carries the badge *Shared* beside its name. When the knowledge base has
topics, they are listed under the name in smaller type after "Topics:". The name is changed later with
*Edit name and contact* on the knowledge base's page.

### Shared

*Shared*, a badge beside a name in the *Knowledge bases* list, means that the knowledge base belongs to another
department, which shares it with yours. Your department's assistants may answer from it, but its sources, settings and
documents belong to the owning department: its page opens read-only with only the *Overview* and *Topics* tabs, and its
*Last fetch* and *Quality* columns show "–". Nothing needs doing about it; the owning department decides on its own
*Sharing* tab who may use it.

### Department

The *Department* column of the *Knowledge bases* list shows the department that owns each knowledge base. Only that
department's people, and platform administrators, can change the knowledge base and its sources. A
*Platform administrator* can move a knowledge base to another department with *Change department* on its page.

### Class

The *Class* column of the *Knowledge bases* list shows each knowledge base's information class: *Public*, *Internal* or
*Sensitive*. The class says who may read the content, and an assistant that uses the knowledge base must have at least
the same class. It is chosen when the knowledge base is created and changed later with *Edit name and contact*. The
[glossary](../reference/glossary.md#information-classes) says what each class means.

### Sharing

The *Sharing* column of the *Knowledge bases* list shows which departments may use each knowledge base in their
assistants: *Only our department*, *Selected departments* or *Whole organisation*. A new knowledge base starts as
*Only our department*. The owning department's administrators change it on the knowledge base's *Sharing* tab.

### Documents

The *Documents* column of the *Knowledge bases* list counts each knowledge base's searchable documents: those that are
not deleted and have been processed into the search. A source in its first fetch therefore counts 0 until its documents
are done, and a document kept out of the search, for example because of personal data, is not counted.

### Last fetch

The *Last fetch* column of the *Knowledge bases* list shows the latest run of any of the knowledge base's sources: when
it started, and its state, such as *Done*, *Done with remarks*, *Failed* or *Running*. Select it to open that run's page.
*Never* means that no source has been fetched yet, and a shared knowledge base of another department shows "–". The
states are listed in [Run states](../reference/run-states.md).

### Quality

The *Quality* column of the *Knowledge bases* list shows the latest finished evaluation of the knowledge base: its
accuracy as a number from 0 to 1 (the share of test questions whose expected document came among the first results) and
the date it ran. "–" means that no evaluation has finished yet, or that the knowledge base is shared from another
department. The evaluation is run and read on the knowledge base's *Quality* tab.

### State

The *State* column of the *Knowledge bases* list shows *Published* or *Not published*. A knowledge base that is not
published works only in an assistant's test panel, not for the published assistants in the apps. It is published with
*Publish* in the header of its page, which the *Platform administrator* and *Department administrator* roles can do.

### Create knowledge base

*Create knowledge base*, at the top of the *Knowledge bases* page, opens the drawer of the same name with the fields of a
new knowledge base, described one by one below. It is shown to the *Platform administrator*, *Department administrator*
and *Editor* roles. *Create knowledge base* at the bottom of the drawer creates the knowledge base, and *Cancel* closes
the drawer without creating anything. A new knowledge base is not published and is shared with no other department.

### Name of a new knowledge base

*Name*, in the *Create knowledge base* drawer, is the knowledge base's name as the admin UI shows it. It is required (the
drawer says "Enter a name." when it is empty) and can be at most 200 characters. The knowledge base's short name is made
from it. When another knowledge base already has that short name, creating is refused with "The short name … is already
in use. Try …", which suggests a free one ([slug_taken](../reference/error-codes.md#slug_taken)); choose another name. A
deleted knowledge base's name is free at once.

### What goes in?

*What goes in?*, in the *Create knowledge base* drawer, chooses the first kind of content, with two choices and none
chosen at first: *Files I upload* ("Documents and whole folders you upload. You add them on the next page.") and
*A website or a list of addresses* ("Pages the platform fetches from the web. You add the source on the next page."). The
drawer says "Choose what goes in." when neither is chosen. *Files I upload* also creates an upload source named Files,
and the knowledge base's page opens on its file list. *A website or a list of addresses* creates the knowledge base
alone, and the website is added on its page with *Add content*. Either way more sources of any type can be added later.

### Who may read the content?

*Who may read the content?*, in the *Create knowledge base* drawer, sets the knowledge base's information class, with
none chosen at first:

- *Public*: "Anyone may read it, also people outside the organisation. For example pages on a public website."
- *Internal*: "Only people in the organisation may read it."
- *Sensitive*: "Only those who need it for their work may read it. Needs extra protection."

The drawer says "Choose who may read the content." when none is chosen. A source can never have a higher class than its
knowledge base, and an assistant that uses the knowledge base needs at least the same class. Personal data is handled
more strictly in a *Public* knowledge base: a document flagged for personal data can be kept out of the search until
someone clears it.

### Department of a new knowledge base

*Department*, in the *Create knowledge base* drawer, is the department that owns the new knowledge base. It is chosen for
you when you belong to a single department; otherwise choose one from the list, which reads "Choose a department." until
you do, and the drawer says the same under the field if it is left empty. A *Platform administrator* can choose any
department. A department that is not one of yours is refused with "That department is not one of yours."
([not_in_scope](../reference/error-codes.md#not_in_scope)).

### Contact person

*Contact*, in the *Create knowledge base* drawer, is filled in with your own name and email, on one line with *Change*
beside it. *Change* unfolds the two fields *Contact person* and *Contact email*. *Contact person* is the person or
functional mailbox that answers for the knowledge base, with the hint "Shown to the departments that may use the
knowledge base. A person or a functional mailbox." It may be empty and can be at most 200 characters. The contact is
changed later with *Edit name and contact* on the knowledge base's page.

### Contact email

*Contact email*, in the *Create knowledge base* drawer after *Change*, is the contact's email address. It may be empty,
can be at most 254 characters and must be an email address; otherwise creating is refused and the fields open with the
reason under them.
### Cancel

*Cancel*, at the bottom of the *Create knowledge base* drawer, closes the drawer without creating anything. What was
typed is not kept: the drawer starts empty the next time it is opened, with your own name and email as the contact.

## What you can do here

The *Knowledge bases* page is where a knowledge base is created and found; everything else is done on the knowledge
base's own page, opened by selecting its row.

### Create a knowledge base

Creating a knowledge base on the *Knowledge bases* page needs the *Platform administrator*, *Department administrator* or
*Editor* role.

1. Select *Create knowledge base* at the top of the page. The *Create knowledge base* drawer opens.
2. Type the knowledge base's *Name*.
3. Under *What goes in?*, choose *Files I upload* or *A website or a list of addresses*.
4. Under *Who may read the content?*, choose *Public*, *Internal* or *Sensitive*.
5. If you belong to several departments, choose the *Department* that will own it.
6. If someone else should be the contact, select *Change* and fill in *Contact person* and *Contact email*.
7. Select *Create knowledge base* at the bottom of the drawer. The notice "The knowledge base … has been created." shows
   and the knowledge base's page opens: on its file list for files, on its *Overview* tab for a website.

Then add the content: upload the files on the *Content* tab, or select *Add content* and add the website. A
*Department administrator* publishes the knowledge base with *Publish* once it holds what the assistants need.

### Find a knowledge base

1. Choose the tab *Ours*, *Shared with us* or *All* above the list.
2. Type part of the name in *Search by name*. The list narrows a moment after the last key.
3. Select the knowledge base's row. Its page opens on the *Overview* tab.

## When something looks wrong

The questions below are the ones people ask about the *Knowledge bases* page. An error message's own section is in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Create knowledge base button?

*Create knowledge base* is shown only to the roles that may create and edit knowledge bases: *Platform administrator*,
*Department administrator* and *Editor*. The *Processing editor*, *Reviewer*, *Skill editor* and *Read access* roles see
the list without the button. Ask a department administrator of your department to create the knowledge base, or to have
your role changed through the organisation's usual way of granting access to the admin UI.

### Why is a knowledge base missing from the list?

The *Knowledge bases* page lists the knowledge bases of your departments under *Ours*, and those shared with your
departments under *Shared with us*; *All* shows both. A knowledge base of another department that is not shared with
yours is not listed unless you are a *Platform administrator*, and a deleted knowledge base is not listed at all. Check
also that *Search by name* is empty, since a search narrows every tab.

### Why does creating say the files source was not created?

"The knowledge base … has been created, but not its files source" appears after *Create knowledge base* with
*Files I upload* when the knowledge base was saved but its upload source could not be made; the message ends with the
reason. The knowledge base exists. Its page opens on the *Content* tab, which offers *Add files*: select it to create the
upload source, then add the files.

### Why does a knowledge base show 0 documents?

A knowledge base shows 0 in *Documents* until a fetch has processed documents into the search: right after it was
created, while its first fetch runs, or when it has no source. *Last fetch* says whether a fetch ran and how it ended;
select it to open the run, whose page lists why a document failed.

## Related

- [Knowledge base, Overview tab](collection-overview.md): the header's actions, publishing and adding content.
- [Knowledge base, Content tab](collection-content.md): the sources and the uploaded files.
- [Knowledge base, Sharing tab](collection-sharing.md): which departments may use a knowledge base.
- [Source](source.md): one source's settings, runs and files.
- [Glossary: information classes](../reference/glossary.md#information-classes) and
  [sharing levels](../reference/glossary.md#sharing-levels).
- [Roles and policies](../reference/roles-and-policies.md).
- [Error codes and messages](../reference/error-codes.md).
