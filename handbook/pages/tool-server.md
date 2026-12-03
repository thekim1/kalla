---
title: Tool server
kind: page
route: tool-server
policy: read
topics: [tool-servers, tools, approvals]
also: [tool server, tool, tools, approve a tool, tool approval, tool definition, system owner, platform admin approval, four eyes, drift, changed definition, planned change, pre-registration, golden tools/list, connection test, discover tools, check now, tool access, grant a tool, revoke a grant, rate limit, withdraw approval, verktyg, verktygsserver, godkänna verktyg, godkännande, verktygsdefinition, systemägare, fyra ögon, ändrad definition, avvikelse, planerad ändring, förregistrering, anslutningstest, testa anslutningen, upptäck verktyg, kontrollera nu, behörighet till verktyg, tilldela verktyg, ta bort tilldelning, anropsgräns, dra tillbaka godkännande, verktyget är avstängt, definitionen har ändrats, ingen godkänn-knapp, två olika personer, verktyget kan inte tillåtas, tilldelningen kan inte tas bort, servern kan inte nås, uppladdningen nekades, ser inte verktyget]
since: 0.13.0
generated: false
---

# Tool server

A tool server's page shows one MCP server: its settings, its tools with their state, each definition waiting for its two
approvals, who may use each tool, the planned changes its system owners upload, and what the tool hub saw differ.

## What it is for

A tool server's page is where the server's tools come into use and stay safe. A tool is something a language model can
call, such as `calculate_fee`, and its definition is the text and schema the model reads: its title, description, input
schema and annotations. A model could be steered by that text, so Källa calls a tool only at a definition that two
different people have approved: a platform administrator, for security, and a system owner of the server, for
correctness. Then a platform administrator allows the tool and grants it to departments, whose assistants can link it.

The page follows a tool through that path. *Discover tools* registers what the server lists; *Review* opens a waiting
definition to approve; *Access* allows the tool and grants it. Afterwards Källa compares what the server lists with the
approved definitions, every 15 minutes and on *Check now*. A definition that changed without a plan turns the tool off
until two people approve the new one. A change planned for a release is uploaded beforehand by a system owner and
approved by one platform administrator, so the tool moves to it without stopping.

The page opens for every role, but shows each person only what they may read: a platform administrator and the server's
system owners see everything; anyone else sees the server's settings and the approved tools granted to their
departments, which their assistants can link.

## Who sees it

A tool server's page opens for every role of the admin UI, because a system owner of a server may hold any role. What
the page shows depends on whether you are a platform administrator, a listed system owner of the server, or neither.
Each row of the table is one kind of person and what they can do on the page.

| Who | On a tool server's page |
|---|---|
| *Platform administrator* | Sees every tool and setting; uses *Edit server*, *Test connection*, *Discover tools* and *Check now*; gives the platform admin approval; sets each tool's access; approves planned changes; reads *Seen by the tool hub*. |
| A listed system owner, any role | Sees every tool and setting, with the badge *You are a system owner*; uses *Check now*; gives the system owner approval; uploads planned changes; reads each tool's access. |
| Anyone else | Sees the server's settings without its address and owners, and only the tools granted to their departments, each with its approved definition and its departments, read-only. |

Someone who is neither, and has no tool of the server granted to a department of theirs, gets "It no longer exists, or
you do not have access to it. Reload the page." The link *Tool servers* above the name shows only for the roles that
open the list. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

A tool server's page shows, from the top: the server's name with its badges and buttons, the *Connection test* card
after a test, the *Server* card with its settings, the *Tools* table, *Planned changes* for platform administrators and
system owners, and *Seen by the tool hub* for platform administrators. *Review* and *Definition* open a side panel with
the tool's definition and its approvals; *Access* opens one with the tool's access and departments. *Edit server* opens
the panel of the *Tool servers* page's *Register server*. Each part has a section below.

### Badges in the header

The header of a tool server's page shows the server's name and badges. The first is its state: *Waiting for approval*
for a new server until its first tool has both approvals, *Active*, or *Turned off* when a platform administrator has
switched it off. *You are a system owner* shows when you are listed among the server's system owners.

