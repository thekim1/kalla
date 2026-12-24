/**
 * The admin assistant's three route refusals (admin design §18.2): HTTP codes of the contract, so they are in ERROR_MESSAGES,
 * and shown inline in the panel, so they are in ADMIN_ASSISTANT_MESSAGES too. One sentence each, written here.
 */
const ASSISTANT_REFUSALS = {
  admin_assistant_off: 'The assistant has been turned off. A platform administrator turns it on under Settings.',
  turn_in_progress: 'The previous question in this chat is still being answered. Wait for it, then ask again.',
  conversation_required: 'This chat can no longer go on. Start a new chat.',
} as const

/**
 * The UI texts for the admin API's error codes (admin design §4.2), `{param}` filled from the problem's `params`.
 * Every code in contracts/admin/v1/error-codes.json has an entry; messages.spec.ts checks it. English now; a Swedish
 * table with the same keys comes later as a translation (Decisions, "Admin UI in English").
 */
export const ERROR_MESSAGES: Record<string, string> = {
  action_gone: 'This proposal can no longer be applied. Ask the assistant again.',
  admin_assistant_off: ASSISTANT_REFUSALS.admin_assistant_off,
  admin_assistant_writes_off: 'The assistant cannot make changes now. A platform administrator turns them on under Settings.',
  admin_only: 'Only a platform administrator can change this.',
  already_exists: 'Something with the same name or key already exists. Choose another one.',
  assistant_below_collection: 'The assistant’s information class is lower than the knowledge base {collection} ({level}). Raise the assistant’s class or remove the knowledge base.',
  assistant_below_skill: 'The assistant’s level is below a linked skill ({level}). Raise the assistant’s level or remove the skill.',
  assistant_contact_missing: 'Add a description and a contact before you publish.',
  attachment_follows_parent: '{name} is an attachment of an e-mail. It is removed, replaced or kept with its e-mail.',
  audience_above_ceiling: 'An app cannot reach an assistant or a knowledge base with the information class {level}.',
  client_managed_by_deployment: 'The deployment manages this app’s key. To replace it, deploy a new one.',
  client_stores_history: 'An assistant with the class Sensitive cannot be offered in an app that saves chat history.',
  closed_approval_in_force: 'The website is approved. End the approval, and choose there to take the pages out of the answers at once.',
  closed_fetched_lower: 'Pages of this source are still stored with a lower information class, such as Public. If the source is Public, raise its information class first: its pages are then fetched again, and it can be marked when none is left with the old class. Deleted pages are left for 14 days.',
  closed_fetching_again: 'The source’s pages are being fetched again with its new information class. Try again when the source’s page no longer says that documents are stored with the old one.',
  closed_host_manage_only: 'Only a department administrator can add another website ({host}) to a source that isn’t open to everyone.',
  closed_level_lowered: 'Some of the content comes from a website that isn’t open to everyone, so the information class can’t be lowered.',
  closed_manage_only: 'Only a department administrator can add a website that isn’t open to everyone.',
  closed_never_public: 'This website isn’t open to everyone, so its content can’t be public. Choose Internal or higher for the source and its knowledge base.',
  closed_not_approved: 'This website isn’t open to everyone, and no approval of it is in force. Nothing is fetched from it until a platform administrator approves it.',
  closed_not_confirmed: 'Tick the box to confirm.',
  closed_not_in_update: 'A source isn’t marked by changing its settings, and the mark can’t be taken back. Use Not open to everyone… in the source’s ⋯ menu.',
  closed_preview_manage_only: 'This website isn’t open to everyone. Only an administrator of its department can check or preview it.',
  closed_readers_mixed: 'Källa can’t follow different access rights for different pages. Narrow the source to pages that the same people can read.',
  closed_readers_some: 'Källa can’t limit an assistant to some departments yet, so it can’t use these pages. Choose pages that everyone who works here can read.',
  closed_withheld: 'The pages of this website are out of the answers, so their text isn’t shown here either. It is shown again when a platform administrator approves the website.',
  collection_built_in: 'The handbook’s knowledge base is built in and read-only. Each release brings its content.',
  collection_in_use: 'The knowledge base is still in use. Remove it from the assistants and remove its sources first.',
  collection_level_conflict: 'The knowledge base cannot be lowered to {level}: a source has a higher information class.',
  collection_not_closed: 'Every website in this knowledge base is open to everyone, so there is nothing to allow. Reload the page.',
  collection_not_shared: 'A knowledge base belongs to another department and is not shared with yours.',
  collection_shared_in_use: 'Assistants of other departments use this knowledge base. They would lose it, so the sharing cannot be narrowed.',
  concurrent_change: 'Someone else changed this while you were working. Reload the page; your changes stay in the form.',
  config_busy: 'Another change is being saved right now. Try again in a moment.',
  conversation_required: ASSISTANT_REFUSALS.conversation_required,
  crawl_politeness_invalid: 'The politeness setting {field} for {host} is not valid: {problem}',
  crawl_settings_invalid: 'The setting {field} is not valid: it {problem}.',
  decision_pending: 'An earlier decision is still being applied. Nothing was saved. Try again in a moment.',
  deletion_superseded: 'The deletion proposal no longer applies. Open the source’s latest run.',
  draft_base_changed: 'The draft is based on an older version than the published one. Confirm to publish it anyway.',
  draft_is_only_version: 'The draft is the assistant’s only version.',
  evaluation_model_unset: 'No model is chosen for creating test questions. A platform administrator chooses it under Settings.',
  file_not_restorable: 'The file {name} cannot be brought back: it is not deleted, or its 14 days have passed.',
  gate_not_finished: 'Version {version} is still being tested. Serve it when its report is ready.',
  gateway_key_embedding_residency: 'The AI gateway key {key} reaches {model}, the knowledge base’s embedding model, only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).',
  gateway_key_invalid: 'The AI gateway key {key} cannot be used ({reason}). Choose an active key of this department.',
  gateway_key_missing: 'No AI gateway key is set up for {ceiling}, so {model} cannot be checked there. Contact the platform administrator.',
  gateway_key_model: 'The AI gateway key {key} does not allow every model this uses.',
  gateway_key_model_residency: 'The AI gateway key {key} reaches {model} only at {modelResidencies}, which the key does not allow (it allows {keyResidencies}).',
  gateway_key_required: 'No AI gateway key is chosen. Choose one under Edit name and contact: the assistant can’t be published without one, and until then its calls are charged to the platform’s owner team.',
  gateway_key_residency: 'The AI gateway key {key} allows no residency within {ceiling}. Choose a key that may run at this information class.',
  gateway_key_system_prompt: 'The AI gateway key {key} adds its team’s system prompt to every call, which changes the assistant’s prompts.',
  gateway_unavailable: 'The AI gateway could not be reached to check the model. Try again.',
  general_knowledge_public_unconfirmed: 'General knowledge ({generalKnowledge}) on a public assistant is not recommended: the public may get general answers that are wrong for your organisation. Confirm to go ahead.',
  host_in_use: 'Other sources fetch {host} and would stop. Read which ones, and confirm.',
  host_reserved: '{host} belongs to a website that isn’t open to everyone, so only the sources approved for it can fetch it. Ask a platform administrator.',
  impact_not_confirmed: 'The change affects which documents the source holds. Check the impact and confirm.',
  in_use: 'The change conflicts with something that refers to it. Remove that reference first.',
  invalid_value: 'The value is not valid. Check the field.',
  key_not_rotatable: 'Only an active key that has not already been replaced can be rotated.',
  key_revoked: 'The key is revoked.',
  key_scope_invalid: 'A key can only be limited to assistants and knowledge bases in the team’s department.',
  key_scope_required: 'Limit the key to at least one assistant or knowledge base in your department.',
  key_secret_unavailable: 'The key’s secret cannot be shown. Rotate the key to get one that can be shown.',
  keys_unavailable: 'Keys cannot be created right now. Contact the platform team.',
  lethal_trifecta: 'The assistant would combine non-public data, text from others and a way to send data out. Remove a knowledge base or a tool.',
  limit_above_cap: '{field} is above the platform’s hard cap.',
  limit_above_default: 'Only a platform admin can raise {field} above the default.',
  link_host_not_allowed: 'A link must be https to an allowed site, and at most 5 links.',
  model_no_tools: 'The model {model} cannot use tools. Choose a model that can.',
  model_not_listed: 'The AI gateway does not offer {model} at {ceiling} right now. Try again later.',
  model_residency: 'The model {model} cannot be used at the level’s ceiling {ceiling}.',
  move_not_confirmed: 'What the move does has changed, or it was not confirmed. Check it again and confirm.',
  move_pipeline_department: 'Sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first.',
  no_department: 'There are no departments yet. Run the organisation sync first.',
  no_draft: 'There is no draft to publish.',
  no_embedding_profile: 'There is no default embedding profile. Contact the platform team.',
  no_evaluation_set: 'The knowledge base has no test questions yet.',
  no_test_questions: 'The assistant has no test questions to run.',
  not_an_upload_source: 'Files can only be uploaded to a source of the type Files.',
  not_found: 'It no longer exists, or you do not have access to it. Reload the page.',
  not_in_scope: 'That department is not one of yours.',
  not_system_owner: 'Only a listed system owner of the tool server can do this.',
  period_too_long: 'The period is too long: at most 400 days by day, or 36 months by month.',
  pii_false_positive_types: 'Tick at least one of the types that were found, and only those.',
  pii_not_flagged: 'The document is not flagged for personal data.',
  pipeline_params_invalid: 'The setting {param} does not work for this processing: {message}',
  platform_rule: 'The change breaks a platform rule ({constraint}). Check the highlighted fields.',
  policy_rule: 'The data protection setting breaks a rule: {rule}',
  price_unknown: 'The model {model} has no known price, so the cost of tool calls cannot be limited. Ask the platform team.',
  profile_in_use: 'The embedding profile {profile} is already used by indexed content, so only its residency ceiling can change. A new model or size needs a profile migration.',
  profile_test_failed: 'The profile was not saved because the test embedding failed ({error}). Run Test to see what to fix.',
  prompt_text_invalid: 'The prompt text {field} cannot be saved: {problem}.',
  publication_not_ready: 'The plan is not ready. Wait a moment or make a new plan.',
  publication_stale: 'The processing has changed since the plan was made. Make a new plan.',
  query_steps_invalid: 'The setting {field} has an invalid value: use a whole number within the allowed range, or true/false for a switch.',
  question_edit_pending: 'An earlier change to the question is still being saved. Try again in a moment.',
  question_not_human: 'Only questions written by people can be changed here.',
  reason_too_short: 'The reason must be at least {min} characters.',
  retention_outside_policy: 'The information class {level} allows history {modes} and at most {maxDays} days.',
  retrieval_settings_invalid: 'The search setting {field} must be {expected}.',
  run_not_active: 'The run has already ended ({state}).',
  run_not_continuable: 'Only the latest crawl run that ended with pages left or failed can be continued. Use Fetch now.',
  same_approver: 'The two approvals must come from two different people. Ask someone else to give the other one.',
  search_unavailable: 'The search could not run right now. Try again in a moment.',
  serve_breaks_assistants: 'Assistants that use the skill would break with this version. See the list.',
  settings_model_residency: 'The model {model} cannot be used for {setting}: it is not a {kind} model the AI gateway offers at {ceiling}.',
  setup_attempts_exhausted: 'Too many setup code attempts. Wait a minute and try again.',
  setup_code_invalid: 'The setup code is not right. Check it in the output of the kalla-admin container and try again.',
  setup_session_required: 'Enter the setup code first.',
  setup_test_refused: 'The test sign-in could not start ({reason}).',
  setup_test_required: 'Saving needs a passed test sign-in by a platform admin with exactly these values ({reason}).',
  sign_in_not_configured: 'Sign-in is not set up yet. Contact the platform team.',
  site_profile_change_pending: 'An earlier change to this profile has not finished yet. Wait a moment, reload the page and try again.',
  site_profile_invalid: 'The site profile field {field} is not valid: {problem}',
  site_profile_no_previous_version:
    'There is no version to go back to: either no other version has been in use, or it is not known which was. A version in the history can still be restored by its number.',
  site_profile_not_proposed: 'This version is no longer a proposal. Reload to see what it is now.',
  site_profile_version_applied: 'That version is already in use.',
  skill_below_link: 'The skill’s level is below what a linked tool returns ({level}). Raise the skill’s level or remove the tool.',
  skill_bodies_too_long:
    'The skills’ instructions are too long for an assistant without tools ({tokens} estimated tokens, at most 6,000). Remove a skill or shorten one.',
  skill_format: 'The skill breaks a format rule: {rule}.',
  skill_not_shared: 'A skill belongs to another department and is not shared with this one.',
  skill_shared_in_use: 'Assistants of the departments you remove use the skill. Remove the skill from them first.',
  skill_tests_too_few: 'Add at least 5 test questions before publishing, one of them a question the skill should not answer.',
  skill_version_not_servable: 'Version {version} cannot be served.',
  skill_version_served: 'Version {version} is served. Serve another version before retiring it.',
  slug_taken: 'The short name {slug} is already in use. Try {suggestion}.',
  source_above_collection: 'A source cannot have a higher information class than its knowledge base {collection} ({level}).',
  source_already_closed: 'This source is already marked as a website that isn’t open to everyone.',
  source_not_closed: 'This website is open to everyone, so it needs no approval.',
  source_not_pausable: 'An upload source has no schedule to pause.',
  source_not_website: 'Only a website or an address list can be marked as not open to everyone.',
  source_paused: 'The source is paused. Resume it first.',
  source_settings_invalid: 'The source setting {field} is not valid: {problem}',
  sync_failed: 'The sync with the AI gateway failed ({error}). The organisation fetched last time is kept.',
  sync_off: 'The sync with the AI gateway is not set up. Contact the platform team.',
  template_unsupported: 'There is no processing for the source type {type} that the running workers support.',
  test_answer_failed: 'The model could not answer the test question ({reason}). Try again.',
  test_assistant_unavailable: '{reason}',
  test_budget_exceeded: '{reason}',
  test_question_document_unlinked: 'The expected document is not in a knowledge base the assistant uses.',
  test_question_invalid: 'The test question is not valid: {rule}.',
  test_run_running: 'The test questions are already running. Wait for that run to finish.',
  test_runs_waiting: 'You already have 3 test-question runs waiting or running. Start another when one has finished.',
  too_many_collections: 'An assistant can use at most 20 knowledge bases.',
  too_many_skills: 'An assistant can use at most 20 skills.',
  too_many_tools: 'An assistant can link at most 20 tools directly.',
  tool_change_breaks_assistants: 'Assistants that use the tool would break with this change. See the list.',
  tool_clearance: 'A tool server may not receive conversations at the assistant’s level.',
  tool_definition_superseded: 'The definition is older than the approved one and cannot be approved again.',
  tool_grant_in_use: 'Assistants or skills of the department use the tool. Remove the tool from them first.',
  tool_grant_missing: 'A linked tool is not available to the department. Ask the platform team for a grant, or remove the tool.',
  tool_not_approved: 'The tool has no approved definition yet. It needs both approvals first.',
  tool_not_granted:
    'A linked tool is not active or not available to the assistant’s department. Remove it, or ask a platform admin for a grant.',
  tool_result_level: 'A tool server returns data above the assistant’s level.',
  toolserver_rule: 'The tool server breaks a platform rule: {rule}.',
  toolserver_unreachable: 'The tool server could not be reached ({reason}). Check its address and that it is running.',
  topic_invalid: 'A topic is invalid. Use at most 20 topics per knowledge base, each in lower case letters, digits and hyphens.',
  turn_in_progress: ASSISTANT_REFUSALS.turn_in_progress,
  upload_batch_committed: 'The batch has already been saved with other files.',
  upload_batch_too_large: 'A batch holds 1 to 100 files and at most 500 MB.',
  upload_file_exists: 'File {n} of the batch has already been sent.',
  upload_file_missing: 'File {n} has not been uploaded to the batch.',
  upload_too_large: 'The file is larger than {mb} MB.',
  upload_type_refused: 'Files of the type {extension} cannot be uploaded.',
  version_link_missing: 'The assistant refers to something that is missing: {link}.',
  version_not_increasing: 'The version must be greater than every existing version ({latest}).',
  version_not_restorable: 'Version {number} is the draft or the published version and cannot be restored.',
  version_not_rollbackable: 'Only an earlier published version can be restored.',
  write_tool_refused: 'Write tools are not enabled. Only a tool marked read-only and not destructive can be approved or allowed.',
}

