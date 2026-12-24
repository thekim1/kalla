---
title: Failure reasons
kind: reference
policy: read
topics: [runs, errors]
also: [worker error, failed run, felorsak, misslyckad körning, varför misslyckades, fel vid hämtning]
since: 0.13.0
generated: true
sources: [src/admin-ui/src/utils/messages.ts]
---

# Failure reasons

The worker's codes for a failed or refused run, command or preview, and the text the admin UI shows.

## How do I read a failure reason?

A failure reason is the worker's code for why a run, a command or a preview failed or was refused, such as `upload.archive`. The admin UI shows the text of the code. A code that starts with `gateway.` or `parser.` and is not listed here gets the text of its prefix with the code after it, and any other unknown code a general text that names the code for support.

## attachment.depth

The failure reason `attachment.depth` is shown as “The attachment is nested too deep (an e-mail in an e-mail in an e-mail) and is not used.”

## attachment.hash_mismatch

The failure reason `attachment.hash_mismatch` is shown as “The attachment does not match what the e-mail held. Upload the e-mail again.”

## attachment.limit

The failure reason `attachment.limit` is shown as “The e-mail holds more attached e-mails than can be read, so this one is not used.”

## attachment.missing

The failure reason `attachment.missing` is shown as “The attachment’s content is missing. Upload the e-mail again.”

## attachment.reference

The failure reason `attachment.reference` is shown as “The attachment is only a link to a file elsewhere, so there is nothing to use.”

## attachment.removed

The failure reason `attachment.removed` is shown as “The attachment is no longer in the e-mail.”

## attachment.too_large

The failure reason `attachment.too_large` is shown as “The attachment is too large.”

## change.noise

The failure reason `change.noise` is shown as “The page changed only in ways that do not affect its text, so nothing was processed again.”

## clamav.limit

The failure reason `clamav.limit` is shown as “The file is too large for the malware scan and is not used.”

## clamav.timeout

The failure reason `clamav.timeout` is shown as “The malware scan took too long. It is tried again later.”

## clamav.unavailable

The failure reason `clamav.unavailable` is shown as “The malware scan is not available right now. It is tried again later.”

## cms.sitevision

The failure reason `cms.sitevision` is shown as “The website is built in Sitevision; the ready-made profile is used.”

## cms.unknown

The failure reason `cms.unknown` is shown as “The publishing system is not recognised; a profile has to be made by hand.”

## collection.unknown

The failure reason `collection.unknown` is shown as “The knowledge base does not exist.”

## command.invalid_payload

The failure reason `command.invalid_payload` is shown as “The command was malformed and did not run. Contact the platform team.”

## command.unknown_kind

The failure reason `command.unknown_kind` is shown as “This kind of command does not exist. Contact the platform team.”

## crawl.breaker

The failure reason `crawl.breaker` is shown as “The website answered with too many errors, so fetching from it is paused for a while.”

## crawl.cancelled

The failure reason `crawl.cancelled` is shown as “The run was cancelled.”

## crawl.claims_pending

The failure reason `crawl.claims_pending` is shown as “Not all pages found could be fetched in time.”

## crawl.continued

The failure reason `crawl.continued` is shown as “The run continued an earlier one, so removed pages are found at the next full pass.”

## crawl.host_blocked

The failure reason `crawl.host_blocked` is shown as “The website is blocked on the platform and is not fetched.”

## crawl.host_paused

The failure reason `crawl.host_paused` is shown as “The website answered with too many errors and was paused during the run.”

## crawl.incremental

The failure reason `crawl.incremental` is shown as “The run fetched only changed pages, so removed pages are found at the next full pass.”

## crawl.lastmod_skip

The failure reason `crawl.lastmod_skip` is shown as “Not fetched: the sitemap says the page has not changed since it was last fetched.”

## crawl.limit_pages

The failure reason `crawl.limit_pages` is shown as “The website has more pages than the limit; only the first ones are fetched.”

