namespace Kalla.Domain.Admin;

/// <summary>
/// A machine-readable admin error (admin design §4.2): the API answers in English with <see cref="Code"/> as the problem's
/// <c>code</c> (or in <c>errorCodes</c> for a field), and the admin UI shows its Swedish text for the code from
/// <c>messages.ts</c>. <see cref="Message"/> may hold <c>{param}</c> placeholders filled from the problem's <c>params</c>.
/// </summary>
public sealed record AdminErrorCode(string Code, int Status, string Message);

/// <summary>
/// Every admin error code. Exported as <c>contracts/admin/v1/error-codes.json</c>; CI checks that the admin UI has a
/// Swedish text for each.
/// </summary>
public static class AdminErrorCodes
{
    /// <summary>
    /// A proposed change that is not the caller's to confirm any more: confirmed or rejected already, expired after five minutes,
    /// replaced by a newer proposal, or of another session or user (admin design §18.11).
    /// </summary>
    public static AdminErrorCode ActionGone { get; } = new("action_gone", 404, "This proposal can no longer be applied. Ask the assistant again.");

    /// <summary>The admin assistant is off: <c>Settings.AdminAssistant</c> has no model or no ceiling (admin design §18.6).</summary>
    public static AdminErrorCode AdminAssistantOff { get; } = new("admin_assistant_off", 409, "The admin assistant is off. A platform admin turns it on by choosing its model and ceiling.");

    /// <summary>
    /// A confirmation while <c>Settings.AdminAssistant.Writes</c> is off (or the assistant is off): nothing runs (admin design §18.11).
    /// </summary>
    public static AdminErrorCode AdminAssistantWritesOff { get; } = new("admin_assistant_writes_off", 409,
        "The admin assistant cannot make changes now. A platform admin turns its changes on under Settings.");

    /// <summary>A field only platform admins may change.</summary>
    public static AdminErrorCode AdminOnly { get; } = new("admin_only", 403, "Only a platform administrator can change this.");

    /// <summary>A unique constraint refused the change (23505).</summary>
    public static AdminErrorCode AlreadyExists { get; } = new("already_exists", 409, "Something with the same name or key already exists.");

    /// <summary>V3: an assistant's level is below the collection <c>{collection}</c> at <c>{level}</c>; <c>affected</c> lists the assistants.</summary>
    public static AdminErrorCode AssistantBelowCollection { get; } = new("assistant_below_collection", 409, "An assistant's level is below the collection {collection} ({level}).");

    /// <summary>V4: an assistant's level is below a linked skill's level <c>{level}</c>; <c>affected</c> lists the skills.</summary>
    public static AdminErrorCode AssistantBelowSkill { get; } = new("assistant_below_skill", 409, "The assistant's level is below a linked skill ({level}).");

    /// <summary>V34: description and contact are required to publish.</summary>
    public static AdminErrorCode AssistantContactMissing { get; } = new("assistant_contact_missing", 409, "Add a description and a contact before publishing.");

    /// <summary>
    /// A delete, replace or restore that names an e-mail's attachment (connectors design §10): a child document follows its
    /// e-mail and has no upload slot of its own, so it is deleted, replaced or kept only with the e-mail.
    /// </summary>
    public static AdminErrorCode AttachmentFollowsParent { get; } = new("attachment_follows_parent", 409,
        "{name} is an attachment of an e-mail. It is deleted, replaced or kept with its e-mail.");

    /// <summary>V7: an audience client's ceiling is below the assistant's level <c>{level}</c>; <c>affected</c> lists the clients.</summary>
    public static AdminErrorCode AudienceAboveCeiling { get; } = new("audience_above_ceiling", 409, "A client cannot reach an assistant or a collection at level {level}.");

    /// <summary>The deployment's own client (identity design §5.2): its key is the deployment's, not the admin's (M-17 C4).</summary>
    public static AdminErrorCode ClientManagedByDeployment { get; } = new("client_managed_by_deployment", 409, "The deployment manages this client's key; deploy a new one to replace it.");

    /// <summary>V9: a sensitive assistant for a client that stores history.</summary>
    public static AdminErrorCode ClientStoresHistory { get; } = new("client_stores_history", 409, "A sensitive assistant cannot be offered to a client that stores chat history.");

    /// <summary>The content taken out of the answers while an approval is in force: ending it is where that is chosen.</summary>
    public static AdminErrorCode ClosedApprovalInForce { get; } = new("closed_approval_in_force", 409,
        "The website is approved. End the approval, and choose there to take the pages out of the answers at once.");

    /// <summary>
    /// A source with something stored, or on its way, at a lower level than it would be marked at can't be marked as a website that isn't
    /// open to everyone. Raising its level brings its pages over; a deleted one is left until it is purged.
    /// </summary>
    public static AdminErrorCode ClosedFetchedLower { get; } = new("closed_fetched_lower", 409,
        "Pages of this source are still stored at a lower level, such as Public. Raise the source's level if it is Public; its pages are then " +
        "fetched again, and it can be marked when none is left at the lower one. Deleted pages are left for 14 days.");

    /// <summary>As <see cref="ClosedFetchedLower"/>, while the pages are being fetched again at the source's level.</summary>
    public static AdminErrorCode ClosedFetchingAgain { get; } = new("closed_fetching_again", 409,
        "The source's pages are being fetched again at its new level. Mark it when none is left at the old one.");

    /// <summary>Another host <c>{host}</c> in a source whose website isn't open to everyone needs <c>Manage</c>, as the mark does.</summary>
    public static AdminErrorCode ClosedHostManageOnly { get; } = new("closed_host_manage_only", 403,
        "Only an administrator of the department can add another website ({host}) to a source that isn't open to everyone.");

    /// <summary>The level of a source whose website isn't open to everyone, or of its knowledge base, set lower than now.</summary>
    public static AdminErrorCode ClosedLevelLowered { get; } = new("closed_level_lowered", 400,
        "The content comes from a website that isn't open to everyone, so the level can't be lowered.");

    /// <summary>The mark needs <c>Manage</c>, also on the create route the editors hold.</summary>
    public static AdminErrorCode ClosedManageOnly { get; } = new("closed_manage_only", 403,
        "Only an administrator of the department can add a website that isn't open to everyone.");

    /// <summary>A source whose website isn't open to everyone, or its knowledge base, at the level <c>public</c>.</summary>
    public static AdminErrorCode ClosedNeverPublic { get; } = new("closed_never_public", 400,
        "This website isn't open to everyone, so its content can't be public. Choose Internal or higher for the source and its knowledge base.");

    /// <summary>
    /// Something that would fetch from a closed source's website, or end its approval, while no approval of a platform admin is in force: never given,
    /// ended, or given for other hosts than the source has now.
    /// </summary>
    public static AdminErrorCode ClosedNotApproved { get; } = new("closed_not_approved", 409,
        "This website isn't open to everyone, and no approval of it is in force. Nothing is fetched from it until a platform admin approves it.");

