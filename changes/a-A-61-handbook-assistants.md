- **The handbook's page files, and the assistants written** (A-61): every admin route and tab has a page file in
  `handbook/pages/` (admin design §19.2). `scripts/handbook/generate.py --pages` writes the skeleton of a missing one
  from the router and the page's view (front matter, the fixed sections, one `TODO` per field, button, column and
  state) and never overwrites a file that exists; `check.py` now fails on a route or tab without a page file and on a
  page file whose route or tab does not exist, and `check.py --release` on a `TODO` left in one. The assistants' pages
  are written: the list, the assistant's *Build*, *Quality*, *Versions*, *Access* and *Usage* tabs, and the test
  panel; the other areas' pages are skeletons until A-62.