## crawl.removal_check

The failure reason `crawl.removal_check` is shown as “The page is no longer in the sitemap, so it was fetched again to see if it still exists.”

## crawl.retry_after

The failure reason `crawl.retry_after` is shown as “The website asked to wait before more pages are fetched.”

## crawl.seeds_failed

The failure reason `crawl.seeds_failed` is shown as “One of the start addresses did not answer.”

## crawl.seeds_unreachable

The failure reason `crawl.seeds_unreachable` is shown as “None of the start addresses could be reached.”

## deletion.not_awaiting

The failure reason `deletion.not_awaiting` is shown as “The run is not waiting for a deletion decision.”

## deletion.rejected

The failure reason `deletion.rejected` is shown as “The proposed removals were rejected and the documents are kept.”

## deletion.superseded

The failure reason `deletion.superseded` is shown as “The proposal was replaced by a newer one from a later run.”

## document.concurrent_insert

The failure reason `document.concurrent_insert` is shown as “The same page was fetched twice at the same time. It is tried again.”

## document.deleted

The failure reason `document.deleted` is shown as “The document has been removed.”

## document.no_content

The failure reason `document.no_content` is shown as “The document has no saved content to process again.”

## document.unknown

The failure reason `document.unknown` is shown as “The document does not exist.”

## egress.blocked_host

The failure reason `egress.blocked_host` is shown as “The website is on the platform’s block list and is not fetched.”

## egress.embedded_address

The failure reason `egress.embedded_address` is shown as “The address hides an internal network address and is not fetched.”

## egress.port

The failure reason `egress.port` is shown as “Only the standard web ports (80 and 443) and the ports the platform allows can be fetched.”

## egress.private_address

The failure reason `egress.private_address` is shown as “The address leads to an internal network address and is not fetched.”

## egress.redirect_downgrade

The failure reason `egress.redirect_downgrade` is shown as “The address redirects from https to http, and an insecure redirect is never followed. Ask the website’s owner to redirect to https, or add the https address the redirect should lead to.”

## egress.scheme

The failure reason `egress.scheme` is shown as “Only http and https addresses can be fetched.”

## egress.userinfo

The failure reason `egress.userinfo` is shown as “An address with a user name or password in it is not fetched.”

## embed.bad_vector

The failure reason `embed.bad_vector` is shown as “The AI gateway returned an unusable embedding. Contact the platform team if it happens again.”

## embed.canary_mismatch

The failure reason `embed.canary_mismatch` is shown as “The embedding model gives different results than before, so embedding is paused. Contact the platform team.”

## embed.input_missing

The failure reason `embed.input_missing` is shown as “The text to embed was not found. Process the document again.”

## embed.input_rejected

The failure reason `embed.input_rejected` is shown as “The AI gateway refused the text to embed.”

## embed.invalid_payload

The failure reason `embed.invalid_payload` is shown as “The embedding step was requested incorrectly and did not run. Contact the platform team.”

## embed.profile_changed

The failure reason `embed.profile_changed` is shown as “The embedding profile was changed while this document was being embedded. It is embedded again with the new profile.”

## embed.profile_unknown

The failure reason `embed.profile_unknown` is shown as “The knowledge base’s embedding model does not exist. Contact the platform team.”

## eval.embedding_profile_unknown

The failure reason `eval.embedding_profile_unknown` is shown as “The knowledge base’s embedding model does not exist. Contact the platform team.”

## eval.embedding_residency

The failure reason `eval.embedding_residency` is shown as “The embedding model cannot be used at the knowledge base’s level.”

## eval.embedding_unavailable

The failure reason `eval.embedding_unavailable` is shown as “The questions could not be embedded during the evaluation. Try again in a moment.”

## eval.invalid_candidate_settings

The failure reason `eval.invalid_candidate_settings` is shown as “The proposed search settings are not valid. Check the values and try again.”

