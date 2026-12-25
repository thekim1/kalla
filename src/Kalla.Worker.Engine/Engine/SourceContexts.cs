using System.Collections.Concurrent;
using System.Text.Json;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Jobs;
using Kalla.Infrastructure.Security;
using Kalla.Pipelines.Definitions;
using Kalla.Pipelines.Sources;

namespace Kalla.Worker.Engine;

/// <summary>
/// A source as the engine runs it: its collection, department and level, its pipeline, and the collection's assigned gateway
/// key (<c>Collections.GatewayKeyId</c>, null without one), which every model call of its documents runs as (engine design §7.7).
/// </summary>
public sealed record SourceContext(
    Guid SourceId,
    string Type,
    string Classification,
    JsonElement Settings,
    bool Active,
    Guid CollectionId,
    string CollectionClassification,
    Guid? DepartmentId,
    Guid EmbeddingProfileId,
    Guid PipelineId,
    Guid? PublishedVersionId,
    Guid? GatewayKeyId)
{
    /// <summary>Its website isn't open to everyone; then <see cref="Approval"/> is its approval as the row has it, else null.</summary>
    public bool Closed => Approval is not null;

    public SourceApproval? Approval { get; init; }

    /// <summary>Who can read the pages of a closed source.</summary>
    public string? Readers { get; init; }

    /// <summary>When a platform admin last approved it.</summary>
    public DateTimeOffset? ApprovedAt { get; init; }

    /// <summary>The source as who asks for its pages.</summary>
    public Asker Asker => Asker.Source(SourceId, Closed);

    /// <summary>
    /// Where the source's documents belong, as <c>Runs.SettingsHashes</c> keeps it: its level, and for a closed source that it is its own part of
    /// it (connectors design §6.2). <see cref="SettingsEffects"/> compares it in SQL.
    /// </summary>
    public string Place => Closed ? Classification + ClosedPlace : Classification;

    /// <summary>What <see cref="Place"/> adds to a closed source's level.</summary>
    public const string ClosedPlace = " closed";

    /// <summary>Whether it may fetch at <paramref name="now"/>: an open source, or a closed one with an approval in force.</summary>
    public bool MayFetch(DateTimeOffset now) => Approval is null || Approval.InForce(Settings.GetRawText(), Readers, now);

    /// <summary>The source's <c>piiMode</c>: what a personal-data flag does in a <c>public</c> collection (settings that do not bind hold).</summary>
    public PiiMode PiiMode => SourceSettings.PiiModeOf(Type, Settings);

    /// <summary>
    /// The knowledge base the source's model calls are counted under and run as (engine design §7.7, §10.6): its collection,
    /// level, department and gateway key.
    /// </summary>
    public Jobs.UsageOwner UsageOwner => new(CollectionId, CollectionClassification, DepartmentId, GatewayKeyId);
}

/// <summary>A published pipeline version, validated and resolved (engine design §4: the worker runs rules 1–3, fail closed).</summary>
public sealed record PipelineRun(Guid VersionId, ResolvedPipeline Pipeline);

/// <summary>A published version the worker refuses to run (engine design §4, §17 event 5105).</summary>
public sealed class PipelineRefusedException : Exception
{
    public PipelineRefusedException()
    {
        Reason = "pipeline.refused";
    }

    public PipelineRefusedException(string message)
        : base(message)
    {
        Reason = "pipeline.refused";
    }

    public PipelineRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Reason = "pipeline.refused";
    }

    public PipelineRefusedException(Guid pipelineVersionId, string reason)
        : base($"Pipeline version {pipelineVersionId} is refused: {reason}.")
    {
        PipelineVersionId = pipelineVersionId;
        Reason = reason;
    }

    public Guid PipelineVersionId { get; }

    public string Reason { get; }
}