    /// <summary>One of the two confirmations of a website that isn't open to everyone is not given.</summary>
    public static AdminErrorCode ClosedNotConfirmed { get; } = new("closed_not_confirmed", 400, "Confirm this first.");

    /// <summary>A <c>closed</c> member in a change of a source's settings, which neither marks a source nor takes a mark away.</summary>
    public static AdminErrorCode ClosedNotInUpdate { get; } = new("closed_not_in_update", 400,
        "A source is not marked by changing its settings, and the mark can't be taken back. Use the source's own action for it.");

    /// <summary>A check or a preview of a website that isn't open to everyone, or what an earlier one stored, for someone without <c>Manage</c> in its department.</summary>
    public static AdminErrorCode ClosedPreviewManageOnly { get; } = new("closed_preview_manage_only", 403,
        "This website isn't open to everyone. Only an administrator of its department can check or preview it.");

    /// <summary>The readers differ from page to page, or are not known.</summary>
    public static AdminErrorCode ClosedReadersMixed { get; } = new("closed_readers_mixed", 400,
        "Källa can't follow different access rights for different pages. Narrow the source to pages that the same people can read.");

    /// <summary>Only some departments or groups can read the pages.</summary>
    public static AdminErrorCode ClosedReadersSome { get; } = new("closed_readers_some", 400,
        "Källa can't limit an assistant to some departments yet, so it can't use these pages. Choose pages that everyone who works here can read.");

    /// <summary>The text of a closed source's content that is out of the answers, or something made from it; also taking it out once more.</summary>
    public static AdminErrorCode ClosedWithheld { get; } = new("closed_withheld", 409,
        "The pages of this website are out of the answers, so their text isn't shown here either. It is shown again when a platform admin approves the website.");

    /// <summary>
    /// A change to the built-in handbook's knowledge base or its source (admin design §19.1): it is platform-owned and read-only; the
    /// handbook sync alone fills it from the bundle the release carries.
    /// </summary>
    public static AdminErrorCode CollectionBuiltIn { get; } = new("collection_built_in", 409,
        "The handbook's knowledge base is built in and read-only. Each release brings its content.");

    /// <summary>A collection is still linked by an assistant's published version or draft, or still has sources; <c>affected</c> lists them.</summary>
    public static AdminErrorCode CollectionInUse { get; } = new("collection_in_use", 409, "The collection is still used. Remove it from the assistants and delete its sources first.");

    /// <summary>V2: lowering a collection to <c>{level}</c> would put a source above it; <c>affected</c> lists the sources.</summary>
    public static AdminErrorCode CollectionLevelConflict { get; } = new("collection_level_conflict", 409, "The collection cannot be lowered to {level}: a source has a higher level.");

    /// <summary>The MCP switch of a collection without a website that isn't open to everyone: its audiences alone decide.</summary>
    public static AdminErrorCode CollectionNotClosed { get; } = new("collection_not_closed", 409,
        "Every website in this knowledge base is open to everyone, so there is nothing to allow.");

    /// <summary>V11: a collection of another department that is not shared with the assistant's; <c>affected</c> lists them.</summary>
    public static AdminErrorCode CollectionNotShared { get; } = new("collection_not_shared", 409, "A knowledge bank belongs to another department and is not shared with this one.");

    /// <summary>V35: narrowing the sharing would cut off published assistants of other departments; <c>affected</c> lists them.</summary>
    public static AdminErrorCode CollectionSharedInUse { get; } = new("collection_shared_in_use", 409, "Assistants of other departments use the knowledge bank. They lose it if the sharing is narrowed.");

    /// <summary>The row changed since it was read; the problem carries the current <c>version</c> (admin design §4.3).</summary>
    public static AdminErrorCode ConcurrentChange { get; } = new("concurrent_change", 409, "Someone else changed this while you were working. Reload and compare.");

    /// <summary>The config version lock was not granted within 5 s (admin design §4.4); retry.</summary>
    public static AdminErrorCode ConfigBusy { get; } = new("config_busy", 503, "Another change is being saved. Try again in a moment.");

    /// <summary>A request with earlier messages and no <c>conversationId</c> (admin design §18.2): a new conversation starts with one message.</summary>
    public static AdminErrorCode ConversationRequired { get; } = new("conversation_required", 400,
        "Earlier messages need the conversation they belong to. A new conversation starts with one message.");

    /// <summary>
    /// V37: a host's politeness profile in <c>Settings.Crawl.HostOverrides</c> (connectors design §6.6) has an unknown member,
    /// a value outside its range or the deployment's ceilings, <c>robots: ignore</c> without a reason, a bad User-Agent, or a
    /// host key that is not a canonical host without a port.
    /// </summary>
    public static AdminErrorCode CrawlPolitenessInvalid { get; } = new("crawl_politeness_invalid", 400, "The politeness setting {field} for {host} is invalid: {problem}");

    /// <summary>
    /// A member of <c>Settings.Crawl</c> the worker reads into a typed record has the wrong type, range or case
    /// (<c>Kalla.Pipelines.Crawl.CrawlSettingsRules</c>; #1493): saved, it would stop the worker reading the section.
    /// </summary>
    public static AdminErrorCode CrawlSettingsInvalid { get; } = new("crawl_settings_invalid", 400, "The crawl setting {field} is invalid: {problem}");

    /// <summary>
    /// A command that must run (<see cref="Ports.JobRequest.MustRun"/>: a document's personal-data clear or reject) while an earlier one of the
    /// same object is queued or running: nothing is saved or audited.
    /// </summary>
    public static AdminErrorCode DecisionPending { get; } = new("decision_pending", 409, "An earlier decision is still being applied. Try again in a moment.");

    /// <summary>V28: the run is no longer waiting for a decision, or its proposal is not the one the user saw (connectors §13.3).</summary>
    public static AdminErrorCode DeletionSuperseded { get; } = new("deletion_superseded", 409, "This deletion proposal is no longer current. Open the source's latest run.");

    /// <summary>V34: the draft was created before the current published version (a restore since); confirm to publish it.</summary>
    public static AdminErrorCode DraftBaseChanged { get; } = new("draft_base_changed", 409, "The draft is based on an older version than the published one. Confirm to publish it anyway.");

    /// <summary>A never-published assistant's draft is its only version and cannot be dropped.</summary>
    public static AdminErrorCode DraftIsOnlyVersion { get; } = new("draft_is_only_version", 409, "The draft is the assistant's only version.");

    /// <summary>Generating test questions needs <c>Settings.EvaluationModel</c> (processing design §13.1: no implicit default).</summary>
    public static AdminErrorCode EvaluationModelUnset { get; } = new("evaluation_model_unset", 409, "No model is chosen for generating test questions.");