## eval.invalid_payload

The failure reason `eval.invalid_payload` is shown as “The evaluation was requested incorrectly and did not run. Contact the platform team.”

## eval.invalid_settings

The failure reason `eval.invalid_settings` is shown as “The knowledge base’s search settings are not valid. Check them and try again.”

## eval.model_not_at_ceiling

The failure reason `eval.model_not_at_ceiling` is shown as “The chosen model cannot be used at the knowledge base’s level. Choose another model.”

## eval.model_not_onprem

The failure reason `eval.model_not_onprem` is shown as “The model for test questions must run on own servers (locally in the AI gateway).”

## eval.model_unknown

The failure reason `eval.model_unknown` is shown as “The AI gateway does not know the chosen model. Choose another model.”

## eval.model_unset

The failure reason `eval.model_unset` is shown as “No model is chosen for creating test questions. Choose one in the evaluation settings.”

## eval.no_key

The failure reason `eval.no_key` is shown as “The platform has no AI gateway key for this level. Contact the platform team.”

## eval.no_onprem_key

The failure reason `eval.no_onprem_key` is shown as “There is no key for local models in the AI gateway. Contact the platform team.”

## eval.no_questions

The failure reason `eval.no_questions` is shown as “The knowledge base has no active test questions to evaluate with.”

## eval.request_rejected

The failure reason `eval.request_rejected` is shown as “The AI gateway refused the request. Contact the platform team if it happens again.”

## eval.search_unavailable

The failure reason `eval.search_unavailable` is shown as “The search was not available during the evaluation. Try again in a moment.”

## eval.stopped

The failure reason `eval.stopped` is shown as “The evaluation stopped because the AI gateway did not answer.”

## eval.unknown_kind

The failure reason `eval.unknown_kind` is shown as “This kind of test question job does not exist.”

## eval.unsupported

The failure reason `eval.unsupported` is shown as “This kind of evaluation is not available yet.”

## eval_question.conflict

The failure reason `eval_question.conflict` is shown as “Someone else has changed the test question. Reload and try again.”

## eval_question.retired

The failure reason `eval_question.retired` is shown as “The test question has been removed and cannot be changed.”

## eval_question.unknown

The failure reason `eval_question.unknown` is shown as “The test question does not exist.”

## eval_question.unknown_document

The failure reason `eval_question.unknown_document` is shown as “The expected document is not in the knowledge base.”

## execution.superseded

The failure reason `execution.superseded` is shown as “A newer processing of the same document finished first, so this one was dropped.”

## fetch.abandoned

The failure reason `fetch.abandoned` is shown as “The page still did not answer after several attempts and is left until the next run.”

## fetch.invalid_payload

The failure reason `fetch.invalid_payload` is shown as “The fetch was requested incorrectly and did not run. Contact the platform team.”

## gateway.budget_exhausted

The failure reason `gateway.budget_exhausted` is shown as “A budget in the AI gateway (the knowledge base’s key, its team’s or its department’s) is used up for now. It is tried again at the next hour.”

## gateway.delegation_not_applied

The failure reason `gateway.delegation_not_applied` is shown as “The AI gateway did not confirm that it ran the call as the knowledge base’s key, so the result was not used. Contact the platform team.”

## gateway.forbidden

The failure reason `gateway.forbidden` is shown as “The AI gateway refused the call. Contact the platform team.”

## gateway.key_unavailable

The failure reason `gateway.key_unavailable` is shown as “The knowledge base’s gateway key cannot be used: it is disabled, expired or revoked, or not assigned to the platform. It is tried again at the next hour. Choose another key or ask the gateway team.”

## gateway.rate_limited

The failure reason `gateway.rate_limited` is shown as “Too many calls to the AI gateway right now. It is tried again in a moment.”

## gateway.residency_above_ceiling

The failure reason `gateway.residency_above_ceiling` is shown as “The model runs at a location above what this level allows.”

