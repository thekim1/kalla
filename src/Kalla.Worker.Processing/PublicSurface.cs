using System.Diagnostics.CodeAnalysis;

// The library's public surface (#511): the types another worker project (a library above this one, the host
// Kalla.Worker, tests/Kalla.Benchmarks or tests/Kalla.ContractTests) uses, and the types their public members
// expose. CA1515 is on in the worker libraries (src/Kalla.Worker.Libraries.globalconfig), so every other type is
// internal; a type moves here only when the build outside the library needs it. Kalla.Worker.Tests sees internals.

[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserBlock",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserBuild",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserCapacity",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserClient",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserConvertOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserConvertResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserErrorBody",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserErrorResponse",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserFormats",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInfo",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInput",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInspectOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInspectPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInspectResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserInspectTimings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserJson",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserLimits",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserModel",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerEntity",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerModel",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerRequest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerText",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserNerTimings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserOcrConfidence",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserOcrMode",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserOcrOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserOutputOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPageRange",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPageSignals",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPageSpan",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPdfium",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPicture",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserEmail",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserEmailAttachment",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserPipeline",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTable",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTableCell",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTableMode",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTableOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTesseract",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserText",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserTimings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserVersion",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Parsing.ParserWarning",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.BlockKinds",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ChunkDraft",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ChunkMetadata",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.Bgem3TokenCounter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.Chunker",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.ChunkOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.DocumentMetadata",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.ITokenCounter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.Metadata",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Chunking.MetadataInput",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ChunkSetDraft",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Clean.Cleaner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.DetectResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.DetectStage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.IDocumentInspector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.InspectFacts",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.InspectPageSignals",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.LanguageDetector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Detect.RawContent",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocBlock",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocCell",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocTable",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocumentProcessor",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbeddedChunks",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbeddingCall",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbeddingCanary",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbeddingClient",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbeddingConcurrency",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Embedding.EmbedStage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.HtmlExtraction",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.HtmlExtractor",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.HtmlPreset",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.HtmlPresets",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.HtmlProfileVersion",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.IHtmlPresetCatalog",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.SitevisionPreset",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.LearnedSiteProfile",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.SiteProfileLearner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Html.SiteProfileSampleInput",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.AdminParseRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.AdminParseRuleReader",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.AdminParseRuleSet",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.GatedParserConverter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IParsePlanner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IParseRangeStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IParserBuild",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IParserConverter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IParserSlotGate",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.PagePlan",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.PageStrategy",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseParams",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParsePlanner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseProgress",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.IAttachmentBlobs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseRange",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserClientConverter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserInfoBuild",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserInspector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserNerClient",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserRoute",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserSlotGate",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserSlotPriority",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParserSlots",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseRuleHints",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseRules",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseRuleScope",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseSliceClock",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseStrategies",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.ParseYieldException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Parse.RangePlanner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ParsedDocument",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.DocAttachment",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ParseObservations",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ChunkRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ChunkSetKey",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ChunkSetRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ChunkSetSalt",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ChunkSetState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.EmbeddingProfileRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.IChunkSetStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.IEmbeddingCache",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.IEmbeddingProfileStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.INodeOutputStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.IParseObservationStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.NodeOutputRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ParseObservationRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.ParseRuleCatalog",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.PiiClearance",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.PostgresEmbeddingCache",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.PostgresEmbeddingProfileStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.PostgresNodeOutputStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.PostgresParseObservationStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Persistence.Vectors",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.EmptyGazetteer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.IFirstNameGazetteer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.INerClient",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.NerAnswer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.NerEntity",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.NerText",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PersonalDataContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PersonalDataStage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiAssessment",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiFlagPolicy",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiLifecycle",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiMatch",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiPatterns",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Pii.PiiSwapContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ProcessedDocument",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ProcessingExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ProcessingInput",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.ProcessingJson",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.StageFatalException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.StageInputs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.StageParser",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.StageTransientException",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Processing.Text.FrontMatter",
    Justification = "Public surface (#511).")]