    /// <summary>A file restore names a slot that is not deleted, past the 14-day grace, or whose bytes are gone (connectors §9.3).</summary>
    public static AdminErrorCode FileNotRestorable { get; } = new("file_not_restorable", 409, "The file {name} cannot be restored: it is not deleted, or its 14 days have passed.");

    /// <summary>V18 (tools design §3.7): serve waits for the version's gate run (<c>{version}</c>) to finish.</summary>
    public static AdminErrorCode GateNotFinished { get; } = new("gate_not_finished", 409, "The test run of version {version} has not finished. Serve it when its report is ready.");

    /// <summary><see cref="GatewayKeyModelResidency"/> for an embedding model, which an object uses as its knowledge base's embedding profile's (#720).</summary>
    public static AdminErrorCode GatewayKeyEmbeddingResidency { get; } = new("gateway_key_embedding_residency", 409,
        "The AI gateway key {key} reaches {model}, the knowledge base's embedding model, only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).");

    /// <summary>V39: the key is unknown, not usable (not active, owner inactive, or no residency in common with Källa's key) or of another department; <c>{reason}</c> says which.</summary>
    public static AdminErrorCode GatewayKeyInvalid { get; } = new("gateway_key_invalid", 409, "The AI gateway key {key} cannot be used: {reason}.");

    /// <summary>
    /// V8: this service holds no gateway key for <c>{ceiling}</c>, so the model cannot be checked or called there (#237): a
    /// deployment setting (the credential key <c>Gateway:Key</c>, or its allowed residencies in the gateway), not a retry.
    /// </summary>
    public static AdminErrorCode GatewayKeyMissing { get; } = new("gateway_key_missing", 503, "No AI gateway key is configured for {ceiling}, so {model} cannot be checked there.");

    /// <summary>V39: the key's model list lacks models the object uses; <c>affected</c> lists them.</summary>
    public static AdminErrorCode GatewayKeyModel { get; } = new("gateway_key_model", 409, "The AI gateway key {key} does not allow every model this uses.");

    /// <summary>
    /// V39 as the key (#720): the key allows <c>{model}</c>, but the model runs within the ceiling only at
    /// <c>{modelResidencies}</c> and the key allows none of them (<c>{keyResidencies}</c>); <c>affected</c> is the model.
    /// </summary>
    public static AdminErrorCode GatewayKeyModelResidency { get; } = new("gateway_key_model_residency", 409,
        "The AI gateway key {key} reaches {model} only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).");

    /// <summary>V39: the object has no key. A warning until the gateway acts as keys (feature <c>act-as-key</c>), then publish refuses it.</summary>
    public static AdminErrorCode GatewayKeyRequired { get; } = new("gateway_key_required", 409, "No AI gateway key is chosen: the assistant can't be published without one, and until then its calls are charged to the platform's owner team.");

    /// <summary>V39: every residency the key allows is above the object's ceiling.</summary>
    public static AdminErrorCode GatewayKeyResidency { get; } = new("gateway_key_residency", 409, "The AI gateway key {key} allows no residency within the ceiling {ceiling}.");

    /// <summary>V39, a warning only: the key has a system prompt.</summary>
    public static AdminErrorCode GatewayKeySystemPrompt { get; } = new("gateway_key_system_prompt", 409, "The AI gateway key {key} adds its team's system prompt to every call, which changes the assistant's prompts.");

    /// <summary>V8: the gateway could not be asked (unreachable, 5xx, a refused key); retry.</summary>
    public static AdminErrorCode GatewayUnavailable { get; } = new("gateway_unavailable", 503, "The AI gateway could not be reached to check the model. Try again.");

    /// <summary>
    /// V36 (#445): a <c>public</c> assistant with general knowledge other than <c>off</c> needs an explicit confirmation
    /// (<c>confirmGeneralKnowledge</c>) on publish, restore and a level change to <c>public</c>; a warning on draft save.
    /// </summary>
    public static AdminErrorCode GeneralKnowledgePublicUnconfirmed { get; } = new("general_knowledge_public_unconfirmed", 409,
        "General knowledge ({generalKnowledge}) on a public assistant is not recommended: the public may get general answers that are wrong for your organisation. Confirm to go ahead.");

    /// <summary>Approving a closed source's hosts would stop other sources from fetching <c>{host}</c>, and that was not confirmed as it is now.</summary>
    public static AdminErrorCode HostInUse { get; } = new("host_in_use", 409,
        "Other sources fetch {host} and would stop. See which ones, and confirm it.");

    /// <summary>A host that belongs to a website that isn't open to everyone, in a source or a check that isn't approved for it.</summary>
    public static AdminErrorCode HostReserved { get; } = new("host_reserved", 409,
        "{host} belongs to a website that isn't open to everyone, so only the sources that are approved for it can fetch it. Ask a platform admin.");

    /// <summary>V25: a scope or identity change was saved without the token from the impact check.</summary>
    public static AdminErrorCode ImpactNotConfirmed { get; } = new("impact_not_confirmed", 409, "The change affects which documents the source holds. Check its impact and confirm.");

    /// <summary>A foreign key refused the change (23503): something still refers to it, or it refers to something missing.</summary>
    public static AdminErrorCode InUse { get; } = new("in_use", 409, "The change conflicts with something that refers to it.");

    public static AdminErrorCode InvalidValue { get; } = new("invalid_value", 400, "The value is invalid.");

    /// <summary>Only active keys that have not been rotated can be rotated.</summary>
    public static AdminErrorCode KeyNotRotatable { get; } = new("key_not_rotatable", 409, "Only an active key that has not been rotated can be rotated.");

    public static AdminErrorCode KeyRevoked { get; } = new("key_revoked", 409, "The key is revoked.");

    /// <summary>V23: a scoped assistant or collection is not of the key team's department.</summary>
    public static AdminErrorCode KeyScopeInvalid { get; } = new("key_scope_invalid", 400, "A key can only be limited to assistants and knowledge banks of its team's department.");

    /// <summary>A department admin's key must be limited to at least one assistant or knowledge bank of the team's department.</summary>
    public static AdminErrorCode KeyScopeRequired { get; } = new("key_scope_required", 400, "Limit the key to at least one assistant or knowledge bank of your department.");

    /// <summary>The key has no stored secret (created outside the admin, e.g. by a seed); rotate it to get one that can be shown.</summary>
    public static AdminErrorCode KeySecretUnavailable { get; } = new("key_secret_unavailable", 409, "The key's secret cannot be shown. Rotate the key to get one that can.");

    /// <summary>The admin has no valid <c>Security:KeyPepper</c>, so it cannot create keys.</summary>
    public static AdminErrorCode KeysUnavailable { get; } = new("keys_unavailable", 503, "Keys cannot be created right now. Ask the platform team.");

