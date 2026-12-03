---
title: Organisation
kind: page
route: organisation
policy: read
topics: [organisation]
also: [departments, teams, member groups, organisation sync, cost centre, AI gateway, organisation, förvaltning, förvaltningar, avdelning, avdelningar, enhet, team, medlemsgrupper, kostnadsställe, synkronisering, organisationssynk, AI-gateway, ser inte min förvaltning, inaktiv förvaltning, ändringen i gatewayen syns inte, nytt team, ny förvaltning, hämta nu saknas]
since: 0.13.0
generated: false
---

# Organisation

The *Organisation* page in the admin UI lists the departments and teams that the platform knows, as they are fetched
from the AI gateway, with each department's member groups and how its knowledge bases are shared.

## What it is for

The *Organisation* page shows the departments and teams the platform works with. They are not created in the admin UI:
the AI gateway owns them, and the platform fetches them from it every five minutes. The page's lead says so: "Departments
and teams are fetched from the AI gateway. Change them in the gateway’s administration."

A department owns knowledge bases and assistants, and a person's departments decide what they see in the admin UI. The
page answers the questions people ask about that: which departments exist, which teams belong to each, which sign-in
groups make someone a member of a department (the member groups), how many knowledge bases a department has and how
many it shares, and whether the department is still active.

A *Platform administrator* can also fetch the organisation at once with *Fetch now*, for example right after a
department was changed in the AI gateway, and open the AI gateway's own organisation page, where member groups are
edited.

## Who sees it

Every role of the admin UI opens the *Organisation* page from *Organisation* in the side menu's *Administration* group.
A *Platform administrator* sees every department; every other role sees the departments they belong to. Each row of the
table is one role and what it can do on the page.

| Role | On the Organisation page |
|---|---|
| *Platform administrator* | Sees every department, uses *Fetch now*, sees when the last fetch was and the warning when fetching fails, and opens the AI gateway's organisation page. |
| *Department administrator* | Sees their departments; cannot fetch or change anything. |
| *Editor* | Sees their departments; cannot fetch or change anything. |
| *Processing editor* | Sees their departments; cannot fetch or change anything. |
| *Reviewer* | Sees their departments; cannot fetch or change anything. |
| *Skill editor* | Sees their departments; cannot fetch or change anything. |
| *Read access* | Sees their departments; cannot fetch or change anything. |

Nothing on the page can be edited in the admin UI, for any role: departments, teams and member groups are changed in
the AI gateway. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Organisation* page has, from the top: the header with *Fetch now* and the AI gateway link for a platform
administrator, a warning when fetching has failed for a while, and the table *Departments*, one row per department,
active departments first and then by name. When no department has been fetched yet, the page says "No departments have
been fetched yet. The sync runs every five minutes."

### Edit member groups in the AI gateway

*Edit member groups in the AI gateway*, in the header of the *Organisation* page, opens the AI gateway's own
organisation page in a new browser tab. That is where departments, teams and member groups are changed; the admin UI
only shows them. The button is shown to a *Platform administrator*, and only when the AI gateway has told the platform
the address of its administration; without that address there is no button. A change made in the AI gateway reaches the
*Organisation* page at the next fetch, within five minutes, or at once with *Fetch now*.

### Fetch now

*Fetch now*, in the header of the *Organisation* page, fetches the departments, teams and member groups from the AI
gateway at once instead of waiting for the next fetch, which runs every five minutes. Beside it, "Last fetched" and a
time, such as "Last fetched 3 min ago", says when the last fetch worked. It is shown only to a *Platform administrator*
and only while the fetch from the AI gateway is set up.

