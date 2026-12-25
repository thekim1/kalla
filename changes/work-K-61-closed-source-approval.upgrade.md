- **Sources whose website isn't open to everyone wait for an approval** after the upgrade. They are not fetched until
  a platform administrator opens each one (*Home* lists them) and chooses *Approve…* on the *Approval* card. Their
  content goes on answering for 90 days after the source was marked, and then leaves the answers until it is approved.
  No release before this one has such sources, so this concerns only a deployment that ran a version in between. Ask
  the website's owner first: the approval records who agreed and when, and lasts 12 months. If the drawer lists other
  sources that fetch the same website, they stop fetching it.
- The database migration adds columns, checks, a function and three triggers around the sources' table, and a column to
  the evaluation runs, which it fills. It takes no noticeable time.