    /// <summary>V13: non-public data, third-party text and an outbound channel together; <c>affected</c> lists the knowledge bases and tools.</summary>
    public static AdminErrorCode LethalTrifecta { get; } = new("lethal_trifecta", 409,
        "The assistant would combine non-public data, text from others and a way to send data out. Remove a knowledge base or a tool.");

    /// <summary>V14: agent limits above <c>Settings.Tools.AgentHardCaps</c> (tools design §6.5); <c>{field}</c> names the first such limit.</summary>
    public static AdminErrorCode LimitAboveCap { get; } = new("limit_above_cap", 409, "{field} is above the platform's hard cap.");

    /// <summary>
    /// V14: agent limits above <c>Settings.Tools.AgentDefaults</c> set by someone who is not a platform admin (tools design §6.5);
    /// <c>{field}</c> names the first such limit.
    /// </summary>
    public static AdminErrorCode LimitAboveDefault { get; } = new("limit_above_default", 403, "Only a platform admin can raise {field} above the default.");

    /// <summary>V15: a not-found link is not https on an allowed host, or there are more than 5.</summary>
    public static AdminErrorCode LinkHostNotAllowed { get; } = new("link_host_not_allowed", 409, "A link must be https on an allowed site, at most 5 links.");

    /// <summary>V14: an assistant that uses tools on a model without tool support (<c>{model}</c>).</summary>
    public static AdminErrorCode ModelNoTools { get; } = new("model_no_tools", 409, "The model {model} cannot use tools.");

    /// <summary>V8: the gateway's <c>/v1/models</c> at <c>{ceiling}</c> does not list <c>{model}</c> (also while its targets are drained).</summary>
    public static AdminErrorCode ModelNotListed { get; } = new("model_not_listed", 409, "The AI gateway does not offer {model} at {ceiling} right now. Try again later.");

    /// <summary>
    /// V8 (admin design §4.6): <c>{model}</c> is not in the gateway model mirror, or none of its residencies is within
    /// <c>{ceiling}</c>.
    /// </summary>
    public static AdminErrorCode ModelResidency { get; } = new("model_residency", 409, "The model {model} cannot run at the level's ceiling {ceiling}.");

    /// <summary>#811: a move without the token of its impact, or one whose impact changed since (admin design §3.2).</summary>
    public static AdminErrorCode MoveNotConfirmed { get; } = new("move_not_confirmed", 409, "Check what moving it to the other department does and confirm.");

    /// <summary>#811: a collection with live sources on a pipeline of another department cannot move; <c>affected</c> lists them.</summary>
    public static AdminErrorCode MovePipelineDepartment { get; } = new("move_pipeline_department", 409, "Sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first.");

    /// <summary>No department exists yet to queue the work for (run the organisation sync first).</summary>
    public static AdminErrorCode NoDepartment { get; } = new("no_department", 409, "There are no departments yet. Run the organisation sync first.");

    /// <summary>Publish without a draft.</summary>
    public static AdminErrorCode NoDraft { get; } = new("no_draft", 409, "There is no draft to publish.");

    /// <summary>No active default embedding profile to put a new collection on (V31; the migrator seeds it).</summary>
    public static AdminErrorCode NoEmbeddingProfile { get; } = new("no_embedding_profile", 409, "There is no default embedding profile. Ask the platform team.");

    /// <summary>The collection has no evaluation set yet (generate one or add human questions first).</summary>
    public static AdminErrorCode NoEvaluationSet { get; } = new("no_evaluation_set", 409, "The knowledge bank has no test questions yet.");

    /// <summary>§7.4: an assistant without test questions gets no run.</summary>
    public static AdminErrorCode NoTestQuestions { get; } = new("no_test_questions", 409, "The assistant has no test questions to run.");

    /// <summary>Upload batches belong to upload sources only.</summary>
    public static AdminErrorCode NotAnUploadSource { get; } = new("not_an_upload_source", 409, "Files can only be uploaded to an upload source.");

    public static AdminErrorCode NotFound { get; } = new("not_found", 404, "It does not exist, or you do not have access to it.");

    /// <summary>A field names a department (or something of one) outside the caller's departments (admin design §3.2).</summary>
    public static AdminErrorCode NotInScope { get; } = new("not_in_scope", 400, "That department is not one of yours.");

    /// <summary>V22: the system-owner approval, a pre-registration and Check now are for the server's listed system owners (and Check now for platform admins).</summary>
    public static AdminErrorCode NotSystemOwner { get; } = new("not_system_owner", 403, "Only a listed system owner of the tool server can do this.");

    /// <summary>A cost report's period beyond 400 days by day or 36 months by month (admin design §8.6).</summary>
    public static AdminErrorCode PeriodTooLong { get; } = new("period_too_long", 400, "The period is too long: at most 400 days by day, or 36 months by month.");

    /// <summary>
    /// A false positive (processing design §9.5) that names no type, or a type that did not fire on the document's flagged set.
    /// </summary>
    public static AdminErrorCode PiiFalsePositiveTypes { get; } = new("pii_false_positive_types", 400,
        "Tick at least one of the types that were found, and only those.");

    /// <summary>PII clear on a document with no flagged chunk set (nothing to release).</summary>
    public static AdminErrorCode PiiNotFlagged { get; } = new("pii_not_flagged", 409, "The document is not flagged for personal data.");

    /// <summary>V24: the pipeline's parameters are not valid for its template version.</summary>
    public static AdminErrorCode PipelineParamsInvalid { get; } = new("pipeline_params_invalid", 400, "The setting {param} is not valid for this processing: {message}");

    /// <summary>A CHECK constraint refused the change (23514); <c>{constraint}</c> names it.</summary>
    public static AdminErrorCode PlatformRule { get; } = new("platform_rule", 400, "The change breaks a platform rule ({constraint}).");

    /// <summary>V29: a data-protection policy breaks a rule (history modes, encryption, retention, blob key).</summary>
    public static AdminErrorCode PolicyRule { get; } = new("policy_rule", 400, "The data protection policy breaks a rule: {rule}");

    /// <summary>V14: an assistant that uses tools on a model without a synced price (<c>{model}</c>).</summary>
    public static AdminErrorCode PriceUnknown { get; } = new("price_unknown", 409, "The model {model} has no known price, so the cost of tool calls cannot be limited.");

    /// <summary>
    /// A chunk set uses the embedding profile <c>{profile}</c>: only its <c>maxResidency</c> may change; a new model or dimension
    /// count is the profile migration (P3; Decisions "Editable embedding profiles before use").
    /// </summary>
    public static AdminErrorCode ProfileInUse { get; } = new("profile_in_use", 409, "The embedding profile {profile} is in use: only its residency ceiling can change.");

    /// <summary>The save's canary embedding with the new values failed (<c>{error}</c>); the problem's <c>test</c> holds the outcome.</summary>
    public static AdminErrorCode ProfileTestFailed { get; } = new("profile_test_failed", 422, "The profile was not saved: the test embedding failed ({error}).");

