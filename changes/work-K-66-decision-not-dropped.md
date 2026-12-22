- **A second personal-data decision is no longer lost** (#1617): when a document is approved or marked as a false
  positive while an earlier such decision on it is still being applied, the admin now says so and asks to try again, and
  nothing is saved. Until now the second decision was written to the audit log but never applied.
