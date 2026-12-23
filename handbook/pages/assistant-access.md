---
title: Assistant, Access tab
kind: page
route: assistant?tab=access
policy: read
topics: [assistants, access, apps]
also: [audience, who can use the assistant, apps, clients, retention, model name, check access, åtkomst, behörighet, vem kan använda, appar, klienter, lagring, lagringstid, modellnamn, kontrollera åtkomst, syns inte i appen, assistenten syns inte, appen nekas, kan inte ändra appar, kan inte ändra lagring]
since: 0.13.0
generated: false
---

# Assistant, Access tab

The *Access* tab of an assistant's page says who can use the assistant, chooses the apps that offer it, sets how its
conversations are stored, shows the model name the apps call it by, and checks why someone can or cannot use it.

## What it is for

The *Access* tab is where a published assistant reaches people. An assistant is used through apps, such as a chat
service or a system that calls the platform with a key, and it is offered only in the apps ticked here.
*Who can use it*, at the top, says in plain words who that means for each app.

The tab also sets how the assistant's conversations are stored, within what its information class allows, and shows the
model name that the apps choose the assistant by. At the end, *Check access: why someone can or cannot use it* tells,
for one app and one person or key, whether they may use the assistant and, if not, why.

The apps and the storage are the assistant's own settings, not part of the draft: saving them takes effect at once,
without a publish. An app shows the assistant only once it is published and not archived.

## Who sees it

Every role that opens an assistant's page sees its *Access* tab; changing it is for the roles that manage a department.
Each row of the table is one role and what it can do on the tab.

| Role | On the Access tab |
|---|---|
| *Platform administrator* | Chooses the apps, sets the storage, uses *Check access* and connects a new app. |
| *Department administrator* | Chooses the apps, sets the storage and uses *Check access*. |
| *Editor* | Reads who can use it, the apps, the storage and the model name. |
| *Processing editor* | Reads who can use it, the apps, the storage and the model name. |
| *Reviewer* | Reads who can use it, the apps, the storage and the model name. |
| *Skill editor* | Reads who can use it, the apps, the storage and the model name. |
| *Read access* | Reads who can use it, the apps, the storage and the model name. |

For the roles that only read, the checkboxes and fields are greyed out and there is no save bar.
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Access* tab shows, from the top: *Who can use it*, *Apps that offer the assistant*, *Storage of conversations*,
*Model name*, the save bar while there are unsaved changes, and the folded
*Check access: why someone can or cannot use it*.

### Who can use it

*Who can use it*, at the top of the *Access* tab, says in plain words who can use the assistant through each app that
offers it, as saved. For a chat service it reads, for example, "Open WebUI: everyone who can sign in to it."; for an
integration, the system that uses the app's key and the people it serves; for a tool that connects with a key, the tools
that use it. With no app it says "Nobody yet: choose an app below and save." It shows the saved choice, so it changes
after *Save changes*, not while you tick.

### Apps that offer the assistant

