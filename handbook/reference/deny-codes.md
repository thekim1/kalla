---
title: Deny codes
kind: reference
policy: read
topics: [access, assistants]
also: [access denied, refused, nekad åtkomst, åtkomst, får inte använda, nekas]
since: 0.13.0
generated: true
sources: [src/Kalla.Domain/Access/AccessModel.cs, src/admin-ui/src/utils/labels.ts]
---

# Deny codes

The reasons the platform refuses a person or an application the use of an assistant.

## What is a deny code?

A deny code says why the platform refused a person or an application the use of an assistant: the first step of the access check that failed. The chat API answers with it, the security event `rag.access.denied` records it, and *Check access* on an assistant shows it in plain words.

## config_unconfirmed

The deny code `config_unconfirmed` is shown in *Check access* as “The configuration is not confirmed yet. Try again in a minute.”

## client_unknown

The deny code `client_unknown` is shown in *Check access* as “The client is not registered.”

## client_disabled

The deny code `client_disabled` is shown in *Check access* as “The client is turned off.”

## client_not_allowed

The deny code `client_not_allowed` is shown in *Check access* as “The client may not use this assistant.”

## credential_not_allowed

The deny code `credential_not_allowed` is shown in *Check access* as “The client may not sign in this way.”

## subject_not_allowed

The deny code `subject_not_allowed` is shown in *Check access* as “This kind of user may not use the client.”

## permission_missing

The deny code `permission_missing` is shown in *Check access* as “The token lacks a permission the call needs.”

## not_found

The deny code `not_found` is shown in *Check access* as “The assistant is not published or not offered here.”

## key_scope

The deny code `key_scope` is shown in *Check access* as “The key is limited to other assistants or knowledge bases.”

## ceiling_exceeded

The deny code `ceiling_exceeded` is shown in *Check access* as “The assistant's information class is above what the client may receive.”

## anonymous_not_allowed

The deny code `anonymous_not_allowed` is shown in *Check access* as “Anonymous use is not allowed for this assistant.”

## client_stores_history

The deny code `client_stores_history` is shown in *Check access* as “The client stores conversations, which the information class does not allow.”

## closed_collection

The deny code `closed_collection` is shown in *Check access* as “A knowledge base of the assistant has a website that isn’t open to everyone, and MCP clients aren’t allowed to search it.”

## audience_mismatch

The deny code `audience_mismatch` is shown in *Check access* as “The user is not in the assistant's audience for this client.”

## membership_unavailable

The deny code `membership_unavailable` is shown in *Check access* as “The user's departments and groups could not be read.”
