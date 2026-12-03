---
title: Knowledge base, Topics tab
kind: page
route: collection?tab=topics
policy: read
topics: [knowledge-bases, topics, processing]
also: [topic, tag, path rule, topic rule, section, limit to topics, ämne, ämnen, tagg, sökvägsregel, avsnitt, kategori, begränsa till ämnen, inga dokument, ämnet visar inga dokument, ämnet är tomt, ämnet väntar, kan inte lägga till ämne, inget att föreslå]
since: 0.13.0
generated: false
---

# Knowledge base, Topics tab

The *Topics* tab of a knowledge base's page lists the knowledge base's topics, the parts of it an assistant can be
limited to, and is where topics are added, changed and removed.

## What it is for

A topic is a part of a knowledge base: the documents under an address or a folder, with a title, or of a file type, as
the tab's lead says. Each topic has a short name in lower case, such as bygglov, and one or more rules that say which
documents it covers. An assistant can then be limited to some topics of a knowledge base with *Limit to topics* on its
*Build* tab, so that it searches only those parts.

The *Topics* tab lists every topic with its rules in words, the sources the rules belong to and how many searchable
documents carry the topic. Under the list, *Suggested from* followed by a source's name offers the sections of that
source with 5 documents or more, to be ticked and saved as topics in one go. *Add topic* opens a form for a rule of any
kind.

A topic is set by the processing of the source's documents, so a saved change is published as a new version of that
processing and the affected documents are processed again. The dialog before it says how many; until they are done a new
topic shows *pending* and a removed one *Pending removal*. A knowledge base shared by another department shows its
topics and counts here, read-only, without rules or sources.

## Who sees it

Every role of the admin UI opens the *Topics* tab, also of a knowledge base that another department shares with theirs.
Changing topics belongs to the roles that may edit processing. Each row of the table is one role and what it can do on
the tab.

| Role | On the Topics tab |
|---|---|
| *Platform administrator* | Adds, edits and removes topics, and adds suggested ones. |
| *Department administrator* | Adds, edits and removes topics, and adds suggested ones. |
| *Processing editor* | Adds, edits and removes topics, and adds suggested ones. |
| *Editor* | Reads the topics; the tab says "Topics are changed by whoever may edit processing." |
| *Reviewer* | Reads the topics; the tab says "Topics are changed by whoever may edit processing." |
| *Skill editor* | Reads the topics; the tab says "Topics are changed by whoever may edit processing." |
| *Read access* | Reads the topics; the tab says "Topics are changed by whoever may edit processing." |

On a knowledge base shared by another department, every role sees only the topics and their counts.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Topics* tab shows its lead, *Add topic*, the list of topics, the suggestions of each source and *Add topics* under
them. Each part has a section below, and the topic form and the save dialog follow. A knowledge base without topics
says "No topics yet. They appear once a source with path rules has been fetched."

### Topic

The *Topic* column of the *Topics* tab shows each topic's name: lower case letters, digits and hyphens, at most 50
characters. Two rules with the same name make one topic, so a topic can cover documents of several sources.

### Rule

The *Rule* column of the *Topics* tab shows each rule of a topic in words, such as "under www.example.org/bygglov/",
"whose title contains “protokoll”" or "PDF files". *No rule any more* means the topic still sits on documents whose
processing has not caught up with a removed rule. For the roles that may change topics, *Edit* beside a rule opens it in
the topic form.

### Source

The *Source* column of the *Topics* tab names the sources whose processing holds the topic's rules. A topic with rules on
two sources names both.

### Documents

The *Documents* column of the *Topics* tab counts the searchable documents that carry each topic. *pending* means a new
rule is saved but its documents are still being processed again. *Pending removal*, after the count, means the topic was
removed and leaves the list once its documents are processed again; it has no ⋯ menu meanwhile.

### Add topic

*Add topic*, at the top of the *Topics* tab, opens the topic form for a new rule. It is shown to the
*Platform administrator*, *Department administrator* and *Processing editor* roles, and greyed out while another change
is being planned or confirmed. The form is described in the sections below.

### Topic of a rule

*Topic*, the first field of the topic form, is the name of the topic the rule sets. It is required ("Write a topic.") and
takes lower-case letters, digits and hyphens, at most 50 ("Use lower-case letters, digits and hyphens, at most 50.");
capitals are made lower case. Using the name of an existing topic adds the rule to that topic.

### Source of a rule

*Source*, in the topic form, chooses the source whose documents the rule covers. It is shown only when the knowledge base
has more than one source, and starts on the first. Moving an edited rule to another source takes it off the old one.

### Which documents

*Documents*, in the topic form, chooses the kind of rule:

- *under the address*: *Address or folder* takes a path such as /bygga-bo-och-miljo/, an address pasted from the browser,
  or a folder of files such as HR/. One that ends in / covers everything under it.
- *whose title contains*: *Title contains* takes a text; upper and lower case do not matter.
- *of the file type*: *File type* chooses a type, such as PDF or Word.
- *Advanced*: every rule kind of the processing, described in its own section.

An empty address, title or pattern gives "Write what the rule matches." A rule the form cannot show in words opens as
*The rule as JSON*.

### Advanced

*Advanced*, in the topic form, writes a rule of any kind. *Match on* chooses what is matched: a path with * and **, a path
by regular expression, the host, the title by regular expression, or the file type. *Pattern* is what it must match.
*Document type (optional)* sets a document type on the matching documents, and *Date from the path (optional)* a date
taken from the path, written as yyyy-MM-dd with ${name} for a named group of the expression.

