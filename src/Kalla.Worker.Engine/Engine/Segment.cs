using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Definitions;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Chunking;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Html;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Processing.Pii;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>
/// The output cache (engine design §8): a stage output is a content-addressed blob (<c>stages/{level}/{stage}/{key}.json.gz</c>,
/// the parse output <c>parse/{level}/{key}/result.json</c>, data-model §9) written before the commit, and a
/// <c>NodeOutputs</c> row written in the segment commit. Levels never share an output: the row is found by its key and level. A hit reads the blob and extends <c>LastUsedAt</c> at most daily; a
/// row whose blob is gone is a miss.
/// </summary>
public sealed class StageOutputs(INodeOutputStore outputs, IBlobStore blobs, TimeProvider time, JobDatabase? database = null)
{
    public const string ResultFile = "result.json";

    /// <summary>The value cached under <paramref name="key"/> at <paramref name="classification"/>, with its output hash, or null.</summary>
    public async Task<(T Value, byte[] OutputHash)?> GetAsync<T>(string classification, byte[] key, CancellationToken cancellationToken)
    {
        if (await outputs.FindAsync(classification, key, cancellationToken) is not { } row)
        {
            return null;
        }

        var blob = new BlobKey(row.IsParseOutput ? $"{row.BlobPath}/{ResultFile}" : row.BlobPath);
        await using var stream = await blobs.OpenReadAsync(blob, null, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        T? value;
        if (row.IsParseOutput)
        {
            value = await JsonSerializer.DeserializeAsync<T>(stream, ProcessingJson.Options, cancellationToken);
        }
        else
        {
            await using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            value = await JsonSerializer.DeserializeAsync<T>(gzip, ProcessingJson.Options, cancellationToken);
        }

        if (value is null)
        {
            return null;
        }

        await outputs.TouchAsync(classification, key, time.GetUtcNow(), cancellationToken);
        return (value, row.OutputHash);
    }

    /// <summary>Writes the value's blob (write-once) and returns the <c>NodeOutputs</c> row for the segment commit.</summary>
    public async Task<NodeOutputRecord> PutAsync<T>(string classification, string stage, byte[] key, byte[] paramsHash, byte[] inputHash, T value,
        CancellationToken cancellationToken)
    {
        var hex = StageKeys.ToHex(key);
        var parse = stage == StageNames.Parse;
        var path = parse ? $"parse/{classification}/{hex}" : $"stages/{classification}/{stage}/{hex}.json.gz";
        using var buffer = new MemoryStream();
        if (parse)
        {
            await JsonSerializer.SerializeAsync(buffer, value, ProcessingJson.Options, cancellationToken);
        }
        else
        {
            await using var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true);
            await JsonSerializer.SerializeAsync(gzip, value, ProcessingJson.Options, cancellationToken);
        }

        // The file may be there already, waiting for the purge: one whose commit never came (UnusedOutputs), or of a content that comes back. The
        // purge asks for the row, which this segment has not written yet, so the tombstone goes first; if the purge has the file already, this
        // waits for it and stores the file again.
        if (database is not null)
        {
            await SourceLevels.ReclaimAsync(database, [path], cancellationToken);
        }

        buffer.Position = 0;
        await blobs.PutAsync(new BlobKey(parse ? $"{path}/{ResultFile}" : path), buffer, buffer.Length, cancellationToken);
        var now = time.GetUtcNow();
        return new NodeOutputRecord(key, classification, stage, StageManifest.P1Version, paramsHash, inputHash, ProcessingJson.OutputHash(value), path,
            parse, now, now);
    }
}

/// <summary>What one document's processing segment needs (engine design §7.1): the document, its pinned pipeline version and the inputs that are not parameters.</summary>
internal sealed record SegmentInput(DocumentRow Document, PipelineRun Pipeline, string CollectionClassification)
{
    /// <summary>The raw blob the fetch has just stored; null: where the document's content lives (<see cref="RawContentKeys"/>).</summary>
    public BlobKey? RawKey { get; init; }

    public string? DeclaredMediaType { get; init; }

    /// <summary>
    /// The applied site profile of the document's host (URL documents), with its version id; null applies a preset.
    /// The HTML parse applies it; its <c>lastmodReliable</c> admits the sitemap <c>lastmod</c> as a date
    /// (<see cref="ReliableLastmod"/>).
    /// </summary>
    public (Guid Id, HtmlProfileVersion Profile)? SiteProfile { get; init; }