## gateway.timeout

The failure reason `gateway.timeout` is shown as “The AI gateway did not answer in time. It is tried again later.”

## gateway.unavailable

The failure reason `gateway.unavailable` is shown as “The AI gateway is busy right now. It is tried again later.”

## gateway.unreachable

The failure reason `gateway.unreachable` is shown as “The AI gateway could not be reached. It is tried again later.”

## host.not_approved

The failure reason `host.not_approved` is shown as “The website isn’t open to everyone, and no approval in force covers the address for this source, so it was not fetched.”

## host.reserved

The failure reason `host.reserved` is shown as “The address belongs to a website that isn’t open to everyone and that is approved for another source, so it was skipped. What was fetched from it earlier is kept.”

## http.200

The failure reason `http.200` is shown as “The address answers.”

## http.301

The failure reason `http.301` is shown as “The address redirects to another address.”

## http.404

The failure reason `http.404` is shown as “The page does not exist (404). Check the address.”

## http.410

The failure reason `http.410` is shown as “The page has been removed (410).”

## http.5xx

The failure reason `http.5xx` is shown as “The website answered with a server error. Try again later.”

## http.body_limit

The failure reason `http.body_limit` is shown as “The page is too large to fetch.”

## http.challenge

The failure reason `http.challenge` is shown as “The website answered with a bot check or a block page instead of the page. The last content found is kept and the website is asked again later; ask the website’s owner to let the crawler through.”

## http.content_type

The failure reason `http.content_type` is shown as “The address gives no content that can be read.”

## http.moved_out_of_scope

The failure reason `http.moved_out_of_scope` is shown as “The address redirects to a page outside the source.”

## http.sign_in_page

The failure reason `http.sign_in_page` is shown as “Sign-in page found: the website asks for a sign-in instead of showing the page, so the page cannot be read. Nothing from the sign-in page is stored, and content found earlier is kept. Ask the website’s owner to let the crawler in, or choose addresses that open without a sign-in.”

## http.soft_404

The failure reason `http.soft_404` is shown as “The website answers this address with its page-not-found page instead of an error, so the last content found is kept. Check the address.”

## http.unexpected

The failure reason `http.unexpected` is shown as “The website answered in an unexpected way.”

## identity-changed

The failure reason `identity-changed` is shown as “The rules for which addresses count as the same page changed, so the document’s address is no longer used.”

## identity.folded

The failure reason `identity.folded` is shown as “The page is the same as another address on the website and is kept under that address.”

## job.exception

The failure reason `job.exception` is shown as “An unexpected error stopped the job. Contact the platform team if it happens again.”

## level-changed

The failure reason `level-changed` is shown as “The source’s information class changed: the document is removed at the old class and fetched again at the new one.”

## net.body

The failure reason `net.body` is shown as “The page broke off while it was being fetched. It is tried again later.”

## net.connect

The failure reason `net.connect` is shown as “The website could not be reached. It is tried again later.”

## net.dns

The failure reason `net.dns` is shown as “The website’s name could not be found. Check the address; it is tried again later.”

## net.timeout

The failure reason `net.timeout` is shown as “The website did not answer in time. It is tried again later.”

## node.fatal

The failure reason `node.fatal` is shown as “A processing step failed. Contact the platform team if it happens again.”

## node.transient

The failure reason `node.transient` is shown as “A processing step failed for now. It is tried again later.”

## not-seen

The failure reason `not-seen` is shown as “A complete run of the website no longer reached the page.”

## pages.within_limit

The failure reason `pages.within_limit` is shown as “The number of pages fits within the limit.”

## parse.empty

The failure reason `parse.empty` is shown as “No text was left after the page was read and cleaned. If the website builds its pages with JavaScript in the browser, the text is not in the page the platform reads: set the source to fetch pages with a browser (JavaScript).”

## parse.invalid_payload

