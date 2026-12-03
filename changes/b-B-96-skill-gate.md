- **The skill gate** (B-96, tools §3.7): publishing a skill version runs its test questions on the models of the active
  assistants that link the skill, as they would answer with the new version (`x-fors-step: skill-gate`, temperature 0,
  tools through the admin's hub as the gate's service subject). The report gives each model's retrieval (recall@10,
  MRR), tool use and restraint against the served version's last run and lists what got worse; *Run again* starts a
  new run; a run a restart left unfinished is started again. Serve waits for the version's run (`gate_not_finished`,
  V18). The cost of the runs is estimated before a publish (`GET …/draft/gate-estimate`).
