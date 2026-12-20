- **Personal-data decisions: approve and false positive** (#1376): a document flagged for personal data is decided with
  *Approve* (the personal data is real and may be shown) or *False positive* (what was found is not personal data, with
  the kinds that were wrong ticked), each with a reason of at least 10 characters, on the knowledge base's *Documents*
  tab and in the source's personal-data report. The decision is stored on the document and audited as `pii.clear` with
  the verdict; a later version flagged with more personal data than the version decided on reopens the review. The
  report now covers every source in a public knowledge base, with a *Decision* column and an *Only not reviewed*
  filter, and *Needs attention* on *Home* counts the same documents. A document cleared before the upgrade becomes
  approved, unless a later version was flagged again.
