---
title: Knowledge base, Content tab
kind: page
route: collection?tab=content
policy: read
topics: [knowledge-bases, sources, files]
also: [sources, upload files, upload a folder, replace a file, remove a file, restore a file, file list, källor, ladda upp filer, ladda upp mapp, ersätta fil, ta bort fil, återställa fil, filer, dokument, uppladdning, inget uppladdningsfält, filen hoppades över, filen misslyckades, kan inte återställa filen]
since: 0.13.0
generated: false
---

# Knowledge base, Content tab

The *Content* tab of a knowledge base's page lists the knowledge base's sources and, for an upload source, its files,
where files and whole folders are uploaded, replaced and removed.

## What it is for

The *Content* tab is where the content of a knowledge base is managed. Its sources are listed first, each a link to its
own page, with *Add source* for a new website, address list or upload source. Under them, the *Files* card of the upload
source lists its files and takes new ones: drag files or folders onto it or choose them, and each file is saved with
its folder path, processed and made searchable.

When an upload source is the knowledge base's only source, the tab opens straight onto the file list, with the source
folded to one line above it: its name, "Files" and its number of documents, with *Open the source*. With several upload
sources, *Upload source* above the list chooses which one the *Files* card shows. The number in the tab's name, as in
*Content* (3), is the number of sources, and a dot before it means that the last run of one of them failed.

The same *Files* card is on the upload source's own page. Websites and address lists have no file list; their documents
are listed on the *Documents* tab and their runs on their source pages.

## Who sees it

Every role of the admin UI opens the *Content* tab of the knowledge bases of its departments; a knowledge base shared by
another department has no *Content* tab. What each role may do differs. Each row of the table is one role and what it can
do on the tab.

| Role | On the Content tab |
|---|---|
| *Platform administrator* | Adds sources, uploads, replaces and removes files, retries failed files, and restores removed files. |
| *Department administrator* | Adds sources, uploads, replaces and removes files, and retries failed files; cannot restore. |
| *Editor* | Adds sources, uploads, replaces and removes files, and retries failed files; cannot restore. |
| *Processing editor* | Reads the sources and the file list; no upload area, no selection and no row menu. |
| *Reviewer* | Reads the sources and the file list; no upload area, no selection and no row menu. |
| *Skill editor* | Reads the sources and the file list; no upload area, no selection and no row menu. |
| *Read access* | Reads the sources and the file list; no upload area, no selection and no row menu. |

A file's passages, in its details, show their text to the roles that may upload and to the *Processing editor*.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Content* tab shows *Add files* and *Add source* above the sources table, the table, then the *Files* card of the
upload source: the upload area, the summary, and the list of uploaded files with its search, sort, filters and
buttons. Each part has a section below. A knowledge base without a source says "Add a source, for example a website or
files."

### Add source

