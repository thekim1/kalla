---
title: Health
kind: page
route: platform-health
policy: admin
topics: [platform-health, operations]
also: [health, status, platform status, heartbeat, silent, version, versions, version mismatch, which version runs, is it working, worker, parser, renderer, ClamAV, database, Postgres, AI gateway, hälsa, status, driftstatus, version, versioner, fungerar plattformen, tyst, hjärtslag, versionskonflikt, databas, arbetare]
since: 0.15.0
generated: false
---

# Health

The *Health* page, under *Administration* in the side menu, lists every deployed part of the platform with its state,
the version it runs and when it was last seen, so a platform administrator can tell at a glance whether the platform
works and whether an update reached every part.

## What it is for

The *Health* page answers two questions about the platform as it runs: is every part working, and does every part run
the version it should. Each service of the platform writes a short report about itself every 30 seconds: who it is,
which version it runs, when it started and what its own checks say. The page reads those reports from the database and
judges them; nothing on the page reaches across the platform's internal networks to ask a part directly.

The rows are the chat and search service (`kalla-api`, one row per slot, so a second slot during an update has a row of
its own), the admin service (`kalla-admin`), each worker, the document parser, the page renderer and the virus scanner
(ClamAV) as the workers report them, the platform's own tool servers (`kalla-mcp-kommun` and `kalla-mcp-evenemang`) when
they are registered, the database, and the AI gateway. Open WebUI and the reverse proxy in front of the platform are not
on the page, and a line under the table says so: "Open WebUI and the proxy are not on this page. The host’s monitoring
watches them."

The page reads the reports again every 30 seconds while it is open. When a part is unhealthy, or has gone silent
without a newer instance taking its place, *Home* shows an item under *Needs attention* that links here. The page
changes nothing: it only shows.

## Who sees it

Only the *Platform administrator* role opens the *Health* page and sees *Health* under *Administration* in the side
menu. Each row of the table is one role and what it gets.

| Role | On the Health page |
|---|---|
| *Platform administrator* | Sees every part, its checks and its instances, and the item on *Home* when a part needs attention. |
| *Department administrator* | No menu entry; the page's address shows *No access*. |
| *Editor* | No menu entry; the page's address shows *No access*. |
| *Processing editor* | No menu entry; the page's address shows *No access*. |
| *Reviewer* | No menu entry; the page's address shows *No access*. |
| *Skill editor* | No menu entry; the page's address shows *No access*. |
| *Read access* | No menu entry; the page's address shows *No access*. |

*No access* says "Your role does not give access to this page. Contact the platform team if you need it." and offers
*Go to the overview*. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Health* page shows, from the top: its title and lead, *Refresh*, two summary tiles, the table of parts, and the
line about Open WebUI and the proxy. The first tile, *State*, reads *All working* or how many parts need attention,
names them, and says when the page last checked. The second, *Version*, shows the version the chat and search service
runs and the database schema, and says *Version mismatch* when one service runs two versions. Each part has a section
below.

### Refresh

*Refresh*, at the top right of the *Health* page, reads the reports again at once instead of waiting for the next read,
which comes by itself every 30 seconds. It changes nothing on the platform. While it reads, the button shows that it is
busy; the table keeps the last answer until the new one arrives.

### Part

The *Part* column of the *Health* page names the part: a service's slot such as `kalla-api-b`, a worker's name, the
dependency (`parser`, `renderer`, `clamav`), a tool server such as `kalla-mcp-kommun`, *Database* or *AI gateway*. A
line under the name says more where there is more to say: the service a slot belongs to, how many running workers report
a dependency, the database's Postgres version and any migrations not applied, or whether the last read of the gateway
failed. For the tool server, *Open the tool server* goes to its page.

### State

The *State* column of the *Health* page shows one of four states. *Healthy* means every check of the part passes.
*Degraded* means it works with a problem, such as a parser still warming up, migrations not applied, or a tool server
not checked yet since the admin service started. *Unhealthy* means a check fails. *Silent* means the part has sent no
report for 2 minutes. Under the state, the checks that are not healthy are listed by name, state and their own short
text. A part that started less than a minute ago shows *Starting* on its instance, and a failing check
then counts as *Degraded*, because its first report often comes before it has finished starting. A silent part whose
service started a newer instance around the time it stopped (up to 10 minutes before its last report, as during an
update) shows *Replaced by a newer instance*: it stays on the page, in grey, until the nightly clean-up removes it 24
hours later. An instance that was already running long before is no replacement, so a second copy of the service that
keeps running does not hide one that stopped. Only an unhealthy part, and a silent one that nothing replaced, are coloured
red and raise the item on *Home*; the AI gateway's failures come as the organisation sync's own item instead.

