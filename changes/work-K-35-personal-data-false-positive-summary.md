- **False positives per type on Settings → Personal data** (#1376): below the flag rules, platform administrators see,
  for each kind of personal data, how many documents a person marked as a false positive in the last 90 days with that
  kind among the wrong ones, and the newest 50 of them with links to the document and its source
  (`GET /api/pii/false-positives`, platform administrators only). A document counts by its latest decision; the list is
  a report and changes no rule.
