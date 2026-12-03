---
title: Skills, Versions tab
kind: page
route: skill?tab=versions
policy: read-skills
topics: [skill]
also: [skill versions, serve skill, roll back skill, retire version, served version, test report, färdighet, versioner, servera, servera version, rulla tillbaka, återställ färdighet, pensionera version, dra tillbaka version, testrapport]
since: 0.13.0
generated: false
---

# Skills, Versions tab

The *Versions* tab of a skill's page lists the skill's published versions and decides which one the assistants use,
with *Serve*, *Roll back* and *Retire*.

## What it is for

The *Versions* tab is where a published skill version reaches the assistants. Every assistant that links the skill uses
its served version, the one marked *Served*; there is never more than one, and an assistant cannot keep an older one.
Publishing on the *Draft* tab only adds a version to the list. *Serve* makes a newer version the served one, and
*Roll back* goes back to an older one, for when a new version made the answers worse. Both reach every linking assistant
from its next question.

*Retire* takes a version out of use for good: a retired version can never be served again, but it stays in the list,
and its number is never used again. The tab also holds the place of the test report, which is to show how each version
did on its test questions.

The *Versions* tab is the tab a skill's page opens on for anyone who has no *Draft* tab: a skill shared with their
department, and a platform skill for anyone but a platform administrator.

## Who sees it

Every role that opens a skill's page sees its *Versions* tab; serving, rolling back and retiring are for the roles that
may edit the skill. Each row of the table is one role and what it can do on the *Versions* tab.

| Role | On the Versions tab |
|---|---|
| *Platform administrator* | Serves, rolls back and retires the versions of every skill, platform skills included. |
| *Department administrator* | Serves, rolls back and retires the versions of the skills of their own departments. |
| *Skill editor* | Serves, rolls back and retires the versions of the skills of their own departments. |
| *Reviewer* | Reads the versions. |
| *Read access* | Reads the versions. |
| *Editor* | Reads the versions. |

A *Department administrator* or *Skill editor* only reads the versions of a *Platform skill* and of a skill marked
*Shared with us*: the row buttons are missing there. A role that reads only sees the same table without the buttons.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Versions* tab starts with the line "Every assistant that links the skill uses its served version. Serve a newer
version, or roll back to an older one.", then a table of the versions, highest number first, with the columns and
buttons below, and the *Test report* after it. A skill that has never been published shows
*No version yet. Publish the draft to make one.* in the table. The draft is not in the table; it is on the *Draft* tab.

### Version

The *Version* column of a skill's *Versions* tab shows each version's number, `MAJOR.MINOR.PATCH` such as `1.1.0`, given
when the draft was published. The table is sorted by it, the highest first, and the numbers only grow: a new version
must be greater than every one in the list, retired versions included, so a number always means the same text. The
version's text itself is not shown on the tab; the *Draft* tab shows the latest version while there is no draft.

### State

The *State* column of a skill's *Versions* tab shows what each version is now. *Served*, in green, is the version every
linking assistant uses; there is at most one. *Published* is a version that can be served: one just published that
nobody has served yet, or one that was served before and has been replaced. *Retired* is a version that can never be
served again. A skill with no *Served* row is *Not served*, and its assistants get nothing from it.

### Served

*Served*, in the *State* column of a skill's *Versions* tab, marks the version every assistant that links the skill uses
now. The header shows the same version as *Served: version* with its number. A served version has no buttons on its row:
it cannot be retired or served again. To stop using it, serve or roll back to another version;
to stop the skill reaching an assistant altogether, remove the skill from the assistant on its *Build* tab.

### Published by

The *Published by* column of a skill's *Versions* tab shows who published each version. The page shows the publisher's
sign-in id, a long code of letters, digits and hyphens, rather than a name. The person behind the id, and who served,
rolled back or retired each version, are found in the audit log, which records every skill change with the person who
made it.

### When

The *When* column of a skill's *Versions* tab shows when each version was published, as a date and time in Swedish time,
such as "3 Dec 2026, 09:07". The time is the publish, not the serve: a version can be published one day and served
later, and serving or rolling back does not change the column. The audit log has the time of each serve, roll back and
retire.

### Actions

The *Actions* column of a skill's *Versions* tab holds the buttons of each row, for the roles that may edit the skill. A
*Published* row with a higher number than the served version has *Serve*; a *Published* row with a lower number has
*Roll back*; with no version served yet, every *Published* row has *Serve*. Each of those rows also has a ⋯ menu,
"Actions for version" and its number, with *Retire*. The *Served* row and the *Retired* rows have no buttons.

### Serve