The failure reason `parse.invalid_payload` is shown as “The reading step was requested incorrectly and did not run. Contact the platform team.”

## parser.conversion_failed

The failure reason `parser.conversion_failed` is shown as “The file could not be converted for reading. It is tried again later.”

## parser.encrypted

The failure reason `parser.encrypted` is shown as “The file is password-protected or encrypted and cannot be read.”

## parser.format_deferred

The failure reason `parser.format_deferred` is shown as “This file format is not supported yet.”

## parser.limit_exceeded

The failure reason `parser.limit_exceeded` is shown as “The file goes beyond the reader’s safety limits and is not read.”

## parser.ner_not_ready

The failure reason `parser.ner_not_ready` is shown as “The name check is not ready yet. It is tried again in a moment.”

## parser.not_configured

The failure reason `parser.not_configured` is shown as “The document reader is not set up. Contact the platform team.”

## parser.ocr_failed

The failure reason `parser.ocr_failed` is shown as “Text recognition (OCR) failed. It is tried again later.”

## parser.resource_limit

The failure reason `parser.resource_limit` is shown as “Reading the file needed more memory than allowed.”

## parser.timeout

The failure reason `parser.timeout` is shown as “Reading the file took too long.”

## parser.too_large

The failure reason `parser.too_large` is shown as “The file is too large to read.”

## parser.too_many_pages

The failure reason `parser.too_many_pages` is shown as “The file has too many pages to read.”

## parser.unavailable

The failure reason `parser.unavailable` is shown as “The document reader is not available right now. It is tried again later.”

## parser.unsupported_format

The failure reason `parser.unsupported_format` is shown as “This file format cannot be read.”

## parser.worker_crashed

The failure reason `parser.worker_crashed` is shown as “The document reader stopped while reading the file.”

## persistent-failure

The failure reason `persistent-failure` is shown as “The page has failed in several runs in a row and has not been reached for a long time.”

## pii.flagged

The failure reason `pii.flagged` is shown as “Personal data was found, so the document is held and not used until an admin clears it.”

## pii.ner_pending

The failure reason `pii.ner_pending` is shown as “The document is held until the check for names has run.”

## pii.rejected

The failure reason `pii.rejected` is shown as “The document was rejected in the personal-data review, so it is held and not used until an admin clears it.”

## pipeline.refused

The failure reason `pipeline.refused` is shown as “The processing version could not be used. Contact the platform team.”

## pipeline.republished

The failure reason `pipeline.republished` is shown as “The processing was published again while this document was being processed; the new version takes over.”

## pipeline.unpublished

The failure reason `pipeline.unpublished` is shown as “The source’s processing has no published version.”

## plan.version_unknown

The failure reason `plan.version_unknown` is shown as “The version to publish or roll back to does not exist.”

## preflight.deadline

The failure reason `preflight.deadline` is shown as “The check took too long and was stopped. Try again.”

## preflight.none_reachable

The failure reason `preflight.none_reachable` is shown as “None of the addresses answered. Check the addresses and that the website can be reached.”

## preview.collection_unknown

The failure reason `preview.collection_unknown` is shown as “The knowledge base does not exist.”

## preview.deadline

The failure reason `preview.deadline` is shown as “The preview took too long and was stopped. Try with fewer documents.”

## preview.document_unknown

The failure reason `preview.document_unknown` is shown as “The document does not exist.”

## preview.invalid_payload

The failure reason `preview.invalid_payload` is shown as “The preview was requested incorrectly and did not run.”

## preview.limit_documents

The failure reason `preview.limit_documents` is shown as “Too many documents for a preview. Choose fewer.”

## preview.source_unknown

The failure reason `preview.source_unknown` is shown as “The source does not exist.”

## preview.unknown_kind

The failure reason `preview.unknown_kind` is shown as “This kind of preview does not exist.”

## preview.unsupported

The failure reason `preview.unsupported` is shown as “This preview is not available yet.”

## preview.upload_unknown

