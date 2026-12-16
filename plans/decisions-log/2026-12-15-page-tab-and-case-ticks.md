- 2026-12-15, user (main session, three questions with four alternatives or fewer, #1542, #1540, #1535): the admin
  assistant's page context sends the tab the page shows, which `PageHeader` registers from `helpTab` (the source
  corrected on 2026-12-16, after the review found pages that keep a tab without `useTabQuery`), so a page's default tab
  is sent too (admin design §18.2; item K-41, after K-25). An item names no line of a case page or another design
  document as its result; the design session that next touches the page records it (SA-13 marked done for K-38). #1535
  is fixed on a `fix/` branch by the main session, without an item.
