- **The admin assistant's *Writes* switch and the audit log's origin** (A-59; admin design §18.11, §18.13, §18.14):
  *Settings → Admin assistant* has a switch *Let the assistant propose changes*, shown only while a model and a
  ceiling are chosen, off by default, with the sentence that each change is shown first and runs only when the person
  confirms it, as that person; the form always sends `writes`, and sends `off` while the assistant is off. `GET
  /api/audit` and `GET /api/audit/{id}` return each entry's `origin` (`admin-assistant` or null), and `GET /api/audit`
  takes `origin=pages|admin-assistant` (anything else `400 invalid_value`) within the route's department scope. The
  *Audit log* shows *via the assistant* beside the actor and in the detail, and has an *Origin* chip (*All*, *The
  pages*, *The assistant*) kept in the address. The *Admin assistant* and *Network* sections' descriptions say what
  they hold. `production-setup.md`, `runbook.md`, `security-events.md` and `how-it-works.md` describe the switch, the
  five changes and what is never proposed, the data protection sentence, the origin, `rag.admin.assistant.actions`'
  outcomes, the card's refusals and 6006 for a confirmation of another session's action. No upgrade step.
