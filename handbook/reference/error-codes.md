---
title: Error codes and messages
kind: reference
policy: read
topics: [errors, validation]
also: [error message, refusal, felkod, felkoder, felmeddelande, fel, nekad, går inte att spara]
since: 0.13.0
generated: true
sources: [contracts/admin/v1/error-codes.json, src/admin-ui/src/utils/messages.ts, plans/admin/design.md]
---

# Error codes and messages

Every error code the admin API answers with, and the message the admin UI shows for it.

## How do I read an error message?

An error message of the admin UI comes from an error code that the admin API answers with. Each code has a section of its own with the HTTP status it comes with, the text the admin UI shows and the API's own text. A word in braces, such as {model}, is filled in with the name or value the error is about. When a form field is wrong, the message appears under that field.

## action_gone

The error code `action_gone` comes with HTTP status 404. The admin UI shows “This proposal can no longer be applied. Ask the assistant again.” The admin API's own text is “This proposal can no longer be applied. Ask the assistant again.”

## admin_assistant_off

The error code `admin_assistant_off` comes with HTTP status 409. The admin UI shows “The assistant has been turned off. A platform administrator turns it on under Settings.” The admin API's own text is “The admin assistant is off. A platform admin turns it on by choosing its model and ceiling.”

## admin_assistant_writes_off

The error code `admin_assistant_writes_off` comes with HTTP status 409. The admin UI shows “The assistant cannot make changes now. A platform administrator turns them on under Settings.” The admin API's own text is “The admin assistant cannot make changes now. A platform admin turns its changes on under Settings.”

## admin_only

The error code `admin_only` comes with HTTP status 403. The admin UI shows “Only a platform administrator can change this.” The admin API's own text is “Only a platform administrator can change this.”

## already_exists

The error code `already_exists` comes with HTTP status 409. The admin UI shows “Something with the same name or key already exists. Choose another one.” The admin API's own text is “Something with the same name or key already exists.”

## assistant_below_collection

The error code `assistant_below_collection` comes with HTTP status 409. The admin UI shows “The assistant’s information class is lower than the knowledge base {collection} ({level}). Raise the assistant’s class or remove the knowledge base.” The admin API's own text is “An assistant's level is below the collection {collection} ({level}).”