    /// <summary>V38: a member of <c>Settings.Chat.prompts</c> (<c>{field}</c>) breaks a rule (<c>{problem}</c>, chat design §7.3).</summary>
    public static AdminErrorCode PromptTextInvalid { get; } = new("prompt_text_invalid", 400, "The prompt text {field} is not valid: {problem}.");

    /// <summary>The plan is not ready (still running, failed or cancelled) or was made for another draft.</summary>
    public static AdminErrorCode PublicationNotReady { get; } = new("publication_not_ready", 409, "The plan is not ready. Wait for it or make a new one.");

    /// <summary>The pipeline changed after the plan was made (admin design §6.6): plan again.</summary>
    public static AdminErrorCode PublicationStale { get; } = new("publication_stale", 409, "The processing changed after the plan was made. Make a new plan.");

    /// <summary>V17 (and V15's text lengths): <c>{field}</c> is outside its range.</summary>
    public static AdminErrorCode QueryStepsInvalid { get; } = new("query_steps_invalid", 409, "The setting {field} is outside its allowed range.");

    /// <summary>An edit of the same question is still waiting for the worker.</summary>
    public static AdminErrorCode QuestionEditPending { get; } = new("question_edit_pending", 409, "An earlier change of this question is still being saved. Try again in a moment.");

    /// <summary>Only questions of the human layer are edited by hand; generated ones are replaced by the generator.</summary>
    public static AdminErrorCode QuestionNotHuman { get; } = new("question_not_human", 409, "Only questions written by people can be changed here.");

    /// <summary>V26: a free-text reason shorter than <c>{min}</c> characters (field error).</summary>
    public static AdminErrorCode ReasonTooShort { get; } = new("reason_too_short", 400, "The reason must be at least {min} characters.");

    /// <summary>V10: the history mode or the retention days are outside the level's data-protection policy.</summary>
    public static AdminErrorCode RetentionOutsidePolicy { get; } = new("retention_outside_policy", 409, "The level {level} allows history {modes} and at most {maxDays} days.");

    /// <summary>V16: <c>{field}</c> must be <c>{expected}</c>.</summary>
    public static AdminErrorCode RetrievalSettingsInvalid { get; } = new("retrieval_settings_invalid", 400, "The retrieval setting {field} must be {expected}.");

    /// <summary>The run is not running (<c>{state}</c>), so it cannot be cancelled.</summary>
    public static AdminErrorCode RunNotActive { get; } = new("run_not_active", 409, "The run has already ended ({state}).");

    /// <summary>
    /// Continue on a run (#804) that cannot be continued: not a crawl, not the source's latest run, still running or waiting
    /// for a deletion decision, or it left no open pages and no failed ones.
    /// </summary>
    public static AdminErrorCode RunNotContinuable { get; } = new("run_not_continuable", 409,
        "Only the latest crawl run that ended with pages left or failed can be continued. Use Fetch now.");

    /// <summary>V22: a new or drifted definition needs its two approvals from two different people (tools design §4.5).</summary>
    public static AdminErrorCode SameApprover { get; } = new("same_approver", 409, "The two approvals must come from two different people.");

    /// <summary>The retrieval test could not search: the database or the query embedding is unavailable (knowledge design §5.5).</summary>
    public static AdminErrorCode SearchUnavailable { get; } = new("search_unavailable", 503, "The search could not run right now. Try again.");

    /// <summary>
    /// V18: serving (or rolling back to) the version would break assistants that link the skill; <c>affected</c> names them and
    /// <c>assistants</c> holds each one's problems.
    /// </summary>
    public static AdminErrorCode ServeBreaksAssistants { get; } = new("serve_breaks_assistants", 409, "Assistants that use the skill would break with this version.");

    /// <summary>
    /// V32: a platform model setting (<c>{setting}</c>) names no <c>chat</c> row of the model mirror servable at the platform
    /// ceiling <c>{ceiling}</c> (<c>Eu</c> until M2).
    /// </summary>
    public static AdminErrorCode SettingsModelResidency { get; } = new("settings_model_residency", 409, "The model {model} cannot be used for {setting}: it is not a {kind} model the gateway serves at {ceiling}.");

    /// <summary>More than 20 code checks in a minute on this instance; answered 429 with <c>Retry-After</c> to the minute's end.</summary>
    public static AdminErrorCode SetupAttemptsExhausted { get; } = new("setup_attempts_exhausted", 429,
        "Too many setup code attempts. Wait a minute and try again.");

    /// <summary>A wrong setup code (identity design §19). It never voids the code.</summary>
    public static AdminErrorCode SetupCodeInvalid { get; } = new("setup_code_invalid", 400, "The setup code is not right.");

    /// <summary>A setup route that needs the setup session: none, an expired one, or one of an earlier opening.</summary>
    public static AdminErrorCode SetupSessionRequired { get; } = new("setup_session_required", 401, "Enter the setup code first.");

    /// <summary>
    /// A test sign-in could not start (identity design §19); <c>{reason}</c> is the step: <c>authority_invalid</c>,
    /// <c>authority_unreachable</c>, <c>tls</c>, <c>redirected</c>, <c>not_discovery</c>, <c>issuer_mismatch</c>,
    /// <c>insecure_endpoint</c>, <c>par_required</c>, <c>keys_unavailable</c>, <c>stored_secret_unreadable</c>, <c>secret_required</c>
    /// or <c>deployment_secret_without_authority</c>; Open WebUI's test also <c>provider_url_invalid</c>.
    /// </summary>
    public static AdminErrorCode SetupTestRefused { get; } = new("setup_test_refused", 400, "The test sign-in could not start ({reason}).");

    /// <summary>
    /// Saving needs the session's latest test, passed, by a platform admin, with exactly the submitted values; <c>{reason}</c> is
    /// <c>unknown_test</c>, <c>not_latest</c>, <c>not_passed</c>, <c>not_platform_admin</c> or <c>values_changed</c>. Saving Open WebUI's
    /// values also needs the session's latest kalla-admin test passed by a platform admin: else <c>admin_test_required</c>.
    /// </summary>
    public static AdminErrorCode SetupTestRequired { get; } = new("setup_test_required", 409,
        "Saving needs a passed test sign-in by a platform admin with exactly these values ({reason}).");

    /// <summary>
    /// A sign-in challenge while kalla-admin has no usable identity provider (identity design §19): no effective authority, an
    /// invalid one, or a stored client secret it cannot read. <c>/bff/user</c> reports the same as <c>signIn.configured</c>.
    /// </summary>
    public static AdminErrorCode SignInNotConfigured { get; } = new("sign_in_not_configured", 409, "Sign-in is not set up yet.");