/**
 * UI texts for the worker's refusal and check codes (`Jobs.LastError`, command and preview results; worker #115,
 * #117, issue #116). Shown on runs, commands and previews; an unknown code falls back to `jobMessage`'s generic text.
 */
export const JOB_MESSAGES: Record<string, string> = {
  'attachment.depth': 'The attachment is nested too deep (an e-mail in an e-mail in an e-mail) and is not used.',
  'attachment.hash_mismatch': 'The attachment does not match what the e-mail held. Upload the e-mail again.',
  'attachment.limit': 'The e-mail holds more attached e-mails than can be read, so this one is not used.',
  'attachment.missing': 'The attachment’s content is missing. Upload the e-mail again.',
  'attachment.reference': 'The attachment is only a link to a file elsewhere, so there is nothing to use.',
  'attachment.removed': 'The attachment is no longer in the e-mail.',
  'attachment.too_large': 'The attachment is too large.',
  'change.noise': 'The page changed only in ways that do not affect its text, so nothing was processed again.',
  'clamav.limit': 'The file is too large for the malware scan and is not used.',
  'clamav.timeout': 'The malware scan took too long. It is tried again later.',
  'clamav.unavailable': 'The malware scan is not available right now. It is tried again later.',
  'cms.sitevision': 'The website is built in Sitevision; the ready-made profile is used.',
  'cms.unknown': 'The publishing system is not recognised; a profile has to be made by hand.',
  'collection.unknown': 'The knowledge base does not exist.',
  'command.invalid_payload': 'The command was malformed and did not run. Contact the platform team.',
  'command.unknown_kind': 'This kind of command does not exist. Contact the platform team.',
  'crawl.breaker': 'The website answered with too many errors, so fetching from it is paused for a while.',
  'crawl.cancelled': 'The run was cancelled.',
  'crawl.claims_pending': 'Not all pages found could be fetched in time.',
  'crawl.continued': 'The run continued an earlier one, so removed pages are found at the next full pass.',
  'crawl.host_blocked': 'The website is blocked on the platform and is not fetched.',
  'crawl.host_paused': 'The website answered with too many errors and was paused during the run.',
  'crawl.incremental': 'The run fetched only changed pages, so removed pages are found at the next full pass.',
  'crawl.lastmod_skip': 'Not fetched: the sitemap says the page has not changed since it was last fetched.',
  'crawl.limit_pages': 'The website has more pages than the limit; only the first ones are fetched.',
  'crawl.removal_check': 'The page is no longer in the sitemap, so it was fetched again to see if it still exists.',
  'crawl.retry_after': 'The website asked to wait before more pages are fetched.',
  'crawl.seeds_failed': 'One of the start addresses did not answer.',
  'crawl.seeds_unreachable': 'None of the start addresses could be reached.',
  'deletion.not_awaiting': 'The run is not waiting for a deletion decision.',
  'deletion.rejected': 'The proposed removals were rejected and the documents are kept.',
  'deletion.superseded': 'The proposal was replaced by a newer one from a later run.',
  'document.concurrent_insert': 'The same page was fetched twice at the same time. It is tried again.',
  'document.deleted': 'The document has been removed.',
  'document.no_content': 'The document has no saved content to process again.',
  'document.unknown': 'The document does not exist.',
  'egress.blocked_host': 'The website is on the platform’s block list and is not fetched.',
  'egress.embedded_address': 'The address hides an internal network address and is not fetched.',
  'egress.port': 'Only the standard web ports (80 and 443) and the ports the platform allows can be fetched.',
  'egress.private_address': 'The address leads to an internal network address and is not fetched.',
  'egress.redirect_downgrade': 'The address redirects from https to http, and an insecure redirect is never followed. Ask the website’s owner to redirect to https, or add the https address the redirect should lead to.',
  'egress.scheme': 'Only http and https addresses can be fetched.',
  'egress.userinfo': 'An address with a user name or password in it is not fetched.',
  'embed.bad_vector': 'The AI gateway returned an unusable embedding. Contact the platform team if it happens again.',
  'embed.canary_mismatch': 'The embedding model gives different results than before, so embedding is paused. Contact the platform team.',
  'embed.input_missing': 'The text to embed was not found. Process the document again.',
  'embed.input_rejected': 'The AI gateway refused the text to embed.',
  'embed.invalid_payload': 'The embedding step was requested incorrectly and did not run. Contact the platform team.',
  'embed.profile_changed': 'The embedding profile was changed while this document was being embedded. It is embedded again with the new profile.',
  'embed.profile_unknown': 'The knowledge base’s embedding model does not exist. Contact the platform team.',
  'eval.embedding_profile_unknown': 'The knowledge base’s embedding model does not exist. Contact the platform team.',
  'eval.embedding_residency': 'The embedding model cannot be used at the knowledge base’s level.',
  'eval.embedding_unavailable': 'The questions could not be embedded during the evaluation. Try again in a moment.',
  'eval.invalid_candidate_settings': 'The proposed search settings are not valid. Check the values and try again.',
  'eval.invalid_payload': 'The evaluation was requested incorrectly and did not run. Contact the platform team.',
  'eval.invalid_settings': 'The knowledge base’s search settings are not valid. Check them and try again.',
  'eval.model_not_at_ceiling': 'The chosen model cannot be used at the knowledge base’s level. Choose another model.',
  'eval.model_not_onprem': 'The model for test questions must run on own servers (locally in the AI gateway).',
  'eval.model_unknown': 'The AI gateway does not know the chosen model. Choose another model.',
  'eval.model_unset': 'No model is chosen for creating test questions. Choose one in the evaluation settings.',
  'eval.no_key': 'The platform has no AI gateway key for this level. Contact the platform team.',
  'eval.no_onprem_key': 'There is no key for local models in the AI gateway. Contact the platform team.',
  'eval.no_questions': 'The knowledge base has no active test questions to evaluate with.',
  'eval.request_rejected': 'The AI gateway refused the request. Contact the platform team if it happens again.',
  'eval.search_unavailable': 'The search was not available during the evaluation. Try again in a moment.',
  'eval.stopped': 'The evaluation stopped because the AI gateway did not answer.',
  'eval.unknown_kind': 'This kind of test question job does not exist.',
  'eval.unsupported': 'This kind of evaluation is not available yet.',
  'eval_question.conflict': 'Someone else has changed the test question. Reload and try again.',
  'eval_question.retired': 'The test question has been removed and cannot be changed.',
  'eval_question.unknown': 'The test question does not exist.',
  'eval_question.unknown_document': 'The expected document is not in the knowledge base.',
  'execution.superseded': 'A newer processing of the same document finished first, so this one was dropped.',
  'fetch.abandoned': 'The page still did not answer after several attempts and is left until the next run.',
  'fetch.invalid_payload': 'The fetch was requested incorrectly and did not run. Contact the platform team.',
  'gateway.budget_exhausted':
    'A budget in the AI gateway (the knowledge base’s key, its team’s or its department’s) is used up for now. It is tried again at the next hour.',
  'gateway.delegation_not_applied':
    'The AI gateway did not confirm that it ran the call as the knowledge base’s key, so the result was not used. Contact the platform team.',
  'gateway.forbidden': 'The AI gateway refused the call. Contact the platform team.',
  'gateway.key_unavailable':
    'The knowledge base’s gateway key cannot be used: it is disabled, expired or revoked, or not assigned to the platform. It is tried again at the next hour. Choose another key or ask the gateway team.',
  'gateway.rate_limited': 'Too many calls to the AI gateway right now. It is tried again in a moment.',
  'gateway.residency_above_ceiling': 'The model runs at a location above what this level allows.',
  'gateway.timeout': 'The AI gateway did not answer in time. It is tried again later.',
  'gateway.unavailable': 'The AI gateway is busy right now. It is tried again later.',
  'gateway.unreachable': 'The AI gateway could not be reached. It is tried again later.',
  'host.not_approved': 'The website isn’t open to everyone, and no approval in force covers the address for this source, so it was not fetched.',
  'host.reserved': 'The address belongs to a website that isn’t open to everyone and that is approved for another source, so it was skipped. What was fetched from it earlier is kept.',
  'http.200': 'The address answers.',
  'http.301': 'The address redirects to another address.',
  'http.404': 'The page does not exist (404). Check the address.',
  'http.410': 'The page has been removed (410).',
  'http.5xx': 'The website answered with a server error. Try again later.',
  'http.body_limit': 'The page is too large to fetch.',
  'http.challenge': 'The website answered with a bot check or a block page instead of the page. The last content found is kept and the website is asked again later; ask the website’s owner to let the crawler through.',
  'http.content_type': 'The address gives no content that can be read.',
  'http.moved_out_of_scope': 'The address redirects to a page outside the source.',
  'http.sign_in_page': 'Sign-in page found: the website asks for a sign-in instead of showing the page, so the page cannot be read. Nothing from the sign-in page is stored, and content found earlier is kept. Ask the website’s owner to let the crawler in, or choose addresses that open without a sign-in.',
  'http.soft_404': 'The website answers this address with its page-not-found page instead of an error, so the last content found is kept. Check the address.',
  'http.unexpected': 'The website answered in an unexpected way.',
  'identity-changed': 'The rules for which addresses count as the same page changed, so the document’s address is no longer used.',
  'identity.folded': 'The page is the same as another address on the website and is kept under that address.',
  'job.exception': 'An unexpected error stopped the job. Contact the platform team if it happens again.',
  'level-changed': 'The source’s information class changed: the document is removed at the old class and fetched again at the new one.',
  'net.body': 'The page broke off while it was being fetched. It is tried again later.',
  'net.connect': 'The website could not be reached. It is tried again later.',
  'net.dns': 'The website’s name could not be found. Check the address; it is tried again later.',
  'net.timeout': 'The website did not answer in time. It is tried again later.',
  'node.fatal': 'A processing step failed. Contact the platform team if it happens again.',
  'node.transient': 'A processing step failed for now. It is tried again later.',
  'not-seen': 'A complete run of the website no longer reached the page.',
  'pages.within_limit': 'The number of pages fits within the limit.',
  'parse.empty': 'No text was left after the page was read and cleaned. If the website builds its pages with JavaScript in the browser, the text is not in the page the platform reads: set the source to fetch pages with a browser (JavaScript).',
  'parse.invalid_payload': 'The reading step was requested incorrectly and did not run. Contact the platform team.',
  'parser.conversion_failed': 'The file could not be converted for reading. It is tried again later.',
  'parser.encrypted': 'The file is password-protected or encrypted and cannot be read.',
  'parser.format_deferred': 'This file format is not supported yet.',
  'parser.limit_exceeded': 'The file goes beyond the reader’s safety limits and is not read.',
  'parser.ner_not_ready': 'The name check is not ready yet. It is tried again in a moment.',
  'parser.not_configured': 'The document reader is not set up. Contact the platform team.',
  'parser.ocr_failed': 'Text recognition (OCR) failed. It is tried again later.',
  'parser.resource_limit': 'Reading the file needed more memory than allowed.',
  'parser.timeout': 'Reading the file took too long.',
  'parser.too_large': 'The file is too large to read.',
  'parser.too_many_pages': 'The file has too many pages to read.',
  'parser.unavailable': 'The document reader is not available right now. It is tried again later.',
  'parser.unsupported_format': 'This file format cannot be read.',
  'parser.worker_crashed': 'The document reader stopped while reading the file.',
  'persistent-failure': 'The page has failed in several runs in a row and has not been reached for a long time.',
  'pii.flagged': 'Personal data was found, so the document is held and not used until an admin clears it.',
  'pii.ner_pending': 'The document is held until the check for names has run.',
  'pii.rejected': 'The document was rejected in the personal-data review, so it is held and not used until an admin clears it.',
  'pipeline.refused': 'The processing version could not be used. Contact the platform team.',
  'pipeline.republished': 'The processing was published again while this document was being processed; the new version takes over.',
  'pipeline.unpublished': 'The source’s processing has no published version.',
  'plan.version_unknown': 'The version to publish or roll back to does not exist.',
  'preflight.deadline': 'The check took too long and was stopped. Try again.',
  'preflight.none_reachable': 'None of the addresses answered. Check the addresses and that the website can be reached.',
  'preview.collection_unknown': 'The knowledge base does not exist.',
  'preview.deadline': 'The preview took too long and was stopped. Try with fewer documents.',
  'preview.document_unknown': 'The document does not exist.',
  'preview.invalid_payload': 'The preview was requested incorrectly and did not run.',
  'preview.limit_documents': 'Too many documents for a preview. Choose fewer.',
  'preview.source_unknown': 'The source does not exist.',
  'preview.unknown_kind': 'This kind of preview does not exist.',
  'preview.unsupported': 'This preview is not available yet.',
  'preview.upload_unknown': 'The upload no longer exists.',
  'raw.missing': 'The fetched content no longer exists. Run the preview again.',
  'redirect.cookie_required': 'The address redirects in a loop because the website wants to set a cookie, and cookies are never kept. Ask the website’s owner for an address that answers without a cookie.',
  'redirect.downgrade': 'The address redirects from https to http, and an insecure redirect is never followed. Ask the website’s owner to redirect to https, or add the https address the redirect should lead to.',
  'redirect.invalid': 'The website redirects without a valid address to go to.',
  'redirect.limit': 'The address redirects too many times, or in a loop.',
  'redirect.out_of_scope': 'The address redirects for now to a page outside the source, often a sign-in page, and is skipped.',
  'removed-from-list': 'The address is no longer in the source’s address list.',
  'render.bad_selector':
    'The browser does not accept the value of “Content is ready when this element has text” as a CSS selector, for example #content or main article (without < >). The last content found is kept; correct the setting and run again.',
  'render.busy': 'All browsers that render pages were busy, so the page was not rendered this time.',
  'render.compared': 'The page holds most of its text without JavaScript.',
  'render.empty':
    'The rendered page has little or no main text. It was probably ready before its content loaded: name the element that holds the loaded content under “Content is ready when this element has text”.',
  'render.mostly_empty':
    'At least half of the rendered pages had no main text. They were probably ready before their content loaded: name the element that holds the loaded content under “Content is ready when this element has text”.',
  'render.not_configured': 'No browser for rendering pages is set up on the platform, so pages cannot be fetched with JavaScript. Contact the platform team.',
  'render.selector_not_found':
    'The page loaded, but no element named in “Content is ready when this element has text” had text in time. The last content found is kept; check that the selector names an element the page really shows, or leave the field empty.',
  'render.suggested': 'The page holds much less text without JavaScript than with it.',
  'render.timeout': 'The page did not finish loading in the browser in time. The last content found is kept and the page is tried again later. If the page shows a loading text, name the element that holds the content.',
  'render.unavailable': 'The browser that renders pages could not be reached. The last content found is kept and the page is tried again later.',
  'reprocess.fetch_unsupported': 'This document cannot be fetched again; process the saved content again instead.',
  'robots.disallow': 'The website’s robots.txt does not allow fetching the address. Change the address or ask the website’s owner for permission.',
  'robots.ignored': 'robots.txt is ignored for this website, as a platform administrator decided.',
  'robots.missing': 'The website has no robots.txt; everything may be fetched.',
  'robots.nofollow_ignored': 'The page asks for its links not to be followed, but on the organisation’s own websites they are followed.',
  'robots.noindex': 'The page asks not to be indexed and is not fetched.',
  'robots.noindex_ignored': 'The page asks not to be indexed, but the organisation’s own websites are always fetched.',
  'robots.ok': 'The website’s robots.txt allows fetching.',
  'robots.unreachable': 'The website’s robots.txt could not be read, or a sign-in page came in its place; fetching waits until it answers with its rules.',
  'robots.web_page': 'The website answers with a sign-in page, or with another website’s page, where its robots.txt should be, so it is not known what may be fetched and nothing is. Ask the website’s owner to publish a robots.txt, or to answer 404 when there is none; a platform administrator can also choose to ignore robots.txt for the website.',
  'rule.unaffected': 'The changed processing rule does not affect this document, so its content was kept.',
  'run.cancelled': 'The run was cancelled.',
  'run.unknown': 'The run does not exist.',
  'sample.too_small': 'Too few pages had a sitemap date to judge whether the dates can be trusted.',
  'scope-narrowed': 'The source’s settings changed and the address is no longer within its scope.',
  'scope.excluded': 'The address matches one of the source’s exclude rules.',
  'scope.not_included': 'The address matches none of the source’s include rules.',
  'scope.off_site': 'The address is on a different website from the source.',
  'scope.type': 'The source leaves out this kind of file.',
  'site_profile.host_mismatch': 'The profile is for another website than the source.',
  'site_profile.not_proposed': 'The version is no longer a proposal.',
  'site_profile.unknown': 'The site profile does not exist.',
  'site_profile.version_conflict': 'The profile has changed since you opened it. Reload and try again.',
  'site_profile.version_unknown': 'The profile version does not exist.',
  'sitemap.depth': 'The sitemap points to further sitemaps too many levels deep; the deepest ones are not read.',
  'sitemap.dtd': 'The sitemap contains a DTD and is not read, for security reasons.',
  'sitemap.found': 'A sitemap was found.',
  'sitemap.invalid': 'The sitemap is malformed; pages are found through links. Check its address under Sitemaps.',
  'sitemap.none': 'No sitemap was found; pages are found through links. If the website has one elsewhere, enter its address under Sitemaps.',
  'sitemap.too_large': 'The sitemap is too large; only part of it is used.',
  'sitemap.truncated': 'The sitemap was too long; only part of it is used.',
  'sitemap.unavailable': 'The sitemap could not be fetched; pages are found through links. Check its address under Sitemaps.',
  'source.approval_unread': 'The website has just been approved. The fetching starts in a moment.',
  'source.not_approved': 'The website isn’t open to everyone, and no approval of it is in force. Nothing is fetched until a platform administrator approves it.',
  'source.paused': 'The source is paused. Resume it first.',
  'source.reclassified': 'The source has got another information class. The document is fetched or processed again with it, so nothing is done with the old copy.',
  'source.unknown': 'The source does not exist.',
  'source.withheld': 'The pages of the website are out of the answers, so no preview is made of them until a platform administrator approves the website.',
  'sync.invalid_payload': 'The sync was requested incorrectly and did not run. Contact the platform team.',
  'sync.run_in_progress': 'Another run of the source is still going; this one waits for it.',
  'sync.unsupported': 'This kind of source cannot be synced this way.',
  'tls.invalid_certificate': 'The website’s certificate is not valid; it is not fetched.',
  'trap.calendar': 'The address looks like an endless calendar and is skipped.',
  'trap.endless_path': 'The address repeats parts of itself without end and is skipped.',
  'trap.query_variants': 'The page has too many variants that differ only in their parameters; the rest are skipped.',
  'upload.archive': 'Archives (such as zip files) are not accepted. Upload the files inside instead.',
  'upload.blob_damaged': 'The uploaded file is damaged. Upload it again.',
  'upload.blob_missing': 'The uploaded file is missing. Upload it again.',
  'upload.deleted': 'The file was removed from the upload.',
  'upload.duplicate': 'The same file is already in the source.',
  'upload.hash_mismatch': 'The uploaded file does not match what was sent. Upload it again.',
  'upload.manifest_missing': 'The upload’s file list is missing. Upload the files again.',
  'upload.slot_in_use': 'Another upload is already changing this file.',
  'upload.too_large': 'The file is too large.',
  'upload.type_mismatch': 'The file’s content does not match its file type.',
  'upload.type_unknown': 'The file type could not be recognised.',
  'upload.unknown_slot': 'The file to replace does not exist in the source.',
  'url.host': 'The address has no valid website name.',
  'url.port': 'The address has an invalid port number.',
  'url.scheme': 'Only http and https addresses can be fetched.',
  'url.syntax': 'This is not a valid web address. Check how it is written.',
  'url.userinfo': 'An address with a user name or password in it is not fetched.',
  'version.swapped_back': 'The document went back to an earlier processed version.',
  'version.unaffected': 'The new processing version does not affect this document, so its content was kept.',
}