After a successful fetch a notice says what changed, for example "Updated 1 department and 2 teams.", or "Everything was
already up to date." when nothing had changed, and the table is read again. A fetch that fails shows its message above
the table and keeps what was fetched last time: [sync_failed](../reference/error-codes.md#sync_failed) when the AI
gateway could not be asked, and [sync_off](../reference/error-codes.md#sync_off) when the fetch is not set up at all.

### Name

*Name*, the first column of the *Organisation* page's table, shows the department's name as the AI gateway has it. A
department that is renamed in the AI gateway shows its new name after the next fetch; its knowledge bases, assistants and
history stay with it, because the platform knows the department by an id that does not change.

### Code

*Code*, a column of the *Organisation* page's table, shows the department's code from the AI gateway, which is its cost
centre code. A person's sign-in account names the departments they belong to by this code, so it is the value to give
the platform team when someone does not see their department.

### Teams

*Teams*, a column of the *Organisation* page's table, lists the names of the department's teams, separated by commas, or
"No teams" when it has none. Teams come from the AI gateway like the departments. A team is what an app's key can be
charged to, so the costs of the key land on the right team; the team of a key is chosen under the key's *Restrictions*
on the *Apps and keys* page.

### Member groups

*Member groups*, a column of the *Organisation* page's table, lists the sign-in groups whose members belong to the
department, such as a group name from the organisation's sign-in service. Anyone in one of those groups gets the
department in their scope when they sign in, in addition to the departments their account names by code; this works
only for an active department. A grey dash means the department has no member groups.

Member groups are set only in the AI gateway, with *Edit member groups in the AI gateway*, and never in the admin UI. A
change reaches the page within five minutes, but a person's departments are fixed when they sign in: someone added to a
group sees the department after they sign in again.

### Knowledge bases

*Knowledge bases*, a column of the *Organisation* page's table, counts the department's knowledge bases, as for example
"3 own · 1 shared". The first number is every knowledge base the department owns; the second is how many of those are
shared beyond the department, with selected departments or with the whole organisation. When some are shared with
selected departments, a second line, "Departments shared with" and a number, says how many other departments they are
shared with. Deleted knowledge bases are not counted. The sharing itself is set on each knowledge base's *Sharing* tab.

### Status

*Status*, a column of the *Organisation* page's table, shows *Active* or *Inactive*. A department is *Inactive* when the
AI gateway has marked it so or no longer lists it. An inactive department keeps its knowledge bases, assistants and
history, but it is no longer offered when departments are chosen, for example when a knowledge base is shared with
selected departments. Inactive departments come last in the table.

### Fetched

*Fetched*, the last column of the *Organisation* page's table, shows when the department's row last changed in the
platform: when it was first fetched, or when a fetch found a new name, code, status or member groups. It reads "Today,"
and a time for today, otherwise a date and time. A fetch that finds nothing new leaves it as it is, so an old time does
not mean that fetching has stopped; "Last fetched" beside *Fetch now* says when the last fetch worked.

### The warning that fetching has not worked

"The sync with the AI gateway has not worked since" and a time is a warning above the *Organisation* page's table, shown
to a *Platform administrator* after three fetches in a row have failed. The time is that of the last fetch that worked.
While the warning shows, the platform keeps using the departments, teams and member groups it fetched last; nobody gets
wider access because of it.

## What you can do here

The tasks below are done on the *Organisation* page. Fetching needs the *Platform administrator* role; reading the
table is open to every role.

### See which departments and teams you belong to

Every role can check its own departments on the *Organisation* page.

1. Select *Organisation* in the side menu, under *Administration*. The *Organisation* page opens with the table
   *Departments*.
2. Read the rows: each department you belong to has a row, with its teams under *Teams*. A *Platform administrator*
   sees every department instead.
3. If a department you work in is missing, give its *Code* and your user name to the platform team.

### Fetch the organisation after a change in the AI gateway

A change to a department, a team or a member group made in the AI gateway is fetched within five minutes; a
*Platform administrator* can fetch it at once.

1. Change the department, team or member groups in the AI gateway, with *Edit member groups in the AI gateway* or the
   AI gateway's own administration.
2. Select *Fetch now* on the *Organisation* page. A notice says how many departments and teams were updated.
3. Check the department's row: *Member groups*, *Teams* and *Status* show the change, and *Fetched* shows the time.
4. Ask the people whose groups changed to sign out and in again, so that their departments follow.

## When something looks wrong

The questions below are the ones people ask about the *Organisation* page. Each error message has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why do I not see my department?

The *Organisation* page shows only the departments a person belongs to, unless they are a *Platform administrator*. A
person belongs to a department when their sign-in account names the department's *Code*, or when they are in one of
the department's *Member groups*. Departments are decided at sign-in, so a change made today shows only after the person
signs out and in again. If the department is still missing, ask the platform team to check the account's department
codes and groups against the row's *Code* and *Member groups*.

### Why is a department marked Inactive?

A department is *Inactive* on the *Organisation* page when the AI gateway has deactivated it or no longer lists it. The
platform never deletes a department: its knowledge bases, assistants, costs and audit history stay, so nothing is lost
if the department comes back. An inactive department cannot be chosen for new sharing, and its member groups no longer
give anyone access. To change it, change the department in the AI gateway; the platform follows at the next fetch.

### Why is there no Fetch now button?

*Fetch now* on the *Organisation* page is shown only to a *Platform administrator*, and only while the fetch from the AI
gateway is set up for the deployment. For other roles the page is read-only by design: the organisation is fetched on its
own every five minutes. When a platform administrator sees no button, the platform team has not set up the AI gateway
connection, and a fetch would only answer [sync_off](../reference/error-codes.md#sync_off).

### Why did a change in the AI gateway not show up?

A change made in the AI gateway reaches the *Organisation* page at the next fetch, within five minutes, or at once with
*Fetch now*. Member groups also need the AI gateway to send them; if it does not, the column keeps what it showed before.
When a fetch fails, the message of [sync_failed](../reference/error-codes.md#sync_failed) names the reason, and after
three failures in a row the page warns that the sync has not worked since a given time. The platform keeps what it
fetched last until a fetch works again; contact the platform team if the warning stays.

## Related

- [Overview](overview.md): your departments and roles on the start page.
- [Knowledge base, Sharing tab](collection-sharing.md): sharing a knowledge base with other departments.
- [Map](map.md): what each department's knowledge bases and assistants are used for.
- [Apps and keys, Apps tab](platform-clients-apps.md): a key's team for the costs.
- [Roles and policies](../reference/roles-and-policies.md).
- [Glossary: sharing levels](../reference/glossary.md#sharing-levels).
- [Error codes and messages](../reference/error-codes.md).
