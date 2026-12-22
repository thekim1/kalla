- **Quarantined files are removed when their date has passed** (#1636): each night the worker removes the files the
  malware scan held back whose *Deleted on* date has passed (*Quarantined files kept (days)*, 30 by default) from the
  source's quarantine, and their stored copy is purged after *Deleted files kept (days)*, so a restored backup still
  finds it. Until now nothing removed them.