/** Codes the worker builds at run time (an HTTP status or the service's own code appended): the longest prefix wins. */
export const JOB_MESSAGE_PREFIXES: Readonly<Record<string, string>> = {
  'gateway.http_': 'The AI gateway answered with a server error. It is tried again later.',
  'parser.http_': 'The document reader answered with an error. It is tried again later.',
  'parser.ner_': 'The name check is busy or not available. It is tried again in a moment.',
  'gateway.': 'The AI gateway refused the call. Contact the platform team.',
  'parser.': 'The document reader could not read the file.',
}

/** The text of a worker code, or a generic text that still names the code for support. */
export function jobMessage(code: string): string {
  const exact = JOB_MESSAGES[code]
  if (exact) return exact
  const prefix = Object.keys(JOB_MESSAGE_PREFIXES).filter((p) => code.startsWith(p)).sort((a, b) => b.length - a.length)[0]
  return prefix
    ? `${JOB_MESSAGE_PREFIXES[prefix]} (${code})`
    : `Something went wrong in the processing (${code}). Contact the platform team if it happens again.`
}

/**
 * The outcome of an embedding profile test (admin design §4.5, `POST /api/embedding-profiles/{id}/test`) in plain words,
 * with the fix on the AI gateway side. `{model}`, `{residency}`, `{dimensions}` and `{expected}` are filled by
 * `embeddingTestMessage`.
 */
