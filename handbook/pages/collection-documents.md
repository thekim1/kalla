---
title: Knowledge base, Documents tab
kind: page
route: collection?tab=documents
policy: read
topics: [knowledge-bases, personal-data]
also: [document list, personal data, flagged document, clear a document, held document, searchable, dokument, dokumentlista, personuppgifter, flaggat dokument, frigöra dokument, godkänna personuppgifter, sökbar, personnummer, dokumentet är inte sökbart, dokumentet syns inte i sökningen, kan inte frigöra dokumentet, färre dokument]
since: 0.13.0
generated: false
---

# Knowledge base, Documents tab

The *Documents* tab of a knowledge base's page lists every document of the knowledge base with its state, and is where a
document flagged for personal data is looked at and cleared.

## What it is for

The *Documents* tab lists the documents that the knowledge base's sources have fetched and that are not deleted: web
pages from a website or an address list, and the documents of uploaded files. For each it shows the title, when it was
fetched, whether the search can find it, and any personal-data or removal state. The number in the tab's name, as in
*Documents* (1 204), counts the searchable documents only, so it can be lower than the number of rows.

The personal-data check reads every document as it is processed and flags one that seems to hold personal data, such as
personal identity numbers, phone numbers, email addresses or names. *Only documents with personal data* narrows the list
to the flagged documents that still need a decision. In a *Public* knowledge base such a document can be kept out of the
search until someone has looked at it; a department administrator then opens *Show highlights* to see what was found,
and *Clear* to say that it may be shown.

*Needs attention* on *Home* links here with the filter already on when a public knowledge base has flagged documents.

## Who sees it

Every role of the admin UI opens the *Documents* tab of the knowledge bases of its departments; a knowledge base shared
by another department has no *Documents* tab. Each row of the table is one role and what it can do on the tab.

| Role | On the Documents tab |
|---|---|
| *Platform administrator* | Reads the list, and opens *Show highlights* and *Clear* on a document that needs a decision. |
| *Department administrator* | Reads the list, and opens *Show highlights* and *Clear* on a document that needs a decision. |
| *Editor* | Reads the list; cannot look at highlights or clear. |
| *Processing editor* | Reads the list; cannot look at highlights or clear. |
| *Reviewer* | Reads the list; cannot look at highlights or clear. |
| *Skill editor* | Reads the list; cannot look at highlights or clear. |
| *Read access* | Reads the list; cannot look at highlights or clear. |

