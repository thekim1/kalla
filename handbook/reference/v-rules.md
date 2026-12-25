---
title: Cross-rules (V-rules)
kind: reference
policy: read
topics: [errors, validation]
also: [validation rule, V-rule, regel, regler, valideringsregel, kontroll, publiceringsregel]
since: 0.13.0
generated: true
sources: [plans/admin/design.md, contracts/admin/v1/error-codes.json, src/admin-ui/src/utils/messages.ts]
---

# Cross-rules (V-rules)

The checks across objects that the admin API runs on save and publish, and the messages they answer with.

## What is a cross-rule?

A cross-rule (V1, V2 and so on) is a check the admin API runs across objects when one of them is saved or published, such as a source's information class against its knowledge base's. A refusal names every object that breaks the rule. On an assistant's draft a broken rule is a warning, and publishing or restoring the version is refused until it holds. The numbers stay stable, so a retired rule leaves a gap.

## V1: Source level ≤ its collection's level

Cross-rule V1, “Source level ≤ its collection's level”, is checked on: source save; collection level lowered. When it fails, the admin UI shows:

- [`source_above_collection`](error-codes.md#source_above_collection) (HTTP 400): “A source cannot have a higher information class than its knowledge base {collection} ({level}).”

## V2: Lowering a collection's level

Cross-rule V2, “Lowering a collection's level”, is checked on: collection save. When it fails, the admin UI shows:

- [`collection_level_conflict`](error-codes.md#collection_level_conflict) (HTTP 409): “The knowledge base cannot be lowered to {level}: a source has a higher information class.”

## V3: Assistant level covers its collections

Cross-rule V3, “Assistant level covers its collections”, is checked on: assistant save; publish; collection level raised. When it fails, the admin UI shows:

- [`assistant_below_collection`](error-codes.md#assistant_below_collection) (HTTP 409): “The assistant’s information class is lower than the knowledge base {collection} ({level}). Raise the assistant’s class or remove the knowledge base.”

## V4: Assistant level ≥ every linked skill; skill level ≥ its tools' result level

Cross-rule V4, “Assistant level ≥ every linked skill; skill level ≥ its tools' result level”, is checked on: skill draft/serve; tool server result level. When it fails, the admin UI shows:

- [`assistant_below_skill`](error-codes.md#assistant_below_skill) (HTTP 409): “The assistant’s level is below a linked skill ({level}). Raise the assistant’s level or remove the skill.”
- [`skill_below_link`](error-codes.md#skill_below_link) (HTTP 409): “The skill’s level is below what a linked tool returns ({level}). Raise the skill’s level or remove the tool.”

## V5: Tool server clearance

Cross-rule V5, “Tool server clearance”, is checked on: publish; level or audience save; skill serve; server edit. When it fails, the admin UI shows:

- [`tool_clearance`](error-codes.md#tool_clearance) (HTTP 409): “A tool server may not receive conversations at the assistant’s level.”

## V6: Every reachable tool server's result level ≤ assistant level

Cross-rule V6, “Every reachable tool server's result level ≤ assistant level”, is checked on: as V5. When it fails, the admin UI shows:

- [`tool_result_level`](error-codes.md#tool_result_level) (HTTP 409): “A tool server returns data above the assistant’s level.”

## V7: An audience client's ceiling ≥ assistant level (else the assistant is invisible to it)

Cross-rule V7, “An audience client's ceiling ≥ assistant level (else the assistant is invisible to it)”, is checked on: audience save; client ceiling lowered; assistant level raised. When it fails, the admin UI shows:

- [`audience_above_ceiling`](error-codes.md#audience_above_ceiling) (HTTP 409): “An app cannot reach an assistant or a knowledge base with the information class {level}.”

## V8: Residency

Cross-rule V8, “Residency”, is checked on: publish; level save; audience save; model sync changed residency (warning on Overview; chat checks per call). When it fails, the admin UI shows:

- [`model_residency`](error-codes.md#model_residency) (HTTP 409): “The model {model} cannot be used at the level’s ceiling {ceiling}.”
- [`model_not_listed`](error-codes.md#model_not_listed) (HTTP 409): “The AI gateway does not offer {model} at {ceiling} right now. Try again later.”
- [`gateway_unavailable`](error-codes.md#gateway_unavailable) (HTTP 503): “The AI gateway could not be reached to check the model. Try again.”
- [`gateway_key_missing`](error-codes.md#gateway_key_missing) (HTTP 503): “No AI gateway key is set up for {ceiling}, so {model} cannot be checked there. Contact the platform administrator.”

## V9: Sensitive assistants only for clients without history

Cross-rule V9, “Sensitive assistants only for clients without history”, is checked on: audience save; policy change. When it fails, the admin UI shows:

- [`client_stores_history`](error-codes.md#client_stores_history) (HTTP 409): “An assistant with the class Sensitive cannot be offered in an app that saves chat history.”

## V10: History mode and retention per level

Cross-rule V10, “History mode and retention per level”, is checked on: assistant save; policy tightened (lists assistants). When it fails, the admin UI shows:

- [`retention_outside_policy`](error-codes.md#retention_outside_policy) (HTTP 409): “The information class {level} allows history {modes} and at most {maxDays} days.”

## V11: Collection links and topics per assistant

Cross-rule V11, “Collection links and topics per assistant”, is checked on: publish; sharing narrowed. When it fails, the admin UI shows:

- [`too_many_collections`](error-codes.md#too_many_collections) (HTTP 409): “An assistant can use at most 20 knowledge bases.”
- [`collection_not_shared`](error-codes.md#collection_not_shared) (HTTP 409): “A knowledge base belongs to another department and is not shared with yours.”
- [`topic_invalid`](error-codes.md#topic_invalid) (HTTP 409): “A topic is invalid. Use at most 20 topics per knowledge base, each in lower case letters, digits and hyphens.”

## V12: Skills and direct tools per assistant

Cross-rule V12, “Skills and direct tools per assistant”, is checked on: publish; skill serve; share list narrowed; a directly linked tool's grant revoked or the tool disabled. When it fails, the admin UI shows:

- [`too_many_tools`](error-codes.md#too_many_tools) (HTTP 409): “An assistant can link at most 20 tools directly.”
- [`tool_not_granted`](error-codes.md#tool_not_granted) (HTTP 409): “A linked tool is not active or not available to the assistant’s department. Remove it, or ask a platform admin for a grant.”
- [`too_many_skills`](error-codes.md#too_many_skills) (HTTP 409): “An assistant can use at most 20 skills.”
- [`skill_not_shared`](error-codes.md#skill_not_shared) (HTTP 409): “A skill belongs to another department and is not shared with this one.”
- [`skill_bodies_too_long`](error-codes.md#skill_bodies_too_long) (HTTP 409): “The skills’ instructions are too long for an assistant without tools ({tokens} estimated tokens, at most 6,000). Remove a skill or shorten one.”

## V13: Lethal trifecta false — a hard refusal, no acceptance in P2

Cross-rule V13, “Lethal trifecta false — a hard refusal, no acceptance in P2”, is checked on: publish; skill serve; tool approval/grant; `ContainsThirdPartyText` changed. When it fails, the admin UI shows:

- [`lethal_trifecta`](error-codes.md#lethal_trifecta) (HTTP 409): “The assistant would combine non-public data, text from others and a way to send data out. Remove a knowledge base or a tool.”

## V14: Assistants that use tools

Cross-rule V14, “Assistants that use tools”, is checked on: publish; skill serve (it can switch an assistant to tools); settings change. When it fails, the admin UI shows:

- [`model_no_tools`](error-codes.md#model_no_tools) (HTTP 409): “The model {model} cannot use tools. Choose a model that can.”
- [`price_unknown`](error-codes.md#price_unknown) (HTTP 409): “The model {model} has no known price, so the cost of tool calls cannot be limited. Ask the platform team.”
- [`limit_above_default`](error-codes.md#limit_above_default) (HTTP 403): “Only a platform admin can raise {field} above the default.”
- [`limit_above_cap`](error-codes.md#limit_above_cap) (HTTP 409): “{field} is above the platform’s hard cap.”

## V15: Not-found texts and links

Cross-rule V15, “Not-found texts and links”, is checked on: publish; allow-list narrowed. When it fails, the admin UI shows:

- [`link_host_not_allowed`](error-codes.md#link_host_not_allowed) (HTTP 409): “A link must be https to an allowed site, and at most 5 links.”

## V16: Retrieval settings ranges

Cross-rule V16, “Retrieval settings ranges”, is checked on: collection settings save. When it fails, the admin UI shows:

- [`retrieval_settings_invalid`](error-codes.md#retrieval_settings_invalid) (HTTP 400): “The search setting {field} must be {expected}.”

## V17: Query step ranges

Cross-rule V17, “Query step ranges”, is checked on: publish; model sync; model limits edited; chat settings saved. When it fails, the admin UI shows:

- [`query_steps_invalid`](error-codes.md#query_steps_invalid) (HTTP 409): “The setting {field} has an invalid value: use a whole number within the allowed range, or true/false for a switch.”

## V18: Skill versions and serving

Cross-rule V18, “Skill versions and serving”, is checked on: skill publish/serve/rollback. When it fails, the admin UI shows:

- [`version_not_increasing`](error-codes.md#version_not_increasing) (HTTP 409): “The version must be greater than every existing version ({latest}).”
- [`gate_not_finished`](error-codes.md#gate_not_finished) (HTTP 409): “Version {version} is still being tested. Serve it when its report is ready.”
- [`serve_breaks_assistants`](error-codes.md#serve_breaks_assistants) (HTTP 409): “Assistants that use the skill would break with this version. See the list.”

## V19: Skill tool grants

Cross-rule V19, “Skill tool grants”, is checked on: skill draft; grant revoked (lists skills); share list widened. When it fails, the admin UI shows:

- [`tool_grant_missing`](error-codes.md#tool_grant_missing) (HTTP 409): “A linked tool is not available to the department. Ask the platform team for a grant, or remove the tool.”

## V22: Tool server registration

Cross-rule V22, “Tool server registration”, is checked on: server save; approval; pre-registration. When it fails, the admin UI shows:

- [`toolserver_rule`](error-codes.md#toolserver_rule) (HTTP 400): “The tool server breaks a platform rule: {rule}.”
- [`same_approver`](error-codes.md#same_approver) (HTTP 409): “The two approvals must come from two different people. Ask someone else to give the other one.”

## V23: Keys and their scopes

Cross-rule V23, “Keys and their scopes”, is checked on: key save; assistant level raised (lists `pk` keys). When it fails, the admin UI shows:

- [`key_scope_invalid`](error-codes.md#key_scope_invalid) (HTTP 400): “A key can only be limited to assistants and knowledge bases in the team’s department.”

## V24: Pipeline parameters and template

Cross-rule V24, “Pipeline parameters and template”, is checked on: parameters save; publish; template version change. When it fails, the admin UI shows:

- [`pipeline_params_invalid`](error-codes.md#pipeline_params_invalid) (HTTP 400): “The setting {param} does not work for this processing: {message}”
- [`template_unsupported`](error-codes.md#template_unsupported) (HTTP 400): “There is no processing for the source type {type} that the running workers support.”

## V25: Source settings

Cross-rule V25, “Source settings”, is checked on: source save. When it fails, the admin UI shows:

- [`source_settings_invalid`](error-codes.md#source_settings_invalid) (HTTP 400): “The source setting {field} is not valid: {problem}”
- [`impact_not_confirmed`](error-codes.md#impact_not_confirmed) (HTTP 409): “The change affects which documents the source holds. Check the impact and confirm.”

## V26: Reasons for PII clears and conversation access

Cross-rule V26, “Reasons for PII clears and conversation access”, is checked on: the action. When it fails, the admin UI shows:

- [`reason_too_short`](error-codes.md#reason_too_short) (HTTP 400): “The reason must be at least {min} characters.”
- [`not_in_scope`](error-codes.md#not_in_scope) (HTTP 400): “That department is not one of yours.”

## V28: Deletion decisions

Cross-rule V28, “Deletion decisions”, is checked on: confirm/reject. When it fails, the admin UI shows:

- [`deletion_superseded`](error-codes.md#deletion_superseded) (HTTP 409): “The deletion proposal no longer applies. Open the source’s latest run.”

## V29: Data protection and history modes

Cross-rule V29, “Data protection and history modes”, is checked on: policy save. When it fails, the admin UI shows:

- [`policy_rule`](error-codes.md#policy_rule) (HTTP 400): “The data protection setting breaks a rule: {rule}”

## V32: Platform model settings

Cross-rule V32, “Platform model settings”, is checked on: settings save; model sync changed residency. When it fails, the admin UI shows:

- [`settings_model_residency`](error-codes.md#settings_model_residency) (HTTP 409): “The model {model} cannot be used for {setting}: it is not a {kind} model the AI gateway offers at {ceiling}.”
- [`model_not_listed`](error-codes.md#model_not_listed) (HTTP 409): “The AI gateway does not offer {model} at {ceiling} right now. Try again later.”
- [`gateway_unavailable`](error-codes.md#gateway_unavailable) (HTTP 503): “The AI gateway could not be reached to check the model. Try again.”

## V33: Assistant test questions

Cross-rule V33, “Assistant test questions”, is checked on: test-question save. When it fails, the admin UI shows:

- [`test_question_invalid`](error-codes.md#test_question_invalid) (HTTP 409): “The test question is not valid: {rule}.”
- [`test_question_document_unlinked`](error-codes.md#test_question_document_unlinked) (HTTP 409): “The expected document is not in a knowledge base the assistant uses.”

## V34: Publish and restore resolve

Cross-rule V34, “Publish and restore resolve”, is checked on: publish; restore. When it fails, the admin UI shows:

- [`version_link_missing`](error-codes.md#version_link_missing) (HTTP 409): “The assistant refers to something that is missing: {link}.”
- [`assistant_contact_missing`](error-codes.md#assistant_contact_missing) (HTTP 409): “Add a description and a contact before you publish.”
- [`draft_base_changed`](error-codes.md#draft_base_changed) (HTTP 409): “The draft is based on an older version than the published one. Confirm to publish it anyway.”

## V35: Narrowing a collection's sharing

Cross-rule V35, “Narrowing a collection's sharing”, is checked on: sharing save. When it fails, the admin UI shows:

- [`collection_shared_in_use`](error-codes.md#collection_shared_in_use) (HTTP 409): “Assistants of other departments use this knowledge base. They would lose it, so the sharing cannot be narrowed.”

## V36: General knowledge on a public assistant

Cross-rule V36, “General knowledge on a public assistant”, is checked on: draft save (warning); publish; restore; level change. When it fails, the admin UI shows:

- [`general_knowledge_public_unconfirmed`](error-codes.md#general_knowledge_public_unconfirmed) (HTTP 409): “General knowledge ({generalKnowledge}) on a public assistant is not recommended: the public may get general answers that are wrong for your organisation. Confirm to go ahead.”

## V37: Host politeness profiles

Cross-rule V37, “Host politeness profiles”, is checked on: settings save. When it fails, the admin UI shows:

- [`crawl_politeness_invalid`](error-codes.md#crawl_politeness_invalid) (HTTP 400): “The politeness setting {field} for {host} is not valid: {problem}”

## V38: Chat prompt texts

Cross-rule V38, “Chat prompt texts”, is checked on: settings save. When it fails, the admin UI shows:

- [`prompt_text_invalid`](error-codes.md#prompt_text_invalid) (HTTP 400): “The prompt text {field} cannot be saved: {problem}.”

## V39: Gateway key

Cross-rule V39, “Gateway key”, is checked on: object save (key, level, audience); draft save; publish; restore; key sync. When it fails, the admin UI shows:

- [`gateway_key_invalid`](error-codes.md#gateway_key_invalid) (HTTP 409): “The AI gateway key {key} cannot be used ({reason}). Choose an active key of this department.”
- [`gateway_key_residency`](error-codes.md#gateway_key_residency) (HTTP 409): “The AI gateway key {key} allows no residency within {ceiling}. Choose a key that may run at this information class.”
- [`gateway_key_model`](error-codes.md#gateway_key_model) (HTTP 409): “The AI gateway key {key} does not allow every model this uses.”
- [`gateway_key_model_residency`](error-codes.md#gateway_key_model_residency) (HTTP 409): “The AI gateway key {key} reaches {model} only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).”
- [`gateway_key_embedding_residency`](error-codes.md#gateway_key_embedding_residency) (HTTP 409): “The AI gateway key {key} reaches {model}, the knowledge base’s embedding model, only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).”
- [`gateway_key_required`](error-codes.md#gateway_key_required) (HTTP 409): “No AI gateway key is chosen. Choose one under Edit name and contact: the assistant can’t be published without one, and until then its calls are charged to the platform’s owner team.”
- [`gateway_key_system_prompt`](error-codes.md#gateway_key_system_prompt) (HTTP 409): “The AI gateway key {key} adds its team’s system prompt to every call, which changes the assistant’s prompts.”
- [`gateway_unavailable`](error-codes.md#gateway_unavailable) (HTTP 503): “The AI gateway could not be reached to check the model. Try again.”

## V40: The level of a closed source

Cross-rule V40, “The level of a closed source”, is checked on: the mark; source save; collection save; by the database on every write. When it fails, the admin UI shows:

- [`closed_never_public`](error-codes.md#closed_never_public) (HTTP 400): “This website isn’t open to everyone, so its content can’t be public. Choose Internal or higher for the source and its knowledge base.”
- [`closed_level_lowered`](error-codes.md#closed_level_lowered) (HTTP 400): “Some of the content comes from a website that isn’t open to everyone, so the information class can’t be lowered.”
- [`closed_fetched_lower`](error-codes.md#closed_fetched_lower) (HTTP 409): “Pages of this source are still stored with a lower information class, such as Public. If the source is Public, raise its information class first: its pages are then fetched again, and it can be marked when none is left with the old class. Deleted pages are left for 14 days.”
- [`closed_fetching_again`](error-codes.md#closed_fetching_again) (HTTP 409): “The source’s pages are being fetched again with its new information class. Try again when the source’s page no longer says that documents are stored with the old one.”

## V41: The answers that mark a source closed

Cross-rule V41, “The answers that mark a source closed”, is checked on: the mark; source create; source save (a new host). When it fails, the admin UI shows:

- [`closed_readers_some`](error-codes.md#closed_readers_some) (HTTP 400): “Källa can’t limit an assistant to some departments yet, so it can’t use these pages. Choose pages that everyone who works here can read.”
- [`closed_readers_mixed`](error-codes.md#closed_readers_mixed) (HTTP 400): “Källa can’t follow different access rights for different pages. Narrow the source to pages that the same people can read.”
- [`closed_not_confirmed`](error-codes.md#closed_not_confirmed) (HTTP 400): “Tick the box to confirm.”
- [`closed_manage_only`](error-codes.md#closed_manage_only) (HTTP 403): “Only a department administrator can add a website that isn’t open to everyone.”
- [`closed_host_manage_only`](error-codes.md#closed_host_manage_only) (HTTP 403): “Only a department administrator can add another website ({host}) to a source that isn’t open to everyone.”

## V42: The approval of a closed source

Cross-rule V42, “The approval of a closed source”, is checked on: sync, preflight and preview start; each read of a preview or a document's text; the approval; source save. When it fails, the admin UI shows:

- [`closed_not_approved`](error-codes.md#closed_not_approved) (HTTP 409): “This website isn’t open to everyone, and no approval of it is in force. Nothing is fetched from it until a platform administrator approves it.”
- [`closed_approval_in_force`](error-codes.md#closed_approval_in_force) (HTTP 409): “The website is approved. End the approval, and choose there to take the pages out of the answers at once.”
- [`closed_withheld`](error-codes.md#closed_withheld) (HTTP 409): “The pages of this website are out of the answers, so their text isn’t shown here either. It is shown again when a platform administrator approves the website.”
- [`closed_preview_manage_only`](error-codes.md#closed_preview_manage_only) (HTTP 403): “This website isn’t open to everyone. Only an administrator of its department can check or preview it.”
- [`host_in_use`](error-codes.md#host_in_use) (HTTP 409): “Other sources fetch {host} and would stop. Read which ones, and confirm.”
- [`host_reserved`](error-codes.md#host_reserved) (HTTP 409): “{host} belongs to a website that isn’t open to everyone, so only the sources approved for it can fetch it. Ask a platform administrator.”
- [`source_not_closed`](error-codes.md#source_not_closed) (HTTP 409): “This website is open to everyone, so it needs no approval.”