export const EMBEDDING_TEST_MESSAGES: Record<string, string> = {
  ok: 'The test worked: {model} answered with {dimensions} dimensions at the residency {residency}.',
  model_not_allowed: 'The AI gateway key of this residency may not use {model}. In the gateway, add the model to the key\'s allowed models, or choose a model the key may use.',
  model_not_found: 'The AI gateway has no model called {model}. Check the name against the gateway\'s model list.',
  max_residency_not_met: 'The AI gateway has no provider for {model} at or below the residency {residency}. In the gateway, add a deployment at that residency, or raise the profile\'s ceiling.',
  bad_vector: 'The AI gateway returned {dimensions} dimensions, but the profile has {expected}. Turn on Send dimensions if the model can shorten its vectors, or set the profile\'s size to {dimensions}.',
  residency_refused: 'The AI gateway answered from a residency ({residency}) above the profile\'s ceiling. Check the routes of {model} in the gateway.',
  canary_mismatch: 'The model now gives different embeddings than the ones already indexed, so the change is refused. Check which model the gateway serves under {model}.',
  gateway_not_configured: 'No AI gateway is configured for the admin service, so the profile cannot be tested.',
  gateway_key_missing: 'The admin service may not call the AI gateway at the residency {residency}. Check its credential key (Gateway:Key) in the deployment and the key’s allowed residencies in the gateway.',
  gateway_unavailable: 'The AI gateway could not be reached or failed. Try again in a moment.',
}

