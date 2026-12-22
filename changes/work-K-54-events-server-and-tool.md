- **A tool for the municipality's holiday calendar, in development only so far** (#1655): the new tool server
  `kalla-mcp-evenemang` has one tool, `search_events`, which finds the holiday activities of *Händer på lovet* by day,
  weekday, weekend, category, price and words, and says how far the calendar reaches and how old its copy is. It works
  out the days itself, never fills in an activity that is not there, masks phone numbers and e-mail addresses in the
  organisers' texts, and links only to the calendar's own site. It reads a file of invented activities in the development
  stack; it does not fetch the real calendar yet, and no deployment runs it, so nothing changes for an existing one.
