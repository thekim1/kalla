- **An e-mail's attachments in the admin** (B-104; connectors design §10): the Documents tab shows an attachment with
  "Attachment of *subject*" under its name, linking the e-mail; a row's name opens the document's page (`?document=`),
  where an e-mail lists its attachments with their outcome and a link to each. The Files list shows an uploaded e-mail's
  attachments under its row and in its details, with no selection, Replace or Remove. `GET /api/documents` gains
  `parentDocumentId` and `parentTitle`; `GET /api/documents/{id}` gains the parent, `attachmentOrdinal`, `depth` and
  `attachments`; `GET /api/sources/{id}/files` gains `attachments` per file. A delete, replace or restore that names an
  attachment is refused with the new code `attachment_follows_parent` (409); the held list and the impact's document
  count leave attachments out.
