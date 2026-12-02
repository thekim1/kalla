- **The admin assistant searches the handbook** (B-117; admin design §19.3): a thirteenth read tool, `search_handbook`,
  finds the handbook's best sections for a question through the retrieval test's core, fixed to the built-in *Källa
  handbook* knowledge base: per section the page's title, its file, the heading, its Help address
  (`/help/<page>#<section>`, which the answer may link), the text cut at 2,000 characters, the page's policy and the
  handbook's version; at most 5 (10 asked for). Every role with access to the admin may use it, the one tool whose
  policy (`Read`) is not its route's. It is listed while the assistant is on, *Search the handbook* is on and the
  handbook has live content with an embedding profile. The assistant is told to search it for how the platform works
  and to say when it has nothing, and, on a page, which handbook file belongs to that page. Its query embedding counts
  against the question's cost limit and in the caption's cost. Only counts are kept: the metric
  `rag.admin.assistant.handbook_searches{outcome}` (`found`, `missed`) and one row per day in the new table
  `config."HandbookSearchDays"` (kept two years by the retention step); never the question, a page or a user. The
  shared search (`HandbookSearch`) is ready for Help's search box (B-118).
