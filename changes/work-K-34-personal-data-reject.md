- **Personal-data decisions: reject** (#1376): a document can now be rejected in the personal-data review, with a reason
  of at least 10 characters, on the knowledge base's *Documents* tab and in the source's personal-data report. A
  rejected document leaves the search at once in every knowledge base, public or not, and every later version of it
  stays out, whatever personal data it holds, until someone approves it or marks it as a false positive; a document
  approved before reads as not cleared once rejected. For a page of a website source the dialog offers to add the
  page's addresses to the source's excluded addresses, so it is no longer fetched. The decision is audited as
  `pii.reject`, and a version kept out because of it has the run reason `pii.rejected`. Decisions on one document now
  take effect in the order they were made, even when they are carried out in another order: an older one changes
  nothing.