The cross-rules that answer with `assistant_below_collection`: [V3](v-rules.md#v3-assistant-level-covers-its-collections).

## assistant_below_skill

The error code `assistant_below_skill` comes with HTTP status 409. The admin UI shows “The assistant’s level is below a linked skill ({level}). Raise the assistant’s level or remove the skill.” The admin API's own text is “The assistant's level is below a linked skill ({level}).”

The cross-rules that answer with `assistant_below_skill`: [V4](v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level).

## assistant_contact_missing

The error code `assistant_contact_missing` comes with HTTP status 409. The admin UI shows “Add a description and a contact before you publish.” The admin API's own text is “Add a description and a contact before publishing.”

The cross-rules that answer with `assistant_contact_missing`: [V34](v-rules.md#v34-publish-and-restore-resolve).

## attachment_follows_parent

The error code `attachment_follows_parent` comes with HTTP status 409. The admin UI shows “{name} is an attachment of an e-mail. It is removed, replaced or kept with its e-mail.” The admin API's own text is “{name} is an attachment of an e-mail. It is deleted, replaced or kept with its e-mail.”

## audience_above_ceiling

The error code `audience_above_ceiling` comes with HTTP status 409. The admin UI shows “An app cannot reach an assistant or a knowledge base with the information class {level}.” The admin API's own text is “A client cannot reach an assistant or a collection at level {level}.”

The cross-rules that answer with `audience_above_ceiling`: [V7](v-rules.md#v7-an-audience-clients-ceiling--assistant-level-else-the-assistant-is-invisible-to-it).

## client_managed_by_deployment

The error code `client_managed_by_deployment` comes with HTTP status 409. The admin UI shows “The deployment manages this app’s key. To replace it, deploy a new one.” The admin API's own text is “The deployment manages this client's key; deploy a new one to replace it.”

## client_stores_history

The error code `client_stores_history` comes with HTTP status 409. The admin UI shows “An assistant with the class Sensitive cannot be offered in an app that saves chat history.” The admin API's own text is “A sensitive assistant cannot be offered to a client that stores chat history.”

The cross-rules that answer with `client_stores_history`: [V9](v-rules.md#v9-sensitive-assistants-only-for-clients-without-history).

## closed_approval_in_force

The error code `closed_approval_in_force` comes with HTTP status 409. The admin UI shows “The website is approved. End the approval, and choose there to take the pages out of the answers at once.” The admin API's own text is “The website is approved. End the approval, and choose there to take the pages out of the answers at once.”

The cross-rules that answer with `closed_approval_in_force`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## closed_fetched_lower

The error code `closed_fetched_lower` comes with HTTP status 409. The admin UI shows “Pages of this source are still stored with a lower information class, such as Public. If the source is Public, raise its information class first: its pages are then fetched again, and it can be marked when none is left with the old class. Deleted pages are left for 14 days.” The admin API's own text is “Pages of this source are still stored at a lower level, such as Public. Raise the source's level if it is Public; its pages are then fetched again, and it can be marked when none is left at the lower one. Deleted pages are left for 14 days.”

The cross-rules that answer with `closed_fetched_lower`: [V40](v-rules.md#v40-the-level-of-a-closed-source).

## closed_fetching_again

The error code `closed_fetching_again` comes with HTTP status 409. The admin UI shows “The source’s pages are being fetched again with its new information class. Try again when the source’s page no longer says that documents are stored with the old one.” The admin API's own text is “The source's pages are being fetched again at its new level. Mark it when none is left at the old one.”

The cross-rules that answer with `closed_fetching_again`: [V40](v-rules.md#v40-the-level-of-a-closed-source).

## closed_host_manage_only

The error code `closed_host_manage_only` comes with HTTP status 403. The admin UI shows “Only a department administrator can add another website ({host}) to a source that isn’t open to everyone.” The admin API's own text is “Only an administrator of the department can add another website ({host}) to a source that isn't open to everyone.”

The cross-rules that answer with `closed_host_manage_only`: [V41](v-rules.md#v41-the-answers-that-mark-a-source-closed).

## closed_level_lowered

The error code `closed_level_lowered` comes with HTTP status 400. The admin UI shows “Some of the content comes from a website that isn’t open to everyone, so the information class can’t be lowered.” The admin API's own text is “The content comes from a website that isn't open to everyone, so the level can't be lowered.”

The cross-rules that answer with `closed_level_lowered`: [V40](v-rules.md#v40-the-level-of-a-closed-source).

## closed_manage_only

The error code `closed_manage_only` comes with HTTP status 403. The admin UI shows “Only a department administrator can add a website that isn’t open to everyone.” The admin API's own text is “Only an administrator of the department can add a website that isn't open to everyone.”

The cross-rules that answer with `closed_manage_only`: [V41](v-rules.md#v41-the-answers-that-mark-a-source-closed).

## closed_never_public

The error code `closed_never_public` comes with HTTP status 400. The admin UI shows “This website isn’t open to everyone, so its content can’t be public. Choose Internal or higher for the source and its knowledge base.” The admin API's own text is “This website isn't open to everyone, so its content can't be public. Choose Internal or higher for the source and its knowledge base.”

The cross-rules that answer with `closed_never_public`: [V40](v-rules.md#v40-the-level-of-a-closed-source).

## closed_not_approved

The error code `closed_not_approved` comes with HTTP status 409. The admin UI shows “This website isn’t open to everyone, and no approval of it is in force. Nothing is fetched from it until a platform administrator approves it.” The admin API's own text is “This website isn't open to everyone, and no approval of it is in force. Nothing is fetched from it until a platform admin approves it.”

The cross-rules that answer with `closed_not_approved`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## closed_not_confirmed

The error code `closed_not_confirmed` comes with HTTP status 400. The admin UI shows “Tick the box to confirm.” The admin API's own text is “Confirm this first.”

The cross-rules that answer with `closed_not_confirmed`: [V41](v-rules.md#v41-the-answers-that-mark-a-source-closed).

## closed_not_in_update

The error code `closed_not_in_update` comes with HTTP status 400. The admin UI shows “A source isn’t marked by changing its settings, and the mark can’t be taken back. Use Not open to everyone… in the source’s ⋯ menu.” The admin API's own text is “A source is not marked by changing its settings, and the mark can't be taken back. Use the source's own action for it.”

## closed_preview_manage_only

The error code `closed_preview_manage_only` comes with HTTP status 403. The admin UI shows “This website isn’t open to everyone. Only an administrator of its department can check or preview it.” The admin API's own text is “This website isn't open to everyone. Only an administrator of its department can check or preview it.”

The cross-rules that answer with `closed_preview_manage_only`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## closed_readers_mixed

The error code `closed_readers_mixed` comes with HTTP status 400. The admin UI shows “Källa can’t follow different access rights for different pages. Narrow the source to pages that the same people can read.” The admin API's own text is “Källa can't follow different access rights for different pages. Narrow the source to pages that the same people can read.”

The cross-rules that answer with `closed_readers_mixed`: [V41](v-rules.md#v41-the-answers-that-mark-a-source-closed).

## closed_readers_some

The error code `closed_readers_some` comes with HTTP status 400. The admin UI shows “Källa can’t limit an assistant to some departments yet, so it can’t use these pages. Choose pages that everyone who works here can read.” The admin API's own text is “Källa can't limit an assistant to some departments yet, so it can't use these pages. Choose pages that everyone who works here can read.”

The cross-rules that answer with `closed_readers_some`: [V41](v-rules.md#v41-the-answers-that-mark-a-source-closed).

## closed_withheld

The error code `closed_withheld` comes with HTTP status 409. The admin UI shows “The pages of this website are out of the answers, so their text isn’t shown here either. It is shown again when a platform administrator approves the website.” The admin API's own text is “The pages of this website are out of the answers, so their text isn't shown here either. It is shown again when a platform admin approves the website.”

The cross-rules that answer with `closed_withheld`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## collection_built_in

The error code `collection_built_in` comes with HTTP status 409. The admin UI shows “The handbook’s knowledge base is built in and read-only. Each release brings its content.” The admin API's own text is “The handbook's knowledge base is built in and read-only. Each release brings its content.”

## collection_in_use

The error code `collection_in_use` comes with HTTP status 409. The admin UI shows “The knowledge base is still in use. Remove it from the assistants and remove its sources first.” The admin API's own text is “The collection is still used. Remove it from the assistants and delete its sources first.”

## collection_level_conflict

The error code `collection_level_conflict` comes with HTTP status 409. The admin UI shows “The knowledge base cannot be lowered to {level}: a source has a higher information class.” The admin API's own text is “The collection cannot be lowered to {level}: a source has a higher level.”

The cross-rules that answer with `collection_level_conflict`: [V2](v-rules.md#v2-lowering-a-collections-level).

## collection_not_closed

The error code `collection_not_closed` comes with HTTP status 409. The admin UI shows “Every website in this knowledge base is open to everyone, so there is nothing to allow. Reload the page.” The admin API's own text is “Every website in this knowledge base is open to everyone, so there is nothing to allow.”

## collection_not_shared

The error code `collection_not_shared` comes with HTTP status 409. The admin UI shows “A knowledge base belongs to another department and is not shared with yours.” The admin API's own text is “A knowledge bank belongs to another department and is not shared with this one.”

The cross-rules that answer with `collection_not_shared`: [V11](v-rules.md#v11-collection-links-and-topics-per-assistant).

## collection_shared_in_use

The error code `collection_shared_in_use` comes with HTTP status 409. The admin UI shows “Assistants of other departments use this knowledge base. They would lose it, so the sharing cannot be narrowed.” The admin API's own text is “Assistants of other departments use the knowledge bank. They lose it if the sharing is narrowed.”

The cross-rules that answer with `collection_shared_in_use`: [V35](v-rules.md#v35-narrowing-a-collections-sharing).

## concurrent_change

The error code `concurrent_change` comes with HTTP status 409. The admin UI shows “Someone else changed this while you were working. Reload the page; your changes stay in the form.” The admin API's own text is “Someone else changed this while you were working. Reload and compare.”

## config_busy

The error code `config_busy` comes with HTTP status 503. The admin UI shows “Another change is being saved right now. Try again in a moment.” The admin API's own text is “Another change is being saved. Try again in a moment.”

## conversation_required

The error code `conversation_required` comes with HTTP status 400. The admin UI shows “This chat can no longer go on. Start a new chat.” The admin API's own text is “Earlier messages need the conversation they belong to. A new conversation starts with one message.”

## crawl_politeness_invalid

The error code `crawl_politeness_invalid` comes with HTTP status 400. The admin UI shows “The politeness setting {field} for {host} is not valid: {problem}” The admin API's own text is “The politeness setting {field} for {host} is invalid: {problem}”

The cross-rules that answer with `crawl_politeness_invalid`: [V37](v-rules.md#v37-host-politeness-profiles).

## crawl_settings_invalid

The error code `crawl_settings_invalid` comes with HTTP status 400. The admin UI shows “The setting {field} is not valid: it {problem}.” The admin API's own text is “The crawl setting {field} is invalid: {problem}”

## decision_pending

The error code `decision_pending` comes with HTTP status 409. The admin UI shows “An earlier decision is still being applied. Nothing was saved. Try again in a moment.” The admin API's own text is “An earlier decision is still being applied. Try again in a moment.”

## deletion_superseded

The error code `deletion_superseded` comes with HTTP status 409. The admin UI shows “The deletion proposal no longer applies. Open the source’s latest run.” The admin API's own text is “This deletion proposal is no longer current. Open the source's latest run.”

The cross-rules that answer with `deletion_superseded`: [V28](v-rules.md#v28-deletion-decisions).

## draft_base_changed

The error code `draft_base_changed` comes with HTTP status 409. The admin UI shows “The draft is based on an older version than the published one. Confirm to publish it anyway.” The admin API's own text is “The draft is based on an older version than the published one. Confirm to publish it anyway.”

The cross-rules that answer with `draft_base_changed`: [V34](v-rules.md#v34-publish-and-restore-resolve).

## draft_is_only_version

The error code `draft_is_only_version` comes with HTTP status 409. The admin UI shows “The draft is the assistant’s only version.” The admin API's own text is “The draft is the assistant's only version.”

## evaluation_model_unset

The error code `evaluation_model_unset` comes with HTTP status 409. The admin UI shows “No model is chosen for creating test questions. A platform administrator chooses it under Settings.” The admin API's own text is “No model is chosen for generating test questions.”

## file_not_restorable

The error code `file_not_restorable` comes with HTTP status 409. The admin UI shows “The file {name} cannot be brought back: it is not deleted, or its 14 days have passed.” The admin API's own text is “The file {name} cannot be restored: it is not deleted, or its 14 days have passed.”

## gate_not_finished

The error code `gate_not_finished` comes with HTTP status 409. The admin UI shows “Version {version} is still being tested. Serve it when its report is ready.” The admin API's own text is “The test run of version {version} has not finished. Serve it when its report is ready.”

The cross-rules that answer with `gate_not_finished`: [V18](v-rules.md#v18-skill-versions-and-serving).

## gateway_key_embedding_residency

The error code `gateway_key_embedding_residency` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} reaches {model}, the knowledge base’s embedding model, only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).” The admin API's own text is “The AI gateway key {key} reaches {model}, the knowledge base's embedding model, only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).”

The cross-rules that answer with `gateway_key_embedding_residency`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_invalid

The error code `gateway_key_invalid` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} cannot be used ({reason}). Choose an active key of this department.” The admin API's own text is “The AI gateway key {key} cannot be used: {reason}.”

The cross-rules that answer with `gateway_key_invalid`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_missing

The error code `gateway_key_missing` comes with HTTP status 503. The admin UI shows “No AI gateway key is set up for {ceiling}, so {model} cannot be checked there. Contact the platform administrator.” The admin API's own text is “No AI gateway key is configured for {ceiling}, so {model} cannot be checked there.”

The cross-rules that answer with `gateway_key_missing`: [V8](v-rules.md#v8-residency).

## gateway_key_model

The error code `gateway_key_model` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} does not allow every model this uses.” The admin API's own text is “The AI gateway key {key} does not allow every model this uses.”

The cross-rules that answer with `gateway_key_model`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_model_residency

The error code `gateway_key_model_residency` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} reaches {model} only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).” The admin API's own text is “The AI gateway key {key} reaches {model} only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).”

The cross-rules that answer with `gateway_key_model_residency`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_required

The error code `gateway_key_required` comes with HTTP status 409. The admin UI shows “No AI gateway key is chosen. Choose one under Edit name and contact: the assistant can’t be published without one, and until then its calls are charged to the platform’s owner team.” The admin API's own text is “No AI gateway key is chosen: the assistant can't be published without one, and until then its calls are charged to the platform's owner team.”

The cross-rules that answer with `gateway_key_required`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_residency

The error code `gateway_key_residency` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} allows no residency within {ceiling}. Choose a key that may run at this information class.” The admin API's own text is “The AI gateway key {key} allows no residency within the ceiling {ceiling}.”

The cross-rules that answer with `gateway_key_residency`: [V39](v-rules.md#v39-gateway-key).

## gateway_key_system_prompt

The error code `gateway_key_system_prompt` comes with HTTP status 409. The admin UI shows “The AI gateway key {key} adds its team’s system prompt to every call, which changes the assistant’s prompts.” The admin API's own text is “The AI gateway key {key} adds its team's system prompt to every call, which changes the assistant's prompts.”

The cross-rules that answer with `gateway_key_system_prompt`: [V39](v-rules.md#v39-gateway-key).

## gateway_unavailable

The error code `gateway_unavailable` comes with HTTP status 503. The admin UI shows “The AI gateway could not be reached to check the model. Try again.” The admin API's own text is “The AI gateway could not be reached to check the model. Try again.”

The cross-rules that answer with `gateway_unavailable`: [V8](v-rules.md#v8-residency), [V32](v-rules.md#v32-platform-model-settings), [V39](v-rules.md#v39-gateway-key).

## general_knowledge_public_unconfirmed

The error code `general_knowledge_public_unconfirmed` comes with HTTP status 409. The admin UI shows “General knowledge ({generalKnowledge}) on a public assistant is not recommended: the public may get general answers that are wrong for your organisation. Confirm to go ahead.” The admin API's own text is “General knowledge ({generalKnowledge}) on a public assistant is not recommended: the public may get general answers that are wrong for your organisation. Confirm to go ahead.”

The cross-rules that answer with `general_knowledge_public_unconfirmed`: [V36](v-rules.md#v36-general-knowledge-on-a-public-assistant).

## host_in_use

The error code `host_in_use` comes with HTTP status 409. The admin UI shows “Other sources fetch {host} and would stop. Read which ones, and confirm.” The admin API's own text is “Other sources fetch {host} and would stop. See which ones, and confirm it.”

The cross-rules that answer with `host_in_use`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## host_reserved

The error code `host_reserved` comes with HTTP status 409. The admin UI shows “{host} belongs to a website that isn’t open to everyone, so only the sources approved for it can fetch it. Ask a platform administrator.” The admin API's own text is “{host} belongs to a website that isn't open to everyone, so only the sources that are approved for it can fetch it. Ask a platform admin.”

The cross-rules that answer with `host_reserved`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## impact_not_confirmed

The error code `impact_not_confirmed` comes with HTTP status 409. The admin UI shows “The change affects which documents the source holds. Check the impact and confirm.” The admin API's own text is “The change affects which documents the source holds. Check its impact and confirm.”

The cross-rules that answer with `impact_not_confirmed`: [V25](v-rules.md#v25-source-settings).

## in_use

The error code `in_use` comes with HTTP status 409. The admin UI shows “The change conflicts with something that refers to it. Remove that reference first.” The admin API's own text is “The change conflicts with something that refers to it.”

## invalid_value

The error code `invalid_value` comes with HTTP status 400. The admin UI shows “The value is not valid. Check the field.” The admin API's own text is “The value is invalid.”

## key_not_rotatable

The error code `key_not_rotatable` comes with HTTP status 409. The admin UI shows “Only an active key that has not already been replaced can be rotated.” The admin API's own text is “Only an active key that has not been rotated can be rotated.”

## key_revoked

The error code `key_revoked` comes with HTTP status 409. The admin UI shows “The key is revoked.” The admin API's own text is “The key is revoked.”

## key_scope_invalid

The error code `key_scope_invalid` comes with HTTP status 400. The admin UI shows “A key can only be limited to assistants and knowledge bases in the team’s department.” The admin API's own text is “A key can only be limited to assistants and knowledge banks of its team's department.”

The cross-rules that answer with `key_scope_invalid`: [V23](v-rules.md#v23-keys-and-their-scopes).

## key_scope_required

The error code `key_scope_required` comes with HTTP status 400. The admin UI shows “Limit the key to at least one assistant or knowledge base in your department.” The admin API's own text is “Limit the key to at least one assistant or knowledge bank of your department.”

## key_secret_unavailable

The error code `key_secret_unavailable` comes with HTTP status 409. The admin UI shows “The key’s secret cannot be shown. Rotate the key to get one that can be shown.” The admin API's own text is “The key's secret cannot be shown. Rotate the key to get one that can.”

## keys_unavailable

The error code `keys_unavailable` comes with HTTP status 503. The admin UI shows “Keys cannot be created right now. Contact the platform team.” The admin API's own text is “Keys cannot be created right now. Ask the platform team.”

## lethal_trifecta

The error code `lethal_trifecta` comes with HTTP status 409. The admin UI shows “The assistant would combine non-public data, text from others and a way to send data out. Remove a knowledge base or a tool.” The admin API's own text is “The assistant would combine non-public data, text from others and a way to send data out. Remove a knowledge base or a tool.”

The cross-rules that answer with `lethal_trifecta`: [V13](v-rules.md#v13-lethal-trifecta-false--a-hard-refusal-no-acceptance-in-p2).

## limit_above_cap

The error code `limit_above_cap` comes with HTTP status 409. The admin UI shows “{field} is above the platform’s hard cap.” The admin API's own text is “{field} is above the platform's hard cap.”

The cross-rules that answer with `limit_above_cap`: [V14](v-rules.md#v14-assistants-that-use-tools).

## limit_above_default

The error code `limit_above_default` comes with HTTP status 403. The admin UI shows “Only a platform admin can raise {field} above the default.” The admin API's own text is “Only a platform admin can raise {field} above the default.”

The cross-rules that answer with `limit_above_default`: [V14](v-rules.md#v14-assistants-that-use-tools).

## link_host_not_allowed

The error code `link_host_not_allowed` comes with HTTP status 409. The admin UI shows “A link must be https to an allowed site, and at most 5 links.” The admin API's own text is “A link must be https on an allowed site, at most 5 links.”

The cross-rules that answer with `link_host_not_allowed`: [V15](v-rules.md#v15-not-found-texts-and-links).

## model_no_tools

The error code `model_no_tools` comes with HTTP status 409. The admin UI shows “The model {model} cannot use tools. Choose a model that can.” The admin API's own text is “The model {model} cannot use tools.”

The cross-rules that answer with `model_no_tools`: [V14](v-rules.md#v14-assistants-that-use-tools).

## model_not_listed

The error code `model_not_listed` comes with HTTP status 409. The admin UI shows “The AI gateway does not offer {model} at {ceiling} right now. Try again later.” The admin API's own text is “The AI gateway does not offer {model} at {ceiling} right now. Try again later.”

The cross-rules that answer with `model_not_listed`: [V8](v-rules.md#v8-residency), [V32](v-rules.md#v32-platform-model-settings).

## model_residency

The error code `model_residency` comes with HTTP status 409. The admin UI shows “The model {model} cannot be used at the level’s ceiling {ceiling}.” The admin API's own text is “The model {model} cannot run at the level's ceiling {ceiling}.”

The cross-rules that answer with `model_residency`: [V8](v-rules.md#v8-residency).

## move_not_confirmed

The error code `move_not_confirmed` comes with HTTP status 409. The admin UI shows “What the move does has changed, or it was not confirmed. Check it again and confirm.” The admin API's own text is “Check what moving it to the other department does and confirm.”

## move_pipeline_department

The error code `move_pipeline_department` comes with HTTP status 409. The admin UI shows “Sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first.” The admin API's own text is “Sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first.”

## no_department

The error code `no_department` comes with HTTP status 409. The admin UI shows “There are no departments yet. Run the organisation sync first.” The admin API's own text is “There are no departments yet. Run the organisation sync first.”

## no_draft

The error code `no_draft` comes with HTTP status 409. The admin UI shows “There is no draft to publish.” The admin API's own text is “There is no draft to publish.”

## no_embedding_profile

The error code `no_embedding_profile` comes with HTTP status 409. The admin UI shows “There is no default embedding profile. Contact the platform team.” The admin API's own text is “There is no default embedding profile. Ask the platform team.”

## no_evaluation_set

The error code `no_evaluation_set` comes with HTTP status 409. The admin UI shows “The knowledge base has no test questions yet.” The admin API's own text is “The knowledge bank has no test questions yet.”

## no_test_questions

The error code `no_test_questions` comes with HTTP status 409. The admin UI shows “The assistant has no test questions to run.” The admin API's own text is “The assistant has no test questions to run.”

## not_an_upload_source

The error code `not_an_upload_source` comes with HTTP status 409. The admin UI shows “Files can only be uploaded to a source of the type Files.” The admin API's own text is “Files can only be uploaded to an upload source.”

## not_found

The error code `not_found` comes with HTTP status 404. The admin UI shows “It no longer exists, or you do not have access to it. Reload the page.” The admin API's own text is “It does not exist, or you do not have access to it.”

## not_in_scope

The error code `not_in_scope` comes with HTTP status 400. The admin UI shows “That department is not one of yours.” The admin API's own text is “That department is not one of yours.”

The cross-rules that answer with `not_in_scope`: [V26](v-rules.md#v26-reasons-for-pii-clears-and-conversation-access).

## not_system_owner

The error code `not_system_owner` comes with HTTP status 403. The admin UI shows “Only a listed system owner of the tool server can do this.” The admin API's own text is “Only a listed system owner of the tool server can do this.”

## period_too_long

The error code `period_too_long` comes with HTTP status 400. The admin UI shows “The period is too long: at most 400 days by day, or 36 months by month.” The admin API's own text is “The period is too long: at most 400 days by day, or 36 months by month.”

## pii_false_positive_types

The error code `pii_false_positive_types` comes with HTTP status 400. The admin UI shows “Tick at least one of the types that were found, and only those.” The admin API's own text is “Tick at least one of the types that were found, and only those.”

## pii_not_flagged

The error code `pii_not_flagged` comes with HTTP status 409. The admin UI shows “The document is not flagged for personal data.” The admin API's own text is “The document is not flagged for personal data.”

## pipeline_params_invalid

The error code `pipeline_params_invalid` comes with HTTP status 400. The admin UI shows “The setting {param} does not work for this processing: {message}” The admin API's own text is “The setting {param} is not valid for this processing: {message}”

The cross-rules that answer with `pipeline_params_invalid`: [V24](v-rules.md#v24-pipeline-parameters-and-template).

## platform_rule

The error code `platform_rule` comes with HTTP status 400. The admin UI shows “The change breaks a platform rule ({constraint}). Check the highlighted fields.” The admin API's own text is “The change breaks a platform rule ({constraint}).”

## policy_rule

The error code `policy_rule` comes with HTTP status 400. The admin UI shows “The data protection setting breaks a rule: {rule}” The admin API's own text is “The data protection policy breaks a rule: {rule}”

The cross-rules that answer with `policy_rule`: [V29](v-rules.md#v29-data-protection-and-history-modes).

## price_unknown

The error code `price_unknown` comes with HTTP status 409. The admin UI shows “The model {model} has no known price, so the cost of tool calls cannot be limited. Ask the platform team.” The admin API's own text is “The model {model} has no known price, so the cost of tool calls cannot be limited.”

The cross-rules that answer with `price_unknown`: [V14](v-rules.md#v14-assistants-that-use-tools).

## profile_in_use

The error code `profile_in_use` comes with HTTP status 409. The admin UI shows “The embedding profile {profile} is already used by indexed content, so only its residency ceiling can change. A new model or size needs a profile migration.” The admin API's own text is “The embedding profile {profile} is in use: only its residency ceiling can change.”

## profile_test_failed

The error code `profile_test_failed` comes with HTTP status 422. The admin UI shows “The profile was not saved because the test embedding failed ({error}). Run Test to see what to fix.” The admin API's own text is “The profile was not saved: the test embedding failed ({error}).”

## prompt_text_invalid

The error code `prompt_text_invalid` comes with HTTP status 400. The admin UI shows “The prompt text {field} cannot be saved: {problem}.” The admin API's own text is “The prompt text {field} is not valid: {problem}.”

The cross-rules that answer with `prompt_text_invalid`: [V38](v-rules.md#v38-chat-prompt-texts).

## publication_not_ready

The error code `publication_not_ready` comes with HTTP status 409. The admin UI shows “The plan is not ready. Wait a moment or make a new plan.” The admin API's own text is “The plan is not ready. Wait for it or make a new one.”

## publication_stale

The error code `publication_stale` comes with HTTP status 409. The admin UI shows “The processing has changed since the plan was made. Make a new plan.” The admin API's own text is “The processing changed after the plan was made. Make a new plan.”

## query_steps_invalid

The error code `query_steps_invalid` comes with HTTP status 409. The admin UI shows “The setting {field} has an invalid value: use a whole number within the allowed range, or true/false for a switch.” The admin API's own text is “The setting {field} is outside its allowed range.”

The cross-rules that answer with `query_steps_invalid`: [V17](v-rules.md#v17-query-step-ranges).

## question_edit_pending

The error code `question_edit_pending` comes with HTTP status 409. The admin UI shows “An earlier change to the question is still being saved. Try again in a moment.” The admin API's own text is “An earlier change of this question is still being saved. Try again in a moment.”

## question_not_human

The error code `question_not_human` comes with HTTP status 409. The admin UI shows “Only questions written by people can be changed here.” The admin API's own text is “Only questions written by people can be changed here.”

## reason_too_short

The error code `reason_too_short` comes with HTTP status 400. The admin UI shows “The reason must be at least {min} characters.” The admin API's own text is “The reason must be at least {min} characters.”

The cross-rules that answer with `reason_too_short`: [V26](v-rules.md#v26-reasons-for-pii-clears-and-conversation-access).

## retention_outside_policy

The error code `retention_outside_policy` comes with HTTP status 409. The admin UI shows “The information class {level} allows history {modes} and at most {maxDays} days.” The admin API's own text is “The level {level} allows history {modes} and at most {maxDays} days.”

The cross-rules that answer with `retention_outside_policy`: [V10](v-rules.md#v10-history-mode-and-retention-per-level).

## retrieval_settings_invalid

The error code `retrieval_settings_invalid` comes with HTTP status 400. The admin UI shows “The search setting {field} must be {expected}.” The admin API's own text is “The retrieval setting {field} must be {expected}.”

The cross-rules that answer with `retrieval_settings_invalid`: [V16](v-rules.md#v16-retrieval-settings-ranges).

## run_not_active

The error code `run_not_active` comes with HTTP status 409. The admin UI shows “The run has already ended ({state}).” The admin API's own text is “The run has already ended ({state}).”

## run_not_continuable

The error code `run_not_continuable` comes with HTTP status 409. The admin UI shows “Only the latest crawl run that ended with pages left or failed can be continued. Use Fetch now.” The admin API's own text is “Only the latest crawl run that ended with pages left or failed can be continued. Use Fetch now.”

## same_approver

The error code `same_approver` comes with HTTP status 409. The admin UI shows “The two approvals must come from two different people. Ask someone else to give the other one.” The admin API's own text is “The two approvals must come from two different people.”

The cross-rules that answer with `same_approver`: [V22](v-rules.md#v22-tool-server-registration).

## search_unavailable

The error code `search_unavailable` comes with HTTP status 503. The admin UI shows “The search could not run right now. Try again in a moment.” The admin API's own text is “The search could not run right now. Try again.”

## serve_breaks_assistants

The error code `serve_breaks_assistants` comes with HTTP status 409. The admin UI shows “Assistants that use the skill would break with this version. See the list.” The admin API's own text is “Assistants that use the skill would break with this version.”

The cross-rules that answer with `serve_breaks_assistants`: [V18](v-rules.md#v18-skill-versions-and-serving).

## settings_model_residency

The error code `settings_model_residency` comes with HTTP status 409. The admin UI shows “The model {model} cannot be used for {setting}: it is not a {kind} model the AI gateway offers at {ceiling}.” The admin API's own text is “The model {model} cannot be used for {setting}: it is not a {kind} model the gateway serves at {ceiling}.”

The cross-rules that answer with `settings_model_residency`: [V32](v-rules.md#v32-platform-model-settings).

## setup_attempts_exhausted

The error code `setup_attempts_exhausted` comes with HTTP status 429. The admin UI shows “Too many setup code attempts. Wait a minute and try again.” The admin API's own text is “Too many setup code attempts. Wait a minute and try again.”

## setup_code_invalid

The error code `setup_code_invalid` comes with HTTP status 400. The admin UI shows “The setup code is not right. Check it in the output of the kalla-admin container and try again.” The admin API's own text is “The setup code is not right.”

## setup_session_required

The error code `setup_session_required` comes with HTTP status 401. The admin UI shows “Enter the setup code first.” The admin API's own text is “Enter the setup code first.”

## setup_test_refused

The error code `setup_test_refused` comes with HTTP status 400. The admin UI shows “The test sign-in could not start ({reason}).” The admin API's own text is “The test sign-in could not start ({reason}).”

## setup_test_required

The error code `setup_test_required` comes with HTTP status 409. The admin UI shows “Saving needs a passed test sign-in by a platform admin with exactly these values ({reason}).” The admin API's own text is “Saving needs a passed test sign-in by a platform admin with exactly these values ({reason}).”

## sign_in_not_configured

The error code `sign_in_not_configured` comes with HTTP status 409. The admin UI shows “Sign-in is not set up yet. Contact the platform team.” The admin API's own text is “Sign-in is not set up yet.”

## site_profile_change_pending

The error code `site_profile_change_pending` comes with HTTP status 409. The admin UI shows “An earlier change to this profile has not finished yet. Wait a moment, reload the page and try again.” The admin API's own text is “An earlier change to this site profile has not finished yet. Try again in a moment.”

## site_profile_invalid

The error code `site_profile_invalid` comes with HTTP status 400. The admin UI shows “The site profile field {field} is not valid: {problem}” The admin API's own text is “The site profile field {field} is invalid: {problem}”

## site_profile_no_previous_version

The error code `site_profile_no_previous_version` comes with HTTP status 409. The admin UI shows “There is no version to go back to: either no other version has been in use, or it is not known which was. A version in the history can still be restored by its number.” The admin API's own text is “The site profile has no recorded previous version to go back to. Name the version to restore.”

## site_profile_not_proposed

The error code `site_profile_not_proposed` comes with HTTP status 409. The admin UI shows “This version is no longer a proposal. Reload to see what it is now.” The admin API's own text is “Only a proposed version can be approved or rejected.”

## site_profile_version_applied

The error code `site_profile_version_applied` comes with HTTP status 400. The admin UI shows “That version is already in use.” The admin API's own text is “That version is already applied.”

## skill_below_link

The error code `skill_below_link` comes with HTTP status 409. The admin UI shows “The skill’s level is below what a linked tool returns ({level}). Raise the skill’s level or remove the tool.” The admin API's own text is “The skill's level is below what a linked tool returns ({level}).”

The cross-rules that answer with `skill_below_link`: [V4](v-rules.md#v4-assistant-level--every-linked-skill-skill-level--its-tools-result-level).

## skill_bodies_too_long

The error code `skill_bodies_too_long` comes with HTTP status 409. The admin UI shows “The skills’ instructions are too long for an assistant without tools ({tokens} estimated tokens, at most 6,000). Remove a skill or shorten one.” The admin API's own text is “The skills' instructions are too long for an assistant without tools ({tokens} estimated tokens, at most 6,000).”

The cross-rules that answer with `skill_bodies_too_long`: [V12](v-rules.md#v12-skills-and-direct-tools-per-assistant).

## skill_format

The error code `skill_format` comes with HTTP status 400. The admin UI shows “The skill breaks a format rule: {rule}.” The admin API's own text is “The skill breaks a format rule: {rule}.”

## skill_not_shared

The error code `skill_not_shared` comes with HTTP status 409. The admin UI shows “A skill belongs to another department and is not shared with this one.” The admin API's own text is “A skill belongs to another department and is not shared with this one.”

The cross-rules that answer with `skill_not_shared`: [V12](v-rules.md#v12-skills-and-direct-tools-per-assistant).

## skill_shared_in_use

The error code `skill_shared_in_use` comes with HTTP status 409. The admin UI shows “Assistants of the departments you remove use the skill. Remove the skill from them first.” The admin API's own text is “Assistants of the departments you remove use the skill. Remove the skill from them first.”

## skill_tests_too_few

The error code `skill_tests_too_few` comes with HTTP status 409. The admin UI shows “Add at least 5 test questions before publishing, one of them a question the skill should not answer.” The admin API's own text is “A skill needs at least 5 test questions, one of them a question the skill should not answer, before it is published.”

## skill_version_not_servable

The error code `skill_version_not_servable` comes with HTTP status 409. The admin UI shows “Version {version} cannot be served.” The admin API's own text is “Version {version} cannot be served.”

## skill_version_served

The error code `skill_version_served` comes with HTTP status 409. The admin UI shows “Version {version} is served. Serve another version before retiring it.” The admin API's own text is “Version {version} is served. Serve another version before retiring it.”

## slug_taken

The error code `slug_taken` comes with HTTP status 400. The admin UI shows “The short name {slug} is already in use. Try {suggestion}.” The admin API's own text is “The short name {slug} is already used. Try {suggestion}.”

## source_above_collection

The error code `source_above_collection` comes with HTTP status 400. The admin UI shows “A source cannot have a higher information class than its knowledge base {collection} ({level}).” The admin API's own text is “A source cannot have a higher level than its collection {collection} ({level}).”

The cross-rules that answer with `source_above_collection`: [V1](v-rules.md#v1-source-level--its-collections-level).

## source_already_closed

The error code `source_already_closed` comes with HTTP status 409. The admin UI shows “This source is already marked as a website that isn’t open to everyone.” The admin API's own text is “This source is already marked as a website that isn't open to everyone.”

## source_not_closed

The error code `source_not_closed` comes with HTTP status 409. The admin UI shows “This website is open to everyone, so it needs no approval.” The admin API's own text is “This website is open to everyone, so it needs no approval.”

The cross-rules that answer with `source_not_closed`: [V42](v-rules.md#v42-the-approval-of-a-closed-source).

## source_not_pausable

The error code `source_not_pausable` comes with HTTP status 409. The admin UI shows “An upload source has no schedule to pause.” The admin API's own text is “An upload source has no schedule to pause.”

## source_not_website

The error code `source_not_website` comes with HTTP status 409. The admin UI shows “Only a website or an address list can be marked as not open to everyone.” The admin API's own text is “Only a website or an address list can be marked as not open to everyone.”

## source_paused

The error code `source_paused` comes with HTTP status 409. The admin UI shows “The source is paused. Resume it first.” The admin API's own text is “The source is paused. Resume it first.”

## source_settings_invalid

The error code `source_settings_invalid` comes with HTTP status 400. The admin UI shows “The source setting {field} is not valid: {problem}” The admin API's own text is “The source setting {field} is invalid: {problem}”

The cross-rules that answer with `source_settings_invalid`: [V25](v-rules.md#v25-source-settings).

## sync_failed

The error code `sync_failed` comes with HTTP status 502. The admin UI shows “The sync with the AI gateway failed ({error}). The organisation fetched last time is kept.” The admin API's own text is “The sync with the AI gateway failed ({error}). The last synced data is kept.”

## sync_off

The error code `sync_off` comes with HTTP status 409. The admin UI shows “The sync with the AI gateway is not set up. Contact the platform team.” The admin API's own text is “The sync with the AI gateway is not configured.”

## template_unsupported

The error code `template_unsupported` comes with HTTP status 400. The admin UI shows “There is no processing for the source type {type} that the running workers support.” The admin API's own text is “There is no pipeline for the source type {type} that the running workers support.”

The cross-rules that answer with `template_unsupported`: [V24](v-rules.md#v24-pipeline-parameters-and-template).

## test_answer_failed

The error code `test_answer_failed` comes with HTTP status 502. The admin UI shows “The model could not answer the test question ({reason}). Try again.” The admin API's own text is “The model could not answer the test question ({reason}). Try again.”

## test_assistant_unavailable

The error code `test_assistant_unavailable` comes with HTTP status 503. The admin UI shows “{reason}” The admin API's own text is “{reason}”

## test_budget_exceeded

The error code `test_budget_exceeded` comes with HTTP status 402. The admin UI shows “{reason}” The admin API's own text is “{reason}”

## test_question_document_unlinked

The error code `test_question_document_unlinked` comes with HTTP status 409. The admin UI shows “The expected document is not in a knowledge base the assistant uses.” The admin API's own text is “The expected document is not in a knowledge base the assistant uses.”

The cross-rules that answer with `test_question_document_unlinked`: [V33](v-rules.md#v33-assistant-test-questions).

## test_question_invalid

The error code `test_question_invalid` comes with HTTP status 409. The admin UI shows “The test question is not valid: {rule}.” The admin API's own text is “The test question is not valid: {rule}.”

The cross-rules that answer with `test_question_invalid`: [V33](v-rules.md#v33-assistant-test-questions).

## test_run_running

The error code `test_run_running` comes with HTTP status 409. The admin UI shows “The test questions are already running. Wait for that run to finish.” The admin API's own text is “The test questions are already running. Wait for that run to finish.”

## test_runs_waiting

The error code `test_runs_waiting` comes with HTTP status 429. The admin UI shows “You already have 3 test-question runs waiting or running. Start another when one has finished.” The admin API's own text is “You already have 3 test-question runs waiting or running. Start another when one has finished.”

## too_many_collections

The error code `too_many_collections` comes with HTTP status 409. The admin UI shows “An assistant can use at most 20 knowledge bases.” The admin API's own text is “An assistant can use at most 20 knowledge banks.”

The cross-rules that answer with `too_many_collections`: [V11](v-rules.md#v11-collection-links-and-topics-per-assistant).

## too_many_skills

The error code `too_many_skills` comes with HTTP status 409. The admin UI shows “An assistant can use at most 20 skills.” The admin API's own text is “An assistant can use at most 20 skills.”

The cross-rules that answer with `too_many_skills`: [V12](v-rules.md#v12-skills-and-direct-tools-per-assistant).

## too_many_tools

The error code `too_many_tools` comes with HTTP status 409. The admin UI shows “An assistant can link at most 20 tools directly.” The admin API's own text is “An assistant can link at most 20 tools directly.”

The cross-rules that answer with `too_many_tools`: [V12](v-rules.md#v12-skills-and-direct-tools-per-assistant).

## tool_change_breaks_assistants

The error code `tool_change_breaks_assistants` comes with HTTP status 409. The admin UI shows “Assistants that use the tool would break with this change. See the list.” The admin API's own text is “Assistants that use the tool would break with this change.”

## tool_clearance

The error code `tool_clearance` comes with HTTP status 409. The admin UI shows “A tool server may not receive conversations at the assistant’s level.” The admin API's own text is “A tool server may not receive conversations at the assistant's level.”

The cross-rules that answer with `tool_clearance`: [V5](v-rules.md#v5-tool-server-clearance).

## tool_definition_superseded

The error code `tool_definition_superseded` comes with HTTP status 409. The admin UI shows “The definition is older than the approved one and cannot be approved again.” The admin API's own text is “The definition is older than the approved one and cannot be approved again.”

## tool_grant_in_use

The error code `tool_grant_in_use` comes with HTTP status 409. The admin UI shows “Assistants or skills of the department use the tool. Remove the tool from them first.” The admin API's own text is “Assistants or skills of the department use the tool. Remove the tool from them first.”

## tool_grant_missing

The error code `tool_grant_missing` comes with HTTP status 409. The admin UI shows “A linked tool is not available to the department. Ask the platform team for a grant, or remove the tool.” The admin API's own text is “A tool is not available to the department.”

The cross-rules that answer with `tool_grant_missing`: [V19](v-rules.md#v19-skill-tool-grants).

## tool_not_approved

The error code `tool_not_approved` comes with HTTP status 409. The admin UI shows “The tool has no approved definition yet. It needs both approvals first.” The admin API's own text is “The tool has no approved definition yet.”

## tool_not_granted

The error code `tool_not_granted` comes with HTTP status 409. The admin UI shows “A linked tool is not active or not available to the assistant’s department. Remove it, or ask a platform admin for a grant.” The admin API's own text is “A linked tool is not active or not available to the assistant's department.”

The cross-rules that answer with `tool_not_granted`: [V12](v-rules.md#v12-skills-and-direct-tools-per-assistant).

## tool_result_level

The error code `tool_result_level` comes with HTTP status 409. The admin UI shows “A tool server returns data above the assistant’s level.” The admin API's own text is “A tool server returns data above the assistant's level.”

The cross-rules that answer with `tool_result_level`: [V6](v-rules.md#v6-every-reachable-tool-servers-result-level--assistant-level).

## toolserver_rule

The error code `toolserver_rule` comes with HTTP status 400. The admin UI shows “The tool server breaks a platform rule: {rule}.” The admin API's own text is “The tool server breaks a platform rule: {rule}.”

The cross-rules that answer with `toolserver_rule`: [V22](v-rules.md#v22-tool-server-registration).

## toolserver_unreachable

The error code `toolserver_unreachable` comes with HTTP status 502. The admin UI shows “The tool server could not be reached ({reason}). Check its address and that it is running.” The admin API's own text is “The tool server could not be reached ({reason}).”

## topic_invalid

The error code `topic_invalid` comes with HTTP status 409. The admin UI shows “A topic is invalid. Use at most 20 topics per knowledge base, each in lower case letters, digits and hyphens.” The admin API's own text is “A topic is invalid: at most 20 per knowledge bank, each lower case letters, digits and hyphens, at most 50 characters.”

The cross-rules that answer with `topic_invalid`: [V11](v-rules.md#v11-collection-links-and-topics-per-assistant).

## turn_in_progress

The error code `turn_in_progress` comes with HTTP status 409. The admin UI shows “The previous question in this chat is still being answered. Wait for it, then ask again.” The admin API's own text is “The previous question in this conversation is still being answered.”

## upload_batch_committed

The error code `upload_batch_committed` comes with HTTP status 409. The admin UI shows “The batch has already been saved with other files.” The admin API's own text is “The batch has already been committed with other files.”

## upload_batch_too_large

The error code `upload_batch_too_large` comes with HTTP status 400. The admin UI shows “A batch holds 1 to 100 files and at most 500 MB.” The admin API's own text is “A batch holds 1 to 100 files and at most 500 MB.”

## upload_file_exists

The error code `upload_file_exists` comes with HTTP status 409. The admin UI shows “File {n} of the batch has already been sent.” The admin API's own text is “File {n} of the batch has already been sent.”

## upload_file_missing

The error code `upload_file_missing` comes with HTTP status 400. The admin UI shows “File {n} has not been uploaded to the batch.” The admin API's own text is “File {n} has not been uploaded to the batch.”

## upload_too_large

The error code `upload_too_large` comes with HTTP status 413. The admin UI shows “The file is larger than {mb} MB.” The admin API's own text is “The file is larger than {mb} MB.”

## upload_type_refused

The error code `upload_type_refused` comes with HTTP status 415. The admin UI shows “Files of the type {extension} cannot be uploaded.” The admin API's own text is “Files of type {extension} cannot be uploaded.”

## version_link_missing

The error code `version_link_missing` comes with HTTP status 409. The admin UI shows “The assistant refers to something that is missing: {link}.” The admin API's own text is “The assistant refers to something that is missing: {link}.”

The cross-rules that answer with `version_link_missing`: [V34](v-rules.md#v34-publish-and-restore-resolve).

## version_not_increasing

The error code `version_not_increasing` comes with HTTP status 409. The admin UI shows “The version must be greater than every existing version ({latest}).” The admin API's own text is “The version must be greater than every existing version ({latest}).”

The cross-rules that answer with `version_not_increasing`: [V18](v-rules.md#v18-skill-versions-and-serving).

## version_not_restorable

The error code `version_not_restorable` comes with HTTP status 409. The admin UI shows “Version {number} is the draft or the published version and cannot be restored.” The admin API's own text is “Version {number} is the draft or the published version and cannot be restored.”

## version_not_rollbackable

The error code `version_not_rollbackable` comes with HTTP status 409. The admin UI shows “Only an earlier published version can be restored.” The admin API's own text is “Only an earlier published version can be restored.”

## write_tool_refused

The error code `write_tool_refused` comes with HTTP status 409. The admin UI shows “Write tools are not enabled. Only a tool marked read-only and not destructive can be approved or allowed.” The admin API's own text is “Write tools are not enabled. Only a tool marked read-only and not destructive can be approved or allowed.”
