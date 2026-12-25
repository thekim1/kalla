using System.Text.Json;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;

namespace Kalla.Worker.Engine;

/// <summary>Which effect tags of a source's settings differ from the settings it last acted on (connectors design §12.3).</summary>
/// <param name="Identity">An <c>identity</c> member changed: a full re-sync, old identities not re-found removed <c>identity-changed</c>.</param>
/// <param name="Scope">A <c>scope</c> member changed: a traversal now; narrowing removals <c>scope-narrowed</c>.</param>
/// <param name="Fetch">
/// <c>fetchMode</c>, <c>readySelector</c> or <c>scrollToLoad</c> changed (§12.3): a sync now that fetches every page again in the
/// new mode, without validators and <c>lastmod</c> skips.
/// </param>
/// <param name="Level">
/// The source has another level (engine design §15): a sync now. Which documents it fetches in full, or processes again, is asked of
/// each document and not of the run: every one that has not reached the level, in whatever run meets it.
/// </param>
internal sealed record SettingsChange(bool Identity, bool Scope, bool Fetch = false, bool Level = false)
{
    public static SettingsChange None { get; } = new(false, false);

    /// <summary>
    /// The change needs a run now (§12.4); other <c>behaviour</c> changes and <c>cosmetic</c> ones wait for the next sync.
    /// </summary>
    public bool NeedsRun => Identity || Scope || Fetch || Level;
}

/// <summary>
/// Settings-change effects (connectors design §12.3, §12.4). Every run stores the per-tag hashes of the settings it opened
/// with (<c>Runs.SettingsHashes</c>, <see cref="SourceSettings.Hashes"/>: the tags are the schemas' <c>x-effect</c>). The
/// scheduler compares an idle source's current hashes with its newest <c>sync</c> run's and enqueues a <c>config-change</c>
/// sync when the scope, identity or fetch hash, or the level, differs (<see cref="ChangedAsync"/>); a run compares its own hashes with
/// the last <c>sync</c> run that applied its settings (finished, and for a crawl a complete traversal;
/// <see cref="SinceAppliedAsync"/>), so a lost or cancelled <c>config-change</c> run leaves the effect to the next sync.
/// </summary>
internal static partial class SettingsEffects
{
    // The settings the source last applied: the newest finished sync run before this one (a crawl's only with a complete traversal).
    private const string SinceAppliedSql = """
        SELECT (SELECT "SettingsHashes"::text FROM content."Runs" WHERE "Id" = $2),
               (SELECT r."SettingsHashes"::text FROM content."Runs" r
                 WHERE r."SourceId" = $1 AND r."Kind" = 'sync' AND r."Id" <> $2 AND r."SettingsHashes" IS NOT NULL
                   AND r."State" IN ('succeeded', 'degraded', 'awaiting-deletion-confirmation')
                   AND coalesce((r."Report" -> 'completeness' ->> 'complete')::boolean, true)
                   AND r."StartedAt" < (SELECT "StartedAt" FROM content."Runs" WHERE "Id" = $2)
                 ORDER BY r."StartedAt" DESC
                 LIMIT 1)
        """;

    // Idle sources with a published pipeline, their settings and the hashes of their newest sync run. A config-change sync
    // that failed before opening a run since then (a refused version) is not enqueued again every pass: the next sync applies it.
    // The level is the one the run opened with, and for a closed source that it was closed then (SourceContext.Place): a source that was marked since fetches
    // its pages again into its own part of the store, once a platform admin has approved it. A run that kept none, an upload batch's or one from before it was kept, says nothing of the
    // other documents: what the source has tells whether it changed. One run per change either way: a document that cannot be brought to
    // the level is met by the source's next syncs (an upload source's nightly one is LevelCatchUp's), not by one a minute.
    private const string ChangedSql = $"""
        SELECT s."Id", s."Type", s."Classification", c."DepartmentId", s."Settings"::text, r."SettingsHashes"::text,
               CASE WHEN r."SettingsHashes" ? 'level' THEN r."SettingsHashes" ->> 'level' <> s."Classification" || CASE WHEN s."Closed" THEN '{SourceContext.ClosedPlace}' ELSE '' END
                    WHEN s."Type" = 'upload' THEN EXISTS (SELECT 1 FROM {LevelCatchUp.Left} l {LevelCatchUp.Unreadable} WHERE {LevelCatchUp.Movable})
                    ELSE EXISTS (SELECT 1 FROM (VALUES ('public'), ('internal'), ('sensitive')) l(level)
                                  WHERE l.level <> s."Classification"
                                    AND EXISTS (SELECT 1 FROM content."Documents" d
                                                 WHERE d."SourceId" = s."Id" AND d."Classification" = l.level AND d."DeletedAt" IS NULL))
                         OR (s."Closed" AND EXISTS (SELECT 1 FROM content."Documents" d WHERE d."SourceId" = s."Id" AND NOT d."Partitioned" AND d."DeletedAt" IS NULL)) END
        FROM config."Sources" s
        JOIN config."Collections" c ON c."Id" = s."CollectionId"
        JOIN config."Pipelines" p ON p."Id" = s."PipelineId"
        CROSS JOIN LATERAL (
            SELECT x."SettingsHashes", x."StartedAt" FROM content."Runs" x
            WHERE x."SourceId" = s."Id" AND x."Kind" = 'sync' AND x."SettingsHashes" IS NOT NULL
            ORDER BY x."StartedAt" DESC
            LIMIT 1) r
        {LevelCatchUp.LastSync}
        WHERE s."State" = 'active' AND s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL AND p."PublishedVersionId" IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM content."Runs" o WHERE o."SourceId" = s."Id" AND o."State" = 'running')
          AND NOT EXISTS (SELECT 1 FROM content."Jobs" j
                          WHERE j."Class" = 'sync' AND j."RunId" IS NULL AND j."State" IN ('failed', 'dead') AND j."CompletedAt" > r."StartedAt"
                            AND j."Payload" ->> 'sourceId' = s."Id"::text AND j."Payload" ->> 'trigger' = 'config-change')
        ORDER BY s."Id"
        """;

