- **The gateway moves to Fors 0.15.1** (from 0.15.0: a rolling update; its one migration only adds a column; Fors's
  upgrade guide, *0.15.1*). The stack file pins its images. To convert a GDM provider's SEK prices at Riksbanken's
  daily rate, turn it on in the gateway only after every admin API instance runs 0.15.1; the admin API then needs
  outbound HTTPS to `api.riksbank.se`.