For platform administrators and system owners a third badge counts the definitions that wait for approval, such as "2
definitions wait for approval". It counts every waiting definition of the server, also those that need an approval you
cannot give; each one has *Review* in the *Tools* table, and a planned change also in *Planned changes*. The *Home* page's
*Needs attention* lists a server only for the definitions that wait for your own approval
([tool_approvals](../reference/needs-attention.md#tool_approvals)).

### You are a system owner

*You are a system owner*, a badge in the header of a tool server's page, shows when your sign-in's object id (oid) is in
the server's *System owners*. It explains why you see the whole server whatever your role.

As a system owner you see every tool of the server, its address and system owners, its instructions and its planned
changes, and you have *Check now*. You give the approval for correctness, *System owner (correctness)*, in the definition
panel: you confirm that the tool does what its description says and returns data of the stated class. You upload a
planned tools/list before a release changes the tool definitions. You cannot edit the server, run discovery, set a tool's
access, or give the platform administrator's approval. The badge goes when a platform administrator removes you from the
list with *Edit server*.

### Edit server

*Edit server*, in the header of a tool server's page, opens the side panel *Edit server*, with the same fields as
*Register server* on the *Tool servers* page and, once the server has left *Waiting for approval*, *Active*. Only a
*Platform administrator* sees it.

*Save* stores the changes; the notice "The tool server has been saved." shows. A change that would break published
assistants that use the server's tools, such as a lower *May receive conversations up to* or turning the server off, is
refused with "Assistants that use the tool would break with this change. See the list."
([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)), with each assistant and its
problem listed. The address and the classes are checked as on registration
([toolserver_rule](../reference/error-codes.md#toolserver_rule)).

### Test connection

*Test connection*, in the header of a tool server's page, connects to the server, lists its tools and compares them with
the registered ones. It stores nothing new. Only a *Platform administrator* sees it.

The result shows in the *Connection test* card above the *Server* card. A test is the first thing to try after
registering a server or changing its address or *Token scope*. One exception: when the server lists an approved, active
tool at another definition, or no longer lists it, the test acts as *Check now* does and turns that tool off at once.

### Connection test

*Connection test*, a card at the top of a tool server's page, shows the result of the last *Test connection*. It shows
until the page is left. A success reads "Connected. The server lists 2 tools; nothing was stored." and lists each tool
with a badge: *new* for a tool not registered yet, *as approved* for one listed at its approved definition,
*Waiting for approval* for one whose first definition waits, and *changed* for one listed at a definition other than the
approved one. "The server’s instructions have changed since the last discovery." shows when the server's instructions
differ.

A failure reads "The connection failed: …" with the reason, such as a refused connection or a token the server did not
accept. The card is not refreshed by *Discover tools*: select *Test connection* again to see the new badges.

### Check now

*Check now*, in the header of a tool server's page, lists the server's tools at once and compares them with the approved
definitions, as Källa does by itself every 15 minutes. A *Platform administrator* and the server's system owners see it.

The notice reads "Checked: the server lists 2 tools." and adds what the check did: "Moved to the pre-registered
definition: …" for tools that moved to an approved planned change, "Turned off after an unexpected change: …" for tools
listed at a definition nobody approved, and "New, waiting for approval: …" for tools the server lists that are not
registered; run *Discover tools* to register those. When the server cannot be reached the notice reads "The check could
not reach the server: …" with the reason. After an approved planned change Källa checks the server every 30 seconds by
itself, for up to 24 hours.

### Discover tools

*Discover tools*, the main button in the header of a tool server's page, lists the server's tools and registers what is
new. Only a *Platform administrator* sees it.

Each tool not registered yet becomes a tool *Waiting for approval*, not allowed, with its definition. A registered tool
listed at a definition it has never had gets that definition, waiting for its two approvals: that is how a changed
definition reaches *Review* after the tool was turned off. Discovery also stores the server's *MCP version* and
instructions, and sets *Last discovered*. The notice reads "The tools have been discovered. New tools wait for approval."
A tool without a name, with a name over 128 characters, or with a definition over 65,536 characters is skipped. When the
server cannot be reached, "The tool server could not be reached (…). Check its address and that it is running."
([toolserver_unreachable](../reference/error-codes.md#toolserver_unreachable)) shows under the header.

### Server

*Server*, the card under the header of a tool server's page, holds the server's settings: *Address*,
*Prefix for models*, *Information class*, *Runs at*, *Text written by others*, *Owner department*, *System owners*,
*MCP version* and *Last discovered*, and the folded *The server’s instructions*.

*Address*, *System owners* and the instructions show only to a platform administrator and the server's system owners;
*MCP version* shows once the server's tools have been discovered. The card is read-only: a platform administrator
changes the settings with *Edit server*, where each field is described on the *Tool servers* page.

### Address

*Address*, in the *Server* card of a tool server's page, is the server's MCP address, such as
`https://mcp-kommun.example/mcp`. Only platform administrators and the server's system owners see it.

Källa connects to this address for *Test connection*, *Discover tools*, *Check now* and every tool call. It must be https
into the network for tool servers and is checked on every connection. A platform administrator changes it with
*Edit server*; a wrong address shows as "The tool server could not be reached (…)" on the next discovery
([toolserver_unreachable](../reference/error-codes.md#toolserver_unreachable)).

### Prefix for models

*Prefix for models*, in the *Server* card of a tool server's page, is the server's short name, such as `kommun`, which
models see before each tool's name. The admin UI shows a tool as prefix and name, `kommun/calculate_fee`, in the
*Add a tool* panel on an assistant's *Build* tab and in the panels of this page.

It is 1 to 20 lower case letters and digits in words joined by single hyphens, and no two servers share one. A platform
administrator changes it with *Edit server*.

### Information class

*Information class*, in the *Server* card of a tool server's page, shows the server's two classes in one line, such as
"Receives up to Internal, returns up to Public". The first is *May receive conversations up to*, the most protected
conversations whose questions the server may see; the second is *Returns data up to*, the class of what its tools return.

An assistant can use the server's tools only when its class lies between the two: not above the first
([tool_clearance](../reference/error-codes.md#tool_clearance)) and not below the second
([tool_result_level](../reference/error-codes.md#tool_result_level)). A platform administrator changes them with
*Edit server*.

### Runs at

*Runs at*, in the *Server* card of a tool server's page, says where the server and anything it forwards to runs:
*Own servers*, *EU* or *Outside the EU*. It limits the conversations the server may receive: *Sensitive* only on
*Own servers*, *Internal* on *Own servers* or in the *EU*, and *Public* only *Outside the EU*. A platform administrator
changes it with *Edit server*, and a combination outside those is refused
([toolserver_rule](../reference/error-codes.md#toolserver_rule)).

### Text written by others

*Text written by others*, in the *Server* card of a tool server's page, reads *Yes* when the server's tools may return
text the municipality did not write, from citizens, the web or other systems, and *No* when they return only the
municipality's own data. It is set as *Returns text written by others* in *Edit server*.

*Yes* counts as one of the three legs of the rule that refuses an assistant combining non-public data, text from others
and a way to send data out ([lethal_trifecta](../reference/error-codes.md#lethal_trifecta)). A tool whose annotations do
not say it is closed to the outside world counts the same way, whatever this setting says.

### Owner department

*Owner department*, in the *Server* card of a tool server's page, names the department that owns the server. The audit
log files the server's changes under it. It grants nothing: the departments whose assistants can link a tool are set
per tool with *Access*. A platform administrator changes it with *Edit server*.

### System owners

*System owners*, in the *Server* card of a tool server's page, lists the people who own the system behind the tools, by
the object id (oid) of their sign-in, comma-separated, or "—" when nobody is listed. The page shows the ids, not names.
Only platform administrators and the system owners themselves see the list.

A listed person gives the approval *System owner (correctness)* and uploads planned changes. At least one must be listed
before any tool can get both approvals, and the person who gives it must be another than the platform administrator who
gives the other. A platform administrator changes the list with *Edit server*, one oid per line, at most 20.

### MCP version

*MCP version*, in the *Server* card of a tool server's page, shows the version of the MCP protocol the server and Källa
agreed on at the last discovery, such as `2026-07-28`. It is missing until *Discover tools* has run. It cannot be
changed in the admin UI: it comes from the server.

### Last discovered

*Last discovered*, in the *Server* card of a tool server's page, shows the date and time a platform administrator last
ran *Discover tools*, or *Never*. Discovery is the step that registers new tools and new definitions; *Check now* and the
automatic checks every 15 minutes do not change the date. The *Tool servers* list shows the same date.

### The server’s instructions

*The server’s instructions*, folded at the bottom of the *Server* card of a tool server's page, shows the instructions the
server sent at the last discovery, as Källa stored them. The line under the heading says "Shown to approvers only. Models
never see them." A server without instructions shows "The server sends no instructions."

Only platform administrators and the server's system owners see the section. Read the instructions when you approve a
tool: they can tell how the server is meant to be used, and text in them that reads like orders to a model is a warning
sign. The stored text is cut at 20,000 characters. When the instructions change, *Test connection* says so, and the
change is recorded in *Seen by the tool hub* without turning any tool off.

### Tools

*Tools*, the table on a tool server's page, lists the server's tools with the columns *Tool*, *State*, *Kind*, *Access*
and *Actions*, sorted by name. For platform administrators and system owners the lead reads "Each tool is callable only at
its approved definition. A changed definition turns the tool off until two people approve it again." Anyone else reads
"The tools granted to your departments. Assistants of those departments can link them.", and sees only those tools.

A server with no tools says "No tools yet. Discover them to register what the server lists." A platform administrator
fills the table with *Discover tools*.

### Tool

*Tool*, the first column of the *Tools* table on a tool server's page, shows each tool's name in a fixed-width font,
such as `calculate_fee`, as the server lists it, and under it the tool's title, such as "Räkna ut en avgift enligt
kommunens taxa", when its definition has one. Models see the name after the server's *Prefix for models*. The name never
changes: a server that renames a tool lists a new tool, which needs its own two approvals.

### State

*State*, a column of the *Tools* table on a tool server's page, shows what each tool is now. *Active* is a tool with an
approved definition; it still needs *Allowed* and a department before an assistant can use it. *Waiting for approval* is a
tool whose definition lacks one or both approvals: a new tool, or one whose approval was withdrawn.
*Off: definition changed* is a tool the server listed at a definition nobody approved; *Removed by the server* is one the
server no longer lists. Both are turned off until a new definition has both approvals
([tool_drift](../reference/needs-attention.md#tool_drift)).

Under the state, "1 definition waits for approval" counts the tool's definitions that wait, shown to platform
administrators and system owners.

### Kind

*Kind*, a column of the *Tools* table on a tool server's page, shows *Reads only* or *Changes data*. A tool is *Reads only*
when its annotations say it only reads (`readOnlyHint` true) and is not destructive; a missing hint counts as
*Changes data*. Write tools are not enabled on the platform: a tool that *Changes data* cannot get the platform
administrator's approval or be allowed ([write_tool_refused](../reference/error-codes.md#write_tool_refused)). The kind
comes from the server's definition and cannot be set in the admin UI.

### Access

*Access*, a column of the *Tools* table on a tool server's page, shows *Not allowed*, *Allowed*, or
"Allowed · All departments" for a tool allowed for every department. *Access* is also the button at the end of each
row: it opens the side panel "Access to …" with the tool's access and its departments.

In the panel a *Platform administrator* sets *Allowed*, *Every department* and the two rate limits, and grants or revokes
departments. Anyone else reads the departments the tool is granted to, or the line "Every department may link the tool,
now and later.". An assistant can use a tool only when the tool is *Active* and *Allowed* and is granted to the
assistant's department.

### Actions

*Actions*, the last column of the *Tools* table on a tool server's page, holds each row's buttons. *Review*, one per
waiting definition, opens that definition to approve; only platform administrators and system owners see it.
*Definition* opens the tool's approved definition, once there is one. *Access* opens the tool's access. A tool whose
approval was withdrawn shows both *Review* and *Definition*, which open the same definition.

### Review

*Review*, a button on a row of the *Tools* table and of *Planned changes* on a tool server's page, opens a definition that
waits for approval in the side panel "Definition of …". Platform administrators and the server's system owners see it.

The panel shows what the model would read, the warnings, what changed from the approved definition when there is one,
and the *Approvals* with the buttons that give them. A new tool's definition, and a changed one, needs two approvals by
two different people; a planned change needs one by a platform administrator. When the last approval is given, the
notice "Both approvals are in: the tool now uses this definition." shows and the tool is *Active*.

### Definition

*Definition*, a button on a row of the *Tools* table on a tool server's page, opens the tool's approved definition in the
side panel "Definition of …" with the badge *Approved definition*. It shows once the tool has a definition with both
approvals.

Anyone who sees the tool can open it. Someone who is not a platform administrator or system owner sees the line "You see
the approved definition because the tool is granted to your department." and the definition only, without warnings or
approvals. Platform administrators and system owners also see the approvals, and can withdraw one.

### The definition panel

The definition panel, "Definition of …" with the server's prefix under it, opens from *Review* or *Definition* on a tool
server's page. Its badges say what the definition is: *Approved definition*, *Waiting for approval* or *Planned change*,
and *Reads only* or *Changes data*, with the time it was *Captured*.

Then comes what the model reads: *Title*, *Description*, *Input schema* and *Annotations*, the schema and annotations as
JSON with their members sorted by name, and the *Fingerprint*, the definition's SHA-256. Read the description as a model
would: it decides when the tool is called. For platform administrators and system owners the panel goes on with
*Check the text before you approve*, *What changed from the approved definition* and *Approvals*.

### Check the text before you approve

*Check the text before you approve*, a part of the definition panel on a tool server's page, lists the warnings Källa
found in the title, description and schema. Its line says: "Heuristic warnings: text that may read as instructions to a
model. They never refuse; you decide." Without any it says "No warnings."

A warning names where it is and what it found: a word such as “ignore” or “system” that can read as an instruction to a
model, an address, a long run of encoded text, an invisible character, or a description above 1,024 characters. A tool's
text should describe the tool, never give orders. Ask the system owner about a warning before you approve; a warning on a
definition that changed unexpectedly is a reason to not approve it. Only platform administrators and system owners see
the warnings.

### What changed from the approved definition

*What changed from the approved definition*, a part of the definition panel on a tool server's page, compares a waiting
definition with the tool's approved one. It shows for a planned change and for a definition that came after a change,
not for a new tool.

Each changed part, *Title*, *Description*, *Input schema* or *Annotations*, shows its lines, with removed lines in red
marked − and added lines in green marked +. When only the formatting or a member the model does not read changed, it says
"Nothing the model reads changed (only formatting or other members)." Read every added line before you approve.

### Approvals

*Approvals*, a part of the definition panel on a tool server's page, lists the two approvals a definition needs, with the
line "A new or changed definition needs two approvals by two different people; a planned change needs one platform
admin." *Platform admin (security)* is the platform administrator's; *System owner (correctness)* is a listed system
owner's. Each row shows who gave it, by sign-in id, when, and the comment, or *Not yet*. On a planned change the system
owner's row says "The system owner’s upload stands for this approval".

Under the rows are the fields and buttons for the approval you can give: *Approve as* platform admin for a platform
administrator, *Approve as* system owner for a listed owner. A refusal shows in red under them. A definition older than
the approved one cannot be approved
([tool_definition_superseded](../reference/error-codes.md#tool_definition_superseded)).

### Approve as

*Approve as*, the button under *Approvals* in the definition panel on a tool server's page, gives your approval:
*Approve as* platform admin for a platform administrator, *Approve as* system owner for a listed system owner. Someone
who is both sees both, but may give only one of them.

The first approval shows "Your approval has been recorded."; the last one "Both approvals are in: the tool now uses this
definition." and the tool becomes *Active*. A platform administrator's approval needs
*I have checked that the tool only reads and changes nothing* ticked, and is offered only for a tool that *Reads only*;
for one that *Changes data* the panel says "The tool says it changes data. Write tools are not enabled, so it cannot be
approved." A second approval by the person who gave the first, or a platform administrator's approval of a planned change
they uploaded, is refused ([same_approver](../reference/error-codes.md#same_approver)).

### I have checked that the tool only reads and changes nothing

*I have checked that the tool only reads and changes nothing*, a tick box in the definition panel on a tool server's
page, is the platform administrator's confirmation that the tool is read-only. It is not ticked at first, and only a
platform administrator sees it.

Selecting *Approve as* platform admin without it gives "Confirm that the tool only reads." under the box. Tick it only
after reading the description, the schema and the annotations: the annotations say the tool only reads, but the server
writes them, and your approval is the check that they are true.

### Comment (optional)

*Comment (optional)*, a field in the definition panel on a tool server's page, takes a note that is stored with your
approval, such as what you checked. It can be at most 1,000 characters. The comment shows after your name and the date
in the *Approvals* row, to platform administrators and system owners, and it is in the audit log. It is emptied after
the approval is given.

### Withdraw

*Withdraw*, on an approval's row in the definition panel on a tool server's page, takes the approval back. A platform
administrator withdraws either approval; a system owner withdraws the system owner's. It asks once, "Withdraw the
approval?": "An approved tool is turned off at once, and the assistants that use it lose it until it is approved again."

After *Withdraw* the notice "The approval has been withdrawn." shows, or "The approval has been withdrawn. These
assistants lost the tool: …" with the assistants named. A tool whose approved definition lost an approval is
*Waiting for approval*, keeps its access and departments, and is *Active* again when the missing approval is given, by a
person other than the one whose approval remains.

### Allowed

*Allowed*, a tick box in the "Access to …" panel on a tool server's page, lets assistants use the tool. Its line says:
"Only an approved tool that reads only can be allowed." It is off for a new tool, and only a *Platform administrator*
changes it; *Save* stores it.

Allowing a tool without an approved definition is refused with "The tool has no approved definition yet. It needs both
approvals first." ([tool_not_approved](../reference/error-codes.md#tool_not_approved)), and one that *Changes data* with
[write_tool_refused](../reference/error-codes.md#write_tool_refused). Turning *Allowed* off while published assistants
link the tool is refused with "Assistants that use the tool would break with this change. See the list."
([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)).

### Every department

*Every department*, a tick box in the "Access to …" panel on a tool server's page, grants the tool to every department,
now and later. Its line says: "Every department may link the tool, now and later." It is off at first, and only a
*Platform administrator* changes it; *Save* stores it. The *Access* column then reads "Allowed · All departments".

Grants to single departments stay in the list while it is on, and count again when it is turned off. Turning it off is
refused while assistants or skills of a department without its own grant use the tool: "Assistants or skills of the
department use the tool. Remove the tool from them first."
([tool_grant_in_use](../reference/error-codes.md#tool_grant_in_use)).

### Calls per minute, all users

*Calls per minute, all users*, a field in the "Access to …" panel on a tool server's page, limits how often the tool may
be called each minute, by every assistant and person together. It protects the system behind the tool. It is 600 at
first and must be a whole number from 1 to 100,000; another value gives "Enter a whole number from 1 to 100000." under the
field. Only a *Platform administrator* sees and changes it; *Save* stores it. A call over the limit is refused.

### Calls per minute per user

*Calls per minute per user*, a field in the "Access to …" panel on a tool server's page, limits how often one person's
questions may call the tool each minute. It is 30 at first and must be a whole number from 1 to 10,000; another value
gives "Enter a whole number from 1 to 10000." under the field. Only a *Platform administrator* sees and changes it; *Save*
stores it. The platform also has a limit per person over all tools, which is a platform setting.

### Save

*Save*, in the "Access to …" panel on a tool server's page, stores *Allowed*, *Every department* and the two rate
limits together. The notice "The tool’s access has been saved." shows, and the tool's *Access* column changes. Only a
*Platform administrator* sees it. Department grants are not part of it: *Grant* and *Revoke* take effect at once. A
refused save shows its reason in red at the bottom of the panel, with the assistants or skills it names.

### Grant to department

*Grant to department*, a list under *Departments* in the "Access to …" panel on a tool server's page, chooses a department
to grant the tool to. It shows *Choose a department* at first and holds the active departments that have no grant yet.
Only a *Platform administrator* sees it. *Grant* beside it gives the grant.

A department asks the platform team for a grant through its usual intake; the admin UI has no request form.

### Grant

*Grant*, beside *Grant to department* in the "Access to …" panel on a tool server's page, grants the tool to the chosen
department at once. It is greyed out until a department is chosen. The notice "Granted to …" shows and the department
joins the list under *Departments*, with "Granted by … on …". The department's assistants can then link the tool on their
*Build* tab, once it is *Active* and *Allowed*. Only a *Platform administrator* sees it.

### Revoke

*Revoke*, on a department's row in the "Access to …" panel on a tool server's page, takes the grant back at once. The
notice "The grant to … has been revoked." shows. Only a *Platform administrator* sees it.

A revoke is refused while assistants or skills of the department use the tool: "Assistants or skills of the department
use the tool. Remove the tool from them first." ([tool_grant_in_use](../reference/error-codes.md#tool_grant_in_use)),
with them named. Remove the tool from those assistants and skills, then revoke.

### Planned changes

*Planned changes*, a section of a tool server's page, lists the definitions a system owner has uploaded for a coming
release. Its lead: "Before a release changes tool definitions, a system owner uploads its tools/list here and one platform
admin approves it. The definition then moves when the server serves it, without turning the tool off." Only platform
administrators and system owners see it; with none, it says "No planned change waits."

Each row shows the tool, "Uploaded by … on …", and "Waiting for a platform admin’s approval" or "Approved on …; moves
when the server serves it", with *Review*. Once the server lists the planned definition, Källa moves the tool to it and the
row goes. A system owner has *Upload planned tools/list* under the list.

### Upload planned tools/list

*Upload planned tools/list*, under *Planned changes* on a tool server's page, opens the dialog *Upload a planned
tools/list*. Only the server's system owners see it.

The dialog's field *tools/list (JSON)* takes the release's golden file. *Upload planned tools/list* in the dialog stores
each listed definition that differs from the approved one as a planned change; the notice "The planned change has been
uploaded. A platform admin approves it next." shows and the rows appear under *Planned changes*. A definition equal to the
approved one is skipped. *Cancel* closes the dialog without storing anything.

### tools/list (JSON)

*tools/list (JSON)*, the field of the *Upload a planned tools/list* dialog on a tool server's page, takes the golden
tools/list of the coming release as JSON. Its hint: "The golden file of the coming release: the result object
{ "tools": [...] } or its array. Only tools already registered, active and approved."

Text that is not JSON gives "This is not JSON. Paste the file’s content as it is." The upload is refused when it names a
tool that is not registered, one that is not active and approved, a definition older than the approved one or one that
already has an approval, or when nothing differs from what is approved or planned
([toolserver_rule](../reference/error-codes.md#toolserver_rule)). A new tool is never a planned change: it comes with
*Discover tools* and needs both approvals.

### Seen by the tool hub

*Seen by the tool hub*, the last section of a tool server's page, lists what Källa saw the server list that differed from
the approved definitions, newest first. Its lead: "What a process saw that differed from the approved definitions, newest
first." Without any it says "Nothing differed." Only a *Platform administrator* sees it.

Each row shows the time, the tool's name or "The server", and the kind: *Definition changed*, *Tool removed*, *New tool*
or *Instructions changed*. A changed or removed tool is turned off; a new tool waits for *Discover tools*; changed
instructions turn nothing off. 20 rows show at first.

### Show more

*Show more*, under *Seen by the tool hub* on a tool server's page, loads the next 20 observations, older ones. It shows
only while there are more to load, and only to a *Platform administrator*.

### Name

*Name*, in the *Edit server* panel of a tool server's page, is the server's name in the admin UI and the page's heading.
It is required ("Enter a name."), at most 200 characters, and no two servers share one
([already_exists](../reference/error-codes.md#already_exists)). Only a *Platform administrator* changes it.

### Token scope

*Token scope*, in the *Edit server* panel of a tool server's page, is the scope Källa asks for when it fetches the token
it sends to the server: "The scope Källa asks for when it fetches the server’s token (client credentials)." It is
optional, at most 500 characters, and given by the platform team. A wrong scope makes *Test connection* and
*Discover tools* fail. Only a *Platform administrator* changes it.

### May receive conversations up to

*May receive conversations up to*, in the *Edit server* panel of a tool server's page, is the highest class of
conversation the server may see in a tool call. Lowering it is refused while published assistants above the new class
use the server's tools ([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)), and
it must fit *Runs at* ([toolserver_rule](../reference/error-codes.md#toolserver_rule)). Only a *Platform administrator*
changes it.

### Returns data up to

*Returns data up to*, in the *Edit server* panel of a tool server's page, is the highest class of what the server's tools
return. Raising it is refused while published assistants below the new class use the tools
([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)). Only a
*Platform administrator* changes it.

### Returns text written by others

*Returns text written by others*, in the *Edit server* panel of a tool server's page, says that the tools may return text
the municipality did not write. The *Server* card shows it as *Text written by others*. Turning it on is refused when it
would give a published assistant all three legs of the rule against data leaving
([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)). Only a
*Platform administrator* changes it.

### Active

*Active*, in the *Edit server* panel of a tool server's page, switches the whole server on or off. It shows once the
server has left *Waiting for approval*. Clearing it shows "Turned off: no assistant can use its tools", and *Save* sets
the server *Turned off*: none of its tools works for any assistant until it is ticked again. It is refused while it would
break published assistants ([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)).

### Cancel

*Cancel*, at the bottom of the *Edit server* panel and of the *Upload a planned tools/list* dialog on a tool server's
page, closes it without saving; the close button at the top does the same. What was typed is not kept.

## What you can do here

The tasks below are done on a tool server's page. Each says who may do it: most steps are a *Platform administrator*'s,
and the second approval and planned changes are a listed system owner's.

### Bring a new tool into use

A platform administrator and a system owner, two different people, take a new tool into use.

1. As a platform administrator, select *Discover tools*. The notice "The tools have been discovered. New tools wait for
   approval." shows and the tool's *State* is *Waiting for approval*.
2. Select *Review* on the tool's row. The definition panel opens.
3. Read the definition and *Check the text before you approve*, tick
   *I have checked that the tool only reads and changes nothing*, and select *Approve as* platform admin. "Your approval
   has been recorded." shows.
4. As a listed system owner, open the same server, select *Review* on the tool, and select *Approve as* system owner.
   "Both approvals are in: the tool now uses this definition." shows and the tool is *Active*.
5. As a platform administrator, select *Access* on the tool's row, tick *Allowed*, and select *Save*.
6. Choose the department in *Grant to department* and select *Grant*, or tick *Every department* and *Save*. The tool
   can now be added on the department's assistants' *Build* tab.

### Approve a changed definition

A tool that shows *Off: definition changed* needs its new definition approved by two people.

1. Ask the system owner whether the change was expected. If it was not, leave the tool off and contact the platform team.
2. As a platform administrator, select *Discover tools*. The new definition waits, and the tool's row has *Review*.
3. Select *Review*. *What changed from the approved definition* shows the removed and added lines.
4. Approve it as on a new tool: the platform administrator with *Approve as* platform admin, a system owner with
   *Approve as* system owner. After the second approval the tool is *Active* again, with its access and departments as
   before.

### Plan a definition change for a release

A system owner uploads the release's tools/list before it is deployed, and one platform administrator approves it.

1. As a system owner, select *Upload planned tools/list* under *Planned changes*. The dialog opens.
2. Paste the release's golden tools/list into *tools/list (JSON)* and select *Upload planned tools/list*. The changed
   tools appear with "Waiting for a platform admin’s approval".
3. As a platform administrator, select *Review* on each row, read *What changed from the approved definition*, tick the
   confirmation and select *Approve as* platform admin. The row says "Approved on …; moves when the server serves it".
4. Deploy the release. Within a minute of the server listing the new definitions, the tools move to them; *Check now*
   moves them at once.

### Withdraw an approval

1. Select *Definition* on the tool's row, or *Review* for a waiting definition.
2. Select *Withdraw* on your approval's row. The dialog "Withdraw the approval?" opens.
3. Select *Withdraw*. "The approval has been withdrawn." shows, with the assistants that lost the tool when there are
   any, and the tool is *Waiting for approval*.

### Revoke a department's grant

1. As a platform administrator, select *Access* on the tool's row.
2. Select *Revoke* on the department's row. "The grant to … has been revoked." shows. If the department's assistants or
   skills use the tool, the revoke is refused with them named: remove the tool from them first.

### Turn a server off

1. As a platform administrator, select *Edit server*.
2. Clear *Active*. The line "Turned off: no assistant can use its tools" shows.
3. Select *Save*. "The tool server has been saved." shows and the header badge reads *Turned off*.

## When something looks wrong

The questions below are the ones people ask about a tool server's page. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why is a tool Off: definition changed?

*Off: definition changed* on a tool server's page means the server listed the tool at a definition nobody approved: its
title, description, schema or annotations differ from the approved one, if only in formatting. Källa turned the tool off
at once, so no model reads an unapproved text, and *Home* shows "The tool … of … changed its definition unexpectedly and
is turned off until two people approve it again" ([tool_drift](../reference/needs-attention.md#tool_drift)).
*Removed by the server* means the server no longer lists the tool. Ask the system owner whether the change was meant;
then a platform administrator runs *Discover tools* and two people approve the new definition. A planned change, uploaded
before the release, avoids this.

### Why is there no Approve button in the definition panel?

The definition panel on a tool server's page offers only the approvals you can give. A platform administrator gives the
platform admin approval, and only to a tool that *Reads only*; a tool that *Changes data* shows that write tools are not
enabled. The system owner approval is for people listed in *System owners*: ask a platform administrator to add your oid.
An approval already given has no button, and a planned change needs only the platform administrator's. *Definition*
opened by someone who is neither shows no approvals at all.

### Why does approving say the two approvals must come from two different people?

"The two approvals must come from two different people. Ask someone else to give the other one."
([same_approver](../reference/error-codes.md#same_approver)), in the definition panel on a tool server's page, means you
already gave the definition's other approval, or you uploaded the planned change you are approving. Someone who is both
a platform administrator and a listed system owner sees both buttons but may give one. Ask another listed system owner or
another platform administrator to give the second approval.

### Why can a tool not be allowed?

*Allowed* in the "Access to …" panel on a tool server's page is refused with "The tool has no approved definition yet. It
needs both approvals first." ([tool_not_approved](../reference/error-codes.md#tool_not_approved)) when the tool has no
definition with both approvals: give the missing approval with *Review* first. It is refused with "Write tools are not
enabled. Only a tool marked read-only and not destructive can be approved or allowed."
([write_tool_refused](../reference/error-codes.md#write_tool_refused)) for a tool that *Changes data*: the server must
mark the tool read-only in its annotations, which is a new definition to approve.

### Why can a grant not be revoked?

*Revoke*, or clearing *Every department*, in the "Access to …" panel on a tool server's page, is refused with "Assistants
or skills of the department use the tool. Remove the tool from them first."
([tool_grant_in_use](../reference/error-codes.md#tool_grant_in_use)) when the department's assistants link the tool, or
its skills' served versions do. The panel names them. Remove the tool on each assistant's *Build* tab and publish, or
serve a skill version without it, then revoke again.

### Why do Test connection and Discover tools fail?

"The connection failed: …" in the *Connection test* card, or "The tool server could not be reached (…). Check its
address and that it is running." ([toolserver_unreachable](../reference/error-codes.md#toolserver_unreachable)) under the
header of a tool server's page, means Källa did not get the server's tool list. The reason is in the brackets: the
server is down, the *Address* is wrong or outside the network for tool servers, the server refused Källa's token because
the *Token scope* is wrong, or the server speaks an older MCP transport that Källa does not use. Check the address and
scope with the platform team, then test again.

### Why was the planned tools/list refused?

An upload in the *Upload a planned tools/list* dialog on a tool server's page is refused when the file names a tool that
is not registered, a tool that is not *Active* with an approved definition, a definition older than the approved one or
one that already has an approval, or when every listed definition is already approved or planned
([toolserver_rule](../reference/error-codes.md#toolserver_rule)). The dialog shows only "The request was refused. Check
what you have filled in." Remove new tools from the file, since they come with *Discover tools*, and wait until a
changed tool is approved before planning its next change.

### Why do I not see a tool, or the server?

A tool server's page shows someone who is neither a platform administrator nor a listed system owner only the tools
granted to one of their departments, by a grant or for every department; the others are left out, and so are waiting
definitions. When no tool of the server is granted to you, the page says "It no longer exists, or you do not have access
to it. Reload the page." Ask the platform team for a grant, or, if you own the system behind the tools, to be listed in
*System owners*.

## Related

- [Tool servers](tool-servers.md): the list of servers and the fields of *Register server* and *Edit server*.
- [Assistant, Build tab](assistant-build.md): linking a tool to an assistant, and the limits of the agent loop.
- [Needs attention: tool_approvals](../reference/needs-attention.md#tool_approvals) and
  [tool_drift](../reference/needs-attention.md#tool_drift).
- [Cross-rules: V5](../reference/v-rules.md#v5-tool-server-clearance),
  [V6](../reference/v-rules.md#v6-every-reachable-tool-servers-result-level--assistant-level),
  [V12](../reference/v-rules.md#v12-skills-and-direct-tools-per-assistant),
  [V13](../reference/v-rules.md#v13-lethal-trifecta-false--a-hard-refusal-no-acceptance-in-p2),
  [V19](../reference/v-rules.md#v19-skill-tool-grants) and
  [V22](../reference/v-rules.md#v22-tool-server-registration).
- [Roles and policies](../reference/roles-and-policies.md).
- [Error codes and messages](../reference/error-codes.md).
