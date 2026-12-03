- **The publish plan as a table** (B-102): a pipeline publication's *Plan* shows one row per group of the worker's
  grouped plan (engine §12.2), by the step the documents start from (*Read*, *Passages*, ...), with documents, pages
  to read, embedding tokens and time, a total line and the estimated cost under it. A zero is a dash, a column with
  only zeros is left out (*LLM tokens* appears only when a group has any), and "N documents need no new work" names the
  documents that are only re-keyed. A plan with nothing to process again shows that sentence alone, and *Confirm*
  stays available. The one-line plan (documents, time, pages) is gone.
