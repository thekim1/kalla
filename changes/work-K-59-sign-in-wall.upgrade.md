- **A robots.txt that is a web page now stops the fetching from that website.** Some websites answer every address,
  `/robots.txt` too, with the same page: a sign-in page, or the one page of a JavaScript site. That used to count as
  "no rules". A run then says that robots.txt could not be read, and nothing is removed. If the website has no
  rules, ask its owner to answer `/robots.txt` with 404, or ignore robots.txt for the host under *Settings → Website
  fetching → Host politeness*, with a reason.
- **A sign-in page stored as a document before this release** stays until the page can be read again, or until it
  has failed in four runs over 14 days and its removal is proposed.
