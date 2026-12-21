---
title: Audit log
kind: page
route: audit
policy: manage
topics: [audit]
also: [audit trail, history, change log, who changed what, event log, granskningslogg, logg, loggen, ändringslogg, historik, händelser, spårbarhet, vem ändrade, vem gjorde, granskningsloggen är tom, id i stället för namn, kan inte öppna granskningsloggen]
since: 0.13.0
generated: false
---

# Audit log

The *Audit log* page in the admin UI lists who changed what in the platform, and when, newest first, with filters and
the stored before and after of each change.

## What it is for

The *Audit log* page answers "who did this, and when?". Every change made in the admin UI is written to the audit log as
an event: a knowledge base created or published, a source fetched, an assistant published, an app's assistants changed,
a key created, shown or revoked, a setting saved. Changes made by the platform itself are there too, such as the
organisation fetched from the AI gateway or old content removed by the retention job; their *Who* is a service name that
starts with "system:".

Each event shows when it happened, who did it, the event in plain words, the object it was about and the reason when one
was given. Selecting an event opens its details, with the person's roles at the time and what the object looked like
before and after the change.

The page is for following up: checking who changed an assistant before a complaint, what happened to a knowledge base,
or which keys were shown. The audit log cannot be changed or deleted from the admin UI. Entries older than its time
under *Settings* ([Audit log kept (days)](../reference/settings.md#retention-audit-log-kept-days), at least 90 days) are
removed each night, as are the records of tool calls and of changed tool definitions of the same age; a night that
removes entries adds one of its own, by "system:retention", with how many went. When the setting is empty, every entry
is kept.

## Who sees it

The *Audit log* page is for the roles that manage departments, and it is in the side menu's *Administration* group only
for them. Each row of the table is one role and what it sees.

| Role | On the Audit log page |
|---|---|
| *Platform administrator* | Sees every event of the platform. |
| *Department administrator* | Sees the events of their departments only. |
| *Editor* | No menu entry; the address shows *No access*. |
| *Processing editor* | No menu entry; the address shows *No access*. |
| *Reviewer* | No menu entry; the address shows *No access*. |
| *Skill editor* | No menu entry; the address shows *No access*. |
| *Read access* | No menu entry; the address shows *No access*. |

The line under the page's title says which: "Who changed what, and when. You see every event." for a
*Platform administrator*, and "… You see the events of your departments." for a *Department administrator*.

A *Department administrator* does not see events that belong to no department, such as changes to apps, settings or
models and the organisation fetch, so their list can be empty while a platform administrator's is not. Every read of the
audit log is itself logged as a security event
([6007](../reference/security-events.md#6007-ragadmindataread)). [Roles and policies](../reference/roles-and-policies.md)
lists the policies behind each role.

## What is on it

The *Audit log* page has a row of filters, *More filters* folded under it, and the table of events, newest first, 50 at
a time. The filters are kept in the page's address, so a filtered list can be bookmarked or sent as a link. At the end
of the filter row a count says how many events are shown, such as "3 events", or "50 events shown, more below" when
there are more. When nothing matches, the page says "No events match the filters."

### Period

*Period*, the first filter of the *Audit log* page, limits the list to the events of a time span: *Last 30 days*, the
default, *Last 7 days*, *This month* or *Custom…*. *Custom…* adds the fields *From* and *To*, both dates; both days are
included, either field can be left empty for an open end, and a range written backwards is read the right way round.
A period other than *Last 30 days* colours the chip and gives it an × that removes the filter.

### Who

*Who*, a filter of the *Audit log* page, finds the events of one person or service. Its placeholder says "Name or user
id": type part of a person's name, in any case, or a user id or service name exactly as the events show it, such as
"system:retention" for the retention job. The list follows as you type. The × in the chip empties the filter.

### Type of object

*Type of object*, a filter of the *Audit log* page, limits the list to the events about one kind of object, such as
*Knowledge base*, *Assistant*, *App*, *Key* or *Settings*; *Any* is the default. Choosing a type also narrows the
*Event* list under *More filters* to the events of that type, and an event chosen there sets the type to match.

### Origin

*Origin*, a filter chip of the *Audit log*, chooses how a change was made: *All* (the default), *The pages* for changes
made on the admin UI's pages or through the API, or *The assistant* for changes a person confirmed after the admin
assistant proposed them. The choice is kept in the address, so a link to the filtered log opens the same view. An event
made through the assistant also shows *via the assistant* beside the name under *Who*, in the table and in the event's
details: the person named is still the one who confirmed the change and who it ran as. With changes through the
assistant switched off, which is the default, *The assistant* shows no events.

### More filters

*More filters*, folded under the filter row of the *Audit log* page, holds three more filters: *Event*, *Service* and
*Object id*. Select it to open it. It opens by itself when one of its filters is set, for example after *Only this
object* or when a link with such a filter is opened, and *Clear filters* folds it again.

### Event

*Event*, under *More filters* on the *Audit log* page, limits the list to one kind of change, named in plain words, such
as *Assistant published*, *Key shown* or *Organisation synced*; *Any* is the default. While a *Type of object* is
chosen, only that type's events are offered. The same words are in the table's *Event* column, where pointing at an
event shows its code.

### Service

*Service*, under *More filters* on the *Audit log* page, limits the list to the events written by one part of the
platform, typed exactly as the events show it: "kalla-admin" for changes made in the admin UI and by the admin's own
jobs, "kalla-worker" for the processing and retention jobs. The field's hint gives those two as its example. The table
shows the service under the *Who* of each event. To find the retention job's events, type "system:retention" in *Who*:
that is the job's *Who*, not its service.

### Object id

*Object id*, under *More filters* on the *Audit log* page, limits the list to the events of one object, by its id typed
exactly. It is easiest to fill with *Only this object* on a row, which sets *Object id* and *Type of object* together.
The event's details show the object's id, for copying.

### Time

*Time*, the first column of the *Audit log* page's table, shows when the event happened, as a date and a time to the
second. The newest event is first. In the details of an event, *Time* shows the same.

### Who in the table

*Who*, a column of the *Audit log* page's table, shows the person's name when it is known, otherwise the user id or the
service actor, such as "system:org-sync" for the organisation fetch; the demo data's events read *Demo data*. Under it,
in small type, is the service that wrote the event. In the details, *Who* adds the user id in brackets after the name.

### Event in the table

*Event*, a column of the *Audit log* page's table, names the change in plain words, such as *Knowledge base published*
or *App’s assistants changed*. Pointing at it shows the event's code, such as "collection.publish". An event the admin
UI has no words for shows its code instead. In the details, *Event* shows the words followed by the code.

### Object

*Object*, a column of the *Audit log* page's table, names the object the event was about. A knowledge base, source,
assistant or run that still exists is a link to its page, and a settings section links to its place under *Settings*. A
deleted object shows its last known name without a link, and an object without a name shows its id. Events about the
whole platform, such as a model sync, show a dash.

### Only this object

*Only this object*, beside the object of a row in the *Audit log* page's table, narrows the list to the events of that
object: it sets *Type of object* and *Object id* and opens *More filters*. It is shown on every row that has an object
id. *Clear filters* takes the list back.

### Reason

*Reason*, the last column of the *Audit log* page's table and a line of the details, shows the reason recorded with the
change, for example the reason typed when a personal-data flag on a document was cleared, or "move" when moving an
assistant to another department changed a knowledge base's sharing. Most events have none, and the column is then
empty.

### Roles

*Roles*, in the details of an event on the *Audit log* page, lists the roles the person held when they made the change,
as the sign-in gave them. It is missing for events of the platform's own services.

### Classification

*Classification*, in the details of an event on the *Audit log* page, shows the information class of the object at the
time of the change, as its stored value, for example "internal" or "sensitive". It is missing where the object has no
information class.

### Request id

*Request id*, in the details of an event on the *Audit log* page, is the id of the call that made the change. It is what
the platform team asks for to find the same call in the platform's logs. It is missing for events made outside a call,
such as the scheduled jobs'.

### Before and after

*Before and after*, at the end of the details of an event on the *Audit log* page, shows what the object looked like
before and after the change, as the stored text, indented for reading. A new object has nothing before, and a deleted
one nothing after. Secrets are never stored: a key's event shows its name and the first characters of the key, never the
key itself. When an event stored nothing, it says "The event has no stored before and after."

### Clear filters

*Clear filters*, in the filter row of the *Audit log* page, puts every filter back to its default (the last 30 days,
anyone, any type, any event) and folds *More filters*. It is shown only while a filter is set.

### Show more

*Show more*, under the table of the *Audit log* page, reads the next 50 older events and adds them to the list. It is
shown only while there are more events than the list holds; the count at the end of the filter row then says "shown,
more below".

## What you can do here

The tasks below are done on the *Audit log* page, by a *Platform administrator* or a *Department administrator*.

### Find out who changed an assistant

The audit log shows every change to an assistant, with who made it.

1. Select *Audit log* in the side menu, under *Administration*. The list opens with the last 30 days.
2. Choose *Assistant* in *Type of object*. The list shows only events about assistants.
3. If the change may be older, choose a longer *Period*, or *Custom…* with a *From* date.
4. Find the assistant in the *Object* column and select *Only this object*. Only that assistant's events remain.
5. Select an event's row. The details open with *Who*, *Roles* and *Before and after*.

### See which keys have been shown

Showing a key's secret is always written to the audit log, so a *Platform administrator* can check who saw a key.

1. Open *More filters* on the *Audit log* page.
2. Choose *Key shown* in *Event*. *Type of object* changes to *Key* and the list shows each time a key was shown.
3. Select a row to see the key's name and the first characters of the key under *Before and after*.

## When something looks wrong

The questions below are the ones people ask about the *Audit log* page.

### Why is the audit log empty?

The *Audit log* page shows the events of the last 30 days by default, so an older change needs a longer *Period*. Check
the count at the end of the filter row and select *Clear filters* if a filter is set. A *Department administrator* sees
only the events of their own departments: changes to apps, settings, models and the organisation belong to no
department and are shown only to a *Platform administrator*.

### Why does the Object column show an id instead of a name?

The *Object* column of the *Audit log* page shows a name when the platform knows one: the object's current name, or the
name stored with the event. An id shows when the object has no name, such as a run, or when neither is known. The id
can still be used with *Only this object* to see every event of that object.

### Why is an object's name not a link?

The *Object* column of the *Audit log* page links only to objects that have a page in the admin UI and still exist:
knowledge bases, sources, assistants, runs and settings sections. A deleted object keeps its name without a link, and
objects such as apps or keys have no page of their own; open *Apps and keys* to find them.

### Why can I not open the Audit log?

The *Audit log* page is only for the *Platform administrator* and *Department administrator* roles. For every other role
it is missing from the side menu, and its address shows *No access* with "Your role does not give access to this page.
Contact the platform team if you need it." Ask the platform team when you need a role that sees it.

## Related

- [Apps and keys, Apps tab](platform-clients-apps.md): the keys whose showing and rotation the audit log records.
- [Platform settings](platform-settings.md): how long the audit log is kept.
- [Security events](../reference/security-events.md), in particular
  [6001](../reference/security-events.md#6001-ragadminchange) and
  [6007](../reference/security-events.md#6007-ragadmindataread).
- [Roles and policies](../reference/roles-and-policies.md).
- [Settings: Audit log kept (days)](../reference/settings.md#retention-audit-log-kept-days).