    /// <summary>The document's HTTP <c>Last-Modified</c>, stored with its last 200 (processing design §7).</summary>
    public DateTimeOffset? HttpLastModified => Document.HttpLastModified;

    /// <summary>The document's sitemap <c>lastmod</c> when its host's profile marks it reliable.</summary>
    public DateTimeOffset? ReliableLastmod =>
        StageInputs.ReliableLastmod(Document.SitemapLastMod, SiteProfile?.Profile.Profile);

    /// <summary>A <c>parse</c> job's slice budget (engine design §9.5); null never yields.</summary>
    public ParseSliceClock? Slice { get; init; }

    /// <summary>A forced reprocess's first bypassed stage (<see cref="StageBypass"/>); null looks every stage up in the cache.</summary>
    public string? BypassFrom { get; init; }
}

/// <summary>
/// The explicit cache bypass of a forced reprocess (engine design §7.5, §8): every cached stage at or after the
/// <c>fromStage</c> takes the document's execution id as the non-parameter input <c>bypass</c> of its settings (§3.3), so
/// its key is new and its lookup misses; the stage runs and stores its output under that key, next to the old output,
/// which stays (write-once). Stages before <c>fromStage</c> keep their keys and are served from the cache. A retry or a
/// later slice of the same execution finds what the execution already stored.
/// </summary>
internal static class StageBypass
{
    /// <summary>The settings input that carries the execution id.</summary>
    public const string Input = "bypass";

    /// <summary>A reprocess never fetches: a bypass from <c>fetch</c> is refused.</summary>
    public const string FetchUnsupported = "reprocess.fetch_unsupported";

    /// <summary>True when <paramref name="stage"/> is a P1 stage name.</summary>
    public static bool IsStage(string? stage) => stage is not null && StageNames.Order.Contains(stage, StringComparer.Ordinal);

    /// <summary>True when a bypass from <paramref name="fromStage"/> covers <paramref name="stage"/>.</summary>
    public static bool Covers(string? fromStage, string stage) =>
        IsStage(fromStage) && Index(stage) >= Index(fromStage!);

    private static int Index(string stage) => StageNames.Order.TakeWhile(s => !string.Equals(s, stage, StringComparison.Ordinal)).Count();
}

/// <summary>Where a segment ended.</summary>
internal abstract record SegmentResult(IReadOnlyList<NodeOutputRecord> Outputs)
{
    /// <summary>An e-mail's attachments, for the child documents its commit writes (connectors §10 step 2); null otherwise.</summary>
    public IReadOnlyList<DocAttachment>? Attachments { get; init; }

    /// <summary>Through <c>personal-data</c>: the <c>embed</c> job continues from <paramref name="PersonalDataKey"/>.</summary>
    internal sealed record Embed(byte[] PersonalDataKey, DocumentFacts Facts, IReadOnlyList<NodeOutputRecord> Outputs) : SegmentResult(Outputs)
    {
        /// <summary>The salt of the set the <c>embed</c> job writes (<see cref="ChunkSetSalt"/>): the admin rules the parse took, and a forced run's execution.</summary>
        public string? ParseRuleKey { get; init; }

        /// <summary>The cleaned parse, for the <c>ParseObservations</c> row the segment commit writes (processing design §3.5).</summary>
        public ParsedDocument? Observed { get; init; }

        /// <summary>The row of this parse of <paramref name="document"/>, for the commit that hands it to <c>embed</c>.</summary>
        public ParseObservationRecord? Observation(DocumentRow document, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(document);
            Uri.TryCreate(document.Url, UriKind.Absolute, out var url);
            return Observed is null
                ? null
                : ParseObservations.Create(document.Id, document.Classification, url, document.DisplayName, Facts.MediaType ?? "unknown", Observed, now);
        }
    }

    /// <summary>A parser-bound document at the end of the <c>fetch</c> job: the <c>parse</c> job continues from <paramref name="DetectKey"/>.</summary>
    internal sealed record Parse(byte[] DetectKey, DocumentFacts Facts, IReadOnlyList<NodeOutputRecord> Outputs) : SegmentResult(Outputs)
    {
        /// <summary>The segment's bypass (<see cref="SegmentInput.BypassFrom"/>), carried to the <c>parse</c> job.</summary>
        public string? BypassFrom { get; init; }
    }

