- **E-mail attachments become child documents** (A-48, part 2; connectors design §10): uploaded and crawled `.eml` and
  `.msg` are no longer `format_deferred`. In the e-mail's `parse` job each attachment part is written to its raw blob
  (`raw/{level}/{sha256}`); the e-mail's fenced commit upserts the child `Documents` rows (`attachment`,
  `<parent>#att/<n>`, `ParentDocumentId`, `AttachmentOrdinal`, `Depth`, the sanitised name as `DisplayName`),
  soft-deletes the children whose ordinal is gone (`deleted` `attachment.removed`) and queues one `fetch` per new or
  changed child (`fetch.payload` gains `attachment`). The child's fetch scans it with ClamAV, sniffs it and applies
  the upload type rules (an archive is `unsupported` `upload.archive`, a finding `malware` with its quarantine and a
  degraded run), then runs the source's pipeline with its own run item. Past depth 2 an attachment is `skipped`
  `attachment.depth`; a reference `skipped` `attachment.reference`. Deleting an e-mail (upload delete, confirmed
  deletion) soft-deletes every descendant in the same transaction; the deletion guard counts leave children out. An
  e-mail's title is its subject.