The failure reason `preview.upload_unknown` is shown as “The upload no longer exists.”

## raw.missing

The failure reason `raw.missing` is shown as “The fetched content no longer exists. Run the preview again.”

## redirect.cookie_required

The failure reason `redirect.cookie_required` is shown as “The address redirects in a loop because the website wants to set a cookie, and cookies are never kept. Ask the website’s owner for an address that answers without a cookie.”

## redirect.downgrade

The failure reason `redirect.downgrade` is shown as “The address redirects from https to http, and an insecure redirect is never followed. Ask the website’s owner to redirect to https, or add the https address the redirect should lead to.”

## redirect.invalid

The failure reason `redirect.invalid` is shown as “The website redirects without a valid address to go to.”

## redirect.limit

The failure reason `redirect.limit` is shown as “The address redirects too many times, or in a loop.”

## redirect.out_of_scope

The failure reason `redirect.out_of_scope` is shown as “The address redirects for now to a page outside the source, often a sign-in page, and is skipped.”

## removed-from-list

The failure reason `removed-from-list` is shown as “The address is no longer in the source’s address list.”

## render.bad_selector

The failure reason `render.bad_selector` is shown as “The browser does not accept the value of "Content is ready when this element has text" as a CSS selector, for example #content or main article (without < >). The last content found is kept; correct the setting and run again.”

## render.busy

The failure reason `render.busy` is shown as “All browsers that render pages were busy, so the page was not rendered this time.”

## render.compared

The failure reason `render.compared` is shown as “The page holds most of its text without JavaScript.”

## render.empty

The failure reason `render.empty` is shown as “The rendered page has little or no main text. It was probably ready before its content loaded: name the element that holds the loaded content under "Content is ready when this element has text".”

## render.mostly_empty

The failure reason `render.mostly_empty` is shown as “At least half of the rendered pages had no main text. They were probably ready before their content loaded: name the element that holds the loaded content under "Content is ready when this element has text".”

## render.not_configured

The failure reason `render.not_configured` is shown as “No browser for rendering pages is set up on the platform, so pages cannot be fetched with JavaScript. Contact the platform team.”

## render.selector_not_found

The failure reason `render.selector_not_found` is shown as “The page loaded, but no element named in "Content is ready when this element has text" had text in time. The last content found is kept; check that the selector names an element the page really shows, or leave the field empty.”

## render.suggested

The failure reason `render.suggested` is shown as “The page holds much less text without JavaScript than with it.”

## render.timeout

The failure reason `render.timeout` is shown as “The page did not finish loading in the browser in time. The last content found is kept and the page is tried again later. If the page shows a loading text, name the element that holds the content.”

## render.unavailable

The failure reason `render.unavailable` is shown as “The browser that renders pages could not be reached. The last content found is kept and the page is tried again later.”

## reprocess.fetch_unsupported

The failure reason `reprocess.fetch_unsupported` is shown as “This document cannot be fetched again; process the saved content again instead.”

## robots.disallow

The failure reason `robots.disallow` is shown as “The website’s robots.txt does not allow fetching the address. Change the address or ask the website’s owner for permission.”

## robots.ignored

The failure reason `robots.ignored` is shown as “robots.txt is ignored for this website, as a platform administrator decided.”

## robots.missing

The failure reason `robots.missing` is shown as “The website has no robots.txt; everything may be fetched.”

## robots.nofollow_ignored

The failure reason `robots.nofollow_ignored` is shown as “The page asks for its links not to be followed, but on the organisation’s own websites they are followed.”

## robots.noindex

The failure reason `robots.noindex` is shown as “The page asks not to be indexed and is not fetched.”

## robots.noindex_ignored

The failure reason `robots.noindex_ignored` is shown as “The page asks not to be indexed, but the organisation’s own websites are always fetched.”

## robots.ok

The failure reason `robots.ok` is shown as “The website’s robots.txt allows fetching.”

