- **A second personal-data decision is no longer lost** (#1617, #1667): when a document is approved or marked as a false
  positive while an earlier such decision on it is still being applied, or rejected while an earlier reject is, the
  admin now says so and asks to try again, and nothing is saved. Until now the second decision was written to the audit
  log but never applied, and a document rejected again after an approval could stay approved.
