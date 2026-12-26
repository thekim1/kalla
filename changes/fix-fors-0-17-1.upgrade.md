- **The gateway moves to Fors 0.17.1** (from 0.16.0: a rolling update, no variable to change; Fors's upgrade guide,
  *0.17.0* and *0.17.1*). The stack file pins its images: if you set `GATEWAY_IMAGE`, `ADMINAPI_IMAGE`,
  `MIGRATIONS_IMAGE` or `DATAAPI_IMAGE` to run a version of your own, remove them, or the gateway stays on that one. A
  gateway key with a personal data policy finds more than before, so one with *Block* can refuse a request it let
  through. A request policy's `reasoning_effort` works in more places, which can change costs and answers.
- **Amazon Bedrock, Google Vertex AI and the Gemini API** are new provider types in the gateway. They need outbound
  HTTPS from the gateway and its admin API to the provider (Fors's *Network and ports*). Delete such providers before
  you go back to an earlier gateway: it can't read them and answers every request with an error.
