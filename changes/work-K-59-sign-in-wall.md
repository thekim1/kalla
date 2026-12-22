- **A website that starts to ask for a sign-in no longer loses content** (#1660): a sign-in page is recognised, by a
  password field on a page with little other text or by the address it was reached at, and is never stored. The
  page's last good text stays, and so do the pages below it, in website sources, address lists and pages fetched
  with a browser. Such a page counts as a failure, as a 403 does, and is proposed for removal only after four runs
  over 14 days. *Check* and *Preview* say *Sign-in page found* and name the host. A robots.txt answered with a web
  page now counts as unreachable instead of as no rules, so a website that answers every address with the same page
  is not fetched until it answers 404 there or a platform administrator chooses to ignore its robots.txt. An
  unreachable robots.txt no longer proposes an address list's pages for removal, and a rendered page's cookies and
  other headers stay at the host they were meant for.
