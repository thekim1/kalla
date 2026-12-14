- **Plans:** a crawl job's three writes outside the fenced commit (the failure count's reset, and the abandon path's
  claim completion and seed failure) check the job's lease in the same statement (#1519; engine §7.5, item K-39).
  `roadmap.html` is brought up to date with the items merged since.
