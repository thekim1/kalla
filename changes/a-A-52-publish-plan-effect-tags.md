- **Publish plans from effect tags** (A-52): the `publish-plan` preview now gives each live document of the pipeline's
  sources its first affected stage, from the parameters that differ between the published and the candidate version
  and apply to the document's route, and from the stage versions that differ; the rest are only re-keyed. The result
  (`contracts/jobs/v1/preview.publish-plan.result.schema.json`) has `groups[]` in stage order (`fromStage`,
  `documents`, `parserPages`, `embeddingTokens`, `llmTokens`, `estimatedMinutes`), `rekeyedOnly`, the sums and
  `sources[]`; P1's top-level `fromStage` is gone. A changed chunk size plans every document from *Chunk* with no
  parser pages; a changed OCR mode plans only the parser documents.
