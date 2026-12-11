- **The gateway moves to Fors 0.15.0** (from 0.14.0: a rolling update; its two migrations only add columns; Fors's
  upgrade guide, *0.15.0*). The stack file pins its images. Add a GDM provider in the gateway only after every gateway
  instance runs 0.15.0. With `FORS_OTEL_ENDPOINT` set, the gateway now keeps a tenth of its own traces; set
  `FORS_OTEL_TRACES_SAMPLER_ARG=1.0` to keep them all. A proxy of your own in front of the gateway: allow 100 MB
  request bodies if GDM's document conversion is used.
