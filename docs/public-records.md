# Public-records requests

How a request for a conversation as a public record (allmän handling) is handled today, what the pinned Open WebUI
allows, and the open choices.

**For:** the registrar and the records owner, the data protection officer, and the operator who runs Open WebUI.
**Before you start:** Open WebUI runs (the profile `openwebui`,
[optional components](optional-components.md#open-webui)), which keeps the conversations. The roles are named in the
runbook's [*Ownership and targets*](runbook.md#ownership-and-targets).

**Status: open; there is no admin procedure yet.** While assistants run history mode `none`, Källa's database holds no
chat content, so a request for a conversation is answered from Open WebUI's own copy, the primary copy. With the
settings in `deploy/compose.rag.yaml` (`ENABLE_ADMIN_CHAT_ACCESS=false`, `ENABLE_ADMIN_EXPORT=false`), **no Open WebUI
admin can find, open or export another user's conversation**. The only route that works today is the user's own export.

Which route the registrar uses is decided in the DPIA (the data protection impact assessment), together with how long
Open WebUI keeps its chat copies. Direct SQL against Open WebUI's database is ruled out. This page gets the procedure
once the DPIA has decided it.

## What Open WebUI allows

What the pinned Open WebUI (v0.12.5) does, read from its source at tag `v0.12.5` (paths below `backend/open_webui/`
unless they start with `src/`):

| Setting or route | Effect at v0.12.5 | Source |
|---|---|---|
| `ENABLE_ADMIN_CHAT_ACCESS` | read once from the environment at start (default `True`; we set `false`), not a persistent setting: changing it means recreating the container | `env.py:371` |
| An admin lists a user's chats: `GET /api/v1/chats/list/user/{user_id}`, the *Chats* button in *Admin > Users* | refused (401) with the flag off; the button is hidden (and never shown for admin-role users) | `routers/chats.py:751-764`; `src/lib/components/admin/Users/UserList.svelte:438` |
| An admin opens a chat by id: `GET /api/v1/chats/{id}`, and the admin fallback of `GET /api/v1/chats/share/{id}` | only the owner can read it with the flag off | `routers/chats.py:1380-1390`, `:1276-1278`; `models/chats.py:2001-2006` |
| `ENABLE_ADMIN_EXPORT` | read once from the environment (default `True`; we set `false`) | `config.py:2150` |
| All chats of all users `GET /api/v1/chats/all/db`, the raw database `GET /api/v1/utils/db/download`, the export section of *Admin > Settings > Database* | refused (401) with the flag off; the section is hidden | `routers/chats.py:1081-1085`; `routers/utils.py:74-78`; `src/lib/components/admin/Settings/Database.svelte:127` |
| The user's own export: `GET /api/v1/chats/all` (only the caller's chats), the chat export under *Data Controls* in the user's settings, and *Download > Export chat (.json)* in a chat's menu | works; the menu entry needs `permissions.chat.export`, default `True` (`USER_PERMISSIONS_CHAT_EXPORT`, which we do not set) | `routers/chats.py:1040-1045`; `src/lib/components/chat/Settings/DataControls.svelte:93-97`, `:185-196`; `src/lib/components/layout/Navbar/Menu.svelte:427-446`; `config.py:1933`, `:2045` |
| Feedback snapshots: an admin reads any feedback with its `snapshot.chat` (`GET /api/v1/evaluations/feedback/{id}`, `GET /api/v1/evaluations/feedbacks/all/export`) | works, but only for rated messages, and only the chat as it was when rated | `routers/evaluations.py:449-459`, `:354-364`; `models/feedbacks.py:92-93` |
| The feedback service account's API key | reaches only the allow-listed paths (prefix match), so it cannot read chats | `utils/auth.py:538-546` |
| The feedback service account itself | created as the store's first user, so as admin, from `WEBUI_ADMIN_EMAIL` and `WEBUI_ADMIN_PASSWORD` when Open WebUI starts with no users; with `ENABLE_PASSWORD_AUTH=false` (our default) it cannot sign in, and `ENABLE_LOGIN_FORM=false` only hides the form | `main.py:399-403`; `utils/auth.py:631-662`; `routers/auths.py:663-674`; `config.py:1704-1708` |
| A chat the user deletes | is removed from the database (rows deleted, not flagged) | `models/chats.py:2824-2832` |

## Handling a request until the DPIA decides

It depends on the user:

1. The registrar records the request and identifies the user and the conversation (date, title).
2. The user opens the conversation in Open WebUI, chooses *Download > Export chat (.json)* (or exports all chats under
   *Data Controls* in the settings), and hands the file to the registrar through the records channel.
3. If the user cannot or will not export it, or has deleted it, there is no admin route with these settings: escalate
   to the records owner and the data protection officer (*Open points*, below).

## The three candidate routes

None of them is the registrar's procedure until the DPIA has decided; then this page keeps the chosen one and drops the
others.

1. **The user's own export.** Works with the settings above and is the interim handling. It depends on the user:
   nothing can be exported if the user cannot or will not, or has deleted the conversation.
2. **A temporary, logged admin-access window.** `ENABLE_ADMIN_CHAT_ACCESS=true` on the Open WebUI service, recreate
   it, an admin signs in and uses *Admin > Users > Chats*, then the flag goes back and the container is recreated
   again. While it is on, **every** Open WebUI admin can read **every** chat. In the stack the only admin is the
   feedback service account ([optional components](optional-components.md#open-webui)): nobody signs in as it, and its
   key reaches only the feedback routes. So the window needs a person with the admin role for its duration, and how the
   window is logged is not settled. Not tested.
3. **Another route the DPIA names.** A read-only query against Open WebUI's database is not one: direct SQL is ruled
   out. With these settings Open WebUI's API has no admin route to another user's conversation (the table above), so
   this route exists only once the DPIA defines one.

## Open points

For the DPIA and the decision on how long Open WebUI keeps chat copies:

- *Feedback snapshots* cover only rated conversations, as of the rating.
- Open WebUI's data (the volume `kalla-openwebui-data`) is not backed up by any script yet, so a deleted conversation
  cannot be recovered.
- Open WebUI (the profile `openwebui`) is off by default.
