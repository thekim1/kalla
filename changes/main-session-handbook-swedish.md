- **The handbook's Swedish search** (admin design §19.2 rule 7; #1313): a handbook file's `also:` words now reach the
  keyword search (every chunk's `SearchText`; nothing shown changes), where before the pipeline dropped them. The page
  files' `also:` lines name each *Why …?* section's symptom in Swedish and the reference files' Swedish words for their
  subject; `docs/local-development.md` and `docs/test-host.md` (the team's own notes) are no longer in the bundle; the
  quick start's, the runbook's and the network page's headings no longer name only the product, which matched questions
  about a source (*källa*); the knowledge base's *Quality* page states the found-nothing threshold's direction in a
  troubleshooting section. The handbook's recall@5 (M-24's 126 questions, real embeddings): **87.3%, Swedish 81.0%,
  English 93.7%**, from 84.1%, 74.6% and 93.7%. A deployment re-indexes the handbook files that changed on its next
  start; no upgrade step.