    // Runs that go on at a level their source no longer has. An upload's listing is left to end: it only writes the batch's slots,
    // which no later sync would find, and its fetches end the run.
    private const string StaleRunsSql = """
        SELECT r."Id" FROM content."Runs" r JOIN config."Sources" s ON s."Id" = r."SourceId"
         WHERE r."State" = 'running' AND r."Classification" <> s."Classification" AND NOT (s."Type" = 'upload' AND r."Phase" = 'list')
        """;

    /// <summary>The settings' per-tag hashes and the level (<see cref="SourceContext.Place"/>) as <c>Runs.SettingsHashes</c> stores them, or null when the settings do not bind to the type's record.</summary>
    public static string? HashesJson(string sourceType, JsonElement settings, string? level = null) =>
        Hashes(sourceType, settings) is { } hashes ? ContractJson.Serialize(hashes with { Level = level }) : null;

    /// <summary>
    /// Ends the runs that go on at a level their source no longer has (engine design §15), so that <see cref="ChangedAsync"/> can start
    /// the sync at the new one. Their queued jobs end when they start; a running one ends at its commit, which is refused, and not
    /// before: until then the queue shows that something may still be stored at the level (<c>config.rag_source_fetched_below</c>).
    /// Returns how many ended.
    /// </summary>
    public static async Task<int> EndStaleRunsAsync(NpgsqlTransaction transaction, RunStore runs, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(runs);
        var stale = new List<Guid>();
        await using (var command = new NpgsqlCommand(StaleRunsSql, transaction.Connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                stale.Add(reader.GetGuid(0));
            }
        }

        foreach (var run in stale)
        {
            await runs.ReclassifiedAsync(run, cancellationToken);
            LogStaleRun(logger, run);
        }

        return stale.Count;
    }

    /// <summary>The tags that differ; nothing when either side is unknown (a run before hashes were stored, settings that do not bind).</summary>
    public static SettingsChange Compare(SettingsHashes? applied, SettingsHashes? current) =>
        applied is null || current is null
            ? SettingsChange.None
            : new SettingsChange(!string.Equals(applied.Identity, current.Identity, StringComparison.Ordinal),
                !string.Equals(applied.Scope, current.Scope, StringComparison.Ordinal),
                !string.Equals(applied.Fetch, current.Fetch, StringComparison.Ordinal));

    /// <summary>What changed between the settings the source last applied and the ones <paramref name="runId"/> opened with.</summary>
    public static async Task<SettingsChange> SinceAppliedAsync(JobDatabase database, Guid sourceId, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(SinceAppliedSql, connection) { Parameters = { Db.P(sourceId), Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Compare(Parse(Db.String(reader, 1)), Parse(Db.String(reader, 0))) : SettingsChange.None;
    }

    /// <summary>
    /// The scheduler's part (§12.4): one <c>config-change</c> <c>sync</c> (dedup <c>sync:{sourceId}</c>) for each idle source
    /// whose scope, identity or fetch hash, or level, differs from its newest <c>sync</c> run's, except <paramref name="skip"/> (a scheduled
    /// sync is enqueued already). Other behaviour changes and cosmetic ones enqueue nothing. Returns the requests, for the caller's enqueue.
    /// </summary>
    public static async Task<IReadOnlyList<JobRequest>> ChangedAsync(NpgsqlTransaction transaction, IReadOnlySet<Guid> skip, ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(skip);
        var jobs = new List<JobRequest>();
        await using var command = new NpgsqlCommand(ChangedSql, transaction.Connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var sourceId = reader.GetGuid(0);
            if (skip.Contains(sourceId))
            {
                continue;
            }

            using var settings = JsonDocument.Parse(reader.GetString(4));
            var change = Compare(Parse(Db.String(reader, 5)), Hashes(reader.GetString(1), settings.RootElement)) with { Level = reader.GetBoolean(6) };
            if (!change.NeedsRun)
            {
                continue;
            }

            var payload = new SyncPayload { SourceId = sourceId, Kind = SyncKind.Sync, Trigger = RunTrigger.ConfigChange };
            jobs.Add(new JobRequest(JobClasses.Sync, Db.Nullable<Guid>(reader, 3), reader.GetString(2), ContractJson.Serialize(payload))
            {
                DedupKey = JobDedupKeys.Sync(sourceId),
            });
            LogChanged(logger, sourceId, change.Scope, change.Identity, change.Fetch, change.Level);
        }

        return jobs;
    }

    private static SettingsHashes? Hashes(string sourceType, JsonElement settings)
    {
        try
        {
            return SourceSettings.Hashes(sourceType, settings);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static SettingsHashes? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return ContractJson.Deserialize<SettingsHashes>(document.RootElement);
    }

    [LoggerMessage(LogLevel.Information, "Source {SourceId}: settings changed (scope {Scope}, identity {Identity}, fetch {Fetch}, level {Level}); config-change sync enqueued")]
    private static partial void LogChanged(ILogger logger, Guid sourceId, bool scope, bool identity, bool fetch, bool level);

    [LoggerMessage(LogLevel.Information, "Run {RunId} ended: its source has another level now")]
    private static partial void LogStaleRun(ILogger logger, Guid runId);
}