    /// <summary>
    /// A change to a site profile while the command of an earlier one still waits or runs: the queue holds one per profile, so the
    /// second would never run.
    /// </summary>
    public static AdminErrorCode SiteProfileChangePending { get; } = new("site_profile_change_pending", 409,
        "An earlier change to this site profile has not finished yet. Try again in a moment.");

    /// <summary>The site profile breaks <c>contracts/site-profiles/v1</c> at <c>{field}</c>: <c>{problem}</c>.</summary>
    public static AdminErrorCode SiteProfileInvalid { get; } = new("site_profile_invalid", 400, "The site profile field {field} is invalid: {problem}");

    /// <summary>A rollback without a version on a profile with no recorded previous version (connectors design §5.6).</summary>
    public static AdminErrorCode SiteProfileNoPreviousVersion { get; } = new("site_profile_no_previous_version", 409,
        "The site profile has no recorded previous version to go back to. Name the version to restore.");

    /// <summary>An approve or reject of a site-profile version that is not <c>proposed</c> (connectors design §5.6; B-101).</summary>
    public static AdminErrorCode SiteProfileNotProposed { get; } = new("site_profile_not_proposed", 409, "Only a proposed version can be approved or rejected.");

    /// <summary>A rollback to the version that is already applied.</summary>
    public static AdminErrorCode SiteProfileVersionApplied { get; } = new("site_profile_version_applied", 400, "That version is already applied.");

    /// <summary>V4: the skill's level is below a linked tool's result level <c>{level}</c>; <c>affected</c> lists the tools.</summary>
    public static AdminErrorCode SkillBelowLink { get; } = new("skill_below_link", 409, "The skill's level is below what a linked tool returns ({level}).");

    /// <summary>V12: an assistant without tools whose skill bodies are above 6,000 estimated tokens together (<c>{tokens}</c>).</summary>
    public static AdminErrorCode SkillBodiesTooLong { get; } = new("skill_bodies_too_long", 409,
        "The skills' instructions are too long for an assistant without tools ({tokens} estimated tokens, at most 6,000).");

    /// <summary>A skill draft breaks a format rule or limit of tools design §3.1/§3.4 (<c>{rule}</c>), or its <c>kalla.json</c> breaks the manifest schema.</summary>
    public static AdminErrorCode SkillFormat { get; } = new("skill_format", 400, "The skill breaks a format rule: {rule}.");

    /// <summary>V12: a skill of another department that is not shared with the assistant's; <c>affected</c> lists them.</summary>
    public static AdminErrorCode SkillNotShared { get; } = new("skill_not_shared", 409, "A skill belongs to another department and is not shared with this one.");

    /// <summary>Removing departments from a skill's share list while their assistants link it; <c>affected</c> lists the assistants.</summary>
    public static AdminErrorCode SkillSharedInUse { get; } = new("skill_shared_in_use", 409,
        "Assistants of the departments you remove use the skill. Remove the skill from them first.");

    /// <summary>Publishing a skill needs at least 5 test questions, one of them negative (tools design §3.4).</summary>
    public static AdminErrorCode SkillTestsTooFew { get; } = new("skill_tests_too_few", 409,
        "A skill needs at least 5 test questions, one of them a question the skill should not answer, before it is published.");

    /// <summary>A retired version (or a draft) cannot be served; <c>{version}</c> names it.</summary>
    public static AdminErrorCode SkillVersionNotServable { get; } = new("skill_version_not_servable", 409, "Version {version} cannot be served.");

    /// <summary>The served version cannot be retired; serve another one first.</summary>
    public static AdminErrorCode SkillVersionServed { get; } = new("skill_version_served", 409, "Version {version} is served. Serve another version before retiring it.");

    /// <summary>The slug <c>{slug}</c> is taken (also by a deleted collection); <c>{suggestion}</c> is free.</summary>
    public static AdminErrorCode SlugTaken { get; } = new("slug_taken", 400, "The short name {slug} is already used. Try {suggestion}.");

    /// <summary>V1: a source above its collection <c>{collection}</c> (<c>{level}</c>).</summary>
    public static AdminErrorCode SourceAboveCollection { get; } = new("source_above_collection", 400, "A source cannot have a higher level than its collection {collection} ({level}).");

    /// <summary>The source is already marked as a website that isn't open to everyone; the mark and its answers stay.</summary>
    public static AdminErrorCode SourceAlreadyClosed { get; } = new("source_already_closed", 409,
        "This source is already marked as a website that isn't open to everyone.");

    /// <summary>An approval of a source whose website is open to everyone: there is nothing to approve.</summary>
    public static AdminErrorCode SourceNotClosed { get; } = new("source_not_closed", 409,
        "This website is open to everyone, so it needs no approval.");

    /// <summary>
    /// Pause on an upload source: it has no schedule, and a paused upload source would take a batch its sync job then drops
    /// (admin design §4.5, #1007).
    /// </summary>
    public static AdminErrorCode SourceNotPausable { get; } = new("source_not_pausable", 409, "An upload source has no schedule to pause.");

    /// <summary>An upload source can't be marked as a website that isn't open to everyone.</summary>
    public static AdminErrorCode SourceNotWebsite { get; } = new("source_not_website", 409,
        "Only a website or an address list can be marked as not open to everyone.");

    /// <summary>Sync now on a paused source: the worker would start no run. Resume it first.</summary>
    public static AdminErrorCode SourcePaused { get; } = new("source_paused", 409, "The source is paused. Resume it first.");

    /// <summary>V25: the source settings break a rule at <c>{field}</c>: <c>{problem}</c>.</summary>
    public static AdminErrorCode SourceSettingsInvalid { get; } = new("source_settings_invalid", 400, "The source setting {field} is invalid: {problem}");

    /// <summary>The gateway did not answer or the mirror could not be written; the last mirror is kept. <c>{error}</c> is the error type.</summary>
    public static AdminErrorCode SyncFailed { get; } = new("sync_failed", 502, "The sync with the AI gateway failed ({error}). The last synced data is kept.");

    /// <summary>The sync has no gateway configured (<c>Gateway:BaseUrl</c> and <c>Gateway:Key</c>).</summary>
    public static AdminErrorCode SyncOff { get; } = new("sync_off", 409, "The sync with the AI gateway is not configured.");

    /// <summary>V24: no published pipeline of a template for source type <c>{type}</c>.</summary>
    public static AdminErrorCode TemplateUnsupported { get; } = new("template_unsupported", 400, "There is no pipeline for the source type {type} that the running workers support.");

    /// <summary>The test panel's answer failed at the model (chat design §3.6: <c>{reason}</c>).</summary>
    public static AdminErrorCode TestAnswerFailed { get; } = new("test_answer_failed", 502, "The model could not answer the test question ({reason}). Try again.");

    /// <summary>The test panel's turn met an unusable gateway key (chat §3.6, B-44); <c>{reason}</c> is chat's message.</summary>
    public static AdminErrorCode TestAssistantUnavailable { get; } = new("test_assistant_unavailable", 503, "{reason}");

