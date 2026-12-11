- **Site-profile proposals in the admin** (B-101): a website profile learned again that failed its check (a sample page
  loses more than 10 % of its text, ends empty, or the boilerplate share rises) is no longer left unseen. *Settings →
  Site profiles* shows *Made by* (learned, edited by hand or preset) and *Proposal* for each host; a row with a proposal
  shows its check, the profile fields it changes and its sample pages, with *Approve proposal* and *Reject proposal*
  (`POST /api/site-profiles/{id}/versions/{v}/approve` and `/reject`, platform admins, audited; the worker's
  `approve-site-profile` and `reject-site-profile` commands). Platform admins see the proposal in *Home*'s *Needs
  attention* (`site_profile_proposal`). `GET /api/site-profiles` returns each host's open `proposal`, and
  `GET /api/site-profiles/{id}/versions/{v}` a learned version's `sample`. New error code `site_profile_not_proposed`
  (409).
