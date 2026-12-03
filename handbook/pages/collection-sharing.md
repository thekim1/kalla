---
title: Knowledge base, Sharing tab
kind: page
route: collection?tab=sharing
policy: read
topics: [knowledge-bases, sharing]
also: [share a knowledge base, shared use, other departments, whole organisation, dela kunskapsbas, delning, andra förvaltningar, hela kommunen, hela organisationen, utvalda förvaltningar, kan inte ändra delningen, delningen går inte att begränsa, annan förvaltning hittar inte kunskapsbasen]
since: 0.13.0
generated: false
---

# Knowledge base, Sharing tab

The *Sharing* tab of a knowledge base's page says which departments may use the knowledge base in their assistants, and
lists the assistants that use it.

## What it is for

A knowledge base belongs to one department, and at first only that department's assistants may use it. The *Sharing* tab
lets the owning department's administrators share it: with selected departments, or with the whole organisation. Shared
use is read-only, as the tab says: other departments use the content in their assistants, not the sources. They cannot
change the knowledge base, its sources or its settings, and they see it in their list with the badge *Shared*.

Under the choice, the tab lists every assistant that uses the knowledge base, of any department, with the topics it is
limited to and whether it is published. That list shows who would be affected by narrowing the sharing: the sharing
cannot be narrowed while another department's published assistant uses the knowledge base.

A change is made in the form and saved with the save bar at the bottom of the page. Leaving the tab or the page with
unsaved changes asks first.

## Who sees it

Every role of the admin UI opens the *Sharing* tab of the knowledge bases of its departments; a knowledge base shared by
another department has no *Sharing* tab. Each row of the table is one role and what it can do on the tab.

| Role | On the Sharing tab |
|---|---|
| *Platform administrator* | Changes the sharing of any department's knowledge base. |
| *Department administrator* | Changes the sharing of their departments' knowledge bases. |
| *Editor* | Reads the sharing and the assistants; the choices are greyed out. |
| *Processing editor* | Reads the sharing and the assistants; the choices are greyed out. |
| *Reviewer* | Reads the sharing and the assistants; the choices are greyed out. |
| *Skill editor* | Reads the sharing and the assistants; the choices are greyed out. |
| *Read access* | Reads the sharing and the assistants; the choices are greyed out. |

For a role that cannot change it, the tab says "Only a department administrator can change the sharing." and shows no
save bar. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Sharing* tab shows the question *Who may use this knowledge base in their assistants?* with its three choices, the
*Departments* list when *Selected departments* is chosen, the line on read-only use, the assistants that use the
knowledge base, and the save bar while there are unsaved changes. Each part has a section below.

### Who may use this knowledge base in their assistants?

*Who may use this knowledge base in their assistants?*, on the *Sharing* tab, has three choices:

- Only and the owning department's name, the default for a new knowledge base: only the owning department's assistants.
- *Selected departments*: also the departments ticked under *Departments*.
- *Whole organisation*: every department's assistants.

A change takes effect when it is saved. Widening the sharing is always allowed. Narrowing it is refused while an assistant
of a department that would lose access is published with the knowledge base: the message "Assistants of other
departments use this knowledge base. They would lose it, so the sharing cannot be narrowed." names those assistants
([collection_shared_in_use](../reference/error-codes.md#collection_shared_in_use)).

### Departments

*Departments*, on the *Sharing* tab, lists the other departments as tick boxes when *Selected departments* is chosen.
Tick each department whose assistants may use the knowledge base. At least one must be ticked; otherwise saving says
"Choose at least one department." The owning department is not in the list, since it always has access.

### Used by

The line under the choices of the *Sharing* tab counts the assistants that use the knowledge base and their departments,
as in "Used by 4 assistants in 3 departments", or says "No assistant uses the knowledge base yet." The table under it has
a row for each assistant, archived ones included.

### Assistant

The *Assistant* column of the table on the *Sharing* tab shows the name of each assistant that uses the knowledge base,
of the owning department or another one.

### Department

The *Department* column of the table on the *Sharing* tab shows the department that owns each assistant. An assistant of
another department uses the knowledge base through the sharing.

### Topics

The *Topics* column of the table on the *Sharing* tab shows the topics each assistant is limited to in the knowledge base,
or "all" when it searches the whole knowledge base. The limit is set with *Limit to topics* on the assistant's *Build*
tab.

### Status

The *Status* column of the table on the *Sharing* tab shows *Published*, *Draft* or *Archived* for each assistant.
*Draft* means the assistant has never been published, so no app uses it yet. Only a published assistant of another
department stops the sharing from being narrowed.

### Archived

*Archived*, in the *Status* column of the *Sharing* tab, marks an assistant that is hidden from every app. It stays listed
because it can be brought back, and it also keeps the knowledge base from being deleted until it is deleted itself or the
knowledge base is removed from it.

### Save changes

The save bar at the bottom of the *Sharing* tab appears as soon as the sharing has an unsaved change, for the roles that
may change it. It counts the changes and has *Discard*, which puts the form back to what is saved, and *Save changes*,
which saves the sharing and shows "The sharing has been saved." A refusal shows under the table. "Someone else changed
this while you were working." means another person saved the knowledge base after you opened it
([concurrent_change](../reference/error-codes.md#concurrent_change)): reload the page and make the change again.

## What you can do here

Changing the sharing needs the *Platform administrator* or *Department administrator* role.

### Share a knowledge base with other departments

1. Under *Who may use this knowledge base in their assistants?*, choose *Selected departments* or *Whole organisation*.
   The save bar appears.
2. For *Selected departments*, tick each department under *Departments*.
3. Select *Save changes* in the save bar. The notice "The sharing has been saved." shows.

The other departments now see the knowledge base under *Shared with us* on their *Knowledge bases* page, and can add it to
their assistants with *Add knowledge base* on an assistant's *Build* tab.

### Stop sharing with a department

1. Check the table for published assistants of the department that is to lose access. They must stop using the knowledge
   base first: ask their department to remove it from the assistant and publish it.
2. Choose the narrower sharing, or untick the department under *Departments*.
3. Select *Save changes*. The notice "The sharing has been saved." shows.

## When something looks wrong

The questions below are the ones people ask about the *Sharing* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why can I not change the sharing?

The choices on the *Sharing* tab are greyed out for every role except *Platform administrator* and
*Department administrator*, and the tab then says "Only a department administrator can change the sharing." Ask a
department administrator of the owning department to change it.

### Why does saving say the sharing cannot be narrowed?

"Assistants of other departments use this knowledge base. They would lose it, so the sharing cannot be narrowed." appears
when a published assistant of a department that would lose access uses the knowledge base. The names in brackets after
the message are those assistants. Their departments must remove the knowledge base from them and publish them first;
then narrow the sharing again. Widening the sharing is never refused.

### Why can another department not find our knowledge base?

A knowledge base is offered to another department's assistants only when its sharing includes that department:
*Whole organisation*, or *Selected departments* with that department ticked, and saved. The other department then finds it
under *Shared with us*. An assistant there also needs an information class at least as high as the knowledge base's.

## Related

- [Knowledge bases](collections.md): the list, with *Shared with us*.
- [Assistant, Build tab](assistant-build.md): adding a shared knowledge base to an assistant.
- [Glossary: sharing levels](../reference/glossary.md#sharing-levels).
- [Cross-rules: V35](../reference/v-rules.md#v35-narrowing-a-collections-sharing) and
  [V11](../reference/v-rules.md#v11-collection-links-and-topics-per-assistant).
- [Error codes and messages](../reference/error-codes.md).
