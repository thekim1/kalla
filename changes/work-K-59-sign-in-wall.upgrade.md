- **A sign-in page stored as a document before this release** is not found by itself. It goes when its address next
  answers in full: the page is read again if it is open, or fails as a sign-in page and is removed after four such
  runs over 14 days. A website that answers "not modified" keeps it until a run that asks for every page in full:
  every fourth full run of a website source, but no scheduled run of an address list. Search the documents for the
  sign-in page's text, and for an address list take the address out and add it again.
- **A website that shows its sign-in page also as its robots.txt** is not fetched until robots.txt answers with
  rules or with 404. A run then says that robots.txt could not be read, and nothing is removed. robots.txt can be
  ignored for the host under *Settings → Website fetching → Host politeness*, with a reason.