/** A test outcome as plain words for the values tested (`profile`); an unknown gateway code is named so support can find it. */
export function embeddingTestMessage(
  result: { ok: boolean; dimensions?: number | null; residency?: string | null; error?: string | null },
  profile: { gatewayModel: string; dimensions: number; maxResidency: string },
): string {
  const key = result.ok ? 'ok' : (result.error ?? 'error')
  const template = EMBEDDING_TEST_MESSAGES[key] ?? `The test embedding failed (${key}). Contact the platform team if it happens again.`
  return formatMessage(template, {
    model: profile.gatewayModel,
    residency: result.residency ?? profile.maxResidency,
    dimensions: result.dimensions ?? undefined,
    expected: profile.dimensions,
  })
}

/** Why an object's gateway key cannot be used now, beside its [Unavailable] badge (admin design §5.5.2, §5.5.4; B-44). */
export const KEY_UNAVAILABLE_MESSAGES: Record<string, string> = {
  missing: 'The gateway key is not known to the platform.',
  disabled: 'The gateway key is disabled.',
  expired: 'The gateway key has expired.',
  revoked: 'The gateway key has been revoked.',
  not_active: 'The gateway key is not active.',
  owner_inactive: 'The team or department of the gateway key is inactive.',
  unusable: 'The gateway key allows no residency in common with the platform’s key.',
  budget_key: 'The key’s budget is used up.',
  budget_team: 'The team’s budget is used up.',
  budget_department: 'The department’s budget is used up.',
}

