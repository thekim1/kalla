using System.Diagnostics.CodeAnalysis;

// The library's public surface (#511): the types another worker project (a library above this one, the host
// Kalla.Worker, tests/Kalla.Benchmarks or tests/Kalla.ContractTests) uses, and the types their public members
// expose. CA1515 is on in the worker libraries (src/Kalla.Worker.Libraries.globalconfig), so every other type is
// internal; a type moves here only when the build outside the library needs it. Kalla.Worker.Tests sees internals.

[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.CommandCommit",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.CommandExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.CommandJobHandler",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.CommandPayload",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.AppliedSiteProfile",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Commands.LearnedSiteProfiles",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.BlobPurgeSweep",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.ChunkSetRow",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.CrawlRunHistory",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.CrawlRunMode",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentFacts",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentPurge",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentPurge.Outcome",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentRow",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.DocumentUpsert",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.EngineCommit",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.EngineExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.EngineSettings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.EngineSettingsValues",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.FetchedDocument",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.FrontierCompletion",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswCheckOutcome",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswHealthSettings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswIndexHealth",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswIndexMetrics",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswRecall",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswScope",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.HnswScopeRecall",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.IndexWriter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.IStageObserver",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.IStageStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.KeywordStatistics",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.KeywordStatisticsCheck",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.KeywordStatisticsService",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.LeftLevelResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.LeftLevelSweep",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.LevelCatchUp",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.ParseContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.PipelineRefusedException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.PipelineRun",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.PurgeResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.QuarantinePurge",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.RawContentKeys",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.RunItemRow",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.RunRow",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.RunStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.SiteProfiles",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.SourceContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.SourceContexts",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.SourceReclassifiedException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageManifest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageManifestConflictException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageManifestEntry",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageManifestRegistrar",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageOutputs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StagePlan",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageResults",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageRunner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.StageRunState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.SyncJobs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.UnusedUploads",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.UnfinishedUploads",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.UnfinishedUploadsResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.UnusedOutputs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Engine.UnusedRaw",
    Justification = "Public surface (#511).")]
