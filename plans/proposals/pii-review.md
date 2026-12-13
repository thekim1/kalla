# Personal-data review (2026-11-21)

The question (user, 2026-11-21): **can an editor review personal-data findings and mark them as OK, as a false
positive, or reject the document?** This is the main session's answer, checked against the designs (processing §9,
admin §4.5 and V26, engine §9.1) and the code on `main` after 0.9.1. It is a proposal, not a binding design: what it
proposes becomes binding only through a Decisions entry and the designs for its areas.

## What there is today

| Part | Designed | Built |
|---|---|---|
| Detection: patterns on every set, NER only when names can change the flag; counts and fired types on the set, never values | processing §9.1–9.4 | yes |
| Hold: a flagged set in a `public` collection is `held`; with `piiMode: report` only personnummer and samordningsnummer hold | processing §9.5 | yes |
| One decision per document, **clear** (`clear-pii-flag`, reason ≥ 10, Manage, audit 6001 `pii.clear`), which releases the held set and covers later sets while no count rises | processing §9.5, admin §4.5, V26 | API and worker yes; **no button in the admin UI** |
| Highlights for the person deciding: `POST /api/documents/{id}/pii-preview` (spans from 24 h preview blobs, audited `pii.view`) | admin §4.5 | API yes; not in the UI |
| The web editors' report per source (`GET /api/sources/{id}/pii-report`) | processing §9.5 | yes, read-only, on the source page |
| Flagged and cleared badges and the `pii` filter on the document list | admin §4.5 | yes |
| Masking (`pii-mask`) | processing §9.7 | P2, not built |

