- **E-mail attachments as child documents: the schema and the serving side** (B-103, #1187): one migration adds the
  `attachment` identity kind to `content."Documents"` with `ParentDocumentId` (foreign key to the e-mail, `ON DELETE
  CASCADE`: purging an e-mail purges its attachments), `AttachmentOrdinal`, `Depth` (default 0) and the check
  `CK_Documents_Attachment` (the three set together, depth 1 or 2, and only for an attachment). The Knowledge API cites
  an attachment by its file name with `parent` `{ id, title }`; its `url`, `download_url` and `source_type` follow the
  e-mail at the top of the chain (an uploaded e-mail's attachment is downloaded by grant, a crawled one's links to the
  e-mail and is not served), and it is visible only while its e-mails are. The chat label reads "Bilaga *name* i
  *subject*" / "Attachment *name* in *subject*". A macro-enabled Office file is never served: no `download_url`, and
  `GET /v1/documents/{id}/content` answers 404 `content_not_served`. Nothing writes attachments yet (A-48).
