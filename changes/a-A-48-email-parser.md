- **The parser converts e-mail** (A-48, part 1; parser design §5): `.eml` and `.msg` are sniffed (`message/rfc822`;
  an Outlook message by its root CLSID or its property streams) and converted: Docling's e-mail backend reads the body
  (no attachment list, no calendar parts), our splitter returns the attachments (`.eml` by the standard library, `.msg`
  by python-oxmsg 0.0.2 with embedded messages rebuilt as RFC 822; inline images under 50 KB referenced from the HTML
  body dropped; reference attachments listed `skipped: "reference"`). The result has an `email_header` block (subject
  and date only), `email` metadata and `attachments[]`, and the response one `att-<index>` part per attachment with
  bytes; the limits `attachments` (100), `attachment_bytes` (1.5 × the input, at most 90 MB) and `mime_depth` (10) give
  `limit_exceeded`. `/v1/info` lists every named format as supported and none as deferred; an OLE file the sniffer
  cannot name is `unsupported_format` `unknown` instead of `format_deferred`. New parser packages: mail-parser 4.11.0,
  python-oxmsg 0.0.2, olefile 0.47, beautifulsoup4 4.15.0, soupsieve 4.1.3. The worker still refuses e-mail until
  part 2 (child documents) is merged.
