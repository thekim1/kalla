---
title: Map
kind: page
route: map
policy: read
topics: [map, sharing]
also: [department map, overview of knowledge bases, who uses what, responsible, channels, drawing, karta, avdelningskarta, kunskapsbaser, assistenter, kanaler, ansvarig, delning, delade kunskapsbaser, assistenten saknas på kartan, ingen källa visas, inget förvaltningsfilter]
since: 0.13.0
generated: false
---

# Map

The *Map* page in the admin UI shows which sources feed which knowledge bases, the assistants that use them, the
channels that offer them and who is responsible.

## What it is for

The *Map* page answers "who uses what?" for your departments. Each row follows one path: a department's source feeds a
knowledge base, an assistant answers from that knowledge base, and a channel, an app such as Open WebUI, offers the
assistant. The *Responsible* column names the person to ask about each path. The page is useful before changing or
deleting a knowledge base, to see which assistants and channels depend on it, and to find knowledge bases that no
assistant uses or that are shared with other departments.

The map shows the department's own knowledge bases, also those no assistant uses, and the knowledge bases of other
departments that its assistants use. Archived assistants are left out, because the map shows what is in use now.

The same paths can be shown as a table or as a drawing with one column for each step. The *Map* page only reads: every
change is made on the page of the knowledge base, assistant or app, which a row or an item opens.

## Who sees it

Every role of the admin UI opens the *Map* page, and each person sees the departments they belong to; a
*Platform administrator* sees every department. The page has no buttons that change anything, so every role can do the same
there: filter, switch between the table and the drawing, and open a row. Each row of the table is one role.

| Role | On the Map page |
|---|---|
| *Platform administrator* | Sees every department's map and can filter by *Department*. |
| *Department administrator* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |
| *Editor* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |
| *Processing editor* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |
| *Reviewer* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |
| *Skill editor* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |
| *Read access* | Sees the map of their departments; the *Department* filter is shown when they have more than one. |

What a row opens follows the role's own access on that page. [Roles and policies](../reference/roles-and-policies.md)
lists the policies behind each role.

## What is on it

The *Map* page has a row of filters, the number of rows shown, the switch between *Table* and *Drawing*, and then the
table or the drawing. When nothing matches the filters, the page says "Nothing to show for this choice."

### Department filter

*Department*, the first filter on the *Map* page, shows the map of one department. *All*, the default, shows every
department you see, one after the other. The filter is shown only to a person who sees more than one department, such
as a *Platform administrator*. The choice is kept in the page's address, so a copied link opens the same map.

### Show

*Show*, a filter on the *Map* page, chooses which knowledge bases' rows are shown. *Everything*, the default, shows
every row. *Shared knowledge bases* shows the knowledge bases shared with other departments and those another
department shares with yours. *Knowledge bases without an assistant* shows the knowledge bases that no assistant of the
department uses, in its draft or published version. The choice is kept in the page's address. Beside the filters the
page counts what is shown, such as "1 row", or in the drawing the number of departments.

### Clear filters

*Clear filters*, on the *Map* page, is shown while *Department* or *Show* is set to something else than its default.
Selecting it sets both back to *All* and *Everything*. The choice between *Table* and *Drawing* stays as it is. Each set
filter also has its own × button, which clears only that filter.

### Table or Drawing

*Table* and *Drawing*, at the end of the filter row on the *Map* page, switch how the map is shown; screen readers name
the switch *Show as*. *Table* is the default. *Drawing* shows one card for each department with something to show,
headed *Map ·* and the department's name, with four columns, *Sources*, *Knowledge bases*, *Assistants* and
*Channels*, and lines from each item to what it feeds. A dashed line, and "(draft)" after the name, means the link is
only in the assistant's unpublished draft. Each item also says in words what it is linked to, "Feeds:", "Used by:" or
"Offered in:", so nothing depends on the lines. Pointing at or focusing an item highlights what it feeds and what feeds
it; a channel is a button that keeps its highlight until it is selected again. Every other item opens its page. On a
narrow screen the columns stack and the lines are left out. The choice is kept in the page's address.

### Department

