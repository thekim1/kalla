- **An upload that is never finished is removed from the store** (#1716). The files of an upload that was started and
  neither saved nor cancelled, for example because the browser was closed, stayed in the store for good. The nightly
  maintenance now removes them one to three days after the last file was sent.
- **An e-mail's attachment that never became a document is removed from the store** (#1716). An infected, refused or too
  deeply nested attachment stayed there for good, also when the e-mail was deleted. It is now removed about six weeks
  after the e-mail was processed; an infected one stays in quarantine for its own time. When the e-mail is processed
  again, such an attachment is read from the e-mail again.
