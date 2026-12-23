---
title: Tool servers
kind: page
route: tool-servers
policy: edit-skills
topics: [tool-servers, tools]
also: [tool server, tool servers, MCP server, register a tool server, tool, tools, hosted MCP server, system owner, verktyg, verktygsserver, verktygsservrar, MCP-server, registrera verktygsserver, lägga till verktygsserver, systemägare, saknar knappen registrera, servern syns inte, adressen bryter mot en regel, servern får inte köras där, väntar på godkännande]
since: 0.13.0
generated: false
---

# Tool servers

The *Tool servers* page lists the MCP servers whose tools assistants and skills can call, and has *Register server*,
which a platform administrator uses to add one. A row opens the server's own page, where its tools are discovered,
approved and granted.

## What it is for

A tool server is an MCP server, run for the municipality, that offers tools such as a fee calculator. An assistant
calls a tool to fetch an answer that no document holds. The page's lead says what a tool needs before anyone can use
it: "MCP servers whose tools assistants and skills can use. A tool works only after two people have approved its
definition and it is granted to a department."

The *Tool servers* page is where a server is registered and found again. Registering only records the server: its
address, its information classes, where it runs and who owns it. Its tools arrive with *Discover tools* on the server's
own page, and each one waits there for two approvals, one by a platform administrator and one by a system owner of the
server, before a platform administrator allows it and grants it to departments.

The list holds at most 200 servers, sorted by name, and has no search field. A platform administrator sees every
server. Anyone else sees the servers with a tool granted to one of their departments, and the servers that list them as
a system owner; for them the lead reads "The tool servers with tools granted to your departments. Ask the platform team
for a server or a grant." With nothing to show, the page says "No tool server you can see yet."

Departments ask the platform team for a new server or a grant through its usual intake; the admin UI has no request
form.

## Who sees it

The *Tool servers* page opens for the *Platform administrator*, *Department administrator* and *Skill editor* roles.
Each row of the table is one role and what it can do on the page.

| Role | On the Tool servers page |
|---|---|
| *Platform administrator* | Sees every server and registers new ones with *Register server*. |
| *Department administrator* | Sees the servers with a tool granted to their departments, and those that list them as a system owner. |
| *Skill editor* | Sees the servers with a tool granted to their departments, and those that list them as a system owner. |
| *Editor*, *Reviewer*, *Processing editor*, *Read access* | The page says *No access*. |

A system owner of a server may hold any role. A system owner whose role does not open the list reaches the server's
page from the *Needs attention* item on *Home*, which links to it, or from a link someone shares; the server's page opens
for every role. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Tool servers* page shows the lead sentence, *Register server* for a platform administrator, and the table of
servers with the columns *Name*, *State*, *Information class*, *Tools* and *Last discovered*. *Register server* opens a
side panel with the fields *Name*, *Prefix for models*, *Address*, *Token scope*, *May receive conversations up to*,
*Returns data up to*, *Runs at*, *Returns text written by others*, *Owner department* and *System owners*. *Edit server*
on the server's page opens the same panel with one more field, *Active*. Each part has a section below.

### Register server

*Register server*, at the top right of the *Tool servers* page, opens the side panel *Register server*. Only a
*Platform administrator* sees it; the admin API refuses a registration by anyone else.

The panel asks for the server's name, its *Prefix for models*, its *Address* and *Token scope*, its two information
classes, where it runs, whether it returns text written by others, its *Owner department* and its *System owners*.
*Register server* at the bottom of the panel saves it: the notice "The tool server … has been registered. Discover its
tools next." shows and the server's page opens. A new server is *Waiting for approval* and has no tools yet.

Registering does not contact the server. Use *Test connection* and *Discover tools* on the server's page next: discovery
lists the server's tools and registers each one, waiting for its two approvals.

### Name

*Name*, the first column of the *Tool servers* page, shows each server's name, under it its *Prefix for models* in a
fixed-width font, and under that its owner department. Select a row to open the server's page.