### Version mismatch

*Version mismatch* appears beside the state of every part of a service whose running instances report different
versions, for example the two slots of the chat and search service during an update. The *Version* column then lists
the versions. A mismatch is expected for the minutes of a rolling update, and should end when the update is finished;
a mismatch that stays means one slot or worker did not get the new version. Instances that are silent do not count, so
an old instance that has stopped leaves no mismatch behind.

### Version

The *Version* column of the *Health* page shows the version a part runs: the build of a service, the last database
migration applied (the database schema), and the AI gateway's own version. *Not reported* means the part sends no
version, as the parser, the renderer and the virus scanner do not.

### Instances

The *Instances* column of the *Health* page counts the running processes of a service, and how many are gone, such as
"1 running, 1 gone" after a restart. Gone instances stay listed until the nightly clean-up, 24 hours after their last
report. Under the count, *Instances* opens the list of the processes, each with its short id, slot, version, start, last
heartbeat, state and checks. The column shows a dash for parts that are not services of the platform.

### Last seen

The *Last seen* column of the *Health* page says how long ago the part last reported, by the database's clock, such as
"2 min ago". For the AI gateway it is the admin service's last successful read of the gateway, for the database the
moment of the check, and for the tool server the last check that reached it.

### Open the tool server

*Open the tool server*, under `kalla-mcp-kommun` or `kalla-mcp-evenemang` on the *Health* page, opens the tool server's
own page, where *Test connection* checks it at once. The *Health* page shows the result of that test, or of the regular
check every 15 minutes, as the tool server's state. The state says whether the server answers, not how old its data is:
the holiday calendar's server goes on answering from its last copy when it can't read the calendar's page, and its
answers then say when the calendar was fetched. A server that is not registered has no row.

## What you can do here

The tasks below are done on the *Health* page and need the *Platform administrator* role.

### Check that an update reached every part

1. Open *Health* under *Administration* in the side menu. The table lists every part.
2. Read the *Version* tile and column. Every service shows the new version.
3. If *Version mismatch* shows, wait a few minutes and select *Refresh*. The flag goes once the old instances stop.
4. If the flag stays, open the part's *Instances* to see which process still runs the old version, and restart it on
   the host.

### Find out why Home says a part needs attention

1. Select *Show* on the item under *Needs attention* on *Home*. The *Health* page opens.
2. Find the red row. The checks under its state say what fails.
3. For a *Silent* part, check on the host whether the service runs.

## When something looks wrong

The questions below are the ones people ask about the *Health* page.

### Why is a part silent?

A part is *Silent* on the *Health* page when it has sent no report for 2 minutes: its service stopped, cannot reach the
database, or hangs. Check the service on the host, for example with the deployment's status command or its logs. A
silent part marked *Replaced by a newer instance* is not a problem: a restart or an update started a new process, and the
old row stays until the nightly clean-up. If every part is silent at once, the services may be running but unable to
write to the database.

### Why is the tool server degraded right after a restart?

The platform's tool server is *Degraded* on the *Health* page until the admin service has checked it once since it
started; the regular check spreads its first round over 15 minutes. Select *Open the tool server* and *Test connection*
there to check it at once; the *Health* page then shows the result.

### Why are Open WebUI and the proxy missing?

Open WebUI and the reverse proxy do not report to the platform's database, so the *Health* page cannot show them. The
host's monitoring watches them, as it watches the readiness address that every service of the platform also offers.

## Related

- [Home](overview.md): the *Needs attention* item that links here.
- [Tool server](tool-server.md): *Test connection* and the tool server's state.
- [Models, Models tab](platform-models-list.md): the AI gateway card with the gateway's version and features.
- [Needs attention](../reference/needs-attention.md): every kind of item on *Home*.
- [Roles and policies](../reference/roles-and-policies.md).
