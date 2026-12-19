---
title: Apps and keys, All keys tab
kind: page
route: platform-clients?tab=keys
policy: admin
topics: [platform-clients, keys]
also: [all keys, API keys, key list, key status, expired key, revoked key, keys, nycklar, alla nycklar, API-nyckel, API-nycklar, nyckelstatus, utgången nyckel, spärrad nyckel, återkallad nyckel, nyckeln fungerar inte, två nycklar med samma namn, hittar inte förvaltningens nycklar]
since: 0.13.0
generated: false
---

# Apps and keys, All keys tab

The *All keys* tab of the *Apps and keys* page lists every key of every app in one table, with its app, status, expiry
and last use, and a filter by status.

## What it is for

The *All keys* tab answers questions about keys across the apps: which keys exist, which app each belongs to, which have
expired or been revoked, which have never been used, and which expire soon. Keys are made, changed, rotated, shown and
revoked in their app's drawer on the *Apps* tab; the *All keys* tab is the overview that leads there.

Selecting a key's row opens the drawer of the key's app with that key's form already open, so a key found here can be
changed at once. A key of an app *Managed by the deployment* opens its app's drawer without a form, as such a key
changes only with a new deployment. The page's address names the tab (it ends in "?tab=keys"), so a link or a reload
opens *All keys* again. A key's secret is never shown on this tab.

## Who sees it

The *Apps and keys* page, both tabs, is for the *Platform administrator* role only, and only that role has *Apps and
keys* in the side menu's *Administration* group. Each row of the table is one role and what it gets.

| Role | On the All keys tab |
|---|---|
| *Platform administrator* | Sees every key and opens its app's drawer to change it. |
| *Department administrator* | No menu entry; the address shows *No access*. |
| *Editor* | No menu entry; the address shows *No access*. |
| *Processing editor* | No menu entry; the address shows *No access*. |
| *Reviewer* | No menu entry; the address shows *No access*. |
| *Skill editor* | No menu entry; the address shows *No access*. |
| *Read access* | No menu entry; the address shows *No access*. |

*No access* says "Your role does not give access to this page. Contact the platform team if you need it."
[Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *All keys* tab has the *Status* filter and the table of keys, in the order of their names. With no key at all it
says "No key yet. Keys are made with an app, or under Keys when you open one." When keys exist but none has the chosen
status, it says "No key has this status."

### Status

*Status*, the filter above the table on the *All keys* tab, shows only the keys with one status. *Any status* is the
default and shows every key; the choices are *Active*, *In grace period*, *Expired*, *Revoked* and *Disabled*. The filter
is applied at once, in the page, and is not kept when the page is left or reloaded.

### Status column

*Status*, a column of the *All keys* tab, shows whether each key works. *Active* keys are accepted. *In grace period* is
an old key that keeps working for 24 hours after a rotation with *Keeps working for 24 hours*. *Expired* means the key's
*Expires* date has passed. *Revoked* means the key was revoked, or rotated with *Stops working at once*, or its grace
period has ended; it never works again. *Disabled* means its *Enabled* switch is off, so it works again when the switch
is turned on.

### Key

*Key*, the first column of the *All keys* tab, shows the key's name and, under it in small type, the first characters of
the key. Those characters help to tell which key an app uses, by comparing them with the start of the key the app has;
they are not enough to use the key. A rotated key's replacement has the same name and new first characters.

### App

*App*, a column of the *All keys* tab, shows the name of the app the key belongs to. A key always belongs to one app and
cannot be moved to another; selecting the row opens that app's drawer at the key.

### Expires

*Expires*, a column of the *All keys* tab, shows the date the key stops working, at the end of that day, or "Never" for a
key without an expiry. The date is set under *Restrictions* in the key's form in the app's drawer. A key past its date
shows *Expired* under *Status*.

### Last used

*Last used*, a column of the *All keys* tab, shows when the key last called the platform: a time such as "2 min ago"
within the last seven days, otherwise a date; pointing at it shows the exact time. "Never used" means the key has not
made a call yet, which, for a key handed out some time ago, may mean it is not in use and can be revoked.

## What you can do here

The tasks below are done on the *All keys* tab of the *Apps and keys* page and need the *Platform administrator* role.

### Find and change a key

A key is found on the *All keys* tab and changed in its app's drawer.

1. Select *All keys* on the *Apps and keys* page. The table of keys opens.
2. Choose a status in *Status* if you look for, say, *Expired* keys. The table shows only those.
3. Select the key's row. The app's drawer opens with the key's form, titled "Key:" and its name.
4. Change the key, for example its *Expires* date under *Restrictions*, and select *Save*. The notice says "Saved".

### Clean up unused keys

Keys that are never used are a risk worth removing. Revoking cannot be undone.

1. Select *All keys* and look for keys with "Never used" or an old date under *Last used*.
2. Check with the app's owner that the key is not needed.
3. Select the key's row. The app's drawer opens at the key.
4. Select *Cancel* to close the key's form, then *Revoke* on the key's row and *Revoke* in the dialog. The key shows
   *Revoked*.

## When something looks wrong

The questions below are the ones people ask about the *All keys* tab.

### Why does an app's key not work?

A key works only while it is *Active* or *In grace period* on the *All keys* tab. *Expired* needs a later *Expires* date
in the key's form; *Disabled* needs its *Enabled* switch turned on; a *Revoked* key never works again, so make a new key
in the app's drawer. When the key is *Active*, check that its app is not *Off* on the *Apps* tab, and the key's
*Allowed IP ranges* and limits under *Restrictions*; *Check access* on an assistant's *Access* tab names the step that
refuses ([Deny codes](../reference/deny-codes.md)).

### Why are there two keys with the same name?

A key rotated on the *Apps* tab keeps its name: the new key and the old one both show on the *All keys* tab, the old one
as *Revoked* or, for 24 hours, *In grace period*. Tell them apart by the first characters under the name and by
*Status*. Revoked keys stay in the list for the record.

### Why do I not find a department's keys here?

The *All keys* tab lists the keys of the apps on the *Apps and keys* page, and that page is for platform administrators
only. A department administrator has no page for keys; ask a platform administrator to make or change a key.

## Related

- [Apps and keys, Apps tab](platform-clients-apps.md): making, rotating, showing and revoking keys, and the key's form.
- [Audit log](audit.md): who made, showed, rotated or revoked a key.
- [Assistant, Access tab](assistant-access.md): *Check access* for an app and a key.
- [Deny codes](../reference/deny-codes.md).
- [Error codes and messages](../reference/error-codes.md).
