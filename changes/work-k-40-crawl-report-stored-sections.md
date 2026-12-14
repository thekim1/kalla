- **The run page counts failures, traps and removals:** a website run's report adds *Failures by reason* (each
  reason's count with up to ten example addresses, and the broken links on a line of their own), *Traps* and the pages
  not requested because their sitemap entry had not changed. Every run that proposes a removal adds *Deletions*: per
  reason, how many are waiting, removed, kept, dropped or replaced by a later run. A failure's reason filters the run's
  documents to it. The admin assistant's `get_run` returns the counts without the example addresses.