*Add source*, on the *Content* tab, opens the *Add source* drawer, where a website, an address list or an upload source
for files is added, with its type, name, information class, addresses, schedule and scope; the
[Overview tab's page](collection-overview.md) describes each field. It is shown to the *Platform administrator*,
*Department administrator* and *Editor* roles, and does the same as *Add content* in the page header.

### Add files

*Add files*, beside *Add source* on the *Content* tab, creates an upload source named Files and opens its file list, for
a knowledge base that has no upload source yet. It is shown to the *Platform administrator*, *Department administrator*
and *Editor* roles while the knowledge base has no upload source. When the knowledge base was created with
*Files I upload* but its upload source could not be made, the tab says "This knowledge base has no files source yet. Add
files creates it." A refusal shows under the buttons.

### Name

The *Name* column of the sources table on the *Content* tab shows each source's name; select the row to open the
source's page, with its settings, runs and processing.

### Type

The *Type* column of the sources table on the *Content* tab shows each source's kind: *Website* (pages found by following
links from start addresses), *Address list* (exactly the listed pages) or *Files* (uploaded files). The
[glossary](../reference/glossary.md#source-types) lists the types as the API names them.

### Last run

The *Last run* column of the sources table on the *Content* tab shows when each source's latest run ended, or started
while it runs, and its state, such as *Done*, *Done with remarks* or *Failed*. "Not run yet" means the source has never
been fetched. The run itself is opened from the source's page. [Run states](../reference/run-states.md) lists the
states.

### Documents

The *Documents* column of the sources table on the *Content* tab counts each source's searchable documents: not deleted,
processed into the search, and not kept out of it because of personal data or a reject. A source in its first fetch
shows 0 until its documents are done.

### State

The *State* column of the sources table on the *Content* tab shows *Active* for a source fetched on its schedule, or
*Paused* for one whose scheduled fetches are stopped. An upload source is always *Active*: it has no schedule. A paused
source is resumed with *Resume* on its page.

### Open the source

*Open the source*, on the one line above the file list when an upload source is the knowledge base's only source, opens
that source's page, with its processing, its runs and the same *Files* card. Every role sees it. The files' information
class and the source's name are changed there, with *Edit* beside *Upload files*.

### Upload source

*Upload source*, above the *Files* card on the *Content* tab, chooses which upload source the card shows when the
knowledge base has more than one. It starts on the first upload source; the card then shows that source's files and
takes new files into it.

### Files

*Files*, a card on the *Content* tab, is an upload source's file list. Its lead names the file types it takes: PDF, Word,
PowerPoint and Excel (also the older .doc, .xls and .ppt, and files with macros, read without them), RTF, OpenDocument,
e-mail, images, text and HTML, at most 50 MB per file by default; large folders are sent in batches of 100 files. A
Word, Excel or PowerPoint file with macros (.docm, .xlsm, .pptm) is read as text from a copy without its macros, which
are never run, and its original is never offered for download. While files are being processed, the summary and the
rows refresh every three seconds, and the refreshing stops when nothing is processing.

### Drag files or folders here

*Drag files or folders here*, the upload area of the *Files* card, takes files and whole folders dropped on it, and has
*Choose files* and *Choose folder* for picking them instead. It is shown to the *Platform administrator*,
*Department administrator* and *Editor* roles. Folders are kept: each file is saved with its folder path, at most 10
folder levels and 300 characters. A topic rule on the path, for example HR/**, tags the documents of a folder;
*Set topic rules*, shown to the *Platform administrator* and *Department administrator* roles (the *Processing editor*,
who also sets topics, has no upload area), opens the *Topics* tab. A file of a type that cannot be uploaded, an empty file, a file above the
limit or one with too long a path is listed as *Skipped* with the reason and never sent.

### Upload files

*Upload* followed by the number of files, under the upload area of the *Files* card, sends the chosen files, three at a
time, and saves them; the summary line counts "files ready", how many are sent and how many skipped, and
*Clear skipped* takes the skipped ones off the list. Each file shows *Waiting*, *Sending*, *Sent*, *Failed* or *Skipped*;
a failed file keeps its error and is sent again by the next *Upload*, and the × beside a file removes it from the list.
When all are sent the notice "… files saved. Fetching has started." shows, and processing begins. The admin API refuses
a file type it does not take ([upload_type_refused](../reference/error-codes.md#upload_type_refused)) and a file above the
limit ([upload_too_large](../reference/error-codes.md#upload_too_large)).

### This file is already uploaded

*This file is already uploaded*, or "… of these files are already uploaded", is a dialog that opens after *Upload* when a
chosen file has the same name and folder as a file already in the source. *Replace the existing file*, the default,
keeps the document and takes the old version out of the search. *Keep both* adds a new document, and the assistant may
then cite either version. *Cancel* sends nothing and leaves the files in the list.

### Summary of the files

The summary line of the *Files* card counts the source's files, as in "120 files · 34 processing · 84 indexed · 2
failed", with a bar of how many are processed. "… files were not scanned for malware: the scan was off when they were
stored" means the platform's malware scan was switched off when those files came in; the platform team decides on the
scan.

### Retry failed

*Retry failed*, above the file list of the *Files* card, processes again every file whose processing failed, and shows
"The failed files are being processed again." It is shown to the *Platform administrator*, *Department administrator*
and *Editor* roles while at least one file has failed. A file that failed because of its content fails again: replace it
with a fixed file instead.

### Show removed

*Show removed*, above the file list of the *Files* card, switches the list to the files removed from the source, with the
date each was removed, and back again. While it is on, the upload area, the filters and the selection are hidden, and a
source with no removed file says "No removed files." Every role sees it. A *Platform administrator* can restore a removed
file within 14 days.

### Restore

*Restore*, on a removed file's row while *Show removed* is on, brings the file back as it was when it was removed. The
dialog "Restore …?" says that the file comes back and that its document returns to the search after the fetch that
starts now; after *Restore* the notice "… is being restored. Fetching has started." shows. Only a
*Platform administrator* sees it, and only within 14 days of the removal; an older one says "Removed more than 14 days
ago: it can no longer be restored." ([file_not_restorable](../reference/error-codes.md#file_not_restorable)).

### Search by name or folder

*Search by name or folder*, above the file list of the *Files* card, narrows the list to the files whose name or folder
path contains the text, a moment after the last key. When nothing matches, the list says "No files match."

### Sort by

*Sort by*, above the file list of the *Files* card, orders the files by *Name*, the default, or *Newest*. Sorted by name,
the files are grouped under their folders, with the files without a folder first; sorted by newest, each row shows the
file's whole path.

### Which files

The chips above the file list of the *Files* card, *All*, *Processing*, *Indexed* and *Failed*, each with its count, show
only the files in that state. *All* is the default.

### Select all

*Select all*, above the file list of the *Files* card, ticks every file shown, so that they can be removed together; each
row also has its own tick box. With files ticked, a button *Remove* followed by the number appears above the list. It is
shown to the *Platform administrator*, *Department administrator* and *Editor* roles. Only the files loaded so far are
ticked: *Show more* loads more.

### A file's row

A row of the file list of the *Files* card shows the file's name, its size and when it was uploaded, an error reason
when its processing failed, and its state: *Received*, *Checked*, *Not scanned*, *Searchable*, *Not searchable*,
*Malware*, *Refused* or *Removed*. *Not searchable* is a processed file that is kept out of the search because of
personal data, or because its document was rejected. Select the name to open the file's details. The row's ⋯ menu, for
the roles that may upload, has *Replace*, which picks a new file for the same document, and *Remove…*.

### Remove files

*Remove…* in a file's ⋯ menu, or *Remove* with the number of ticked files, opens a dialog that says the documents
disappear from the search at the next fetch and that the platform team can bring them back within 14 days. Confirming
starts that fetch and shows "… files are removed by the fetch that has started." When the stored files are gone for good
is in [When is a removed or replaced file gone for good?](#when-is-a-removed-or-replaced-file-gone-for-good).

### Replace

*Replace*, in a file's ⋯ menu or its details, opens the file picker for a new version of the file. The new file keeps the
old one's folder and document, so links to the document stay; it is sent at once, and the notice "… is being replaced.
Fetching has started." shows. It is shown to the *Platform administrator*, *Department administrator* and *Editor* roles.

### A file's details

A file's details, opened by selecting its name in the file list, show *Folder* ("No folder" for none), *Size*, *Type*,
*Uploaded*, *Replaced* and *Removed* when they apply, *State* with any reason, and *Used by*: the assistants that use
the knowledge base. For a processed file, *Passages* counts the pieces of text it was cut into and, for the roles that
may upload and the *Processing editor*, shows the first three. The roles that may upload also get *Replace* and *Remove*
at the bottom.

### Show more

*Show more*, under the file list of the *Files* card, loads the next 50 files. It is shown while the source has more
files than the list holds.

## What you can do here

The tasks below are done on the *Content* tab and need the *Platform administrator*, *Department administrator* or
*Editor* role, unless they say otherwise.

### Upload files or a folder

1. If the knowledge base has no upload source, select *Add files*. The *Files* card appears.
2. Drag the files or the folder onto *Drag files or folders here*, or select *Choose files* or *Choose folder*. The files
   are listed with *Waiting*, and those that cannot be uploaded with *Skipped* and the reason.
3. Select *Upload* with the number of files. The files show *Sending*, then *Sent*.
4. If the dialog *This file is already uploaded* opens, choose *Replace the existing file* or *Keep both*.
5. Wait for the notice "… files saved. Fetching has started." The summary counts the files as processing, then indexed.

### Replace a file with a new version

1. Select the ⋯ button on the file's row, then *Replace*. The file picker opens.
2. Choose the new file. The notice "… is being replaced. Fetching has started." shows, and the file is processed again.

### Remove files

1. Tick the files, or select *Select all*.
2. Select *Remove* with the number of files. The dialog opens.
3. Confirm with the dialog's *Remove* button. The notice says the files are removed by the fetch that has started.

### Restore a removed file

Restoring needs the *Platform administrator* role, within 14 days of the removal.

1. Select *Show removed*. The removed files are listed.
2. Select *Restore* on the file's row. The dialog "Restore …?" opens.
3. Select *Restore*. The notice "… is being restored. Fetching has started." shows.

## When something looks wrong

The questions below are the ones people ask about the *Content* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no upload area?

The upload area, *Drag files or folders here*, is shown only to the *Platform administrator*, *Department administrator*
and *Editor* roles, and only while *Show removed* is off. A knowledge base without an upload source has no *Files* card
at all: select *Add files* to create one. Websites and address lists are not uploaded to; they are fetched.

### Why was a file skipped?

A file listed as *Skipped* in the *Files* card was never sent, and the reason is beside it: a file type that cannot be
uploaded, an empty file, a file larger than the limit, an e-mail file, or a folder path deeper than 10 levels or longer
than 300 characters. Save the file as PDF or a supported Office format, or move it to a shorter folder, and add it again.

### Why did a file fail?

A file whose state is *Refused* or *Malware*, or that is counted under *Failed*, shows the reason on its row and in its
details. A refused file could not be read or is not what its name says; replace it with a working copy. A file in which
the virus scan found malware is kept in the source's quarantine and cannot be downloaded. *Retry failed* processes the
failed files again, which helps when the failure was temporary.

### Why can I not restore a removed file?

*Restore* is shown only to a *Platform administrator*, and only for 14 days after the removal; after that the row says
"Removed more than 14 days ago: it can no longer be restored." Ask a platform administrator within the 14 days, or upload
the file again.

### When is a removed or replaced file gone for good?

A removed file is gone for good about seven weeks after it was removed. It leaves the search with the fetch that the
removal starts. For 14 days a *Platform administrator* can restore it. Then its document and passages are deleted, and
the stored file is kept for as long as the database backups are, 35 days unless the platform team has changed *Deleted
files kept (days)*. A file that was refused or infected goes the same way. An e-mail's searchable attachments go with
it. The file's name stays in the list of removed files and in the audit log.

An e-mail's attachment that never became searchable, because it was infected, refused or attached to an e-mail inside
another attached e-mail, is gone about six weeks after the e-mail was processed, also while the e-mail is still there.
An infected one is kept in the source's quarantine for its own time. An upload that was started and never finished, for
example because the browser was closed, is removed after one to three days.

A replaced file's earlier version is kept while it still answers: until the new version is processed, and for as long as
the new version is refused. After that it is kept for 14 days and then for as long as the backups. To have the text of a
file removed because of personal data, remove the file or replace it, and check that the new version is *Searchable*: until
then the old text answers.

## Related

- [Knowledge base, Overview tab](collection-overview.md): the *Add source* drawer and its fields.
- [Source](source.md): an upload source's own page, its runs and its quarantine.
- [Knowledge base, Topics tab](collection-topics.md): topics from folders and addresses.
- [Knowledge base, Documents tab](collection-documents.md): every document and its personal-data state.
- [Run states](../reference/run-states.md) and [Failure reasons](../reference/failure-reasons.md).
- [Error codes and messages](../reference/error-codes.md).
