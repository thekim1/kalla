- **On Fors 0.16.0**: the Portainer stack pins the gateway's 0.16.0 images. The gateway can post alerts to Teams or
  Slack (`FORS_ALERT_WEBHOOK_URL`, `FORS_ALERT_WEBHOOK_FORMAT`), skips a provider whose account does not work, and no
  longer accepts the names from before Fors. Its integration contract loses only the old copy of the model facts.
- **A slow model's streamed answer is not cut off.** The gateway now sends a stream's headers with the model's first
  event, so Källa waits 60 seconds for them instead of 15 (`Chat:GatewayHeadersTimeoutSeconds`). The wait counts
  towards the answer's whole limit (`Chat:MaxAnswerDurationSeconds`, 240 seconds). In the metric
  `rag.chat.stage.duration`, the stage `gateway_headers` now includes the model's time to its first event.
