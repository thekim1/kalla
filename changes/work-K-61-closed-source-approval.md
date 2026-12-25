- **A website that isn't open to everyone is approved by a platform administrator** (#1658), for 12 months, before
  anything is fetched from it: its hosts, how Källa gets in, who can read it and the owner's agreement. Another host
  needs a new approval; taking one out doesn't. The source's page has an *Approval* card, and *Home* says what waits
  and reminds 30 days before an approval ends. A platform administrator can end it at once.
- **When an approval ends** (#1658) the crawl stops, also a run that is going, and nothing is deleted. After 90 more
  days the website's content is out of every search, answer, MCP call, document and download link. It is kept, and a
  renewal brings it back at once without a crawl. The same happens 90 days after a website was marked, if nobody has
  approved it. The admin UI shows no text of such content either, nor test questions and test answers made from it.
- **The pages can be taken out of the answers at once** (#1658), for an owner who no longer agrees: a platform
  administrator chooses it when ending an approval, or afterwards. Only a new approval brings them back.
- **An approved website's hosts are reserved** (#1658): no other source in any department fetches them, checks them,
  previews them, follows a redirect to them or loads parts of a page from them. The approval shows the sources that
  fetch a host today, those in a public knowledge base first. They then skip it, keep what they have, and say so on
  their page and on *Home*. An editor can no longer add such a website as an open one.
- **Previews of such a website** (#1658) are for administrators of its department, also those stored earlier, and each
  is in the audit log.
