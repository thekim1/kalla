- **The admin assistant's first five write tools, shipped off** (B-114, admin design §18.12): with
  `Settings.AdminAssistant.Writes` on, a user with `Edit` gets `pause_source`, `resume_source`, `sync_source`,
  `cancel_run` and `save_assistant_draft`. Each mirrors its route (`POST /api/sources/{id}/pause`, `/resume`, `/sync`,
  `POST /api/runs/{id}/cancel`, `PUT /api/assistants/{id}/draft`): the route's write is now one method that the route
  and the tool's confirmed change both call, beside a preview half that runs the route's checks without saving, so the
  policy, the department scope, the refusals (`source_not_pausable`, `source_paused`, `run_not_active`), the version
  check and the audit entry are the route's own. A card shows fixed texts per tool and field, in the admin UI's words
  (a source is fetched; states, phases and times as the pages write them), and stored values only: the source with its
  knowledge base, schedule and next scheduled fetch; the last fetch and the fetch that starts; the run with its
  progress; the draft's changed fields before and after with every V-rule finding as a warning.
  `save_assistant_draft` never publishes and takes only the instructions, the model or the knowledge bases to change;
  every field it is not given keeps the draft's value, or the published version's. A sync expects the source as the
  preview saw it, a cancel the run's state, a draft save the draft (without one, the assistant): a change since is
  `concurrent_change`. With writes on, the assistant's frame no longer sends the user to the page for these changes.