/** The cost views' sentences (admin design §8.6). */
export const COST_MESSAGES = {
  estimatedNote: (calls: string) => `Estimated: ${calls} calls had no cost from the gateway and are priced from the model list.`,
  gatewayRecord: 'The gateway’s figures are the record for internal charging; they also count retries and fallbacks.',
  empty: 'No model calls in this period.',
  ownDepartmentOnly: 'Only the department that owns the knowledge base sees its cost.',
  gatewayFigures: (cost: string, requests: string) => `The AI gateway counted ${cost} in ${requests} requests for the key.`,
  sharedKey: 'The gateway’s figures are the key’s: when other assistants or knowledge bases share the key, theirs are included.',
} as const

/** The Content gaps card (admin design §8.7). */
export const CONTENT_GAP_MESSAGES = {
  share: (share: string, notFound: string, general: string) =>
    `${share} of the questions in this period were not answered from the knowledge (${notFound} not found, ${general} answered from general knowledge).`,
  empty: 'No question in this period ended not found or was answered from general knowledge.',
} as const

/** The sentences of the Feedback on documents card (admin design §8.8, B-66). */
export const DOCUMENT_FEEDBACK_MESSAGES = {
  explanation: 'A document counts each time an answer that cited it was rated. A downvote may be about the answer, not the document.',
  empty: 'No rated answer cited this knowledge base in this period.',
} as const