## robots.unreachable

The failure reason `robots.unreachable` is shown as “The website’s robots.txt could not be read, or a sign-in page came in its place; fetching waits until it answers with its rules.”

## robots.web_page

The failure reason `robots.web_page` is shown as “The website answers with a sign-in page, or with another website’s page, where its robots.txt should be, so it is not known what may be fetched and nothing is. Ask the website’s owner to publish a robots.txt, or to answer 404 when there is none; a platform administrator can also choose to ignore robots.txt for the website.”

## rule.unaffected

The failure reason `rule.unaffected` is shown as “The changed processing rule does not affect this document, so its content was kept.”

## run.cancelled

The failure reason `run.cancelled` is shown as “The run was cancelled.”

## run.unknown

The failure reason `run.unknown` is shown as “The run does not exist.”

## sample.too_small

The failure reason `sample.too_small` is shown as “Too few pages had a sitemap date to judge whether the dates can be trusted.”

## scope-narrowed

The failure reason `scope-narrowed` is shown as “The source’s settings changed and the address is no longer within its scope.”

## scope.excluded

The failure reason `scope.excluded` is shown as “The address matches one of the source’s exclude rules.”

## scope.not_included

The failure reason `scope.not_included` is shown as “The address matches none of the source’s include rules.”

## scope.off_site

The failure reason `scope.off_site` is shown as “The address is on a different website from the source.”

## scope.type

The failure reason `scope.type` is shown as “The source leaves out this kind of file.”

## site_profile.host_mismatch

The failure reason `site_profile.host_mismatch` is shown as “The profile is for another website than the source.”

## site_profile.not_proposed

The failure reason `site_profile.not_proposed` is shown as “The version is no longer a proposal.”

## site_profile.unknown

The failure reason `site_profile.unknown` is shown as “The site profile does not exist.”

## site_profile.version_conflict

The failure reason `site_profile.version_conflict` is shown as “The profile has changed since you opened it. Reload and try again.”

## site_profile.version_unknown

The failure reason `site_profile.version_unknown` is shown as “The profile version does not exist.”

## sitemap.depth

The failure reason `sitemap.depth` is shown as “The sitemap points to further sitemaps too many levels deep; the deepest ones are not read.”

## sitemap.dtd

The failure reason `sitemap.dtd` is shown as “The sitemap contains a DTD and is not read, for security reasons.”

## sitemap.found

The failure reason `sitemap.found` is shown as “A sitemap was found.”

## sitemap.invalid

The failure reason `sitemap.invalid` is shown as “The sitemap is malformed; pages are found through links. Check its address under Sitemaps.”

## sitemap.none

The failure reason `sitemap.none` is shown as “No sitemap was found; pages are found through links. If the website has one elsewhere, enter its address under Sitemaps.”

## sitemap.too_large

The failure reason `sitemap.too_large` is shown as “The sitemap is too large; only part of it is used.”

## sitemap.truncated

The failure reason `sitemap.truncated` is shown as “The sitemap was too long; only part of it is used.”

## sitemap.unavailable

The failure reason `sitemap.unavailable` is shown as “The sitemap could not be fetched; pages are found through links. Check its address under Sitemaps.”

## source.approval_unread

The failure reason `source.approval_unread` is shown as “The website has just been approved. The fetching starts in a moment.”

## source.not_approved

The failure reason `source.not_approved` is shown as “The website isn’t open to everyone, and no approval of it is in force. Nothing is fetched until a platform administrator approves it.”

## source.paused

The failure reason `source.paused` is shown as “The source is paused. Resume it first.”

## source.reclassified

The failure reason `source.reclassified` is shown as “The source has got another information class. The document is fetched or processed again with it, so nothing is done with the old copy.”

## source.unknown

The failure reason `source.unknown` is shown as “The source does not exist.”

## source.withheld

