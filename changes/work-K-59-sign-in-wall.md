- **A website that starts to ask for a sign-in no longer loses content** (#1660): a sign-in page is recognised, by a
  password field on a page with little other text or by the address it was reached at, and is never stored. The
  page's last good text stays, and so do the pages below it, in website sources, address lists and pages fetched
  with a browser. The same goes for a redirect that is not followed: out of the source, in a circle, from https to
  http, or to an address the crawler may not fetch. Such a page counts as a failure, as a 403 does, and is removed
  only after four runs over 14 days. *Check* and *Preview* say *Sign-in page found* and name the host. A sign-in
  page in robots.txt's place counts as an unreachable robots.txt instead of as no rules, and an unreachable
  robots.txt no longer removes an address list's pages. A rendered page's cookies and other headers stay at the host
  they were meant for.