/** Settings → Personal data's false positives per type (admin design §5.10): a report for tuning the flag rules. */
export const PII_FALSE_POSITIVE_MESSAGES = {
  explanation:
    'Documents a person marked as a false positive in the last 90 days, by the type that was wrong. Use it to tune the rules above. Nothing here changes them.',
  empty: 'No document was marked as a false positive in the last 90 days.',
} as const

/**
 * The admin assistant's errors (admin design §18.2, §18.7), shown inline in the panel's transcript: the stream's `error`
 * codes and the chat route's refusals by code, then the failures that have no code. Kept apart from ERROR_MESSAGES, which
 * holds exactly the codes of contracts/admin/v1/error-codes.json; the three refusals that are in both share
 * ASSISTANT_REFUSALS.
 */
export const ADMIN_ASSISTANT_MESSAGES: Record<string, string> = {
  residency_not_met: 'This chat touched sensitive content, which needs an on-prem model. None is available.',
  gateway_unavailable: 'The AI gateway could not be reached. Ask again in a moment.',
  budget_exceeded: 'The assistant’s budget in the AI gateway is used up for now. Try again later, or ask the platform team.',
  limit_reached: 'The question needed more work than one answer may use. Ask something narrower.',
  // The chat route's refusals are HTTP codes of the contract too: one sentence each (ASSISTANT_REFUSALS).
  admin_assistant_off: ASSISTANT_REFUSALS.admin_assistant_off,
  turn_in_progress: ASSISTANT_REFUSALS.turn_in_progress,
  conversation_required: ASSISTANT_REFUSALS.conversation_required,
}

/** The assistant's failures that have no code. */
export const ADMIN_ASSISTANT_FAILURES = {
  rateLimited: 'You have asked many questions in a short time. Wait a minute and ask again.',
  brokenOff: 'The answer broke off before it was finished. Ask again.',
  conversationGone: 'This chat is no longer available. Start a new chat.',
  unknown: 'The assistant could not answer. Ask again.',
} as const

/** When the problem has no code we know: by status. */
/** Help's states (admin design §19.4): a deployment without the handbook, an address that names no page of it. */
export const HELP_MESSAGES = {
  unavailable: 'Help is not available in this deployment. The handbook comes with the release; ask the platform team to install a release that includes it.',
  unknownPage: 'There is no help page at this address. It may have been renamed: choose a page from the contents.',
  noResults: 'The handbook has nothing on that. Try other words, or choose a page from the contents.',
  weakResults: 'Nothing in the handbook answers that well. These sections come closest:',
} as const

export const STATUS_MESSAGES = {
  offline: 'The server cannot be reached. Check your connection and try again.',
  unknown: 'Something went wrong. Try again.',
  401: 'Your session has expired. Sign in again.',
  403: 'You do not have permission to do that.',
  404: 'It no longer exists. Reload the page.',
  409: 'The change conflicts with something that already exists.',
  429: 'Too many requests. Wait a moment and try again.',
  server: 'The server had a problem. Try again in a moment.',
  rejected: 'The request was refused. Check what you have filled in.',
} as const

/** Fills `{name}` placeholders; a missing parameter leaves its placeholder out. */
export function formatMessage(template: string, params?: Record<string, unknown>): string {
  return template.replace(/\{(\w+)\}/g, (_, name: string) => (params?.[name] === undefined ? '' : String(params[name])))
}

/**
 * A `platform_rule` refusal's text by its `constraint`, where the generic one would name the constraint raw and point at
 * fields the refusal does not mark.
 */
export const PLATFORM_RULE_MESSAGES: Record<string, string> = {
  limits_from_gateway: 'The AI gateway now sends this model’s limits, so they can no longer be set here. Reload the page to see them.',
}

/**
 * Why a test sign-in failed (identity design §19; the codes are SETUP_TEST_REASONS in setup/setupValues.ts): the step that
 * failed and what to do. An unknown code gets `setupTestMessage`'s generic text, naming the code.
 */