The failure reason `source.withheld` is shown as “The pages of the website are out of the answers, so no preview is made of them until a platform administrator approves the website.”

## sync.invalid_payload

The failure reason `sync.invalid_payload` is shown as “The sync was requested incorrectly and did not run. Contact the platform team.”

## sync.run_in_progress

The failure reason `sync.run_in_progress` is shown as “Another run of the source is still going; this one waits for it.”

## sync.unsupported

The failure reason `sync.unsupported` is shown as “This kind of source cannot be synced this way.”

## tls.invalid_certificate

The failure reason `tls.invalid_certificate` is shown as “The website’s certificate is not valid; it is not fetched.”

## trap.calendar

The failure reason `trap.calendar` is shown as “The address looks like an endless calendar and is skipped.”

## trap.endless_path

The failure reason `trap.endless_path` is shown as “The address repeats parts of itself without end and is skipped.”

## trap.query_variants

The failure reason `trap.query_variants` is shown as “The page has too many variants that differ only in their parameters; the rest are skipped.”

## upload.archive

The failure reason `upload.archive` is shown as “Archives (such as zip files) are not accepted. Upload the files inside instead.”

## upload.blob_damaged

The failure reason `upload.blob_damaged` is shown as “The uploaded file is damaged. Upload it again.”

## upload.blob_missing

The failure reason `upload.blob_missing` is shown as “The uploaded file is missing. Upload it again.”

## upload.deleted

The failure reason `upload.deleted` is shown as “The file was removed from the upload.”

## upload.duplicate

The failure reason `upload.duplicate` is shown as “The same file is already in the source.”

## upload.hash_mismatch

The failure reason `upload.hash_mismatch` is shown as “The uploaded file does not match what was sent. Upload it again.”

## upload.manifest_missing

The failure reason `upload.manifest_missing` is shown as “The upload’s file list is missing. Upload the files again.”

## upload.slot_in_use

The failure reason `upload.slot_in_use` is shown as “Another upload is already changing this file.”

## upload.too_large

The failure reason `upload.too_large` is shown as “The file is too large.”

## upload.type_mismatch

The failure reason `upload.type_mismatch` is shown as “The file’s content does not match its file type.”

## upload.type_unknown

The failure reason `upload.type_unknown` is shown as “The file type could not be recognised.”

## upload.unknown_slot

The failure reason `upload.unknown_slot` is shown as “The file to replace does not exist in the source.”

## url.host

The failure reason `url.host` is shown as “The address has no valid website name.”

## url.port

The failure reason `url.port` is shown as “The address has an invalid port number.”

## url.scheme

The failure reason `url.scheme` is shown as “Only http and https addresses can be fetched.”

## url.syntax

The failure reason `url.syntax` is shown as “This is not a valid web address. Check how it is written.”

## url.userinfo

The failure reason `url.userinfo` is shown as “An address with a user name or password in it is not fetched.”

## version.swapped_back

The failure reason `version.swapped_back` is shown as “The document went back to an earlier processed version.”

## version.unaffected

The failure reason `version.unaffected` is shown as “The new processing version does not affect this document, so its content was kept.”

## Codes starting with gateway.http_

A failure reason that starts with `gateway.http_` and has no text of its own is shown as “The AI gateway answered with a server error. It is tried again later.” followed by the code.

## Codes starting with parser.http_

A failure reason that starts with `parser.http_` and has no text of its own is shown as “The document reader answered with an error. It is tried again later.” followed by the code.

## Codes starting with parser.ner_

A failure reason that starts with `parser.ner_` and has no text of its own is shown as “The name check is busy or not available. It is tried again in a moment.” followed by the code.

## Codes starting with gateway.

A failure reason that starts with `gateway.` and has no text of its own is shown as “The AI gateway refused the call. Contact the platform team.” followed by the code.

## Codes starting with parser.

A failure reason that starts with `parser.` and has no text of its own is shown as “The document reader could not read the file.” followed by the code.