/// <summary>
/// Reads sources, collections and pipeline versions (engine design §15): each execution resolves the source's published
/// version at its start and carries the version id through its continuations, which load that version by id. Versions
/// are immutable once published, so a validated version is cached per id. Each refusal logs event 5105.
/// </summary>
public sealed class SourceContexts(JobDatabase database, ILoggerFactory loggers)
{
    private const string SourceSql = """
        SELECT s."Id", s."Type", s."Classification", s."Settings"::text, s."State" = 'active' AND s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL,
               c."Id", c."Classification", c."DepartmentId", c."EmbeddingProfileId", p."Id", p."PublishedVersionId", c."GatewayKeyId",
               s."Closed", s."Readers", s."ApprovedAt", s."ApprovedHosts", s."ApprovedMethod", s."ApprovedReaders", s."ApprovedUntil",
               s."ClosedAt", s."WithheldAt"
        FROM config."Sources" s
        JOIN config."Collections" c ON c."Id" = s."CollectionId"
        JOIN config."Pipelines" p ON p."Id" = s."PipelineId"
        WHERE s."Id" = $1
        """;

    private const string VersionSql = """SELECT "Definition"::text, "State", "PipelineId" FROM config."PipelineVersions" WHERE "Id" = $1""";

    private static readonly PipelineValidator Validator = new(TemplateCatalog.BuiltIn);

    private readonly ConcurrentDictionary<Guid, PipelineRun> _versions = new();

    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);

    public async Task<SourceContext?> GetAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(SourceSql, connection) { Parameters = { Db.P(sourceId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        using var settings = JsonDocument.Parse(reader.GetString(3));
        return new SourceContext(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), settings.RootElement.Clone(), reader.GetBoolean(4),
            reader.GetGuid(5), reader.GetString(6), Db.Nullable<Guid>(reader, 7), reader.GetGuid(8), reader.GetGuid(9), Db.Nullable<Guid>(reader, 10),
            Db.Nullable<Guid>(reader, 11))
        {
            Readers = Db.String(reader, 13),
            ApprovedAt = Db.Nullable<DateTimeOffset>(reader, 14),
            Approval = reader.GetBoolean(12)
                ? new SourceApproval(reader.GetFieldValue<string[]>(15), Db.String(reader, 16), Db.String(reader, 17), Db.Nullable<DateTimeOffset>(reader, 18),
                    Db.Nullable<DateTimeOffset>(reader, 19), Db.Nullable<DateTimeOffset>(reader, 20))
                : null,
        };
    }

    /// <summary>The version by id, validated against the template catalogue; a refused version throws <see cref="PipelineRefusedException"/>.</summary>
    public async Task<PipelineRun> VersionAsync(Guid versionId, string sourceType, CancellationToken cancellationToken)
    {
        if (_versions.TryGetValue(versionId, out var cached))
        {
            return cached;
        }

        string definition;
        Guid pipelineId;
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(VersionSql, connection) { Parameters = { Db.P(versionId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                // An unknown version belongs to no pipeline.
                throw Refuse(Guid.Empty, versionId, "version_unknown");
            }

            pipelineId = reader.GetGuid(2);
            if (reader.GetString(1) == PipelineVersionStates.Draft)
            {
                throw Refuse(pipelineId, versionId, "version_unpublished");
            }

            definition = reader.GetString(0);
        }

        using var json = JsonDocument.Parse(definition);
        var result = Validator.Validate(json.RootElement, sourceType);
        if (!result.IsValid || result.Pipeline is not { } pipeline)
        {
            throw Refuse(pipelineId, versionId, (result.Errors.Count > 0 ? result.Errors[0].Code : null) ?? "definition_invalid");
        }

        var unsupported = pipeline.Template.Template.Stages.FirstOrDefault(s => !StageManifest.Supports(s.Key, s.Value));
        if (unsupported.Key is not null)
        {
            throw Refuse(pipelineId, versionId, PipelineValidationCodes.StageVersionUnsupported);
        }

        return _versions[versionId] = new PipelineRun(versionId, pipeline);
    }

    private PipelineRefusedException Refuse(Guid pipelineId, Guid versionId, string reason)
    {
        SecurityEvents.PipelineRefused(_security, pipelineId, versionId, reason);
        return new PipelineRefusedException(versionId, reason);
    }
}