    /// <summary>The test panel's turn met a spent budget (chat §3.6, B-44); <c>{reason}</c> is the gateway's message, which names the scope.</summary>
    public static AdminErrorCode TestBudgetExceeded { get; } = new("test_budget_exceeded", 402, "{reason}");

    /// <summary>V33: the expected document is not in a knowledge base the draft or the published version links.</summary>
    public static AdminErrorCode TestQuestionDocumentUnlinked { get; } = new("test_question_document_unlinked", 409,
        "The expected document is not in a knowledge base the assistant uses.");

    /// <summary>V33 (admin design §7.4): too many test questions, or a text out of range.</summary>
    public static AdminErrorCode TestQuestionInvalid { get; } = new("test_question_invalid", 409, "The test question is not valid: {rule}.");

    /// <summary>§7.4: one test-question run per assistant at a time.</summary>
    public static AdminErrorCode TestRunRunning { get; } = new("test_run_running", 409, "The test questions are already running. Wait for that run to finish.");

    /// <summary>The caller has as many test-question runs waiting as one person may start (<c>AssistantTestRunner.MaxWaitingPerActor</c>).</summary>
    public static AdminErrorCode TestRunsWaiting { get; } = new("test_runs_waiting", 429, "You already have 3 test-question runs waiting or running. Start another when one has finished.");

    /// <summary>V11: at most 20 collections.</summary>
    public static AdminErrorCode TooManyCollections { get; } = new("too_many_collections", 409, "An assistant can use at most 20 knowledge banks.");

    /// <summary>V12: more than 20 skills.</summary>
    public static AdminErrorCode TooManySkills { get; } = new("too_many_skills", 409, "An assistant can use at most 20 skills.");

    /// <summary>V12: more than 20 tools linked directly.</summary>
    public static AdminErrorCode TooManyTools { get; } = new("too_many_tools", 409, "An assistant can link at most 20 tools directly.");

    /// <summary>
    /// V5, V6, V12, V13 re-checked on a tool server edit, a tool's approval or a change of who may use a tool: assistants that
    /// reach the tool would break; <c>affected</c> names them and <c>assistants</c> holds each one's new problems.
    /// </summary>
    public static AdminErrorCode ToolChangeBreaksAssistants { get; } = new("tool_change_breaks_assistants", 409, "Assistants that use the tool would break with this change.");

    /// <summary>V5: a reachable tool server's clearance is below the assistant's level or a history-resending client's ceiling; <c>affected</c> lists the servers.</summary>
    public static AdminErrorCode ToolClearance { get; } = new("tool_clearance", 409, "A tool server may not receive conversations at the assistant's level.");

    /// <summary>
    /// Four eyes on every pin move (Decisions "Tools and MCP"): a definition older than the pinned one cannot be approved again;
    /// approvals count only on the pinned definition and newer ones.
    /// </summary>
    public static AdminErrorCode ToolDefinitionSuperseded { get; } = new("tool_definition_superseded", 409,
        "The definition is older than the approved one and cannot be approved again.");

    /// <summary>V12, V19: revoking a department's grant while its assistants or skills link the tool; <c>affected</c> lists them.</summary>
    public static AdminErrorCode ToolGrantInUse { get; } = new("tool_grant_in_use", 409,
        "Assistants or skills of the department use the tool. Remove the tool from them first.");

    /// <summary>V19: a linked tool is not granted to the skill's department (platform skills: not for all departments), or does not exist; <c>affected</c> lists them.</summary>
    public static AdminErrorCode ToolGrantMissing { get; } = new("tool_grant_missing", 409, "A tool is not available to the department.");

    /// <summary>A tool cannot be allowed before its definition has both approvals (tools design §4.4).</summary>
    public static AdminErrorCode ToolNotApproved { get; } = new("tool_not_approved", 409, "The tool has no approved definition yet.");

    /// <summary>
    /// V12: a tool linked directly that is not active, not allowed, or not granted to the assistant's department (or does not
    /// exist); <c>affected</c> lists them.
    /// </summary>
    public static AdminErrorCode ToolNotGranted { get; } = new("tool_not_granted", 409, "A linked tool is not active or not available to the assistant's department.");

    /// <summary>V6: a reachable tool server returns data above the assistant's level; <c>affected</c> lists the servers.</summary>
    public static AdminErrorCode ToolResultLevel { get; } = new("tool_result_level", 409, "A tool server returns data above the assistant's level.");

    /// <summary>
    /// V22: a tool server registration breaks a rule of tools design §4.2–§4.5, §5.3 (<c>{rule}</c>): the clearance its residency
    /// cannot hold (<c>CK_ToolServers_Clearance</c>), a hosting other than <c>hosted</c>, a URL refused by the hosted-subnet check.
    /// </summary>
    public static AdminErrorCode ToolServerRule { get; } = new("toolserver_rule", 400, "The tool server breaks a platform rule: {rule}.");

    /// <summary>Discovery could not list the server's tools (<c>{reason}</c>, a short code, never the server's text).</summary>
    public static AdminErrorCode ToolServerUnreachable { get; } = new("toolserver_unreachable", 502, "The tool server could not be reached ({reason}).");

    /// <summary>V11: a link names more than 20 topics, or a topic outside the chunk tag format; <c>affected</c> lists the collections.</summary>
    public static AdminErrorCode TopicInvalid { get; } = new("topic_invalid", 409, "A topic is invalid: at most 20 per knowledge bank, each lower case letters, digits and hyphens, at most 50 characters.");

    /// <summary>A turn of the conversation is still running: one turn at a time per conversation (admin design §18.2).</summary>
    public static AdminErrorCode TurnInProgress { get; } = new("turn_in_progress", 409, "The previous question in this conversation is still being answered.");

    /// <summary>The batch is committed: no more files, and a commit with other entries is refused.</summary>
    public static AdminErrorCode UploadBatchCommitted { get; } = new("upload_batch_committed", 409, "The batch has already been committed with other files.");

    /// <summary>A batch holds 1–100 entries and at most 500 MB.</summary>
    public static AdminErrorCode UploadBatchTooLarge { get; } = new("upload_batch_too_large", 400, "A batch holds 1 to 100 files and at most 500 MB.");

    /// <summary>File number <c>{n}</c> of the batch was already sent.</summary>
    public static AdminErrorCode UploadFileExists { get; } = new("upload_file_exists", 409, "File {n} of the batch has already been sent.");

    /// <summary>The commit names file <c>{n}</c>, which the batch does not hold.</summary>
    public static AdminErrorCode UploadFileMissing { get; } = new("upload_file_missing", 400, "File {n} has not been uploaded to the batch.");

    /// <summary>The file is larger than the source's limit (<c>{mb}</c> MB).</summary>
    public static AdminErrorCode UploadTooLarge { get; } = new("upload_too_large", 413, "The file is larger than {mb} MB.");

