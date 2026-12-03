- **Site-profile learning columns** (A-45, A-46): `content."SiteProfiles"` gets `LastLearnedAt` and
  `NextLearnAfter`; `content."SiteProfileVersions"` gets `LearnedFromRunId` and `Sample jsonb`, the origin
  `learned`, the states `proposed` and `rejected`, and an index of the open proposals (data-model §2.2). Migration
  `SiteProfileLearning`; existing profiles keep their versions.
