- **The audit log is kept as long as its setting says** (#1601): each night entries of the audit log, and the records
  of tool calls and of changed tool definitions, older than *Audit log kept (days)* (default 730, at least 90 whatever
  is stored) are removed, and a night that removed some adds one entry by `system:retention` with the count. An empty
  setting keeps them for ever. *Quarantined files kept (days)* now sets the removal date of each file the malware scan
  holds back from then on; files already held keep theirs. Files are not yet removed automatically when that date
  passes. The *Preview budget (USD)* is no longer on the *Processing*
  settings, since no preview uses a language model yet; the value stays saved and the API still reads and writes it.
