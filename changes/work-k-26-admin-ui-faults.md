- **The admin pages' faults found while the handbook was written** (#1260, #1271): what each page offers and says now
  matches what it does.
  - *Assistants:* a role that cannot edit sees the draft's fields and *Test* disabled; an assistant that was never
    published shows a *Draft* badge; *Keep* is gone from the test report; the draft's problem list runs publish's
    check as the assistant's AI gateway key, so an embedding-residency refusal shows before *Publish*, and
    `gateway_unavailable` when the gateway does not answer; *Shared with us* lists only knowledge bases shared with
    the assistant's department (`GET /api/collections` takes `departmentId`); the admin console is no longer listed as
    an app (`GET /api/clients?apps=true`); the *Usage* card shows only to roles that read feedback.
  - *Knowledge bases, sources, runs and publications:* an upload run names its files (`GET /api/runs/{id}/items` adds
    `name`); the *Documents* filter, *Show removed* and the *Personal data* card say what is true; *Continue* is not
    offered for a paused source; the publish plan prices its embedding tokens at each knowledge base's embedding
    model's input price instead of showing 0; *Keep* is gone from the publication page; an editor no longer gets the
    topic rules link, and a processing editor reads a file's passages.
  - *Home, Costs, Feedback, Audit log, Apps and keys:* *Create the embedding profile* opens the *Embedding* tab; Costs
    offers no export over 36 months; Feedback drops the *Comment* filter (no comment is stored), adds the
    general-knowledge outcome, drops *Dismissed* from *State*, and tells a platform admin who marks ratings handled;
    the audit log's lead and *Service* hint are right for each role; a key managed by the deployment opens no form;
    `run_not_continuable` names *Fetch now*.
  - *Models and Settings:* the generic forms' messages are in English; the Models tab shows a model's type, where it
    runs and its source in words; the create drawers read "New site profile" and "New assistant template"; every
    Settings field has a label of its own and a hint without design text, and the three that are saved but not yet
    applied say so (#1601); Data protection names its classes and history modes; the *Processing* and *Retention*
    descriptions name the fields they have.