export const SETUP_TEST_MESSAGES: Record<string, string> = {
  authority_invalid:
    'The provider address is not valid. Enter the full https address of the provider, without a query or #, for example https://login.example.org/realms/fors.',
  authority_unreachable:
    'kalla-admin could not reach the provider address. Check the address, and that kalla-admin can reach the provider through the network and any proxy. On a Docker Compose host with the host firewall, kalla-admin reaches only the provider the deployment names: run init-deployment.sh again with --oidc-authority and this address, then the host firewall.',
  tls: 'kalla-admin does not trust the provider’s certificate. Add the provider’s certificate authority to kalla-admin’s trusted certificates, or check the address.',
  redirected:
    'The provider address answered with a redirect, and kalla-admin follows none. Enter the address the provider names as its issuer, exactly.',
  not_discovery:
    'The provider address does not lead to a sign-in discovery document. Check the address: for Keycloak it ends with /realms/ and the realm, for Entra ID with /v2.0.',
  issuer_mismatch:
    'The provider names itself with another address (its issuer). Enter exactly the issuer address the provider names, including any trailing slash.',
  insecure_endpoint: 'The provider lists an address that is not https, and kalla-admin signs in over https only. Fix the provider’s public address.',
  par_required:
    'The provider requires pushed authorization requests, which kalla-admin does not make. Turn that requirement off for this client at the provider.',
  keys_unavailable: 'kalla-admin could not fetch the provider’s signing keys. Check that the provider publishes its keys and that kalla-admin can reach them.',
  stored_secret_unreadable: 'The stored client secret can no longer be read. Type the client secret again.',
  provider_error:
    'The provider sent you back with an error instead of signing you in. Check that the redirect URI is registered for this client, that the client is enabled and that you may use it. Then test again.',
  token_refused: 'The provider refused kalla-admin’s sign-in request. Most often the client secret or the client ID is wrong. Check both and test again.',
  token_endpoint_unreachable:
    'kalla-admin could not reach the provider’s token address. Check that kalla-admin can reach the provider through the network and any proxy.',
  id_token_missing: 'The provider sent no ID token. Check that the client is an OpenID Connect client that allows the openid scope.',
  id_token_invalid:
    'The provider’s ID token did not pass the checks of its signature, issuer, audience (the client ID) or lifetime. Check the client ID, and that the clocks of kalla-admin and the provider are right.',
  nonce_mismatch: 'The provider’s answer did not belong to this test. Test again.',
  secret_required:
    'You changed the provider address or the client ID, so the stored client secret is not sent to it. Type the client secret of this client.',
  deployment_secret_without_authority:
    'The deployment sets the client secret but not the provider address, so that secret is not sent to an address typed here. Set the provider address in the deployment too, or remove the deployment’s secret.',
  provider_url_invalid:
    'The provider address is not valid. Enter the full https address of the provider’s discovery document, without a query or #, for example https://login.example.org/realms/fors/.well-known/openid-configuration.',
  client_refused: 'The provider refused this client ID or client secret. Check both at the provider and check again.',
  client_unverified: 'The provider’s answer did not say whether it accepts this client ID and client secret.',
  browser_mismatch: 'The sign-in finished in another browser than the one that started the test. Test again, and sign in in the window the test opens.',
  session_expired: 'Your setup session ended before the sign-in finished. Enter the setup code again, then test again.',
  unknown_test: 'The test is unknown, already used or expired. Test again.',
  wrong_tenant: 'The account does not belong to the tenant under Tenant ID. Check the tenant ID, or sign in with an account of that tenant.',
  guest_refused: 'The account is a guest account, and guests are refused. Sign in with an account of your own organisation, or turn off Refuse guests.',
}

/** A test reason's text; an unknown code gets a generic text that names it. */
export function setupTestMessage(reason: string): string {
  return SETUP_TEST_MESSAGES[reason] ?? `The test sign-in failed (${reason}). Check the values and test again.`
}

/** Why `POST /bff/setup/complete` refused to save (`setup_test_required`; SETUP_COMPLETE_REASONS in setup/setupValues.ts). */
export const SETUP_COMPLETE_MESSAGES: Record<string, string> = {
  unknown_test: 'The test is unknown to this setup session. Test sign-in again, then finish.',
  not_latest: 'A newer test was started. Wait for its result, then finish.',
  not_passed: 'The latest test sign-in did not pass. Test again.',
  not_platform_admin: 'The person who tested is not a platform admin. Give them the role rag-platform-admin at the provider and test again.',
  values_changed: 'The values differ from the ones tested. Test sign-in again with these values.',
  admin_test_required:
    'Open WebUI’s values are saved only after a passed test sign-in by a platform admin in this setup session. Go to the Sign-in step and test sign-in first.',
}

/** A completion refusal's text; an unknown code gets a generic text that names it. */
export function setupCompleteMessage(reason: string): string {
  return SETUP_COMPLETE_MESSAGES[reason] ?? `Saving needs a passed test sign-in by a platform admin (${reason}). Test sign-in again.`
}

/**
 * Open WebUI's step (admin design §5.11 step 4) checks instead of signing in: where a reason of SETUP_TEST_REASONS or
 * SETUP_COMPLETE_REASONS needs other words there (the address is a discovery document's, and the step has a Check button and
 * Save, not Test sign-in and Finish), its text; every other reason keeps its text above.
 */
export const OPENWEBUI_CHECK_MESSAGES: Record<string, string> = {
  redirected:
    'The provider address answered with a redirect, and kalla-admin follows none. Enter the discovery document’s address exactly: the issuer followed by /.well-known/openid-configuration.',
  not_discovery:
    'The provider address does not lead to a sign-in discovery document. Check the address: it ends with /.well-known/openid-configuration.',
  issuer_mismatch:
    'The discovery document names another issuer than the address it was fetched from. Enter the issuer the provider names, followed by /.well-known/openid-configuration.',
  unknown_test: 'The check is unknown to this setup session. Check again, then save.',
  not_latest: 'A newer check was made. Save after the newest one.',
  not_passed: 'The latest check did not pass. Check again.',
  values_changed: 'The values differ from the ones checked. Check again with these values.',
}

/** A reason's text in Open WebUI's step: its own wording where it has one, else the test's or the completion's. */
export function openWebUiCheckMessage(reason: string): string {
  return OPENWEBUI_CHECK_MESSAGES[reason] ?? SETUP_TEST_MESSAGES[reason] ?? setupCompleteMessage(reason)
}

/**
 * The proposal card's sentences for a choice that did not go through and has no code of its own (admin design §18.13):
 * the confirmation route's 403 (the user's role no longer allows the change). `action_gone`,
 * `admin_assistant_writes_off` and a route's validation codes are in ERROR_MESSAGES; a choice that never reached the
 * server is STATUS_MESSAGES' by status.
 */
export const ADMIN_ASSISTANT_ACTION_MESSAGES = {
  forbidden: 'Your role no longer allows this change.',
} as const