[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Documents* tab shows the checkbox *Only documents with personal data* and the list of documents, with
*Show more* under it while there are more. Each part, and each state a document can show, has a section below. A
knowledge base without documents says "No documents yet. They arrive when a source has been fetched."

### Only documents with personal data

*Only documents with personal data*, at the top of the *Documents* tab, narrows the list to the documents flagged for
personal data. It is off by default, and on when the tab was opened from a personal-data item on *Home*. With the filter on
and no flagged document, the list shows the same empty text as a knowledge base without documents, "No documents yet.
They arrive when a source has been fetched.": that means only that no document is flagged.

### Document

The *Document* column of the *Documents* tab shows each document's title, or its file name or web address when it has no
title; for a web page the address is shown under the title in smaller type. The documents are not links: a document's
text is read from its file's details on the *Content* tab, or through *Show highlights* for a flagged one.

### Fetched

The *Fetched* column of the *Documents* tab shows when each document was last fetched, as a date and time.

### State

The *State* column of the *Documents* tab shows one or more badges for each document: *Searchable* or *Not searchable*
first, then *Personal data*, *Cleared for public* or *Kept* when they apply. *Searchable* means the assistants can find
the document now. *Not searchable* means it has no processed version in the search yet, for example during its first
fetch, after a processing failure, or while it is kept out because of personal data.

### Personal data

*Personal data*, a yellow badge in the *State* column of the *Documents* tab, means the personal-data check flagged the
document and nobody has cleared it, or that a cleared document was held again because a later version holds more personal
data than the one cleared. In a *Public* knowledge base whose source keeps such documents out of the search, the document
is *Not searchable* until it is cleared; in one whose source makes them searchable, it stays searchable and is listed in
the source's personal-data report. A *Platform administrator* or *Department administrator* sees *Show highlights* and
*Clear* under the badges.

### Cleared for public

*Cleared for public*, a badge in the *State* column of the *Documents* tab, means someone cleared the document's personal
data with a reason, so it may be shown. Later versions of the document stay cleared as long as no kind of personal data
is found more often than in the cleared version; if a count rises, the document is held again and shows *Personal data*.

### Kept

*Kept*, a badge in the *State* column of the *Documents* tab, means the document was not found in a run but was kept when
someone stopped its removal. It stays in the search even though its source no longer has it. The kept documents are
listed, and released, under *Held and quarantined* on the source's page.

### Show highlights

*Show highlights*, under the badges of a document flagged for personal data, opens a side panel
"Personal data in …" with the document's text and each finding marked, passage by passage, with its kind, such as
*Phone numbers*. "Finding the personal data…" shows while it is worked out, and "Nothing was found in the current text."
when the current version holds none. Opening it is recorded in the audit log. It is shown to the
*Platform administrator* and *Department administrator* roles, on the department's own knowledge base.

### Clear

*Clear*, under the badges of a document flagged for personal data, opens the dialog "Clear …?". The dialog says that
clearing allows the personal data to be shown, that a version held back is released to the search at once, that later
versions are covered as long as no count rises, and that the reason is recorded in the audit log. It is shown to the
*Platform administrator* and *Department administrator* roles, on the department's own knowledge base.

### Why may it be shown?

*Why may it be shown?*, in the dialog "Clear …?", is the reason for clearing the document, kept in the audit log. It needs
at least 10 characters, as its hint says ("At least 10 characters, for example: "The phone numbers are the contact
centre’s.""); a shorter reason gives "Write at least 10 characters." and the admin API refuses it with
[reason_too_short](../reference/error-codes.md#reason_too_short). *Clear* in the dialog sends it, "Clearing the
document…" shows, and the dialog closes with "The document has been cleared." "The document could not be cleared. Try
again." means it failed; "Källa could not check whether the document was cleared. Reload the page to see its state." means
the outcome is not known.

### Cancel

*Cancel*, in the dialog "Clear …?", closes the dialog without clearing the document. The reason typed is not kept.

### Show more

*Show more*, under the list of the *Documents* tab, loads the next 50 documents. It is shown while the knowledge base has
more documents than the list holds; the list is not searchable, so use *Show more* to page through it.

## What you can do here

Clearing a document needs the *Platform administrator* or *Department administrator* role.

### Clear a document flagged for personal data

1. Tick *Only documents with personal data*. The list shows the flagged documents.
2. Select *Show highlights* under the document's badges. The side panel shows the text with the findings marked.
3. Decide whether the personal data may be shown, for example a contact centre's own phone number. If it may not, close
   the panel and have the document fixed at its source instead.
4. Select *Clear*. The dialog "Clear …?" opens.
5. Type the reason in *Why may it be shown?*, at least 10 characters.
6. Select *Clear* in the dialog. The notice "The document has been cleared." shows, and the document's badge turns to
   *Cleared for public*.

## When something looks wrong

The questions below are the ones people ask about the *Documents* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is a document not searchable?

A document marked *Not searchable* on the *Documents* tab has no processed version in the search. It is new and still
being processed, its processing failed (the run on its source's page says why), or it is kept out because of personal
data in a *Public* knowledge base, shown by the badge *Personal data*. A department administrator clears it with
*Clear*, or the text is fixed where the document comes from and fetched again.

### Why is there no Clear button?

*Show highlights* and *Clear* are shown only to the *Platform administrator* and *Department administrator* roles, only on
the department's own knowledge base, and only on a document that still needs a decision: flagged and not cleared, or held
again after a clearance. A document marked *Cleared for public* needs nothing more.

### Why does the tab count fewer documents than the list shows?

The number in the tab's name counts only searchable documents, as the *Documents* tile on the *Overview* tab does. The
list also shows the documents that are not searchable, such as those being processed, those that failed and those kept
out because of personal data.

## Related

- [Knowledge base, Content tab](collection-content.md): the sources and the uploaded files.
- [Source](source.md): a source's personal-data report, and its kept and quarantined documents.
- [Knowledge base, Overview tab](collection-overview.md): the knowledge base's summary.
- [Needs attention](../reference/needs-attention.md#personal_data_public): the *Home* item for flagged documents.
- [Cross-rules: V26](../reference/v-rules.md#v26-reasons-for-pii-clears-and-conversation-access).
- [Error codes and messages](../reference/error-codes.md).
