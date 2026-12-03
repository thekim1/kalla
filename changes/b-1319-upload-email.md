- **E-mail can be uploaded** (#1319): `.eml` and `.msg` pass the admin's upload pre-check like any allowed type (the
  worker sniffs them and makes the attachments child documents, A-48); the error code `upload_format_deferred` is gone.