### The rule as JSON

*The rule as JSON*, in the topic form, shows a rule that has more than the form can show, as one JSON object with
"match", "on" and "tags"; the topics are its "tags". It must stay one valid rule ("Write one rule as a JSON object with
"match", "on" and "tags".") with at least one topic ("Give the rule at least one topic in "tags"."), and saving replaces
the whole rule.

### Matches

Under the fields of the topic form, the count of matching documents updates as the rule is written: "Matches 212 of 2 323
documents", with the first ten listed under *The first ten*. A large source may be checked in part, and the line then
says how many documents were checked. "No document of … matches this rule yet." means the rule covers nothing now.

### Save topic

*Save topic*, at the bottom of the topic form, plans the change and opens the save dialog with what it processes again.
A rule that matches no document asks first, *Save a rule that matches nothing?*: "No document matches it now. It is
allowed: it tags pages that are fetched later." *Save anyway* goes on. A refused plan keeps the form open with the reason.
*Cancel* closes the form without saving.

### Remove topic

*Remove topic*, in a topic's ⋯ menu on the *Topics* tab, removes every rule of the topic. The dialog
"Remove the topic …?" says that the processing is published without the topic's rules and that these documents are
processed again, with the count per processing. After *Confirm*, the notice "The topic … is removed. The documents are
being processed again." shows and the row reads *Pending removal* until they are done. It is shown to the
*Platform administrator*, *Department administrator* and *Processing editor* roles.

### Suggested sections

*Suggested from* followed by a source's name, under the list of the *Topics* tab, lists the source's sections with 5
documents or more, with their documents, so they can be ticked as topics. Ticking a section proposes a topic name, which
can be changed in place; *show the sections under it* opens the next level. A section a topic already covers shows
"Already a topic:" with the topic and cannot be unticked there. "No section of this source has 5 documents or more yet."
means there is nothing to suggest. It is shown to the roles that may change topics.

### Add topics

*Add topics*, under the suggestions of the *Topics* tab, saves the ticked sections as topics; once sections are ticked it
reads *Add* followed by the number of new topics. It is greyed out until a section is ticked and every proposed name is
valid. It opens the save dialog.

### Confirm

*Confirm*, in the save dialog of the *Topics* tab, publishes the change. The dialog, such as "Add 1 topic?", says that
the processing is published with the new rules and that these documents are processed again, with one line per
processing ("…: saving processes … documents again") and the sources it affects; an unpublished change to the same
processing's settings is replaced. After *Confirm* the notice says the topics are saved and the documents are being
processed again; *Cancel* saves nothing.

## What you can do here

The tasks below need the *Platform administrator*, *Department administrator* or *Processing editor* role.

### Add topics from the suggestions

1. Under *Suggested from* and the source's name, tick the sections that should be topics. A proposed name appears beside
   each.
2. Change a name if needed; it must be lower case letters, digits and hyphens.
3. Select *Add* with the number of topics. The save dialog opens with the number of documents processed again.
4. Select *Confirm*. The notice says the topics are saved, and they show *pending* until the documents are done.

### Add a topic with a rule of your own

1. Select *Add topic*. The topic form opens.
2. Type the *Topic*.
3. If the knowledge base has several sources, choose the *Source*.
4. Under *Documents*, choose the kind of rule and fill in its field. "Matches … of … documents" shows what it covers.
5. Select *Save topic*. The save dialog opens.
6. Select *Confirm*. The notice "The topic is saved. The documents are being processed again." shows.

### Remove a topic

1. Select the ⋯ button on the topic's row, then *Remove topic*. The dialog opens.
2. Select *Confirm*. The row reads *Pending removal* until the documents are processed again.

## When something looks wrong

The questions below are the ones people ask about the *Topics* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why can I not add a topic?

*Add topic*, the suggestions and the row menus are shown only to the *Platform administrator*, *Department administrator*
and *Processing editor* roles, on the department's own knowledge base; the others read "Topics are changed by whoever may
edit processing." The buttons are greyed out while another change is being planned or waits for its *Confirm*: finish or
cancel that one first.

### Why does a topic show pending?

*pending* in the *Documents* column means the topic's rule is published but its documents are still being processed
again; the count appears when they are done. How long that takes depends on how many documents the dialog said would be
processed. The runs on the source's page show the processing.

### Why does a topic show no documents?

A topic whose count is 0 has a rule that matches no searchable document: the address, title or file type does not occur,
or its pages have not been fetched yet. Select *Edit* beside the rule and read "Matches … of … documents" while changing
it.

### Why is there nothing to suggest?

"No section of this source has 5 documents or more yet." means the source has no section, such as a part of a website or
a folder of files, with at least 5 documents. Write the rule with *Add topic* instead.

## Related

- [Assistant, Build tab](assistant-build.md): limiting an assistant to some topics with *Limit to topics*.
- [Source](source.md): the source's processing and its read-only *Topics* field.
- [Publication](publication.md): how a change of processing is planned and confirmed.
- [Knowledge base, Content tab](collection-content.md): folders of uploaded files.
- [Error codes and messages](../reference/error-codes.md), in particular
  [topic_invalid](../reference/error-codes.md#topic_invalid).
