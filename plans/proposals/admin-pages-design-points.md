# The admin pages' design points left out of K-26 (#1260, #1271)

> **Status:** **decided** (user, 2026-12-13: the recommended option of each question; in admin §3.3, §6.6, §7.2,
> §7.4 and V39, and in K-26's parts). Filed by a design session from the points that K-26
> leaves to the design: #1260 points 3, 6 and 7, and the design differences at the end of #1271's body. Every point
> was checked on `main` `8a25ed0d`; file and line references are to that commit.

## Already settled: no question

- **#1271's design differences**, all seven, came into the admin design with #1286 (`023ca51f`, 2026-12-02, "the admin
  design follows the pages"), and the pages match it:
  - no department picker on Home (`design.md:229-231`);
  - no granularity picker on Costs (`:2408`);
  - the source page is cards, with no site profile or *Preview* (`:1390-1397`);
  - the knowledge base's sources table (`:1240-1241`);
  - *Get started* (`:1105-1108`);
  - *Website fetching* (`:1914-1915`);
  - the Models tab (`:1750-1758`).

  Nothing is left for a design session.
- **#1271 point 14** (Home's *Queue* dot is always green) is as designed: "the queue has no threshold: its dot is
  always green" (`design.md:1119-1121`). It comes out of K-26 p3. A queue alert belongs to the monitoring proposal
  ([`monitoring-over-otlp.md`](monitoring-over-otlp.md), Q3).

## Q1. Who sees an assistant's *Access* tab (#1260 point 3)

- **The design:** admin §3.3 hides *Access* from the processing editor and the skill editor (`design.md:247`).
- **The code:** the tab is shown to every role (`src/admin-ui/src/views/AssistantView.vue:196-202`).
- **The API:** it gives those roles the same data anyway. `GET /api/assistants/{id}` returns the audiences under Read
  (`AssistantEndpoints.cs:23`), and `GET /api/clients` is Read. Writes and *Explain access* are Manage.
- **The handbook** already describes the code (`handbook/pages/assistant-access.md:32,40,42`).
- No policy in `contracts/admin/v1/permissions.json` matches the design's set of roles.

Options:

- **A (recommended).** The design follows the code: *Access* is R for the processing editor and the skill editor. Who
  may use an assistant is not secret inside the admin UI, and hiding the tab would hide nothing that the API does not
  already return.
- **B.** Hide the tab for those two roles with a role list in the view. It matches the design's table, but it is
  cosmetic: the data stays in the response.
- **C.** Hide the tab and leave the audiences out of the assistant's response for those roles. That is a contract
  change and a new policy.
- **D.** A new permission policy for reading audiences, applied to the tab and the responses. It is the most
  thorough, and the most work for a read-only view.

## Q2. *Keep* after a test report or a publish plan (#1260 point 6, with #1271 point 11's *Keep*)

- **The design:** *Keep* on the Quality report "closes the choice on the page; nothing is stored"
  (`design.md:2284`). The publication page's *Keep* is the same kind of flag on the open page
  (`views/PublicationView.vue:181`). The code matches the design.
- **The fault:** after a reload the choice is back. Storing it needs a column on `EvaluationRuns` and a route, and
  neither exists.

Options:

- **A (recommended).** Don't offer *Keep*. The report offers *Restore the previous version*, and doing nothing keeps
  the version. The same goes for the publication page. A button that saves nothing promises what it does not do.
  Nothing in the design reads a stored *Keep*: Home's worse-evaluation item ends with a newer report or after 29 days.
  The design's §6.6 diagram, the §7.2 card, §3.3's row "Publication (plan, report, keep/restore)" and §7.4 lose the
  button.
- **B.** Store it: a `KeptAt`/`KeptBy` on the evaluation run and a route, and the card shows who kept it. The
  publication page has no row to store on (a publication is its plan job, §6.6), so it would need a table of its own
  or keep the page-only flag.
- **C.** Keep the button and call it *Close*. The handbook says the choice comes back after a reload.
- **D.** Leave it as it is.

## Q3. Where the embedding-residency check shows (#1260 point 7)

- **The design:** V39 (`design.md:811`) re-checks a key's residencies against the models "when: object save (key,
  level, audience); draft save (warnings on the version's models and links); publish".
- **The code:**
  - The draft's problem list does not pass the key's models (`AssistantDrafts.cs:139`), so
    `gateway_key_embedding_residency` appears only on *Publish*.
  - *Edit assistant* checks it when the key changes, and when a published assistant's level changes
    (`AssistantService.cs:199-214`). It does not check it on any other save of a key already set.
  - The residency check itself reads the mirror (`db.GatewayModels` and the key's mirrored `AllowedResidencies`,
    `GatewayEndpoints.cs:162-189`). It runs inside the key's model check, which calls the gateway for the key's model
    list.

Options:

- **A (recommended).** Pass the key to the draft's check, as publish does. *Fix these before you publish* then lists
  the refusal publish would give, as V39 says, and never one it would not. It costs the gateway's model list for the
  key on each read of the draft's problem list: the call publish makes (`GatewayEndpoints.cs:125`), uncached. A
  gateway that does not answer gives the warning that the check could not run, as publish does.
- **B.** A check on the mirror alone, with no gateway call: the draft's and the knowledge bases' models against the
  key's mirrored residencies. Publish checks residencies only for the models the gateway does **not** list for the
  key (`GatewayEndpoints.cs:142-147`), and the mirror cannot tell which those are. So B can warn about a model the
  gateway allows.
- **C.** The design follows the code: the refusal stays at *Publish*, and V39's "draft save" is narrowed. The handbook
  already says so (`handbook/pages/assistant-build.md:408-411`).
- **D.** Check at key save for every save, not only a changed key. The draft's list stays as it is.

## Once answered

The answers go into admin §3.3, §7.2, the publication page's section and V39. Each point becomes a line in K-26's
part for its page group (Q1 and Q3: p1; Q2: p1 and p2), so no new item is needed. #1260 and #1271 close with K-26.