*Department*, the first column of the *Map* table, is the department whose map the row belongs to: the department that
owns the source, the knowledge base or the assistant of the path.

### Source

*Source*, a column of the *Map* table, names the source that feeds the row's knowledge base. A knowledge base with
several sources has one row for each. The column shows "–" for a knowledge base another department shares with yours,
because its sources belong to that department, and for a knowledge base without a source yet.

### Knowledge base

*Knowledge base*, a column of the *Map* table, is the knowledge base's name. Under it, "shared by" and a department's
name means the knowledge base belongs to another department and is shared with yours. The department's own knowledge
bases come first, in the order of their names.

### Shared

*Shared*, a column of the *Map* table, says how far the department's own knowledge base is shared:
*Selected departments* or *Whole organisation*. It shows "–" for a knowledge base kept to *Only our department*, and for one that
another department shares with yours. Sharing is changed on the knowledge base's *Sharing* tab.

### Assistant

*Assistant*, a column of the *Map* table, names the assistant that answers from the row's knowledge base, with a line
under it: "version" and the number of its published version, or "draft" when the knowledge base is only in the
assistant's draft and not yet published. When the assistant searches only some topics of the knowledge base, "topics:"
and their names follow. The column shows "–" when no assistant uses the knowledge base.

### Channel

*Channel*, a column of the *Map* table, names the app that offers the row's assistant, such as Open WebUI. An assistant
offered in several apps has one row for each. The column shows "–" when no app offers the assistant yet; the apps are
chosen on the assistant's *Access* tab.

### Responsible

*Responsible*, a column of the *Map* table, names the person to ask about the row: the assistant's contact person when
the row has an assistant, else the knowledge base's contact person, by name or else by email address. It shows "–"
when no contact is set. The contact is changed with *Edit name and contact* on the assistant's or the knowledge base's
page.

## What you can do here

The tasks below are done on the *Map* page by any role.

### See which assistants use a knowledge base

Checking a knowledge base's users on the *Map* page shows what a change to it would affect.

1. Keep *Table* selected, and set *Department* to the knowledge base's department if the filter is shown.
2. Find the knowledge base's rows in the *Knowledge base* column. Each row names an assistant and a channel that use it.
3. Select a row to open the assistant's page, or the knowledge base's page when no assistant uses it.

### Find knowledge bases that no assistant uses

Unused knowledge bases are found on the *Map* page with the *Show* filter.

1. Set *Show* to *Knowledge bases without an assistant*. The table shows only those knowledge bases, and the count
   beside the filters changes.
2. Select a row to open the knowledge base's page.
3. Select *Clear filters* to see the whole map again.

### See the map as a drawing

The drawing on the *Map* page shows the same paths as columns with lines.

1. Select *Drawing* at the end of the filter row. One card for each department appears.
2. Point at an item, or move to it with the keyboard. What it feeds and what feeds it are highlighted.
3. Select *Table* to go back to the rows.

## When something looks wrong

The questions below are the ones people ask about the *Map* page.

### Why is an assistant missing from the map?

An assistant is missing from the *Map* page when it is archived, since the map shows what is in use now, or when it
uses no knowledge base yet. An assistant of another department is shown only in that department's map, which you see
only if you belong to that department or are a *Platform administrator*. Check the filters too: *Show* set to
*Knowledge bases without an assistant* hides every row that has an assistant.

### Why does a shared knowledge base show no source?

A knowledge base that another department shares with yours shows "–" under *Source* on the *Map* page, because its
sources belong to the department that owns it. That department's map shows them, and the knowledge base's owner is
named under its name, after "shared by".

### Why is there no Department filter?

The *Department* filter on the *Map* page is shown only to a person who sees more than one department. With one
department there is nothing to choose, and the map shows that department.

## Related

- [Knowledge bases](collections.md): the knowledge bases of your departments.
- [Knowledge base, Sharing tab](collection-sharing.md): sharing a knowledge base with other departments.
- [Assistants](assistants.md): the assistants and their pages.
- [Assistant, Access tab](assistant-access.md): the apps that offer an assistant.
- [Organisation](organisation.md): the departments and teams.
- [Home](overview.md): the start page.