So a held document can be released today only through the API, and there is a single decision, *clear*, with no record
of **why**. False positives are meant to be handled by the rules (§9.2's look-alikes, `Settings.PiiFlagRules`), but
nothing feeds the people's findings back to whoever tunes them.

## What is proposed

### 1. Three decisions instead of one

The decision is still on the **document**, by the same people (`rag-department-admin` of the source's department, or
`rag-platform-admin`), with a reason of at least 10 characters (V26). The detected values are still never stored
(Decisions "Personal data"), so a decision covers the document's fired **types**, not single findings.

| Decision | Meaning | Effect |
|---|---|---|
| **Approve** | the personal data is real and may be published (a named official's contact page, say) | today's `clear-pii-flag`: releases the held set; later sets are covered while no count rises |
| **False positive** | what was found is not personal data; the editor ticks which fired types were wrong | as *approve*, plus the verdict and the ticked types are stored, so the rules can be tuned from them |
| **Reject** | the document must not be served | the document is kept out: its held set stays held, a live flagged set (`piiMode: report`) is withdrawn, and every later set is held until the decision is undone |

*Reject* is fail-closed: content that changes does not lift it. To undo it, someone with Manage clears the document
(*approve* or *false positive*), with a reason. For a crawled page the dialog also offers to add an `exclude` pattern for
the page's URL to the source (connectors §5.2), so the page is no longer even fetched. For an uploaded file it points to
removing the file from the source.

### 2. Data

- `Documents`: `PiiDecision` (`approved` | `false_positive` | `rejected`, NULL before any decision) and
  `PiiFalsePositiveTypes text[]` next to the existing `PiiClearedAt`, `PiiClearedBy` and `PiiClearedCounts`. A reject
  sets `PiiDecision` and the `…At`/`…By` columns, with no counts.
- Commands: `clear-pii-flag` takes a `verdict` (`approved` | `false_positive`) and the types; a new `reject-pii-document`
  (dedup `pii-reject:{documentId}`). Audit 6001 `pii.clear` with the verdict, and a new `pii.reject`. The reason stays
  in the audit event, as today.
- The swap rule (engine §14 rule 3) gains one case: a document with `PiiDecision = rejected` swaps every new set in
  `held`, whatever the counts and the source's `piiMode`.

### 3. Admin UI

- **The document page's personal-data panel:** the counts per type and the fired types; *Show highlights*
  (`pii-preview`, audited); the three decisions, each with its reason dialog and the consequence spelled out, as the admin
  design's other destructive actions do ("The page stays out of the knowledge base until someone clears it").
- **The source page's report:** a *Decision* column (none, approved, false positive, rejected, with who and when) and a
  filter *Not reviewed*, so the web editors can work through the list.
- **Home's *Needs attention*** (B-59) counts held documents with no decision.
- **A false-positive summary** for platform admins: per type, how many documents were marked false positive in the last
  90 days, with links. It is a report for whoever tunes `Settings.PiiFlagRules` and §9.2's keywords. Nothing changes the
  rules automatically.

## Order

1. **The *Clear* button and the highlights** on the document page. Already designed (admin §4.5) and built in the API:
   a stream item with no new decision.
2. **Verdicts** (*approve* and *false positive*) with the report's *Decision* column and *Not reviewed* filter.
3. **Reject**, with the swap rule's new case and the exclude-pattern shortcut.
4. **The false-positive summary**, once there are verdicts to count.

Steps 2–4 need a Decisions entry and changes to processing §9.5, engine §14, admin §4.5 and V26, and data-model
`Documents`.

## Decided (user, 2026-11-21)

Asked with four alternatives each on #925; recorded in `archive/decisions-log.md` (2026-11-21, session 53):

1. **Reject is a state of its own** on the document, fail-closed, the same for crawled and uploaded documents. The
   exclude-pattern shortcut stays as an offer in the dialog.
2. **A false positive needs the ticked types**, not only the reason.
3. **Who decides stays as today:** the admin of the source's department, or a platform admin, with a reason of at least
   10 characters, audited.
4. **Step 1 is queued now** in P2 wave 1 as stream b's **B-63** (`work/stream-b.md`): the *Clear* button and the
   highlights. It needs no new decision (admin §4.5).

Steps 2–4 get their Decisions entry and design changes from this proposal's session, with the review's two points
(main session on #925):

- *Reject* withdrawing a **live** set under `piiMode: report` goes further than *clear* does today: processing §9.5 and
  the swap rule in engine §14 both have to say it.
- The *Not reviewed* filter and the *Needs attention* count (B-59) both need "held with no decision". If B-59 lands
  first, it counts held documents now and adds "no decision" with step 2.

## Steps 2 to 4: what the code shows, and four questions (design session, 2026-12-13, #1376)

The design session checked steps 2 to 4 against the code on `main` (`8a25ed0d`) before the Decisions entry and the
items. Step 1 (B-63, #963) built the *Clear* button and the highlights. These facts change the plan above.

**Decided (user, 2026-12-13):** the recommended option of each of the four questions below; Decisions "Personal
data", processing §9.5, engine §14, admin §4.5 and V26, data-model `Documents`; items K-33 (step 2), K-34 (step 3) and
K-35 (step 4).

### Findings

- **The clearance columns mean "cleared" everywhere.**
  - A non-null `PiiClearedAt` is read as cleared by the worker's clearance (`PostgresChunkSetStore.cs:96`), the
    document list's `cleared` filter (`DocumentEndpoints.cs:60,77`), Home's count (`AttentionList.cs:278`), the report
    (`PiiReportEndpoints.cs:55,62`) and the UI badge.
  - §2's "a reject sets the `…At`/`…By` columns" would therefore make a rejected document read as cleared.
- **The swap rule lets every non-public set go live before any other check** (`PiiLifecycle.StateFor`, `:57-60`).
  - It has three callers that all need the reject case: the swap (`ChunkSetSwap.cs:108`), the pending sweep
    (`DriftSweep.cs:209-229`) and the preview (`PreviewSegment.cs:338`).
  - The decided "the same for crawled and uploaded documents" does not say whether this holds for every
    classification.
- **The report covers `piiMode: report` sources in public collections only** (`PiiReportEndpoints.cs:43`).
  - A `hold` source's held documents are found only through the document list's `pii=flagged` filter.
  - §3's *Decision* column and *Not reviewed* filter would not reach them.
- **Home's count is "flagged and never cleared"** (`AttentionList.cs:278`), not "held with no decision". A cleared
  document that is held again after its counts rose is not counted.
- **The audit action is `pii-clear`** in the code (`DocumentEndpoints.cs:143`), but `pii.clear` in processing §9.5
  and the admin design. The item makes them one.
- **No storage exists for any of it.** There is no verdict column, no `reject-pii-document` command, no
  `pii.reject` action, no verdict in the `clear-pii-flag` contract
  (`contracts/jobs/v1/command.clear-pii-flag.*.schema.json`) and no PII metric.

### Q1. Where a decision is stored

- **A (recommended).** Each decision is a column of its own on `Documents`:
  - `PiiDecision` (`approved`, `false_positive`, `rejected`; null before any), with `PiiDecidedAt` and `PiiDecidedBy`;
  - `PiiFalsePositiveTypes text[]`;
  - `PiiCleared*` keep their one meaning, so a reject leaves them null and every reader above stays right. For
    *approve* and *false positive*, `PiiDecidedAt/By` repeat `PiiClearedAt/By`: the decision says what was decided,
    and the clearance says which counts it covers;
  - **a re-flag reopens the review.** Today the worker writes nothing to the document when a newer set is flagged
    with counts above the cleared ones (`PiiLifecycle.cs:116-124`), so a decision would outlive the content it was
    made on. Wherever a set is marked flagged (`ChunkSetSwap.cs:136-139`, `PiiLifecycle.cs:102-105` and `:171-175`,
    the pending sweep included), a count above the decision's clears `PiiDecision` and `PiiFalsePositiveTypes` unless
    the decision is `rejected`. That holds whether the set goes held or, in a `report` source, live, and the document
    is *not reviewed* again;
  - the history is in the audit log (`pii.clear` with the verdict, and `pii.reject`), as the reason already is.
- **B.** Reuse `PiiClearedAt`/`By` for every decision, with `PiiDecision` beside them. Fewer columns, but every reader
  above has to learn that a reject is not a clearance, and a missed one releases rejected content.
- **C.** A `PiiDecisions` table, one row per decision with its types. It keeps the history in the database, but the
  current decision becomes a join on every swap.
- **D.** Reject as a document state outside personal data (`Documents.Withheld`), usable later for other reasons. It
  is broader than what was asked, and the false-positive verdict still needs A's columns.

### Q2. Reject outside public collections

- **A (recommended).** Reject holds the document in every classification. In `StateFor`, the reject case comes before
  the public-only return: fail-closed, as decided, and a department that rejects a page in an internal knowledge base
  gets what it asked for.
  - *Approve* and *false positive* stay where clearing is today: any document with a flagged set, in any
    classification (`DocumentEndpoints.cs:134-139`).
  - They are also the undo of a reject in every classification, even when the current set is not flagged. The
    `PiiNotFlagged` guard lets a rejected document through.
  - Decisions "Personal data" and processing §9.5 ("in other collections … nothing is blocked") gain the reject as the
    one exception.
- **B.** Reject only in public collections, where the flag and the hold exist. The button is not offered elsewhere.
- **C.** Reject anywhere, but outside public collections it only marks the document, and an admin removes it from the
  source by hand.
- **D.** Decide later: step 3 builds the public case only and leaves the others open.

### Q3. The list the editors work through

- **A (recommended).** The report covers every source in a public collection, `hold` as well as `report`, with
  *Decision* and *Not reviewed*.
  - "Held" means a held set, flagged or not: a rejected document's new sets and a set waiting for NER
    (`pii.ner_pending`) are held without being flagged. The report's queries filter on `PiiFlagged` today, so they
    widen to the held state.
  - For a `hold` source a live flagged set is a cleared one, so it shows with its decision.
  - *Not reviewed* and Home's *Needs attention* use one rule: a flagged set, held or the current live one, and no
    current decision. That is today's rule (`AttentionList.cs:278-280`) with "never cleared" replaced by "no current
    decision", so a re-flag reopened by Q1 counts again. A held set waiting for NER is listed with that state, but it
    is not counted: it waits for the worker, not for a person.
- **B.** The report stays `report`-only. A `hold` source's documents get *Decision* and *Not reviewed* in the document
  list's `pii` filter instead. That is two places with one rule.
- **C.** The report stays as it is, and only the document page shows the decision.
- **D.** One list over all sources of a department, a new page in place of the per-source report.

### Q4. Step 4's summary

- **A (recommended).** Read from the documents:
  - per type, the count of documents whose `PiiDecision = false_positive` was set in the last 90 days, with links;
  - a platform admin's section on the *Settings* page beside `Settings.PiiFlagRules`;
  - no new storage. A document decided again counts its latest decision.
- **B.** Read from the audit log's `pii.clear` events. That keeps every verdict, and it survives a document's
  deletion, but it parses JSON and lasts as long as `AuditRetentionDays` (730 days).
- **C.** A counter table per type and day, written by the clear command. It is fast to read, but it is a second
  record of the same fact.
- **D.** Drop step 4. Whoever tunes the rules filters the document list by false positive.
