- **Security: only allowed addresses are clickable in an answer** (#1655): the check of what an answer may show is
  rewritten and holds for every answer, streamed or not, with or without tools, and in the test panel. A web or e-mail
  address stays clickable only when it goes to an allowed host or is exactly the address of a document found for the
  question. The rest of a document's site is no longer allowed with it: add the site under *Settings → Chat*, *Hosts
  answers may link to*, to allow all of it. Every other address shows as plain text, in code as well, where the
  backslash that keeps it from becoming a link can show. A code block in a language that an app may draw or run (for
  example `mermaid`, `html` or `python`) is shown as plain text. The passage and the titles that Open WebUI shows for
  a source follow the same rule. A streamed answer now comes out the same as one delivered whole. Update to this
  release.
- **A link from a tool reaches the reader** (#1655): an answer may also show an `https` address that one of its own tool
  calls returned in a field named `url`, such as an event's page, exactly as the tool gave it. Look at the `url` fields
  of a tool before you approve it ([tools](docs/tools.md#links-in-the-answer)).
- **Everyday text in answers** (#1655): `<` before a number, a space or `=` shows as `<` in Open WebUI, `<br>` within a
  line is a line break, and a link with a title keeps the link.
