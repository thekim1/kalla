# Gateway integration contract

`integrations.json` is the gateway's published integration contract (`docs/openapi/integrations.json` in
github.com/thekim1/fors), copied unchanged: `/v1/fors/context`, `/v1/models` with the `fors` facts, and the parts
of `/v1/chat/completions` and `/integration/v1` an integration uses.

- **Taken from:** release `v0.17.1` (`400ddd5`), the same file as `v0.17.0` (`2ec50dc`) and `v0.16.0` (`0c1b2d7`), which
  only drops the deprecated copy of the model facts under `ume`.
  Before that, release `v0.15.1` (`e038e13`), the same file as `v0.15.0` (`7b9c1c7`), `v0.14.0` (`94ace2d`) and
  `v0.13.0` (`9dc9315`) and unchanged since thekim1/fors#126 (`6c3c412`), which adds only the Integration API's
  `GET /integration/v1/branding/logo` and the feature `organisation-logo` in the context's feature list.
- **Checked by:** `tests/Kalla.Api.Tests/FakeGatewayContractTests.cs`. The FakeGateway's answers must conform to it:
  a field the document does not describe, or a required one that is missing, fails (`GatewayContract` in TestKit, as
  the gateway's own `IntegrationContract`).