    /// <summary>Connectors §9.2: an extension (<c>{extension}</c>) the platform does not accept.</summary>
    public static AdminErrorCode UploadTypeRefused { get; } = new("upload_type_refused", 415, "Files of type {extension} cannot be uploaded.");

    /// <summary>V34: the definition does not resolve (<c>{link}</c>); <c>affected</c> lists the ids.</summary>
    public static AdminErrorCode VersionLinkMissing { get; } = new("version_link_missing", 409, "The assistant refers to something that is missing: {link}.");

    /// <summary>V18: a skill version label must be greater than every existing one (<c>{latest}</c>).</summary>
    public static AdminErrorCode VersionNotIncreasing { get; } = new("version_not_increasing", 409, "The version must be greater than every existing version ({latest}).");

    /// <summary>Restore takes an earlier published version: not the draft and not the version that is live.</summary>
    public static AdminErrorCode VersionNotRestorable { get; } = new("version_not_restorable", 409, "Version {number} is the draft or the published version and cannot be restored.");

    /// <summary>Rollback takes a superseded version of this pipeline.</summary>
    public static AdminErrorCode VersionNotRollbackable { get; } = new("version_not_rollbackable", 409, "Only an earlier published version can be restored.");

    /// <summary>V22, tools design §5.5: write tools are off, so a tool that is not read-only and non-destructive cannot be approved by a platform admin or allowed.</summary>
    public static AdminErrorCode WriteToolRefused { get; } = new("write_tool_refused", 409,
        "Write tools are not enabled. Only a tool marked read-only and not destructive can be approved or allowed.");

    public static IReadOnlyList<AdminErrorCode> All { get; } =
    [
        ActionGone,
        AdminAssistantOff,
        AdminAssistantWritesOff,
        AdminOnly,
        AlreadyExists,
        AssistantBelowCollection,
        AssistantBelowSkill,
        AssistantContactMissing,
        AttachmentFollowsParent,
        AudienceAboveCeiling,
        ClientManagedByDeployment,
        ClientStoresHistory,
        ClosedApprovalInForce,
        ClosedFetchedLower,
        ClosedFetchingAgain,
        ClosedHostManageOnly,
        ClosedLevelLowered,
        ClosedManageOnly,
        ClosedNeverPublic,
        ClosedNotApproved,
        ClosedNotConfirmed,
        ClosedNotInUpdate,
        ClosedPreviewManageOnly,
        ClosedReadersMixed,
        ClosedReadersSome,
        ClosedWithheld,
        CollectionBuiltIn,
        CollectionInUse,
        CollectionLevelConflict,
        CollectionNotClosed,
        CollectionNotShared,
        CollectionSharedInUse,
        ConcurrentChange,
        ConfigBusy,
        ConversationRequired,
        CrawlPolitenessInvalid,
        CrawlSettingsInvalid,
        DecisionPending,
        DeletionSuperseded,
        DraftBaseChanged,
        DraftIsOnlyVersion,
        EvaluationModelUnset,
        FileNotRestorable,
        GateNotFinished,
        GatewayKeyEmbeddingResidency,
        GatewayKeyInvalid,
        GatewayKeyMissing,
        GatewayKeyModel,
        GatewayKeyModelResidency,
        GatewayKeyRequired,
        GatewayKeyResidency,
        GatewayKeySystemPrompt,
        GatewayUnavailable,
        GeneralKnowledgePublicUnconfirmed,
        HostInUse,
        HostReserved,
        ImpactNotConfirmed,
        InUse,
        InvalidValue,
        KeyNotRotatable,
        KeyRevoked,
        KeyScopeInvalid,
        KeyScopeRequired,
        KeySecretUnavailable,
        KeysUnavailable,
        LethalTrifecta,
        LimitAboveCap,
        LimitAboveDefault,
        LinkHostNotAllowed,
        ModelNoTools,
        ModelNotListed,
        ModelResidency,
        MoveNotConfirmed,
        MovePipelineDepartment,
        NoDepartment,
        NoDraft,
        NoEmbeddingProfile,
        NoEvaluationSet,
        NoTestQuestions,
        NotAnUploadSource,
        NotFound,
        NotInScope,
        NotSystemOwner,
        PeriodTooLong,
        PiiFalsePositiveTypes,
        PiiNotFlagged,
        PipelineParamsInvalid,
        PlatformRule,
        PolicyRule,
        PriceUnknown,
        ProfileInUse,
        ProfileTestFailed,
        PromptTextInvalid,
        PublicationNotReady,
        PublicationStale,
        QueryStepsInvalid,
        QuestionEditPending,
        QuestionNotHuman,
        ReasonTooShort,
        RetentionOutsidePolicy,
        RetrievalSettingsInvalid,
        RunNotActive,
        RunNotContinuable,
        SameApprover,
        SearchUnavailable,
        ServeBreaksAssistants,
        SettingsModelResidency,
        SetupAttemptsExhausted,
        SetupCodeInvalid,
        SetupSessionRequired,
        SetupTestRefused,
        SetupTestRequired,
        SignInNotConfigured,
        SiteProfileChangePending,
        SiteProfileInvalid,
        SiteProfileNoPreviousVersion,
        SiteProfileNotProposed,
        SiteProfileVersionApplied,
        SkillBelowLink,
        SkillBodiesTooLong,
        SkillFormat,
        SkillNotShared,
        SkillSharedInUse,
        SkillTestsTooFew,
        SkillVersionNotServable,
        SkillVersionServed,
        SlugTaken,
        SourceAboveCollection,
        SourceAlreadyClosed,
        SourceNotClosed,
        SourceNotPausable,
        SourceNotWebsite,
        SourcePaused,
        SourceSettingsInvalid,
        SyncFailed,
        SyncOff,
        TemplateUnsupported,
        TestAnswerFailed,
        TestAssistantUnavailable,
        TestBudgetExceeded,
        TestQuestionDocumentUnlinked,
        TestQuestionInvalid,
        TestRunRunning,
        TestRunsWaiting,
        TooManyCollections,
        TooManySkills,
        TooManyTools,
        ToolChangeBreaksAssistants,
        ToolClearance,
        ToolDefinitionSuperseded,
        ToolGrantInUse,
        ToolGrantMissing,
        ToolNotApproved,
        ToolNotGranted,
        ToolResultLevel,
        ToolServerRule,
        ToolServerUnreachable,
        TopicInvalid,
        TurnInProgress,
        UploadBatchCommitted,
        UploadBatchTooLarge,
        UploadFileExists,
        UploadFileMissing,
        UploadTooLarge,
        UploadTypeRefused,
        VersionLinkMissing,
        VersionNotIncreasing,
        VersionNotRestorable,
        VersionNotRollbackable,
        WriteToolRefused,
    ];
}
