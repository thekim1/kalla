using System.Globalization;
using System.Text;
using System.Text.Json;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Schemas;
using Kalla.Pipelines.SiteProfiles;

namespace Kalla.Pipelines.Tests;

/// <summary>
/// The job contracts (engine design §9.1, admin design §4.7): what the records write validates against their schemas,
/// the kinds and enums are the documented strings, the cross-member rules hold, readers tolerate unknown members, and
/// the payloads stay within 4 KB.
/// </summary>
public sealed class JobContractTests
{
    private const string G = "0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a";
    private static readonly Guid Id = Guid.Parse(G);

    private static IReadOnlyList<SchemaError> Check<T>(string json) =>
        ContractSchemas.Validator(typeof(T)).Validate(Repository.Json(json));

    [Fact]
    public void Every_record_writes_what_its_schema_accepts()
    {
        var facts = Repository.Json("""{"chunks":14,"tokens":5200}""");
        object[] samples =
        [
            new SyncPayload { SourceId = Id, Kind = SyncKind.Sync, Trigger = RunTrigger.Manual },
            new SyncPayload { SourceId = Id, RunId = Id, Kind = SyncKind.Sync, Trigger = RunTrigger.Upload, BatchId = Id, Phase = SyncPhase.Reconcile, Traceparent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01" },
            new SyncPayload { SourceId = Id, Kind = SyncKind.Reprocess, Trigger = RunTrigger.SiteProfile, Force = true, FromStage = "parse" },
            new SyncPayload { SourceId = Id, Kind = SyncKind.Reprocess, Trigger = RunTrigger.Publish },
            new SyncPayload { SourceId = Id, Kind = SyncKind.Reprocess, Trigger = RunTrigger.Rollback },
            new SyncPayload { SourceId = Id, Kind = SyncKind.RetryFailed, Trigger = RunTrigger.Manual },
            new SyncPayload { SourceId = Id, Kind = SyncKind.Sync, Trigger = RunTrigger.Schedule, Incremental = true, ScheduledFor = DateTimeOffset.UnixEpoch },
            new FetchPayload { SourceId = Id, RunId = Id, UrlHash = new string('a', 64) },
            new FetchPayload { SourceId = Id, RunId = Id, UploadId = Id, ExecutionId = Id },
            new ParsePayload { DocumentId = Id, Level = "internal", ExecutionId = Id, PipelineVersionId = Id, InputKey = new string('0', 64), Slice = 2 },
            new ParsePayload { DocumentId = Id, Level = "public", ExecutionId = Id, PipelineVersionId = Id, InputKey = new string('1', 64), BypassFrom = "chunk" },
            new EmbedPayload { DocumentId = Id, Level = "public", ExecutionId = Id, PipelineVersionId = Id, RunId = Id, InputKey = new string('f', 64) },
            new EmbedPayload { DocumentId = Id, Level = "public", ExecutionId = Id, PipelineVersionId = Id, RunId = Id, InputKey = new string('f', 64), ParseRuleKey = $"force:{Id:N};rule:{Id:D}@0123456789abcdef" },
            new StagePreviewPayload { PipelineVersionId = Id, CollectionId = Id, SourceId = Id, DocumentIds = [Id], BasePreviewJobId = Id, UntilStage = "chunk" },
            new StagePreviewPayload { PipelineVersionId = Id, CollectionId = Id, Urls = ["https://www.umea.se/"], Embed = true, PiiSpans = true },
            new StagePreviewPayload { PipelineVersionId = Id, CollectionId = Id, SourceId = Id, UploadIds = [Id] },
            new PreflightPayload { CollectionId = Id, SourceType = "url-list", Settings = Repository.Json("""{"urls":["https://www.umea.se/"]}""") },
            new PreflightPayload { CollectionId = Id, SourceType = "crawl", Settings = Repository.Json("""{"startUrls":["https://www.umea.se/"],"maxPages":20000}""") },
            new PublishPlanPayload { PipelineId = Id, PipelineVersionId = Id },
            new EvalPublishReportPayload { CollectionId = Id, RunId = Id, PipelineVersionId = Id },
            new EvalNightlyPayload { CollectionId = Id, ScheduledFor = new DateTimeOffset(2026, 11, 2, 3, 0, 0, TimeSpan.FromHours(1)) },
            new EvalGenerateSetPayload { CollectionId = Id },
            new EvalTopUpSetPayload { CollectionId = Id },
            new EvalOnDemandPayload { CollectionId = Id, Variants = [EvaluationVariant.Vector, EvaluationVariant.Hybrid, EvaluationVariant.HybridNoDecompounder] },
            new EvalOnDemandPayload { CollectionId = Id, CandidateSettings = Repository.Json("""{"vectorWeight":1.0,"keywordWeight":1.5,"candidates":100,"maxChunksPerDocument":3,"recency":null}""") },
            new CancelRunCommand { RunId = Id },
            new EditSiteProfileCommand { Host = "www.umea.se", PresetId = "sitevision", Profile = Umea },
            new RollbackSiteProfileCommand { SiteProfileId = Id, ToVersion = 2 },
            new ApproveSiteProfileCommand { SiteProfileId = Id, Version = 3, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001" },
            new RejectSiteProfileCommand { SiteProfileId = Id, Version = 3 },
            new EditEvalQuestionCommand { Action = QuestionAction.Create, CollectionId = Id, QuestionId = Id, Question = "Hur söker jag bygglov?", ExpectedDocumentIds = [Id] },
            new EditEvalQuestionCommand { Action = QuestionAction.Retire, CollectionId = Id, QuestionId = Id },
            new ConfirmDeletionCommand { RunId = Id, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001" },
            new RejectDeletionCommand { RunId = Id, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001" },
            new ReleaseHoldCommand { SourceId = Id },
            new DeleteSourceCommand { SourceId = Id },
            new ClearPiiFlagCommand { DocumentId = Id, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001", DecidedAt = DateTimeOffset.Parse("2026-12-21T10:00:00+00:00", CultureInfo.InvariantCulture), Verdict = "approved" },
            new ClearPiiFlagCommand { DocumentId = Id, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001", DecidedAt = DateTimeOffset.Parse("2026-12-21T10:00:00+00:00", CultureInfo.InvariantCulture), Verdict = "false_positive", FalsePositiveTypes = ["phone", "name"] },
            new RejectPiiDocumentCommand { DocumentId = Id, DecidedBy = "6f1c2d3e-0000-4000-8000-000000000001", DecidedAt = DateTimeOffset.Parse("2026-12-21T10:00:00+00:00", CultureInfo.InvariantCulture) },
            new ReprocessDocumentCommand { DocumentId = Id },
            new ReprocessDocumentCommand { DocumentId = Id, FromStage = "fetch" },
            new CheckHnswIndexCommand { EmbeddingProfileId = Id, Trigger = HnswCheckTrigger.Nightly },
            new CheckHnswIndexCommand { EmbeddingProfileId = Id, Trigger = HnswCheckTrigger.Sync },
            new SyncResult { RunId = Id, Phase = SyncPhase.List, Listed = 1000, Enqueued = 12, Unchanged = 988, Continued = true },
            new DocumentJobResult { DocumentId = Id, ExecutionId = Id, Continuation = Continuation.Embed, Strategy = "parse=html(profile=www.umea.se@3)" },
            new DocumentJobResult { DocumentId = Id, Outcome = RunItemOutcome.TooLarge, Reason = "parser.too_large" },
            new DocumentJobResult { DocumentId = Id, Outcome = RunItemOutcome.Added, ChunkSetId = Id, Chunks = 14, Swap = SwapKind.New },
            new CancelRunResult { CancelledJobs = 4 },
            new SiteProfileCommandResult { SiteProfileId = Id, AppliedVersionId = Id, AppliedVersion = 3 },
            new EditEvalQuestionResult { QuestionId = Id, SetId = Id },
            new StagePreviewResult
            {
                ExpiresAt = DateTimeOffset.UnixEpoch,
                Documents =
                [
                    new PreviewDocumentResult
                    {
                        Url = "https://www.umea.se/",
                        Stages =
                        [
                            new PreviewStageResult { Stage = "parse", State = PreviewStageState.Succeeded, DurationMs = 820, CacheHit = true, Output = $"previews/{Id}/0/parse.json", EstimatedCostUsd = 0m, CostUsd = 0m },
                            new PreviewStageResult { Stage = "embed", State = PreviewStageState.Skipped, Facts = facts },
                            new PreviewStageResult { Stage = "personal-data", State = PreviewStageState.Failed, Error = "ner.not_ready", Truncated = true },
                        ],
                        SiteProfile = new PreviewSiteProfile { Host = "www.umea.se", Origin = SiteProfileOrigin.Preset, PresetId = "sitevision", Before = $"previews/{Id}/0/before.json", After = $"previews/{Id}/0/after.json" },
                    },
                ],
            },
            new PreflightResult
            {
                State = PreflightState.Warn,
                EstimatedPages = 14100,
                Cms = "sitevision",
                Checks =
                [
                    new PreflightCheckResult { Check = "reachability", State = PreflightState.Pass, Code = "http.200", Target = "https://www.umea.se/" },
                    new PreflightCheckResult { Check = "pages", State = PreflightState.Warn, Code = "crawl.limit_pages", Facts = Repository.Json("""{"estimated":14100,"maxPages":10000}""") },
                ],
            },
            new PublishPlanResult
            {
                PipelineVersionId = Id, Documents = 1240, RekeyedOnly = 0,
                Groups =
                [
                    new PublishPlanGroup { FromStage = "parse", Documents = 60, ParserPages = 900, EmbeddingTokens = 310_000, LlmTokens = 0, EstimatedMinutes = 60 },
                    new PublishPlanGroup { FromStage = "chunk", Documents = 1180, ParserPages = 0, EmbeddingTokens = 2_100_000, LlmTokens = 0, EstimatedMinutes = 25 },
                ],
                ParserPages = 900, EmbeddingTokens = 2_410_000, EstimatedMinutes = 85, EstimatedCostUsd = 0.25m,
                Sources = [new PublishPlanSource { SourceId = Id, Documents = 1240 }],
            },
            new PublishPlanResult { PipelineVersionId = Id, Documents = 12, RekeyedOnly = 12, Groups = [], Sources = [new PublishPlanSource { SourceId = Id, Documents = 12 }] },
            new EvalRunResult { EvaluationRunId = Id, ComparedRunId = Id, QuestionCount = 140, Found = 101, Wins = 4, Losses = 2, RecallAlert = true },
            new EvalSetResult { SetId = Id, Round = 2, Generated = 160, Kept = 96, Retired = 7, Tokens = 198_000 },
            new EvalOnDemandResult { Runs = [new EvaluationRunRef { Variant = EvaluationVariant.HybridNoDecompounder, EvaluationRunId = Id, QuestionCount = 140, Found = 101 }] },
            new EvalOnDemandResult { Runs = [new EvaluationRunRef { Variant = EvaluationVariant.Hybrid, EvaluationRunId = Id, QuestionCount = 140, Found = 101, Candidate = true }] },
            new DeletionCommandResult { Deleted = 12, Dropped = 1 },
            new DeletionCommandResult { Held = 30 },
            new ReleaseHoldResult { Released = 30 },
            new DeleteSourceResult { Documents = 13, Uploads = 13, CancelledJobs = 2 },
            new ClearPiiFlagResult { ReleasedChunkSetId = Id },
            new ClearPiiFlagResult(),
            new ClearPiiFlagResult { Stale = true },
            new RejectPiiDocumentResult { HeldChunkSetId = Id },
            new RejectPiiDocumentResult(),
            new RejectPiiDocumentResult { Stale = true },
            new ReprocessDocumentResult { RunId = Id, ExecutionId = Id },
            new CheckHnswIndexResult { Scopes = 1, Queries = 200, Recall = 0.62, Rebuilt = true, RecallAfter = 0.99 },
            new CheckHnswIndexResult(),
        ];

        foreach (var sample in samples)
        {
            var json = JsonSerializer.SerializeToElement(sample, sample.GetType(), ContractJson.Options);
            ContractSchemas.Validator(sample.GetType()).Validate(json).ShouldBeEmpty(json.GetRawText());
            JsonSerializer.Serialize(ContractJson.Deserialize(json, sample.GetType()), sample.GetType(), ContractJson.Options).ShouldBe(json.GetRawText());
        }
    }

    [Fact]
    public void Kinds_names_and_enums_are_the_documented_strings()
    {
        PreviewKinds.All.ShouldBe(["stage-preview", "preflight", "publish-plan", "site-profile"]);
        EvalKinds.All.ShouldBe(["generate-set", "top-up-set", "publish-report", "nightly", "on-demand"]);
        CommandKinds.All.ShouldBe(
        [
            "cancel-run", "edit-site-profile", "rollback-site-profile", "edit-eval-question",
            "confirm-deletion", "reject-deletion", "release-hold", "clear-pii-flag", "reject-pii-document", "reprocess-document", "edit-parse-rule", "disable-parse-rule",
            "check-hnsw-index", "delete-source", "approve-site-profile", "reject-site-profile",
        ]);
        ContractJson.Serialize(new SyncPayload { SourceId = Id, RunId = Id, Kind = SyncKind.RetryFailed, Trigger = RunTrigger.ConfigChange, Phase = SyncPhase.Fetch })
            .ShouldBe($$"""{"sourceId":"{{G}}","runId":"{{G}}","kind":"retry-failed","trigger":"config-change","phase":"fetch","force":false,"resumeFromCheckpoint":false,"incremental":false}""");
        ContractJson.Serialize(new EvalOnDemandPayload { CollectionId = Id, Variants = [EvaluationVariant.HybridNoDecompounder] })
            .ShouldBe($$"""{"kind":"on-demand","collectionId":"{{G}}","variants":["hybrid-no-decompounder"]}""");
        ContractJson.Serialize(new ReprocessDocumentCommand { DocumentId = Id }).ShouldBe($$"""{"kind":"reprocess-document","documentId":"{{G}}","fromStage":"parse"}""");
        ContractJson.Serialize(new StagePreviewPayload { PipelineVersionId = Id, CollectionId = Id, DocumentIds = [Id] })
            .ShouldBe($$"""{"kind":"stage-preview","pipelineVersionId":"{{G}}","collectionId":"{{G}}","documentIds":["{{G}}"],"untilStage":"personal-data","embed":false,"piiSpans":false}""");
    }

    [Fact]
    public void Readers_ignore_members_they_do_not_know()
    {
        var payload = ContractJson.Deserialize<CancelRunCommand>(Repository.Json($$"""{"kind":"cancel-run","runId":"{{G}}","reason":"added later"}"""));
        payload.RunId.ShouldBe(Id);
        Check<CancelRunCommand>($$"""{"kind":"cancel-run","runId":"{{G}}","reason":"added later"}""").ShouldBeEmpty();
    }

    [Fact]
    public void An_upload_sync_names_its_batch() =>
        Check<SyncPayload>($$"""{"sourceId":"{{G}}","kind":"sync","trigger":"upload"}""").ShouldNotBeEmpty();

    [Fact]
    public void A_fetch_or_reconcile_sync_belongs_to_a_run() =>
        Check<SyncPayload>($$"""{"sourceId":"{{G}}","kind":"sync","trigger":"manual","phase":"reconcile"}""").ShouldNotBeEmpty();

    [Theory]
    [InlineData("""{"kind":"sync","trigger":"publish"}""")]
    [InlineData("""{"kind":"retry-failed","trigger":"rollback"}""")]
    [InlineData("""{"kind":"reprocess","trigger":"schedule","incremental":true}""")]
    public void Publish_and_rollback_reprocess_and_only_a_sync_runs_incrementally(string members) =>
        Check<SyncPayload>($$"""{"sourceId":"{{G}}",{{members[1..]}}""").ShouldNotBeEmpty();

    [Theory]
    [InlineData("")]
    [InlineData(""","urlHash":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","uploadId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a" """)]
    [InlineData(""","urlHash":"AAAA" """)]
    public void A_fetch_names_exactly_one_frontier_entry_or_upload_slot(string target) =>
        Check<FetchPayload>($$"""{"sourceId":"{{G}}","runId":"{{G}}"{{target}}}""").ShouldNotBeEmpty();

    [Theory]
    [InlineData("""{"kind":"edit-eval-question","action":"create","collectionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a","questionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a"}""")]
    [InlineData("""{"kind":"edit-eval-question","action":"delete","collectionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a","questionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a"}""")]
    [InlineData("""{"kind":"cancel-run","action":"retire","collectionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a","questionId":"0193a4c2-7d1e-7b3f-9c2a-1f2e3d4c5b6a"}""")]
    public void An_eval_question_edit_is_complete(string json) =>
        Check<EditEvalQuestionCommand>(json).ShouldNotBeEmpty();

    [Theory]
    [InlineData(typeof(RollbackSiteProfileCommand), $$"""{"siteProfileId":"{{G}}","toVersion":1}""")]
    [InlineData(typeof(ApproveSiteProfileCommand), $$"""{"siteProfileId":"{{G}}","version":1}""")]
    [InlineData(typeof(RejectSiteProfileCommand), $$"""{"siteProfileId":"{{G}}","version":1}""")]
    [InlineData(typeof(EvalOnDemandPayload), $$"""{"collectionId":"{{G}}"}""")]
    [InlineData(typeof(StagePreviewPayload), $$"""{"pipelineVersionId":"{{G}}","collectionId":"{{G}}","documentIds":["{{G}}"]}""")]
    [InlineData(typeof(PreflightPayload), $$$"""{"collectionId":"{{{G}}}","sourceType":"crawl","settings":{}}""")]
    [InlineData(typeof(PublishPlanPayload), $$"""{"pipelineId":"{{G}}","pipelineVersionId":"{{G}}"}""")]
    [InlineData(typeof(EvalPublishReportPayload), $$"""{"collectionId":"{{G}}","runId":"{{G}}","pipelineVersionId":"{{G}}"}""")]
    [InlineData(typeof(EvalNightlyPayload), $$"""{"collectionId":"{{G}}","scheduledFor":"2026-11-02T03:00:00+01:00"}""")]
    [InlineData(typeof(EvalGenerateSetPayload), $$"""{"collectionId":"{{G}}"}""")]
    [InlineData(typeof(EvalTopUpSetPayload), $$"""{"kind":"generate-set","collectionId":"{{G}}"}""")]
    [InlineData(typeof(ConfirmDeletionCommand), $$"""{"kind":"reject-deletion","runId":"{{G}}","decidedBy":"x"}""")]
    [InlineData(typeof(RejectDeletionCommand), $$"""{"runId":"{{G}}","decidedBy":"x"}""")]
    [InlineData(typeof(ReleaseHoldCommand), $$"""{"sourceId":"{{G}}"}""")]
    [InlineData(typeof(DeleteSourceCommand), $$"""{"kind":"release-hold","sourceId":"{{G}}"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"approved"}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x"}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x"}""")]
    [InlineData(typeof(ReprocessDocumentCommand), $$"""{"documentId":"{{G}}"}""")]
    [InlineData(typeof(CheckHnswIndexCommand), $$"""{"embeddingProfileId":"{{G}}","trigger":"nightly"}""")]
    public void Kind_is_required_and_exact(Type type, string json) =>
        ContractSchemas.Validator(type).Validate(Repository.Json(json)).ShouldNotBeEmpty();

    [Theory]
    [InlineData(typeof(StagePreviewPayload), $$"""{"kind":"stage-preview","collectionId":"{{G}}","documentIds":["{{G}}"]}""")]
    [InlineData(typeof(PreflightPayload), $$"""{"kind":"preflight","collectionId":"{{G}}","sourceType":"crawl"}""")]
    [InlineData(typeof(PublishPlanPayload), $$"""{"kind":"publish-plan","pipelineVersionId":"{{G}}"}""")]
    [InlineData(typeof(EvalPublishReportPayload), $$"""{"kind":"publish-report","collectionId":"{{G}}","pipelineVersionId":"{{G}}"}""")]
    [InlineData(typeof(EvalNightlyPayload), $$"""{"kind":"nightly","collectionId":"{{G}}"}""")]
    [InlineData(typeof(EvalTopUpSetPayload), """{"kind":"top-up-set"}""")]
    [InlineData(typeof(ConfirmDeletionCommand), $$"""{"kind":"confirm-deletion","runId":"{{G}}"}""")]
    [InlineData(typeof(RejectDeletionCommand), $$"""{"kind":"reject-deletion","runId":"{{G}}","decidedBy":""}""")]
    [InlineData(typeof(ReleaseHoldCommand), """{"kind":"release-hold"}""")]
    [InlineData(typeof(DeleteSourceCommand), """{"kind":"delete-source"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","verdict":"approved"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"rejected"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"false_positive"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"false_positive","falsePositiveTypes":[]}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"false_positive","falsePositiveTypes":null}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"false_positive","falsePositiveTypes":["address"]}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"false_positive","falsePositiveTypes":["phone","phone"]}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x","verdict":"approved","falsePositiveTypes":["phone"]}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"kind":"reject-pii-document","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00"}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"kind":"reject-pii-document","documentId":"{{G}}","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":""}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), """{"kind":"reject-pii-document","decidedAt":"2026-12-21T10:00:00+00:00","decidedBy":"x"}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"kind":"reject-pii-document","documentId":"{{G}}","decidedBy":"x"}""")]
    [InlineData(typeof(RejectPiiDocumentCommand), $$"""{"kind":"reject-pii-document","documentId":"{{G}}","decidedBy":"x","decidedAt":"yesterday"}""")]
    [InlineData(typeof(ClearPiiFlagCommand), $$"""{"kind":"clear-pii-flag","documentId":"{{G}}","decidedBy":"x","verdict":"approved"}""")]
    [InlineData(typeof(ReprocessDocumentCommand), """{"kind":"reprocess-document","fromStage":"parse"}""")]
    [InlineData(typeof(ReprocessDocumentCommand), $$"""{"kind":"reprocess-document","documentId":"{{G}}","fromStage":"ocr"}""")]
    [InlineData(typeof(CheckHnswIndexCommand), $$"""{"kind":"check-hnsw-index","embeddingProfileId":"{{G}}"}""")]
    [InlineData(typeof(CheckHnswIndexCommand), $$"""{"kind":"check-hnsw-index","embeddingProfileId":"{{G}}","trigger":"weekly"}""")]
    public void A_payload_missing_a_required_member_or_out_of_range_fails(Type type, string json) =>
        ContractSchemas.Validator(type).Validate(Repository.Json(json)).ShouldNotBeEmpty();

    [Theory]
    [InlineData("")]
    [InlineData($$""","documentIds":["{{G}}"],"urls":["https://www.umea.se/"]""")]
    [InlineData(""","documentIds":[]""")]
    [InlineData($$""","documentIds":["{{G}}","0193a4c2-7d1e-7b3f-9c2a-000000000001","0193a4c2-7d1e-7b3f-9c2a-000000000002","0193a4c2-7d1e-7b3f-9c2a-000000000003","0193a4c2-7d1e-7b3f-9c2a-000000000004","0193a4c2-7d1e-7b3f-9c2a-000000000005"]""")]
    [InlineData(""","urls":["ftp://www.umea.se/"]""")]
    [InlineData($$""","uploadIds":["{{G}}"]""")]
    [InlineData($$""","documentIds":["{{G}}"],"untilStage":"ocr" """)]
    public void A_stage_preview_names_one_to_five_documents_one_way(string target) =>
        Check<StagePreviewPayload>($$"""{"kind":"stage-preview","pipelineVersionId":"{{G}}","collectionId":"{{G}}"{{target}}}""").ShouldNotBeEmpty();

    [Fact]
    public void A_url_list_preflight_samples_at_most_20_urls()
    {
        static string Payload(string sourceType, int count, string member) =>
            $$$"""{"kind":"preflight","collectionId":"{{{G}}}","sourceType":"{{{sourceType}}}","settings":{"{{{member}}}":[{{{string.Join(",", Enumerable.Range(0, count).Select(i => $"\"https://www.umea.se/{i}\""))}}}]}}""";

        Check<PreflightPayload>(Payload("url-list", 20, "urls")).ShouldBeEmpty();
        Check<PreflightPayload>(Payload("url-list", 21, "urls")).ShouldNotBeEmpty();
        Check<PreflightPayload>(Payload("crawl", 21, "startUrls")).ShouldBeEmpty();
        Check<PreflightPayload>($$$"""{"kind":"preflight","collectionId":"{{{G}}}","sourceType":"upload","settings":{}}""").ShouldNotBeEmpty();
        Check<PreflightPayload>($$"""{"kind":"preflight","collectionId":"{{G}}","sourceType":"crawl","settings":[]}""").ShouldNotBeEmpty();
    }

    [Fact]
    public void On_demand_candidate_settings_are_an_object()
    {
        Check<EvalOnDemandPayload>($$$"""{"kind":"on-demand","collectionId":"{{{G}}}","candidateSettings":{"vectorWeight":2.0}}""").ShouldBeEmpty();
        Check<EvalOnDemandPayload>($$"""{"kind":"on-demand","collectionId":"{{G}}","candidateSettings":"vectorWeight=2"}""").ShouldNotBeEmpty();
        var payload = ContractJson.Deserialize<EvalOnDemandPayload>(Repository.Json($$$"""{"kind":"on-demand","collectionId":"{{{G}}}","candidateSettings":{"vectorWeight":2.0}}"""));
        payload.CandidateSettings.ShouldNotBeNull().GetProperty("vectorWeight").GetDouble().ShouldBe(2.0);
    }

    [Fact]
    public void Results_carry_codes_and_preview_paths_only()
    {
        Check<PreflightResult>("""{"state":"fail","checks":[{"check":"egress","state":"fail","code":"Egress blocked"}]}""").ShouldNotBeEmpty();
        Check<StagePreviewResult>("""{"expiresAt":"2026-11-01T00:00:00Z","documents":[{"stages":[{"stage":"parse","state":"succeeded","output":"raw/internal/abc"}]}]}""").ShouldNotBeEmpty();
        Check<StagePreviewResult>("""{"expiresAt":"2026-11-01T00:00:00Z","documents":[{"stages":[{"stage":"parse","state":"done"}]}]}""").ShouldNotBeEmpty();
    }

    [Fact]
    public void A_publish_plan_is_grouped_by_stage_and_needs_its_groups_and_re_keyed_count()
    {
        var plan = $$"""{"pipelineVersionId":"{{G}}","documents":3,"rekeyedOnly":1,"groups":[{"fromStage":"chunk","documents":2,"parserPages":0,"embeddingTokens":800,"llmTokens":0,"estimatedMinutes":1}],"sources":[]}""";
        Check<PublishPlanResult>(plan).ShouldBeEmpty();
        Check<PublishPlanResult>($$"""{"pipelineVersionId":"{{G}}","documents":3,"sources":[]}""").ShouldNotBeEmpty("groups and rekeyedOnly are required");
        Check<PublishPlanResult>(plan.Replace("\"chunk\"", "\"re-chunk\"", StringComparison.Ordinal)).ShouldNotBeEmpty("fromStage is a stage name");
        Check<PublishPlanResult>(plan.Replace(",\"llmTokens\":0", "", StringComparison.Ordinal)).ShouldNotBeEmpty("a group carries every figure");
        ContractSchemas.All.Single(c => c.Type == typeof(PublishPlanResult)).Export()["properties"]!.AsObject().ContainsKey("fromStage")
            .ShouldBeFalse("P1's top-level fromStage goes: the groups replace it");
    }

    [Fact]
    public void The_largest_realistic_payloads_stay_within_4_kb()
    {
        var question = new EditEvalQuestionCommand
        {
            Action = QuestionAction.Update,
            CollectionId = Id,
            QuestionId = Id,
            Question = new string('å', 500),
            ExpectedAnswer = new string('ö', 1000),
            ExpectedDocumentIds = [.. Enumerable.Range(0, 10).Select(_ => Guid.CreateVersion7())],
        };
        var preview = new StagePreviewPayload
        {
            PipelineVersionId = Id,
            CollectionId = Id,
            SourceId = Id,
            Urls = [.. Enumerable.Range(0, 5).Select(i => $"https://www.umea.se/{new string('a', 600)}/{i}")],
            BasePreviewJobId = Id,
        };
        var preflight = new PreflightPayload
        {
            CollectionId = Id,
            SourceType = "url-list",
            Settings = ContractJson.ToElement(new { urls = Enumerable.Range(0, 20).Select(i => $"https://www.umea.se/kommun-och-politik/{new string('a', 100)}/{i}") }),
        };

        Encoding.UTF8.GetByteCount(ContractJson.Serialize(question)).ShouldBeLessThanOrEqualTo(4096);
        Encoding.UTF8.GetByteCount(ContractJson.Serialize(new EditSiteProfileCommand { Host = "www.umea.se", BaseVersion = 3, Profile = Umea })).ShouldBeLessThanOrEqualTo(4096);
        Encoding.UTF8.GetByteCount(ContractJson.Serialize(preview)).ShouldBeLessThanOrEqualTo(4096);
        Encoding.UTF8.GetByteCount(ContractJson.Serialize(preflight)).ShouldBeLessThanOrEqualTo(4096);
    }

    [Fact]
    public void Dedup_keys_follow_admin_4_7()
    {
        new[]
        {
            JobDedupKeys.Sync(Id), JobDedupKeys.SyncUpload(Id), JobDedupKeys.Eval(Id), JobDedupKeys.CancelRun(Id), JobDedupKeys.SiteProfile(Id),
            JobDedupKeys.PiiPreview(Id), JobDedupKeys.Plan(Id), JobDedupKeys.EvalGenerate(Id), JobDedupKeys.Deletion(Id),
            JobDedupKeys.ReleaseHold(Id), JobDedupKeys.PiiClear(Id), JobDedupKeys.PiiReject(Id), JobDedupKeys.Reprocess(Id), JobDedupKeys.EvalReport(Id), JobDedupKeys.DeleteSource(Id),
        }.ShouldBe(
        [
            $"sync:{G}", $"sync-upload:{G}", $"eval:{G}", $"cancel:{G}", $"site-profile:{G}",
            $"pii-preview:{G}", $"plan:{G}", $"eval-generate:{G}", $"deletion:{G}",
            $"release-hold:{G}", $"pii-clear:{G}", $"pii-reject:{G}", $"reprocess:{G}", $"eval-report:{G}", $"delete-source:{G}",
        ]);
        JobDedupKeys.EvalNightly(Id).ShouldNotBe(JobDedupKeys.Eval(Id));
    }

    /// <summary>A Sitevision-shaped manual profile (the hand-checked umea.se profile itself is P1a item 8).</summary>
    private static SiteProfile Umea { get; } = new()
    {
        Cms = "sitevision",
        MainRoot = "main",
        Boilerplate = new SiteProfileBoilerplate { Selectors = [".sv-share", ".sv-shorturl"], Phrases = ["Dela Facebook Twitter LinkedIn Mail Stäng dela"] },
        LinkBlocks = [".sv-subpages"],
        Breadcrumb = "nav[aria-label=\"Brödsmulor\"] ol.sol-breadcrumbs",
        DatePattern = "Sidan uppdaterades (?<d>\\d{4}-\\d{2}-\\d{2})",
        IdentityRule = new SiteProfileIdentityRule { Pattern = "^/(?:.*/)?[^/]*?\\.?(?<id>\\d+\\.[0-9a-f]+)\\.html$", Replacement = "/${id}.html" },
        IgnoreQueryParams = ["sv.state", "contactUserId"],
    };
}
