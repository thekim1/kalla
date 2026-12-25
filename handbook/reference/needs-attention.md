---
title: Needs attention kinds
kind: reference
policy: read
topics: [home, monitoring]
also: [attention, alert, warning, kräver uppmärksamhet, varning, varningar, larm, avvikelse, startsidan]
since: 0.13.0
generated: true
sources: [src/Kalla.AdminApi/Home/AttentionList.cs, src/admin-ui/src/utils/labels.ts]
---

# Needs attention kinds

Every kind of item on Home's Needs attention, with the line it shows and why it is raised.

## What is Needs attention?

*Needs attention* on *Home* lists what someone has to look at: a removal waiting for a decision, fetches that keep failing, search quality that dropped, a gateway key that cannot be used, backups that are behind. Each line is one item of one of the kinds listed here, shown only to the people who can act on it. A word in braces, such as {name}, is filled in with the object or figure the item is about, and … stands for a word the item chooses.

## deletion_waiting

The *Needs attention* item `deletion_waiting` reads “Removal waiting for a decision: {name} in {collectionName}, {proposed} documents”. It is raised for: a run held for the deletion decision.

## evaluation_worse

The *Needs attention* item `evaluation_worse` reads “The evaluation got worse after publishing: {name} (−{points} points)” or “The evaluation got worse last night: {name} (−{points} points)”. It is raised for: a retrieval report (after a publish, or nightly) 5 points or more worse than the run it compares with.

## recall_below_median

The *Needs attention* item `recall_below_median` reads “Search quality last night is {points} points below the usual: {name}”. It is raised for: the nightly recall@10 5 points below its median of the last 28 days.

## personal_data_public

The *Needs attention* item `personal_data_public` reads “1 document with personal data cannot be shown in the public knowledge base {name}” or “{documents} documents with personal data cannot be shown in the public knowledge base {name}”. It is raised for: documents flagged for personal data in a `public` knowledge base with no current decision.

## run_degraded

The *Needs attention* item `run_degraded` reads “The last fetch finished with remarks: {name} in {collectionName}”. It is raised for: a source whose latest run finished with remarks.

## source_failing

The *Needs attention* item `source_failing` reads “The last {failed} fetches failed: {name} in {collectionName}”. It is raised for: a source whose last 3 runs failed.

## source_incomplete

The *Needs attention* item `source_incomplete` reads “The last {runs} crawls did not reach the whole site, so nothing is removed: {name} in {collectionName}”. It is raised for: a website source whose last `Settings.Crawl.IncompleteRunsAlert` (3) crawls were not complete traversals.

## feedback_import_failing

The *Needs attention* item `feedback_import_failing` reads “Feedback import has failed {failed} times in a row: {name}”. It is raised for: an Open WebUI client whose feedback import failed 4 runs in a row.

## sync_failing

The *Needs attention* item `sync_failing` reads “The model sync with the AI gateway has failed {failures} times in a row” or “The organisation sync with the AI gateway has failed {failures} times in a row”. It is raised for: the organisation or the model sync failing.

## gateway_key

The *Needs attention* item `gateway_key` reads “{name}: …”. It is raised for: an assistant's or knowledge base's gateway key that cannot be used for what the object does. The … is one of: “its gateway key is not known to the AI gateway”; “its gateway key is disabled, revoked or expired”; “the team or department of its gateway key is inactive”; “its gateway key has no residency in common with Källa’s”; “its gateway key belongs to another department”; “its gateway key no longer allows the model it uses”; “its gateway key no longer allows a residency at its information class”.

## platform_model

The *Needs attention* item `platform_model` reads “The model {model} in … is no longer available at {ceiling} or below”. It is raised for: a platform model setting whose model is no longer servable within the platform ceiling. The … is one of: “Evaluation › Model for test questions”; “Evaluation › Judge model”; “Chat › Condense model”; “Search › Rerank model (chat)”; “Search › Rerank model (gateway)”.

## template_unsupported

The *Needs attention* item `template_unsupported` reads “No worker runs version {templateVersion} of the {template} template, which {name} publishes. Update the worker.”. It is raised for: a pipeline's published template version with a stage version no live worker runs.

## assistant_tests_worse

The *Needs attention* item `assistant_tests_worse` reads “Version {version} of {name} answers {asExpected} test questions as expected, {before} before”. It is raised for: an assistant's test run with fewer questions as expected than the previous version's.

## answers_below_median

The *Needs attention* item `answers_below_median` reads “Citation precision last night is {points} points below the usual: {name}” or “Faithfulness last night is {points} points below the usual: {name}”. It is raised for: the nightly answer run's faithfulness or citation precision 5 points below its 28-day median.

