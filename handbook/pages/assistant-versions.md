---
title: Assistant, Versions tab
kind: page
route: assistant?tab=versions
policy: read
topics: [assistants, publishing]
also: [version history, restore, roll back, compare versions, versioner, versionshistorik, återställ, återställa version, jämför versioner, tidigare version, går inte att återställa, återställningen nekas, ingen återställningsknapp]
since: 0.13.0
generated: false
---

# Assistant, Versions tab

The *Versions* tab of an assistant's page lists every version of the assistant, compares two of them, and restores an
earlier one.

## What it is for

The *Versions* tab is the history of an assistant. Every publish of the draft becomes a new version with the next
number, and so does every restore; the version the apps use now is marked *Published*, the ones before it *Earlier*, and
a draft that is not published yet is listed as *Draft*. For each version the tab shows who published it and when, and
for a restored one which version it was restored from.

*Compare* shows what differs between a version and the draft, or the published version when there is no draft: the
settings, the knowledge bases and the instructions, line by line. *Restore* publishes an earlier version again as a new
version, for when a publish made the answers worse. A draft in progress is kept through a restore, so nothing anyone is
working on is lost.

## Who sees it

Every role that opens an assistant's page sees its *Versions* tab and can compare versions. Restoring is for the roles
that may edit assistants. Each row of the table is one role and what it can do on the tab.

| Role | On the Versions tab |
|---|---|
| *Platform administrator* | Compares versions and restores an earlier one. |
| *Department administrator* | Compares versions and restores an earlier one. |
| *Editor* | Compares versions and restores an earlier one. |
| *Processing editor* | Reads the versions and compares them. |
| *Reviewer* | Reads the versions and compares them. |
| *Skill editor* | Reads the versions and compares them. |
| *Read access* | Reads the versions and compares them. |

[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Versions* tab starts with the line "Every publication becomes a new version. Restore publishes an earlier version
again as a new version." and a table of the versions, newest first, with the columns and buttons below. An empty table
says *No versions yet.*

### Version

The *Version* column of the *Versions* tab shows each version's number. A draft has the number it will be published as,
and a restore takes the next free number. "restored from version" with a number, under a version's number, means the
version was made by restoring that earlier version.

### State

The *State* column of the *Versions* tab shows what each version is now. *Published* is the version the apps use; there
is at most one. *Earlier* is a version that was published before and has been replaced. *Draft* is the saved draft,
which is not published yet. Only an *Earlier* version can be restored.

### Published by and When

The *Published by* and *When* columns of the *Versions* tab show who published each version and when. For the draft,
which is not published, they show who started it and when. The person is named as the assistant's audit log names
them, by their latest name; their sign-in id is shown only when the audit log has no name for them.

### Compare

*Compare*, on a row of the *Versions* tab, opens a side panel titled "Version … compared with the draft", or with the
published version when the assistant has no draft. It is on every row except the draft and the version compared with.
The panel lists the changed *Settings*, each with *Before* and *After*, the *Knowledge bases* added or removed and their
topics, and the instructions and not-found texts line by line, with added and removed lines marked. A text over 20,000
characters is only marked as changed. "Nothing differs." means the two are the same.

### Restore

*Restore*, in the ⋯ menu of an *Earlier* row of the *Versions* tab, publishes that version again as a new version. It
asks once, *Restore version* and its number: "Version … is published again as a new version. Your draft is kept." A
restore is checked like a publish, so what would stop a publish stops it too, such as a knowledge base that has been
deleted or a model that is no longer offered ([version_link_missing](../reference/error-codes.md#version_link_missing)),
and a restored *Public* version with general knowledge asks for a confirmation first. A version that is the draft or the
published one cannot be restored ([version_not_restorable](../reference/error-codes.md#version_not_restorable)). After a
restore the assistant's test questions run on the new version, when it has some.

## What you can do here

The tasks below are done on an assistant's *Versions* tab. Restoring needs the *Platform administrator*,
*Department administrator* or *Editor* role; comparing does not.

### Compare a version with the draft

Comparing on the *Versions* tab shows what a publish would change, or what changed since an earlier version.

1. Find the version's row in the table.
2. Select *Compare* on the row. A side panel opens with the differences between that version and the draft, or the
   published version when there is no draft.
3. Read *Settings*, *Knowledge bases* and the instructions in the panel.
4. Close the panel. The table shows again.

### Restore an earlier version

Restoring on the *Versions* tab makes an earlier version the one the apps use, as a new version.

1. Find the row of the version to restore; its *State* is *Earlier*.
2. Select the ⋯ button at the end of the row, then *Restore*. The dialog *Restore version* opens with the version's
   number.
3. Select *Restore* in the dialog. If the version uses general knowledge on a *Public* assistant, the browser asks for a
   confirmation first; accept it to go on.
4. The notice "Version … is published." shows, with the new version's number, and the table has a new *Published* row
   with "restored from version" and the number you restored.

A draft that was in progress is still there. When it is published later, the publish dialog first asks
*Publish a draft based on an older version?*, because the draft was started before the restore.

## When something looks wrong

The questions below are the ones people ask about the *Versions* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is there no Restore on a version?

*Restore* is offered only on versions whose *State* is *Earlier*: the published version is already in use, and the draft
is published with *Publish draft* on the *Build* tab instead. *Restore* is also hidden from the *Processing editor*,
*Reviewer*, *Skill editor* and *Read access* roles.

### Why is a restore refused?

A restore on the *Versions* tab is refused for the same reasons as a publish, because it publishes the earlier version
under today's rules. The earlier version may link a knowledge base that has been deleted, use a model the AI gateway no
longer offers at the assistant's information class ([model_not_listed](../reference/error-codes.md#model_not_listed)),
or break a rule that was added or tightened since. The message names the reason; when the earlier version cannot be
fixed, copy what you need from it into the draft on the *Build* tab and publish that.

## Related

- [Assistant, Build tab](assistant-build.md): the draft, *Publish draft* and *Compare with published*.
- [Assistant, Quality tab](assistant-quality.md): the test report after a publish, with its own *Restore version*.
- [Cross-rules: V34, publish and restore resolve](../reference/v-rules.md#v34-publish-and-restore-resolve).
- [Error codes and messages](../reference/error-codes.md).