    /// <summary>A stage ended the document (<c>skipped</c>, <c>unsupported</c>, …; engine design §7.1).</summary>
    internal sealed record Ended(Outcome Outcome, string Reason, IReadOnlyList<NodeOutputRecord> Outputs) : SegmentResult(Outputs);

    /// <summary>The <c>parse</c> job's slice is used up at a range boundary: the job continues in its next slice (engine design §9.5).</summary>
    internal sealed record Yielded(IReadOnlyList<NodeOutputRecord> Outputs) : SegmentResult(Outputs);
}

/// <summary>
/// The processing stages of one document as the engine runs them (engine design §7.1, §7.4, §8): <c>detect</c>,
/// <c>parse</c>, <c>clean</c>, <c>chunk</c> and <c>personal-data</c> in order, each looked up by its stage key first
/// (<see cref="StageKeys"/>) and stored after a miss. In a <c>fetch</c> job a parser-bound document stops after
/// <c>detect</c> (its <c>parse</c> job continues); in a <c>parse</c> job the segment starts at <c>parse</c> from the cached
/// detect output. Keys: <c>detect</c> and <c>parse</c> take the raw content hash as input (the parse key with the route and,
/// for HTML, the site-profile version as inputs; a parser-bound parse is keyed by content, parser build and parser
/// settings, <see cref="StageKeys.ParserKey"/>, plus the document's admin-made parse-rule candidates when it has any,
/// <see cref="ParseRuleCatalog"/>), every later stage its predecessor's output hash; <c>chunk</c> also takes
/// the document's metadata inputs (URL, name, dates) and <c>personal-data</c> the collection's level, since both read them.
/// In a <c>parse</c> job the parser route stores each range under the parse output's prefix (<see cref="BlobParseRanges"/>)
/// and resumes from them, and yields at a range boundary when the job's slice is used up (§9.5). A forced reprocess salts
/// the keys of the stages it bypasses with the execution id (<see cref="StageBypass"/>), so they run again instead of being
/// served from the cache; the set the <c>embed</c> job writes is salted separately (<see cref="SegmentResult.Embed.ParseRuleKey"/>),
/// with the admin rules the parse took and, when forced, the execution id, so it is a new set that is swapped in.
/// </summary>
internal sealed class ProcessingSegment(
    StageOutputs outputs,
    IBlobStore blobs,
    DetectStage detect,
    HtmlExtractor html,
    Chunker chunker,
    PersonalDataStage personalData,
    IParsePlanner planner,
    IOptions<ParseOptions> parseOptions,
    EngineSettings settings,
    IParserConverter? converter = null,
    IParserBuild? parserBuild = null,
    ParseRuleCatalog? parseRules = null,
    JobDatabase? database = null,
    TimeProvider? time = null)
{
    /// <summary>The tombstone reason of a parse whose output is not stored yet.</summary>
    public const string UnfinishedParse = "parse.unfinished";

    private readonly StageRunner _runner = new(detect, new StageParser(html, planner, parseOptions, converter), chunker, personalData, settings);

    public async Task<SegmentResult> RunAsync(SegmentInput input, string jobClass, byte[]? detectKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var store = new OutputCacheStore(outputs, input.Document.Classification);
        try
        {
            return await RunStagesAsync(input, jobClass, detectKey, store, cancellationToken);
        }
        catch (StageFatalException fatal)
        {
            return new SegmentResult.Ended(fatal.Outcome, fatal.Reason, store.Written);
        }
        catch (ParseYieldException)
        {
            return new SegmentResult.Yielded(store.Written);
        }
    }

    /// <summary>The <c>detect</c> key of content <paramref name="contentHash"/> under <paramref name="pipeline"/>: the input key of a <c>parse</c> job.</summary>
    public static byte[] DetectKey(ResolvedPipeline pipeline, byte[] contentHash, string? bypass = null) => StageRunner.DetectKey(pipeline, contentHash, bypass);

    private async Task<SegmentResult> RunStagesAsync(SegmentInput input, string jobClass, byte[]? detectKey, OutputCacheStore store,
        CancellationToken cancellationToken)
    {
        var document = input.Document;
        var level = document.Classification;
        var pipeline = input.Pipeline.Pipeline;
        var contentHash = document.ContentHash ?? throw new InvalidOperationException("The document has no content yet.");
        var forcedExecutionId = input.BypassFrom is null
            ? (Guid?)null
            : document.CurrentExecutionId ?? throw new InvalidOperationException("A forced reprocess has an execution id.");
        var salt = forcedExecutionId?.ToString("N");
        var isParseJob = jobClass == Domain.Entities.JobClasses.Parse;
        var plan = new StagePlan(pipeline, level, input.CollectionClassification, contentHash)
        {
            // An upload key may name no level: it is read by the document's (data-model §7).
            Raw = async ct =>
            {
                var key = input.RawKey ?? await RawContentKeys.OfAsync(blobs, document, ct);
                await using var stream = await blobs.ForLevel(level).OpenReadAsync(key, null, ct)
                    ?? throw new StageTransientException("raw.missing", TimeSpan.FromMinutes(1), countsAttempt: true);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                return buffer.ToArray();
            },
            ParseContext = async (detected, ct) =>
            {
                var parser = detected.Route == ParseRoute.Parser;
                var rules = parser && parseRules is not null
                    ? await parseRules.CandidatesAsync(level, document.SourceId, document.Url, detected.MediaType, ct)
                    : [];
                return new ParseContext(input.SiteProfile, input.ReliableLastmod, parser ? await ParserBuildAsync(ct) : null, rules);
            },
            Partition = document.Raw.Partition,
            DeclaredMediaType = input.DeclaredMediaType,
            Url = document.Url is { } url ? new Uri(url) : null,
            DisplayName = document.DisplayName,
            Handbook = Domain.Entities.HandbookKnowledgeBase.SourceId == document.SourceId,
            HttpLastModified = input.HttpLastModified,
            Salt = stage => StageBypass.Covers(input.BypassFrom, stage) ? salt : null,
            DetectKey = detectKey,
            StopBeforeParserRoute = !isParseJob,
            Progress = parseKey => isParseJob
                ? new ParseProgress(new BlobParseRanges(blobs, level, parseKey, UnfinishedAsync), input.Slice, new RawAttachmentBlobs(blobs.ForLevel(level), document.Raw, ReclaimAsync))
                : null,
            PartsStored = (parsed, ct) => isParseJob ? PartsStoredAsync(document, parsed, ct) : Task.FromResult(true),
            RequestId = document.CurrentExecutionId?.ToString("N") ?? Guid.CreateVersion7().ToString("N"),
        };

        var run = await _runner.RunAsync(plan, store, EveryStage.Instance, cancellationToken);
        if (run.StoppedBefore == StageNames.Parse)
        {
            return new SegmentResult.Parse(run.DetectKey!, Facts(run.Detected!, null, null, null, input), store.Written) { BypassFrom = input.BypassFrom };
        }

        return new SegmentResult.Embed(run.PersonalDataKey!, Facts(run.Detected!, run.Parsed, run.Cleaned, run.ParseKey, input), store.Written)
        {
            ParseRuleKey = ChunkSetSalt.Of(ChunkSetSalt.Rule(AdminParseRuleSet.Key(run.ParseContext!.Rules)), forcedExecutionId),
            Attachments = run.Parsed?.Attachments,
            // The cached stages hold no build: a parse from the cache was made by the build its key names.
            Observed = (run.Cleaned ?? run.Parsed) is { } observed
                ? observed with { ParserBuild = run.Parsed?.ParserBuild ?? run.ParseContext.ParserBuild }
                : null,
        };
    }

    /// <summary>
    /// The first range of a parse is stored before its output has a row, so its prefix is tombstoned with it: the output takes the tombstone
    /// when the parse is done (<see cref="StageOutputs"/>), and what a parse left that never was goes after the purge delay.
    /// </summary>
    private Task UnfinishedAsync(string prefix, CancellationToken cancellationToken) =>
        database is null ? Task.CompletedTask
            : SourceLevels.TombstoneAsync(database, [prefix], UnfinishedParse, (time ?? TimeProvider.System).GetUtcNow(), cancellationToken);

    private Task ReclaimAsync(BlobKey key, CancellationToken cancellationToken) =>
        database is null ? Task.CompletedTask : SourceLevels.ReclaimAsync(database, [key.Value], cancellationToken);

    /// <summary>
    /// Whether the store has the attachments of an e-mail whose parse comes from the cache: those that never became documents are removed after a
    /// while (<see cref="UnusedRaw"/>), and the commit asks for each of them again. One whose attachments become no documents needs none.
    /// </summary>
    private async Task<bool> PartsStoredAsync(DocumentRow document, ParsedDocument parsed, CancellationToken cancellationToken)
    {
        if (AttachmentChildren.DepthOf(document.CanonicalIdentity) >= AttachmentChildren.MaxDepth)
        {
            return true;
        }

        foreach (var part in parsed.Attachments ?? [])
        {
            if (part.Sha256 is { } sha256)
            {
                var key = document.Raw.Content(sha256);
                await ReclaimAsync(key, cancellationToken);
                if (!await blobs.ExistsAsync(key, cancellationToken))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private async Task<string> ParserBuildAsync(CancellationToken cancellationToken) =>
        parserBuild is null || converter is null
            ? throw new StageTransientException("parser.not_configured", TimeSpan.FromMinutes(1), countsAttempt: false)
            : await parserBuild.GetAsync(cancellationToken);

    private static DocumentFacts Facts(DetectResult detected, ParsedDocument? parsed, ParsedDocument? cleaned, byte[]? parseKey, SegmentInput input) =>
        new(detected.MediaType, cleaned?.Language ?? detected.Language, cleaned?.Title, cleaned?.Description, cleaned?.Keywords ?? [], parsed?.Strategy,
            parseKey, detected.PageCount ?? (parsed is { Pages.Count: > 0 } ? parsed.Pages.Count : null), input.SiteProfile?.Id, parsed is null ? "pending" : "success");

    /// <summary>
    /// The <c>parse</c> stage key and settings hash, shared with the preview so both look up the same cache entries.
    /// Parser-bound output is keyed by (content hash, parser build, parser settings), so a parser upgrade never reuses a
    /// cached parse (simplification pass §2; parser design §7.6; engine design §3.3); the planner's thresholds belong to the
    /// parse stage's version (processing design §3.1), so that version is a parser setting. <paramref name="parseRule"/> is the
    /// document's admin-made candidates (<see cref="AdminParseRuleSet.Key"/>), the <c>parseRule</c> input (engine design §3.3):
    /// a rule change re-keys only the documents in its scope, and without candidates the key is the built-in one.
    /// <paramref name="partition"/> is the closed source the content was fetched for (<see cref="DocumentRow.Partitioned"/>). A web page's
    /// content hash leaves out what its source calls noise, so a page of another source can have the same hash and other text: a closed
    /// source's is therefore parsed for it alone. A file's hash is of all its bytes, and the later stages are keyed by the text itself: only
    /// who has it already finds what is stored of it.
    /// </summary>
    public static (byte[] Key, byte[] Settings) ParseKey(ResolvedPipeline pipeline, byte[] contentHash, ParseRoute route, Guid? siteProfileVersionId, string? parserBuildHash,
        string? parseRule = null, string? bypass = null, Guid? partition = null)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var parseVersion = StageVersion(pipeline, StageNames.Parse);
        var parseInputs = route switch
        {
            ParseRoute.Html => new Dictionary<string, string>(StringComparer.Ordinal) { ["siteProfileVersion"] = siteProfileVersionId?.ToString("D") ?? "preset" },
            ParseRoute.Parser => new Dictionary<string, string>(StringComparer.Ordinal) { ["stageVersion"] = parseVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            _ => null,
        };
        if (parseInputs is not null && route == ParseRoute.Parser && parseRule is not null)
        {
            parseInputs["parseRule"] = parseRule;
        }

        if (parseInputs is not null && ParsedFor(route, partition) is { } source)
        {
            parseInputs["partition"] = source.ToString("D");
        }

        var settings = StageKeys.SettingsHash(pipeline, StageNames.Parse, RouteName(route), StageRunner.Salted(parseInputs, bypass));
        var key = route == ParseRoute.Parser
            ? StageKeys.ParserKey(contentHash, parserBuildHash ?? throw new ArgumentNullException(nameof(parserBuildHash)), settings)
            : StageKeys.Key(contentHash, StageNames.Parse, parseVersion, settings);
        return (key, settings);
    }

    /// <summary>The closed source that content fetched for <paramref name="partition"/> is parsed for alone: a web page's; a file's parse is shared.</summary>
    public static Guid? ParsedFor(ParseRoute route, Guid? partition) => route == ParseRoute.Html ? partition : null;

    private static int StageVersion(ResolvedPipeline pipeline, string stage) => StageRunner.StageVersion(pipeline, stage);

    private static string RouteName(ParseRoute route) => route switch
    {
        ParseRoute.Html => ParseRoutes.Html,
        ParseRoute.Text => ParseRoutes.Text,
        ParseRoute.Csv => ParseRoutes.Csv,
        _ => ParseRoutes.Parser,
    };

    /// <summary>The output cache as a stage run's store, collecting the rows the segment commit writes.</summary>
    private sealed class OutputCacheStore(StageOutputs outputs, string level) : IStageStore
    {
        public List<NodeOutputRecord> Written { get; } = [];

        public Task<(T Value, byte[] OutputHash)?> GetAsync<T>(string stage, byte[] key, CancellationToken cancellationToken) =>
            outputs.GetAsync<T>(level, key, cancellationToken);

        public async Task<byte[]> PutAsync<T>(string stage, byte[] key, byte[] settingsHash, byte[] inputHash, Guid? partition, T value, CancellationToken cancellationToken)
        {
            var row = await outputs.PutAsync(level, stage, key, settingsHash, inputHash, value, cancellationToken) with { Partition = partition };
            Written.Add(row);
            return row.OutputHash;
        }
    }

    /// <summary>The engine runs every stage and shows nothing.</summary>
    private sealed class EveryStage : IStageObserver
    {
        public static readonly EveryStage Instance = new();

        public bool Wants(string stage) => true;

        public void Begin(string stage)
        {
        }

        public ValueTask DoneAsync(string stage, bool cacheHit, StageRunState run, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}

/// <summary>
/// Where a document's raw content lives (data-model §9): the fetched blob by its content hash (<see cref="DocumentRow.Raw"/>), or the upload
/// itself, at the document's level (<see cref="LevelBlobKeys"/>).
/// </summary>
public static class RawContentKeys
{
    public static async Task<BlobKey> OfAsync(IBlobStore blobs, DocumentRow document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var hash = Convert.ToHexStringLower(document.ContentHash ?? throw new InvalidOperationException("The document has no content yet."));
        return document.IdentityKind == Domain.Entities.IdentityKinds.Upload && Guid.TryParse(document.CanonicalIdentity.AsSpan("upload:".Length), out var slot)
            ? await LevelBlobKeys.UploadAtAsync(blobs, document.SourceId, slot, hash, document.Classification, cancellationToken)
            : document.Raw.Content(hash);
    }
}

/// <summary>
/// The applied site profile of a (level, host) (connectors design §5.6; P1: manual and preset versions); the host is the
/// URL's <see cref="SiteProfileHost"/> key, so every port of the host finds the same profile.
/// </summary>
public sealed class SiteProfiles(JobDatabase database)
{
    private const string AppliedSql = """
        SELECT v."Id", v."Number", v."Profile"::text
        FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
        WHERE p."Classification" = $1 AND p."Host" = $2
        """;

    public async Task<(Guid Id, HtmlProfileVersion Profile)?> AppliedAsync(string classification, string? url, CancellationToken cancellationToken)
    {
        if (SiteProfileHost.Of(url) is not { } host)
        {
            return null;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(AppliedSql, connection) { Parameters = { Db.P(classification), Db.P(host) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        using var json = JsonDocument.Parse(reader.GetString(2));
        return (reader.GetGuid(0), new HtmlProfileVersion(host, reader.GetInt32(1), ContractJson.Deserialize<SiteProfile>(json.RootElement)));
    }

    /// <summary>The origin of a version (<c>learned</c>, <c>manual</c> or <c>preset</c>), or null when it is gone.</summary>
    public async Task<string?> OriginAsync(Guid versionId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""SELECT "Origin" FROM content."SiteProfileVersions" WHERE "Id" = $1""", connection)
        {
            Parameters = { Db.P(versionId) },
        };
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }
}