*Apps that offer the assistant*, on the *Access* tab, has one checkbox per app of the platform; the assistant is offered
in the ticked ones. The test panel's own client, `admin-console`, is not an app and is not listed, here or in *Check
access*. Its hint says "Users see the assistant in the apps you choose." An app can show an assistant only up
to its own information class ([audience_above_ceiling](../reference/error-codes.md#audience_above_ceiling)), and an
assistant with the class *Sensitive* may be refused in an app that saves chat history
([client_stores_history](../reference/error-codes.md#client_stores_history)). For a published assistant, saving also
checks its whole published version and its model at the apps' class
([model_residency](../reference/error-codes.md#model_residency)). An assistant can be offered in at most 50 apps. With
no apps on the platform it says "There are no apps yet. A platform administrator adds them under Apps and keys."

### An app that doesn't say who is asking

An app of the type *Integration* has one key for everyone who uses it, so Källa doesn't know who is asking. When such an
app is ticked under *Apps that offer the assistant*, and the assistant uses a knowledge base with a website that isn't open
to everyone, a line under the apps says that everyone who can open the app can get answers from that website. It is
information, and nothing is stopped: untick the app if people who don't work here can open it. The same line is in the
app's drawer under *Apps and keys*, and in the dialog that publishes the assistant.

### Connect a new app

*Connect a new app*, under the apps on the *Access* tab, opens *Apps and keys* to add an app, with this assistant
already ticked for it. Only a *Platform administrator* sees it.

### Storage of conversations

*Storage of conversations*, on the *Access* tab, sets how the assistant's conversations are saved; its lead says "How
conversations with the assistant are saved. The information class decides what is allowed." *History* chooses what is
kept, among the modes the information class allows; today the only mode that can be saved is
*Questions and answers are not saved*. *Number of days that details about the conversations are kept* is a whole number
from 1 to the most the information class allows, which the hint names ("At most … days for the information class."); a
new assistant starts at 90. Another number shows "Enter a whole number from 1 to …." under the field, and a mode or
number the class does not allow is refused with the message of
[retention_outside_policy](../reference/error-codes.md#retention_outside_policy).

### Model name

*Model name*, on the *Access* tab, is the name the apps choose the assistant by, for example in a chat service's list of
models; its hint says so. *Copy the model name* copies it, to give to whoever sets up an app. The model name is made
from the assistant's name when it is created and does not change when the assistant is renamed.

### The save bar on Access

The save bar on the *Access* tab appears as soon as an app's checkbox or a storage field is changed, for the roles that
may change them. One save bar holds both: *Save changes* saves the apps, then the storage, and shows "The audience has
been saved." and "The storage has been saved." for what changed. *Discard* puts both back to what is saved. Leaving the
tab with unsaved changes asks first, and the changes stay for when you come back.

### Check access

*Check access: why someone can or cannot use it*, folded at the end of the *Access* tab, opens the *Check access* card;
it is shown to the *Platform administrator* and *Department administrator* roles while the platform has apps. Choose the
*Client* (the app), under *Who* whether it is an organisation account, an application with a key (chosen at first), or a
chat service user when the platform runs Open WebUI, and enter the id the field asks for (for example *Key id* or
*Object id (oid)*); for an organisation account, the *Department ids* and *Groups* to check with, one per line.
*Check access* then answers *Allowed*, or *Refused* with the reason in plain words and the step of the check that
failed. Nothing is opened or logged as access. [Deny codes](../reference/deny-codes.md) explains each reason.

## What you can do here

The tasks below are done on an assistant's *Access* tab. Each needs the *Platform administrator* or
*Department administrator* role.

### Offer the assistant in an app

Offering an assistant in an app, on the *Access* tab, makes it show in that app once it is published.

1. Tick the app under *Apps that offer the assistant*. The save bar appears.
2. Select *Save changes*. The notice "The audience has been saved." shows, and *Who can use it* names the app.
3. If the assistant is not published yet, publish it from the *Build* tab with *Publish draft*; the app shows it from
   then on.
4. Select *Copy the model name* under *Model name* if whoever sets up the app needs the name.

### Find out why someone cannot use the assistant

Checking access on the *Access* tab answers why one person or key can or cannot use the assistant in one app.

1. Select *Check access: why someone can or cannot use it* at the end of the tab. The *Check access* card opens.
2. Choose the app in *Client*.
3. Choose under *Who* what kind of user to check, and enter the id the next field asks for.
4. Select *Check access*. The answer shows under the form: *Allowed*, or *Refused* with the reason.
5. If it says *Refused*, read the reason in [Deny codes](../reference/deny-codes.md) and fix that setting; then check
   again.

## When something looks wrong

The questions below are the ones people ask about the *Access* tab. Each error message also has its own section in
[Error codes and messages](../reference/error-codes.md).

### Why do people not see the assistant in their app?

An app shows an assistant only when it is ticked under *Apps that offer the assistant* and saved, and the assistant is
published and not archived. Check *Who can use it* on the *Access* tab, the *Published: version* badge in the header,
and that there is no *Archived* or *Unavailable* badge. When all of that looks right, use *Check access* for one of the
people who cannot see it: it names the step that refuses them.

### Why is an app refused when I save?

Saving the apps on the *Access* tab is refused when an app may not show the assistant: its information class is lower
than the assistant's ([audience_above_ceiling](../reference/error-codes.md#audience_above_ceiling)), or it saves chat
history while the assistant is *Sensitive* ([client_stores_history](../reference/error-codes.md#client_stores_history)).
For a published assistant the whole published version is checked again, so a problem with its model or knowledge bases
can refuse the save too. Untick that app, or ask a platform administrator about the app's settings.

### Why can I not change the apps or the storage?

The checkboxes under *Apps that offer the assistant* and the *Storage of conversations* fields are greyed out for every
role but *Platform administrator* and *Department administrator*. Editors can build and publish an assistant, but
choosing who may use it is for those who manage the department.

## Related

- [Assistant, Build tab](assistant-build.md): publishing, and *Edit name and contact* for the information class.
- [Deny codes](../reference/deny-codes.md): the reasons *Check access* gives.
- [Cross-rules: V7](../reference/v-rules.md#v7-an-audience-clients-ceiling--assistant-level-else-the-assistant-is-invisible-to-it),
  [V9](../reference/v-rules.md#v9-sensitive-assistants-only-for-clients-without-history) and
  [V10](../reference/v-rules.md#v10-history-mode-and-retention-per-level).
- [Glossary: information classes](../reference/glossary.md#information-classes).
- [Error codes and messages](../reference/error-codes.md).