In the *Register server* panel, *Name* is the name people see in the admin UI. It is required: an empty name gives
"Enter a name." under the field. It can be at most 200 characters, and no two servers may have the same name: a name
already in use gives "Something with the same name or key already exists. Choose another one."
([already_exists](../reference/error-codes.md#already_exists)) under *Prefix for models*, where the admin API reports it.

### State

*State*, a column of the *Tool servers* page, shows each server's state. *Waiting for approval* is a new server: it stays
so until the first of its tools has both approvals, and then becomes *Active* by itself. *Active* is a server whose
approved, allowed and granted tools assistants can use. *Turned off* is a server a platform administrator has switched
off with *Active* in *Edit server*: no assistant can use any of its tools, whatever their own state.

Only an *Active* server is checked for changed definitions every 15 minutes. The state of each tool is on the server's
page, in its *Tools* table.

### Information class

*Information class*, a column of the *Tool servers* page, shows the server's two classes in one line, such as "Receives
up to Internal, returns up to Public", and under it where the server runs: *Own servers*, *EU* or *Outside the EU*.

The first class is *May receive conversations up to*: the most protected conversations whose questions the server may
see. The second is *Returns data up to*: the class of what its tools return. An assistant can use the server's tools
only when its own class is at most the first and at least the second (cross-rules
[V5](../reference/v-rules.md#v5-tool-server-clearance) and
[V6](../reference/v-rules.md#v6-every-reachable-tool-servers-result-level--assistant-level)). A skill that links a tool
must have at least the second class, too.

### Tools

*Tools*, a column of the *Tool servers* page, counts the server's tools that you can see, such as "2 tools". When some
are not active, it adds how many: "2 tools, 2 not active". A tool is not active while it waits for approval, and after
its definition changed on the server or the server stopped listing it.

A platform administrator and the server's system owners count every tool of the server. Anyone else counts only the
tools granted to one of their departments, by a grant or because the tool is for every department. A new server shows
"0 tools" until a platform administrator runs *Discover tools* on its page.

### Last discovered

*Last discovered*, the last column of the *Tool servers* page, shows the date a platform administrator last ran
*Discover tools* on the server, or *Never* for a server whose tools have not been discovered yet. The server's page shows
the same date with the time.

Discovery is the step that registers new tools and new definitions. The automatic checks for changed definitions, every
15 minutes, and *Check now* compare what the server lists with the approved definitions, but they register nothing and
do not change the date.

### Prefix for models

*Prefix for models*, in the *Register server* panel, is the server's short name, which language models read: they see
each tool as the prefix and the tool's name joined, and the admin UI shows a tool as `kommun/calculate_fee`. The hint
says: "Lowercase letters, digits and hyphens. Models see each tool as prefix_tool, so keep it short."

It is required: an empty field gives "Enter a prefix." It must be 1 to 20 lower case letters and digits, in words joined
by single hyphens; another form gives the message of [invalid_value](../reference/error-codes.md#invalid_value). Every
server has its own: one in use gives "Something with the same name or key already exists. Choose another one."
([already_exists](../reference/error-codes.md#already_exists)). A platform administrator can change it later with
*Edit server*.

### Address

*Address*, in the *Register server* panel, is the server's MCP address, such as `https://mcp-kommun.example/mcp`. The
hint says: "The server’s MCP address: https, in the network for tool servers." It is required; an empty field gives
"Enter the address."

The address must be an absolute https address without a user name or password, and its host must resolve into the
network for tool servers that the platform is set up with. Otherwise saving gives "The tool server breaks a platform
rule: …" with the reason, such as "the host must resolve into the mcp network (Tools:HostedNetworks)" or "the host does
not resolve" ([toolserver_rule](../reference/error-codes.md#toolserver_rule), cross-rule
[V22](../reference/v-rules.md#v22-tool-server-registration)). The address is checked again on every connection. It can be
at most 500 characters. Only platform administrators and the server's system owners see it on the server's page.

### Token scope

*Token scope*, in the *Register server* panel, is the scope Källa asks for when it fetches a token for the server. The
hint says: "The scope Källa asks for when it fetches the server’s token (client credentials)." Källa calls every tool
server as one service identity, never as the person who asked, and the token it sends is for this scope only.

The field is optional and can be at most 500 characters; the platform team gives the value when it sets the server up,
such as `kalla-mcp-kommun` or `kalla-mcp-evenemang`. A wrong scope shows on the server's page: *Test connection* and
*Discover tools* fail with the reason. Only platform administrators and system owners read the scope.

### May receive conversations up to

*May receive conversations up to*, in the *Register server* panel, is the highest information class of the conversations
whose questions the server may see in a tool call: *Public*, *Internal* or *Sensitive*. It is *Internal* at first.

An assistant whose class is above it cannot use the server's tools, and publishing such an assistant is refused
([tool_clearance](../reference/error-codes.md#tool_clearance)). The class also limits where the server may run: a server
that may receive *Sensitive* conversations must run on *Own servers*, one for *Internal* on *Own servers* or in the *EU*,
and one *Outside the EU* may receive only *Public* ones. Another combination gives "The tool server breaks a platform
rule: a server that may receive … conversations cannot run at residency …"
([toolserver_rule](../reference/error-codes.md#toolserver_rule)) under *Runs at*.

### Returns data up to

*Returns data up to*, in the *Register server* panel, is the highest information class of what the server's tools
return: *Public*, *Internal* or *Sensitive*. The hint says: "The highest information class of what its tools return. An
assistant below it cannot use the tools." It is *Internal* at first.

An assistant whose class is below it cannot use the tools, and publishing one that links them is refused
([tool_result_level](../reference/error-codes.md#tool_result_level)). A skill that links one of the tools must have at
least this class, too ([skill_below_link](../reference/error-codes.md#skill_below_link)). Set it to the class of the most
protected data any of the server's tools returns: a fee calculator that returns published tariffs returns *Public* data.

### Runs at

*Runs at*, in the *Register server* panel, says where the server and anything it forwards to runs: *Own servers*, *EU* or
*Outside the EU*. It is *Own servers* at first, and the list shows it under the server's classes.

The choice must fit *May receive conversations up to*: *Sensitive* needs *Own servers*, *Internal* needs *Own servers*
or *EU*, and *Outside the EU* is only for a server that receives *Public* conversations. A combination outside that is
refused with "The tool server breaks a platform rule: …" under the field
([toolserver_rule](../reference/error-codes.md#toolserver_rule)), and the server is not saved.

### Returns text written by others

*Returns text written by others*, in the *Register server* panel, says that the server's tools may return text the
municipality did not write: from citizens, the web or other systems. The hint says: "Text from citizens, the web or
other systems that a model could read as instructions. Turn off only for the municipality’s own data." It is on at
first.

Such text is one of the three legs of the rule against data leaving through an assistant: an assistant that combines
non-public data, text from others and a way to send data out cannot be published
([lethal_trifecta](../reference/error-codes.md#lethal_trifecta), cross-rule
[V13](../reference/v-rules.md#v13-lethal-trifecta-false--a-hard-refusal-no-acceptance-in-p2)). Turn it off only for a
server that returns the municipality's own data, such as its tariffs. The server's page shows it as
*Text written by others*.

### Owner department

*Owner department*, in the *Register server* panel, is the department that owns the server. It is required: the list
shows *Choose a department* at first, and saving without a choice gives "Choose a department" under the field. The list
holds the active departments.

The owner department is shown under the server's name in the list and on the server's page, and the audit log files the
server's changes under it. It does not grant any tool: a tool reaches a department's assistants only through a grant on
the server's page, the owner department included. A platform administrator can change it later with *Edit server*.

### System owners

*System owners*, in the *Register server* panel, lists the people who own the system behind the tools, by the object id
(oid) of their sign-in, one per line, at most 20. The hint says: "The object ids (oid) of the people who own the system
behind the tools, one per line. They give the second approval."

A system owner gives the approval for correctness: that a tool does what its description says and returns data of the
stated class. A system owner may hold any role. On the server's page they see every tool, the badge
*You are a system owner*, *Check now* and the planned changes, and they can upload a planned tools/list. The page shows
the owners by their ids, not their names. The field is optional, but a tool cannot get both approvals until at least one
owner is listed.

### Active

*Active*, in the *Edit server* panel on a server's page, switches the server on or off. It is not in *Register server*,
and it is not shown while the server is *Waiting for approval*: a new server becomes *Active* by itself when its first
tool has both approvals.

Clearing it shows "Turned off: no assistant can use its tools" under the field; *Save* then sets the server's *State* to
*Turned off*, and every tool of the server stops working for every assistant at once. Ticking it again makes the server
*Active*. When turning it off would break published assistants, the save is refused with "Assistants that use the tool
would break with this change. See the list."
([tool_change_breaks_assistants](../reference/error-codes.md#tool_change_breaks_assistants)) and the assistants named.

### Cancel

*Cancel*, at the bottom of the *Register server* and *Edit server* panels, closes the panel without saving; the close
button at the top does the same. What was typed is not kept: *Register server* opens empty the next time, and
*Edit server* shows the server's saved values.

## What you can do here

Registering a server needs the *Platform administrator* role. Opening a server needs any role that sees it in the list,
or a link to it.

### Register a tool server

1. Select *Register server* at the top of the *Tool servers* page. The panel *Register server* opens.
2. Type the *Name* and a short *Prefix for models*.
3. Type the server's *Address* and the *Token scope* the platform team gave.
4. Choose *May receive conversations up to*, *Returns data up to* and *Runs at*.
5. If the server returns only the municipality's own data, clear *Returns text written by others*.
6. Choose the *Owner department*, and type each system owner's oid on its own line under *System owners*.
7. Select *Register server* at the bottom of the panel. The notice "The tool server … has been registered. Discover its
   tools next." shows and the server's page opens, *Waiting for approval*.
8. On the server's page, select *Test connection*, then *Discover tools*.

### Open a tool server

1. Find the server on the *Tool servers* page by its name, its prefix or its owner department.
2. Select its row. The server's page opens with its details and its *Tools* table.

## When something looks wrong

The questions below are the ones people ask about the *Tool servers* page. Each error message also has its own section
in [Error codes and messages](../reference/error-codes.md).

### Why is there no Register server button?

*Register server* on the *Tool servers* page is shown only to the *Platform administrator* role. A
*Department administrator* or *Skill editor* sees the list but cannot add a server, and the admin API refuses one from
them. A department that needs a new tool server, or a tool on an existing one, asks the platform team through its usual
intake; the admin UI has no request form. The platform team registers the server and lists the department's system
owners on it.

### Why is a tool server missing from the list?

The *Tool servers* page shows a department administrator or skill editor only the servers with a tool granted to one of
their departments, by a grant or because the tool is for every department, and the servers that list them as a system
owner. A server whose tools are not granted to your department is not in your list, even when it is *Active*: ask the
platform team for a grant. A platform administrator sees every server. An *Editor*, *Reviewer* or *Read access* user gets
*No access* on the list; a system owner among them opens their server from the *Needs attention* item on *Home*.

### Why does registering say the address breaks a platform rule?

"The tool server breaks a platform rule: …" under *Address*, in the *Register server* panel, means the address is not
one Källa may call ([toolserver_rule](../reference/error-codes.md#toolserver_rule)). The reason follows the colon. "the
URL must be absolute https without user information" asks for a full `https://` address without a user name. "the host
must resolve into the mcp network" means the host is outside the network for tool servers, and "the host does not
resolve" means the name is unknown. Check the address with the platform team, which runs the servers in that network.

### Why does registering say a server may not run there?

"The tool server breaks a platform rule: a server that may receive … conversations cannot run at residency …" under
*Runs at*, in the *Register server* panel, means the classes and the place do not fit
([toolserver_rule](../reference/error-codes.md#toolserver_rule)). A server that may receive *Sensitive* conversations
must run on *Own servers*; one for *Internal* on *Own servers* or in the *EU*; one *Outside the EU* may receive only
*Public* conversations. Lower *May receive conversations up to*, or choose a place that fits, and register again.

### Why does a server stay Waiting for approval?

A new server on the *Tool servers* page is *Waiting for approval* until the first of its tools has both approvals, by a
platform administrator and a system owner, two different people. Until then no tool of it can be used. Open the server:
if its *Tools* table is empty, a platform administrator runs *Discover tools*; if the tools show *Waiting for approval*,
each needs its two approvals with *Review*. Check that *System owners* lists at least one person, since only a listed
owner can give the second approval.

## Related

- [Tool server](tool-server.md): a server's tools, approvals, access and planned changes.
- [Assistant, Build tab](assistant-build.md): linking a tool to an assistant, and the limits of the agent loop.
- [Skills](skills.md): skills, whose served version can carry tools.
- [Needs attention: tool_approvals](../reference/needs-attention.md#tool_approvals) and
  [tool_drift](../reference/needs-attention.md#tool_drift).
- [Cross-rules: V5](../reference/v-rules.md#v5-tool-server-clearance),
  [V6](../reference/v-rules.md#v6-every-reachable-tool-servers-result-level--assistant-level),
  [V13](../reference/v-rules.md#v13-lethal-trifecta-false--a-hard-refusal-no-acceptance-in-p2) and
  [V22](../reference/v-rules.md#v22-tool-server-registration).
- [Roles and policies](../reference/roles-and-policies.md).
- [Error codes and messages](../reference/error-codes.md).