*Serve*, on a row of a skill's *Versions* tab, makes a newer published version the one every linking assistant uses. It
asks once, "Serve version 1.1.0?": "Every assistant that links the skill uses version 1.1.0 from its next question. Each
is checked first." Selecting *Serve* in the dialog checks every assistant whose published version links the skill
against the new version: the assistant's class against the skill's, and, when the version links tools, their grants and
the model. When one would break, the serve is refused in the dialog with "Assistants that use the skill would break with
this version. See the list." and a line per assistant with its problems
([serve_breaks_assistants](../reference/error-codes.md#serve_breaks_assistants)). Otherwise the notice "Version 1.1.0 is
served." shows, and the skill's class in the header becomes the version's. A serve does not wait for a test report.

### Roll back

*Roll back*, on a row of a skill's *Versions* tab, serves an older published version again, for when a newer one made the
answers worse. It asks once, "Roll back to version 1.0.0?": "Every assistant that links the skill uses version 1.0.0
again from its next question. Each is checked first." A roll back is checked like a serve and refused the same way when
an assistant would break ([serve_breaks_assistants](../reference/error-codes.md#serve_breaks_assistants)). After it the
notice "Version 1.0.0 is served." shows; the newer version stays *Published* with *Serve* on its row, so it can be served
again later or retired. A roll back makes no new version, and a draft on the *Draft* tab is kept.

### Retire

*Retire*, in the ⋯ menu of a *Published* row of a skill's *Versions* tab, takes a version out of use for good. It asks
once, "Retire version 1.1.0?": "A retired version can never be served again.", with a red *Retire*. After it the notice
"Version 1.1.0 has been retired." shows and the row's *State* is *Retired*. Retiring is rare: a version that is not served
reaches no assistant anyway, so retire one only to make sure nobody serves it again, such as a version with a wrong fact.
The served version cannot be retired ([skill_version_served](../reference/error-codes.md#skill_version_served)), and a
retired version cannot be served or rolled back to
([skill_version_not_servable](../reference/error-codes.md#skill_version_not_servable)).

### Test report

*Test report*, under the table of a skill's *Versions* tab, is the place for the report of how a published version did on
its test questions, compared with the served version. The report is not built yet: the section says "The test report of
a published version arrives with the skill gate. Until then, read the test questions before you serve." Until then the
test questions on the *Draft* tab are the check; read them, and try the skill in an assistant's test panel, before a
serve.

## What you can do here

The tasks below are done on a skill's *Versions* tab and need the *Platform administrator*, *Department administrator* or
*Skill editor* role for a skill of their own department, and the *Platform administrator* role for a platform skill.

### Serve a new version

Serving on the *Versions* tab gives a published version to every assistant that links the skill.

1. Find the version's row; its *State* is *Published*.
2. Select *Serve* on the row. The dialog "Serve version …?" opens with the version's number.
3. Select *Serve* in the dialog.
4. The notice "Version … is served." shows, the row's *State* is *Served*, and the header shows *Served: version* with
   the number. If an assistant would break, the dialog lists it instead: fix the assistant, or the skill, and serve again.

### Roll back to an older version

Rolling back on the *Versions* tab serves an earlier version again.

1. Find the older version's row; its *State* is *Published* and it has *Roll back*.
2. Select *Roll back* on the row. The dialog "Roll back to version …?" opens.
3. Select *Roll back* in the dialog.
4. The notice "Version … is served." shows, and that row's *State* is *Served*. The newer version's row now has *Serve*.

### Retire a version

Retiring on the *Versions* tab makes sure a version is never served again.

1. If the version is served, serve or roll back to another version first.
2. Select the ⋯ button at the end of the version's row, then *Retire*. The dialog "Retire version …?" opens.
3. Select *Retire* in the dialog.
4. The notice "Version … has been retired." shows, and the row's *State* is *Retired*.

## When something looks wrong

The questions below are the ones people ask about a skill's *Versions* tab. Each error message also has its own section
in [Error codes and messages](../reference/error-codes.md).

### Why is there no Serve or Roll back on a version?

*Serve* and *Roll back* are offered only on *Published* rows: the *Served* row is in use already, and a *Retired* row can
never be served. Which of the two a row shows depends on its number: higher than the served version is *Serve*, lower is
*Roll back*. The buttons are also hidden from the *Reviewer*, *Read access* and *Editor* roles, and from everyone but a
*Platform administrator* on a *Platform skill* and on a skill marked *Shared with us*, which the owning department serves.
A newly published version needs no test report before it can be served.

### Why was a serve or roll back refused?

A serve or roll back on the *Versions* tab is refused with "Assistants that use the skill would break with this version.
See the list." when an assistant whose published version links the skill would break a rule with the version
([serve_breaks_assistants](../reference/error-codes.md#serve_breaks_assistants)). Each line names an assistant and its
problems. The most common is a version with a higher information class than the assistant
([assistant_below_skill](../reference/error-codes.md#assistant_below_skill)): raise the assistant's class, publish a
version of the skill with a lower class, or remove the skill from the assistant on its *Build* tab, then serve again.

### Why can a version not be retired?

A version cannot be retired while it is served: its row has no ⋯ menu, and the admin API answers "Version … is served.
Serve another version before retiring it." ([skill_version_served](../reference/error-codes.md#skill_version_served)).
Serve or roll back to another version first, then retire it. A version that is already *Retired* has no menu either,
because retiring cannot be undone. When no other version exists, there is nothing to switch to: publish a new version on
the *Draft* tab, serve it, then retire the old one.

## Related

- [Skills, Draft tab](skill-draft.md): edit, validate and publish the draft.
- [Skills, Sharing tab](skill-sharing.md): the departments whose assistants may link the skill.
- [Skills](skills.md): the list of skills.
- [Assistant, Build tab](assistant-build.md): the skills an assistant links.
- [Cross-rules: V18, versions and serving](../reference/v-rules.md#v18-skill-versions-and-serving) and
  [V4, levels](../reference/v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level).
- [Error codes and messages](../reference/error-codes.md).
