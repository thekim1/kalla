- **Admin UI waits for its data before it speaks** (#1253): Home shows a loading line until its overview has come (and
  Try again when it fails), not a page with only the greeting; a knowledge base's Quality tile shows a dash until the
  evaluation has been read, not *Not measured*; an assistant's knowledge bases show a loading line until their names
  are known, not their ids.
- **Who published a version, by name** (#1253): an assistant's Versions tab names the person who published or created
  each version, from the assistant's audit entries (`publishedByName`, `createdByName` in
  `GET /api/assistants/{id}/versions`); the subject id is shown only when the audit log has no name. Compare and the
  ⋯ menu sit on one line.
- **Used by keeps its commas** (#1253): on a knowledge base's Overview, a wrapped list of assistants no longer starts a
  line with a comma.