## document_downvoted

The *Needs attention* item `document_downvoted` reads “Cited in {downvotes} downvoted answers in the last {days} days: {documentTitle} in {name}”. It is raised for: a document cited in 3 or more downvoted answers in the last 7 days.

## assistant_unused

The *Needs attention* item `assistant_unused` reads “No questions in {days} days: {name}, last asked {lastUsed}” or “No questions in {days} days: {name}, never asked”. It is raised for: a published assistant without a message in 90 days, published 90 days ago or more, and not kept.

## backup_status_stale

The *Needs attention* item `backup_status_stale` reads “The backup status hasn’t been updated since {statusAt}. Check that rag-backup-status.timer runs on the host.” or “The backup status can’t be read. Check that rag-backup-status.timer runs on the host.”. It is raised for: the backup status can't be read, or is too old to trust.

## backup_stanza

The *Needs attention* item `backup_stanza` reads “Backups: there is no pgBackRest stanza, or the backup target can’t be reached” or “Backups: pgBackRest reports status {status} for the stanza”. It is raised for: no pgBackRest stanza, or its repository can't be read.

## backup_wal_behind

The *Needs attention* item `backup_wal_behind` reads “Backups: the WAL archive is {minutes} minutes behind (at most 5 allowed), {readySegments} segments waiting” or “Backups: the WAL archive is {minutes} minutes behind (at most 5 allowed)” or “Backups: {readySegments} WAL segments are waiting to be archived”. It is raised for: the WAL archive behind the 5-minute RPO, or segments waiting to be archived.

## backup_old

The *Needs attention* item `backup_old` reads “Backups: there is no full backup of the database” or “Backups: no backup in the last {hours} hours, the newest is from {newestAt}”. It is raised for: no full backup, or no backup in the last 26 hours.

## site_profile_proposal

The *Needs attention* item `site_profile_proposal` reads “A newly learned site profile for {name} waits for your decision (version {version})”. It is raised for: a re-learned site profile stored `proposed` because its check failed, it would replace a hand-edited version or it changes how pages are identified; platform admins.

## tool_drift

The *Needs attention* item `tool_drift` reads “The tool {tool} is no longer listed by {name}, so it is turned off” or “The tool {tool} of {name} changed its definition unexpectedly and is turned off until two people approve it again”. It is raised for: a tool disabled after its server listed it at another definition, or not at all.

## tool_approvals

The *Needs attention* item `tool_approvals` reads “1 tool definition waits for your approval on {name}: {tools}” or “{definitions} tool definitions wait for your approval on {name}: {tools}”. It is raised for: a tool server's definitions waiting for an approval the caller can give.

## closed_waiting

The *Needs attention* item `closed_waiting` reads “Waits for a new approval, and is not fetched until then: {name} in {collectionName}” or “Waits for a platform administrator’s approval. Its pages left the answers on {withheldFrom}: {name} in {collectionName}” or “Waits for a platform administrator’s approval, and is not fetched until then. The pages it has leave the answers on {withheldFrom}: {name} in {collectionName}”. It is raised for: a website that isn't open to everyone waits for a platform admin's approval; nothing is fetched from it. Administrators.

## closed_ending

The *Needs attention* item `closed_ending` reads “The approval ends on {until}, and the fetching with it: {name} in {collectionName}”. It is raised for: the approval of such a website ends within 30 days. Administrators.

## closed_ended

The *Needs attention* item `closed_ended` reads “The approval ended on {until}, and the pages left the answers on {withheldFrom}: {name} in {collectionName}” or “The approval ended on {until}, so nothing is fetched. The pages leave the answers on {withheldFrom}: {name} in {collectionName}”. It is raised for: the approval of such a website has ended: nothing is fetched, and its content leaves, or has left, the answers. Administrators.

## host_reserved

The *Needs attention* item `host_reserved` reads “No longer fetches {hosts}, which belongs to a website that isn’t open to everyone: {name} in {collectionName}” or “Skipped 1 address of a website that isn’t open to everyone: {name} in {collectionName}” or “Skipped {pages} addresses of a website that isn’t open to everyone: {name} in {collectionName}”. It is raised for: a source skips addresses whose host belongs to a website that isn't open to everyone.

## platform_health

The *Needs attention* item `platform_health` reads “{name} has sent no heartbeat for 2 minutes” or “{name} is unhealthy” or “{parts} parts of the platform are unhealthy or silent: {names}”. It is raised for: a part of the platform unhealthy, or silent for 2 minutes and not replaced by a newer instance (Platform → Health); platform admins.
