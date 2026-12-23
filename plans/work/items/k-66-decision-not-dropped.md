---
id: K-66
status: done
order: 786
waits-on: []
area: admin
wave: "User decisions (user, 2026-12-21)"
---

# K-66 A second personal-data decision is refused, not audited and dropped (#1617) (#1677)

- **Do:** #1617 (user, 2026-12-21): `POST /api/documents/{id}/pii-clear` while an earlier clear of the document is still
  queued or running writes the audit entry and answers with a `jobId`, but the queue drops the job (dedup
  `pii-clear:{documentId}`), so the audit names a verdict that never applied.
  - A job the admin's change path enqueues can be marked as **one that must run**. The change path reads the ids the queue
    returns; when a marked job was deduplicated away, the whole change rolls back, its audit entry with it, and no
    security event 6001 is written. The endpoint answers 409 with an error code of its own.
  - `clear-pii-flag` is marked, and `reject-pii-document` (user, 2026-12-23; #1667): a second reject dropped behind the
    first would lose to an approval decided between them. Every other command keeps its dedup as it is: a second identical request still answers as
    today.
  - The admin UI says that another decision on the document is being applied and asks to try again; the dialog keeps what
    was typed.
- **Paths:** `src/Kalla.Domain/Ports/IJobQueue.cs` (the mark), `src/Kalla.AdminApi/Common/AdminContext.cs`,
  `src/Kalla.AdminApi/Common/CommandJobs.cs`, `src/Kalla.AdminApi/Documents/DocumentEndpoints.cs`,
  `src/Kalla.Domain/Admin/AdminErrorCodes.cs`, `src/admin-ui/src/components/documents/PiiActions.vue`,
  `src/admin-ui/src/utils/messages.ts`, `handbook/**`, the tests of each.
- **Done when:**
  - with a clear of the document queued, and with one running, a second clear with another verdict answers 409, and the
    audit log, the security events and the queue hold only the first; the test fails without the change;
  - once the first has run, the same request is accepted and `Documents.PiiDecision` is the second verdict;
  - a command that is not marked, sent twice, answers as before;
  - Vitest shows the message and the kept reason; the changed .NET test classes pass 10 repeats, and the browser tests
    (`pilot`, `accessibility`) pass locally.
- **Waits on:** nothing.
- **Read:** #1617; processing §9.5; admin design §4.4 and §5.5; data-model §4 (*Dedup*); K-33's pull request (#1615).
