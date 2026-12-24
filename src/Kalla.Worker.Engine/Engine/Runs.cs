using System.Text.Json;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>A <c>content."Runs"</c> row as the engine reads it.</summary>
public sealed record RunRow(Guid Id, Guid SourceId, string Classification, string Kind, string Trigger, string? Phase, string State, Guid? PipelineVersionId);

/// <summary>
/// How a crawl run, or a forced URL-list run, fetches (connectors design §4, §5.4), fixed when its listing starts and kept in
/// <c>Runs.Report</c> under <c>mode</c>, so every job of the run, and the next runs' <c>revalidateEvery</c> count, read the same answer.
/// </summary>
/// <param name="Incremental">An incremental run (kept only on hosts whose profile marks <c>lastmod</c> reliable).</param>
/// <param name="Revalidate">No validators and no <c>lastmod</c> skips in this run.</param>
public sealed record CrawlRunMode(bool Incremental, bool Revalidate);

/// <summary>An earlier crawl run's completeness, newest first, for the incomplete-traversal count.</summary>
public sealed record CrawlRunHistory(bool Complete, bool Incremental);

/// <summary>
/// <c>content."Runs"</c> (engine design §10): a run is opened by the first <c>sync</c> job of a source with the job's own id,
/// so a retried first job finds its run instead of opening a second one, with the per-tag hashes of the settings it opened
/// with (<c>SettingsHashes</c>, <see cref="SettingsEffects"/>). Counters are never incremented by jobs: the
/// <see cref="RunFinalizer"/> derives them from the run items.
/// </summary>
public sealed class RunStore(JobDatabase database)
{
    private const string OpenSql = """
        INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "PipelineVersionId", "ScheduledFor", "SettingsHashes", "ContinuesRunId",
                                   "Phase", "State", "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd")
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8::jsonb, $9, 'list', 'running', 0, 0, 0, 0, 0, 0, 0)
        ON CONFLICT ("Id") DO NOTHING
        """;

    private const string GetSql = """
        SELECT "Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "PipelineVersionId" FROM content."Runs" WHERE "Id" = $1
        """;

    private const string PhaseSql = """UPDATE content."Runs" SET "Phase" = $2 WHERE "Id" = $1 AND "State" = 'running'""";

    /// <summary>
    /// Each document's or identity's latest outcome in run <c>$1</c> (superseded items left out): the basis of the run's
    /// counters, for the finalizer and for a cancelled run alike, and of the report's <c>failures</c> and <c>summary</c>
    /// (<see cref="RunItemReport"/>).
    /// </summary>
    internal const string LatestOutcomesCte = """
        latest AS (
            SELECT DISTINCT ON (coalesce("DocumentId"::text, "Identity")) "Id", "DocumentId", "Identity", "Outcome", "Reason"
            FROM content."RunItems"
            WHERE "RunId" = $1 AND "Outcome" <> 'superseded'
            ORDER BY coalesce("DocumentId"::text, "Identity"), "CreatedAt" DESC, "Id" DESC)
        """;

    // A cancelled run keeps what it did up to the cancel: the counters are taken from its items, as the finalizer does. One that ended
    // because its source has another level ($2) forgets its level, so the scheduler starts a sync also when the level is back again.
    private const string CancelSql = $"""
        WITH {LatestOutcomesCte}, counted AS (
            SELECT count(*) FILTER (WHERE "Outcome" = 'added') AS added,
                   count(*) FILTER (WHERE "Outcome" IN ('updated', 'degraded')) AS updated,
                   count(*) FILTER (WHERE "Outcome" IN ('unchanged', 'skipped')) AS unchanged,
                   count(*) FILTER (WHERE "Outcome" = 'deleted') AS deleted,
                   count(*) FILTER (WHERE "Outcome" IN ('unsupported', 'too-large', 'encrypted', 'malware', 'blocked', 'failed')) AS failed
            FROM latest)
        UPDATE content."Runs" r
           SET "Added" = c.added, "Updated" = c.updated, "Unchanged" = c.unchanged, "Deleted" = c.deleted, "Failed" = c.failed,
               "CostUsd" = (SELECT coalesce(sum("CostUsd"), 0) FROM content."RunItems" WHERE "RunId" = $1),
               "State" = 'cancelled', "Phase" = 'done', "FinishedAt" = now(),
               "SettingsHashes" = CASE WHEN $2 AND r."SettingsHashes" IS NOT NULL THEN r."SettingsHashes" || jsonb_build_object('level', '') ELSE r."SettingsHashes" END
          FROM counted c
         WHERE r."Id" = $1 AND r."State" = 'running'
        """;

    private const string ModeSql = """SELECT ("Report" -> 'mode')::text FROM content."Runs" WHERE "Id" = $1""";

    private const string SetModeSql = """
        UPDATE content."Runs" SET "Report" = coalesce("Report", '{}'::jsonb) || jsonb_build_object('mode', $2::jsonb)
         WHERE "Id" = $1 AND ("Report" -> 'mode') IS NULL
        """;

    // Earlier full traversals of the source (incremental runs are no traversals), for revalidateEvery.
    private const string TraversalsSql = """
        SELECT count(*) FROM content."Runs"
        WHERE "SourceId" = $1 AND "Kind" = 'sync' AND "Id" <> $2 AND ("Report" -> 'mode' ->> 'incremental') = 'false'
          AND "StartedAt" < (SELECT "StartedAt" FROM content."Runs" WHERE "Id" = $2)
        """;

    // Incremental from CrawlRuns (#102).
    private const string HistorySql = """
        SELECT (r."Report" -> 'completeness' ->> 'complete')::boolean, coalesce(c."Incremental", false)
        FROM content."Runs" r
        LEFT JOIN content."CrawlRuns" c ON c."RunId" = r."Id"
        WHERE r."SourceId" = $1 AND r."Kind" = 'sync' AND r."Id" <> $2 AND (r."Report" -> 'completeness') IS NOT NULL
          AND r."StartedAt" < (SELECT "StartedAt" FROM content."Runs" WHERE "Id" = $2)
        ORDER BY r."StartedAt" DESC
        LIMIT 100
        """;

    private const string ReportSql = """UPDATE content."Runs" SET "Report" = coalesce("Report", '{}'::jsonb) || $2::jsonb WHERE "Id" = $1""";

    /// <summary>
    /// Opens the run. It keeps the level it applies to the whole source, for <see cref="SettingsEffects"/>; an upload batch's applies it to
    /// the batch's files only, so it keeps none.
    /// </summary>
    public async Task<RunRow> OpenAsync(Guid runId, SourceContext source, SyncPayload payload, Guid? pipelineVersionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(payload);
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(OpenSql, connection)
        {
            Parameters =
            {
                Db.P(runId), Db.P(source.SourceId), Db.P(source.Classification), Db.P(Text(payload.Kind)), Db.P(Text(payload.Trigger)),
                Db.P(pipelineVersionId), Db.P(Db.Utc(payload.ScheduledFor)), Db.P(SettingsEffects.HashesJson(source.Type, source.Settings, payload.BatchId is null ? source.Classification : null)),
                Db.P(payload.ContinuesRunId),
            },
        })
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return await GetAsync(runId, cancellationToken) ?? throw new InvalidOperationException("The run was not opened.");
    }

    public async Task<RunRow?> GetAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(GetSql, connection) { Parameters = { Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new RunRow(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), Db.String(reader, 5),
            reader.GetString(6), Db.Nullable<Guid>(reader, 7));
    }

    /// <summary>Moves a running run to <paramref name="phase"/>; inside the caller's transaction when given.</summary>
    public async Task SetPhaseAsync(Guid runId, string phase, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        if (transaction is not null)
        {
            await using var inTransaction = new NpgsqlCommand(PhaseSql, transaction.Connection, transaction) { Parameters = { Db.P(runId), Db.P(phase) } };
            await inTransaction.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(PhaseSql, connection) { Parameters = { Db.P(runId), Db.P(phase) } };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary><c>cancel-run</c>, a paused or deleted source: the run ends <c>cancelled</c> (engine design §10.1, §15).</summary>
    public Task<bool> CancelAsync(Guid runId, CancellationToken cancellationToken) => CancelAsync(runId, reclassified: false, cancellationToken);

    /// <summary>
    /// A run whose source has another level now ends <c>cancelled</c> (<see cref="SourceLevels.Reclassified"/>, engine design §15): its
    /// jobs write nothing more, and the scheduler starts the sync at the new level (<see cref="SettingsEffects"/>).
    /// </summary>
    public Task<bool> ReclassifiedAsync(Guid runId, CancellationToken cancellationToken) => CancelAsync(runId, reclassified: true, cancellationToken);

    private async Task<bool> CancelAsync(Guid runId, bool reclassified, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(CancelSql, connection) { Parameters = { Db.P(runId), Db.P(reclassified) } };
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>The run's mode, or null before a crawl's listing fixed one and for a URL-list run that is not forced.</summary>
    public async Task<CrawlRunMode?> CrawlModeAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ModeSql, connection) { Parameters = { Db.P(runId) } };
        return await command.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<CrawlRunMode>(json, JsonSerializerOptions.Web) : null;
    }

    /// <summary>Fixes the crawl run's mode once; a resumed listing keeps the first one, which it returns.</summary>
    public async Task<CrawlRunMode> SetCrawlModeAsync(Guid runId, CrawlRunMode mode, CancellationToken cancellationToken)
    {
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(SetModeSql, connection)
        {
            Parameters = { Db.P(runId), Db.P(JsonSerializer.Serialize(mode, JsonSerializerOptions.Web)) },
        })
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return await CrawlModeAsync(runId, cancellationToken) ?? mode;
    }

    /// <summary>The source's full traversals started before <paramref name="runId"/> (<c>revalidateEvery</c>, connectors design §5.4).</summary>
    public async Task<int> TraversalsBeforeAsync(Guid sourceId, Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(TraversalsSql, connection) { Parameters = { Db.P(sourceId), Db.P(runId) } };
        return (int)(long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The source's earlier crawl runs with a completeness section, newest first.</summary>
    public async Task<IReadOnlyList<CrawlRunHistory>> CrawlHistoryAsync(Guid sourceId, Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(HistorySql, connection) { Parameters = { Db.P(sourceId), Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var history = new List<CrawlRunHistory>();
        while (await reader.ReadAsync(cancellationToken))
        {
            history.Add(new CrawlRunHistory(!reader.IsDBNull(0) && reader.GetBoolean(0), reader.GetBoolean(1)));
        }

        return history;
    }

    /// <summary>Merges <paramref name="sections"/> (a JSON object) into <c>Runs.Report</c>, in the caller's transaction.</summary>
    public static async Task AddReportAsync(Guid runId, string sections, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await using var command = new NpgsqlCommand(ReportSql, transaction.Connection, transaction) { Parameters = { Db.P(runId), Db.P(sections) } };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// A <c>sync</c> job hands its run on (engine design §7.4, §9.2): in one transaction the phase (when given) is set, the
    /// job completes and <paramref name="continuation"/> is enqueued. Completing first frees the run's continuation dedup
    /// key, which a continuation that yields again holds itself. When the lease was lost nothing is written.
    /// </summary>
    public async Task<JobResult> ContinueAsync(IJobQueue queue, LeasedJob job, JobRequest continuation, Guid runId, string? phase,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(job);
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        if (phase is not null)
        {
            await SetPhaseAsync(runId, phase, commit.Transaction, cancellationToken);
        }

        if (!await commit.CompleteJobAsync(queue, job, null, cancellationToken))
        {
            return new JobResult.Success();
        }

        await commit.EnqueueAsync(queue, [continuation], cancellationToken);
        await commit.CommitAsync(cancellationToken);
        return new JobResult.Committed();
    }

    /// <summary><c>Runs.Kind</c> and <c>Runs.Trigger</c> as the CHECK constraints list them (kebab case).</summary>
    public static string Text<TEnum>(TEnum value) where TEnum : struct, Enum => ContractJson.Serialize(value).Trim('"');
}

/// <summary>
/// The run finalizer (engine design §10.3–§10.4): every <c>Worker:FinalizerSeconds</c> (30 s) the instance holding the
/// advisory lock looks at <c>running</c> runs that no queued or running job serves. A <c>sync</c> run whose fetches are done
/// first gets its <c>reconcile</c> job (deletions and the guard), and so does a crawl's <c>continue</c> run; a URL-list or crawl run (<c>sync</c>,
/// <c>continue</c> or <c>retry-failed</c>) with claims still open gets its fetch phase first (the frontier releaser releases them; one
/// lost between its release and its enqueue is enqueued again), so no claim is lost work. <c>retry-failed</c> and <c>reprocess</c> runs have
/// no reconcile. Then the counters are derived from the run items (the latest item per document or identity;
/// <c>superseded</c> items are not counted), jobs that died without an item count as failed, and the state is set:
/// <c>failed</c> when the sync job failed, every processed item failed or the crawl reached no seed; <c>awaiting-deletion-confirmation</c>
/// while the guard holds proposals; <c>degraded</c> above <c>Settings.DegradedFailureRatio</c>, on any <c>malware</c>, or
/// when the crawl hit its page limit or a host was paused (the report's <c>verdict</c>); else <c>succeeded</c>. While the
/// malware scan is off (<c>ClamAv:Mode = off</c>) every run it finishes gets <c>malwareScan: "off"</c> in its report
/// (connectors design §5.5). A finished
/// <c>reprocess</c> run of a publish or rollback enqueues its <c>eval</c> <c>publish-report</c> in the same transaction, and
/// a run that made more than 10 % of an embedding profile's live chunks live its <c>check-hnsw-index</c>
/// (<see cref="HnswCheckTriggers.AfterRunAsync"/>, knowledge design §6.4). After the commit, each finished run's collection gets
/// its keyword statistics checked (<see cref="KeywordStatisticsService"/>, knowledge design §6.2).
/// </summary>
internal sealed partial class RunFinalizer(
    JobDatabase database,
    IJobQueue queue,
    EngineSettings settings,
    IOptions<WorkerOptions> options,
    IOptions<ClamAvOptions> clamAv,
    TimeProvider time,
    ILogger<RunFinalizer> logger,
    KeywordStatisticsService? keywords = null) : BackgroundService
{
    private const long LockKey = 0x5241_4731_0001;

    private const string IdleRunsSql = """
        SELECT r."Id", r."SourceId", r."Classification", r."Kind", r."Trigger", r."Phase", s."Type", c."DepartmentId",
               EXISTS (SELECT 1 FROM content."CrawlClaims" f
                        WHERE f."Classification" = r."Classification" AND f."SourceId" = r."SourceId" AND f."RunId" = r."Id" AND f."State" <> 'idle'),
               r."Report" -> 'verdict' ->> 'runFailure', r."Report" -> 'verdict' ->> 'runDegradation',
               c."Id", c."Classification", r."PipelineVersionId"
        FROM content."Runs" r
        JOIN config."Sources" s ON s."Id" = r."SourceId"
        JOIN config."Collections" c ON c."Id" = s."CollectionId"
        WHERE r."State" = 'running'
          AND NOT EXISTS (SELECT 1 FROM content."Jobs" j WHERE (j."RunId" = r."Id" OR j."Id" = r."Id") AND j."State" IN ('queued', 'running'))
        ORDER BY r."StartedAt"
        LIMIT 100
        """;

    private const string CountersSql = $"""
        WITH {RunStore.LatestOutcomesCte}
        SELECT count(*) FILTER (WHERE "Outcome" = 'added'),
               count(*) FILTER (WHERE "Outcome" IN ('updated', 'degraded')),
               count(*) FILTER (WHERE "Outcome" IN ('unchanged', 'skipped')),
               count(*) FILTER (WHERE "Outcome" = 'deleted'),
               count(*) FILTER (WHERE "Outcome" IN ('unsupported', 'too-large', 'encrypted', 'malware', 'blocked', 'failed')),
               count(*) FILTER (WHERE "Outcome" = 'malware'),
               (SELECT coalesce(sum("CostUsd"), 0) FROM content."RunItems" WHERE "RunId" = $1),
               (SELECT count(*) FROM content."Jobs" WHERE "RunId" = $1 AND "Class" IN ('fetch', 'parse', 'embed') AND "State" IN ('failed', 'dead')),
               EXISTS (SELECT 1 FROM content."Jobs" WHERE ("RunId" = $1 OR "Id" = $1) AND "Class" = 'sync' AND "State" IN ('failed', 'dead')),
               (SELECT count(*) FROM content."DeletionProposals" WHERE "RunId" = $1 AND "Decision" = 'pending')
        FROM latest
        """;

    // $10: the malware scan is off (ClamAv:Mode = off), which the report says (connectors design §5.5, §11).
    private const string FinishSql = """
        UPDATE content."Runs"
           SET "Added" = $2, "Updated" = $3, "Unchanged" = $4, "Deleted" = $5, "Failed" = $6, "ProposedDeletions" = $7, "CostUsd" = $8,
               "State" = $9, "Phase" = 'done', "FinishedAt" = now(),
               "Report" = CASE WHEN $10 THEN coalesce("Report", '{}'::jsonb) || '{"malwareScan": "off"}'::jsonb ELSE "Report" END
         WHERE "Id" = $1 AND "State" = 'running'
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.FinalizerSeconds), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await FinalizeAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex);
            }
        }
    }

    /// <summary>One pass; returns the runs finished.</summary>
    public async Task<int> FinalizeAsync(CancellationToken cancellationToken)
    {
        var values = await settings.GetAsync(cancellationToken);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock($1)", connection, transaction) { Parameters = { Db.P(LockKey) } })
        {
            if (await lockCommand.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return 0;
            }
        }

        var idle = new List<IdleRun>();
        await using (var command = new NpgsqlCommand(IdleRunsSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                idle.Add(new IdleRun(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    Db.String(reader, 5), reader.GetString(6), Db.Nullable<Guid>(reader, 7), reader.GetBoolean(8), Db.String(reader, 9), Db.String(reader, 10),
                    reader.GetGuid(11), reader.GetString(12), Db.Nullable<Guid>(reader, 13)));
            }
        }

        var finished = 0;
        var collections = new HashSet<Guid>();
        foreach (var run in idle)
        {
            // Rows still open with no job are released again by a fetch-phase continuation (URL lists and crawls).
            var topUp = run.OpenFrontier && run.SourceType is SourceTypes.UrlList or SourceTypes.Crawl;
            if (run.Phase is RunPhases.List or RunPhases.Fetch && (run.Kind is RunKinds.Sync or RunKinds.Continue || (run.Kind == RunKinds.RetryFailed && topUp)))
            {
                var phase = topUp ? SyncPhase.Fetch : SyncPhase.Reconcile;
                if (phase == SyncPhase.Reconcile)
                {
                    await using var setPhase = new NpgsqlCommand("""UPDATE content."Runs" SET "Phase" = 'reconcile' WHERE "Id" = $1""", connection, transaction)
                    {
                        Parameters = { Db.P(run.Id) },
                    };
                    await setPhase.ExecuteNonQueryAsync(cancellationToken);
                }

                await queue.EnqueueAsync([SyncJobs.Continuation(run.SourceId, run.Id, run.DepartmentId, run.Classification, run.Kind, run.Trigger, phase)],
                    transaction, cancellationToken);
                continue;
            }

            await using var counters = new NpgsqlCommand(CountersSql, connection, transaction) { Parameters = { Db.P(run.Id) } };
            Counters c;
            await using (var reader = await counters.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                c = new Counters(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4) + reader.GetInt64(7),
                    reader.GetInt64(5), reader.GetDecimal(6), reader.GetBoolean(8) || run.Phase == RunPhases.Reconcile, reader.GetInt64(9));
            }

            var state = StateOf(c, values.DegradedFailureRatio);
            if (run.CrawlFailure is not null)
            {
                state = RunStates.Failed;
            }
            else if (run.CrawlDegradation is not null && state == RunStates.Succeeded)
            {
                state = RunStates.Degraded;
            }

            await using var finish = new NpgsqlCommand(FinishSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Id), Db.P((int)c.Added), Db.P((int)c.Updated), Db.P((int)c.Unchanged), Db.P((int)c.Deleted), Db.P((int)c.Failed),
                    Db.P((int)c.Proposed), Db.P(c.Cost), Db.P(state), Db.P(clamAv.Value.ScanOff),
                },
            };
            if (await finish.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                continue;
            }

            finished++;
            collections.Add(run.CollectionId);
            LogFinished(logger, run.Id, state, c.Added, c.Updated, c.Unchanged, c.Deleted, c.Failed);
            var checks = await HnswCheckTriggers.AfterRunAsync(connection, transaction, run.Id, run.SourceId, run.DepartmentId, run.CollectionClassification,
                cancellationToken);
            if (checks.Count > 0)
            {
                await queue.EnqueueAsync(checks, transaction, cancellationToken);
                LogHnswChecks(logger, run.Id, checks.Count);
            }

            if (run is { SourceType: SourceTypes.Crawl, Kind: RunKinds.Sync or RunKinds.Continue })
            {
                // Connectors design §5.6 Re-learning: the report's site-profile section, and a re-learning where it shows a drop. Under a
                // savepoint: this transaction finishes every idle run, and a failure here must cost only this run's section.
                IReadOnlyList<JobRequest> relearn = [];
                await transaction.SaveAsync(RelearnSavepoint, cancellationToken);
                try
                {
                    relearn = await SiteProfileRelearnTriggers.AfterRunAsync(connection, transaction, run.Id, run.SourceId, run.Classification, run.DepartmentId,
                        time.GetUtcNow(), cancellationToken);
                    await transaction.ReleaseAsync(RelearnSavepoint, cancellationToken);
                }
                catch (Exception ex) when (ex is NpgsqlException or System.Text.Json.JsonException or InvalidOperationException)
                {
                    await transaction.RollbackAsync(RelearnSavepoint, cancellationToken);
                    LogRelearnFailed(logger, run.Id, ex.GetType().Name);
                }

                if (relearn.Count > 0)
                {
                    await queue.EnqueueAsync(relearn, transaction, cancellationToken);
                    LogRelearn(logger, run.Id, relearn.Count);
                }
            }

            if (run is { Kind: RunKinds.Reprocess, Trigger: RunTriggers.Publish or RunTriggers.Rollback, PipelineVersionId: { } versionId })
            {
                // The publish report (engine design §10.4, §12.1 step 6), in the transaction that finishes the run.
                await queue.EnqueueAsync([SyncJobs.PublishReport(run.CollectionId, run.CollectionClassification, run.DepartmentId, run.Id, versionId)],
                    transaction, cancellationToken);
                LogPublishReport(logger, run.Id, run.CollectionId);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var collection in collections)
        {
            keywords?.Post(collection); // §6.2: the stop list's statistics after a run of the collection's sources
        }

        return finished;
    }

    /// <summary>Engine design §10.3.</summary>
    internal static string StateOf(Counters c, decimal degradedRatio)
    {
        var processed = c.Added + c.Updated + c.Unchanged + c.Deleted + c.Failed;
        if (c.SyncFailed || (processed > 0 && c.Failed == processed))
        {
            return RunStates.Failed;
        }

        if (c.Proposed > 0)
        {
            return RunStates.AwaitingDeletionConfirmation;
        }

        var changed = processed - c.Unchanged;
        return c.Malware > 0 || (changed > 0 && (decimal)c.Failed / changed > degradedRatio) ? RunStates.Degraded : RunStates.Succeeded;
    }

    private const string RelearnSavepoint = "site_profile_relearn";

    [LoggerMessage(LogLevel.Warning, "Run {RunId}: the site-profile quality check failed ({ExceptionType}); the run finishes without it")]
    private static partial void LogRelearnFailed(ILogger logger, Guid runId, string exceptionType);

    [LoggerMessage(LogLevel.Information, "Run {RunId} showed a site-profile quality drop: {Count} host(s) to re-learn")]
    private static partial void LogRelearn(ILogger logger, Guid runId, int count);

    internal sealed record Counters(long Added, long Updated, long Unchanged, long Deleted, long Failed, long Malware, decimal Cost, bool SyncFailed, long Proposed);

    private sealed record IdleRun(Guid Id, Guid SourceId, string Classification, string Kind, string Trigger, string? Phase, string SourceType, Guid? DepartmentId,
        bool OpenFrontier, string? CrawlFailure, string? CrawlDegradation, Guid CollectionId, string CollectionClassification, Guid? PipelineVersionId);

    [LoggerMessage(LogLevel.Information, "Run {RunId} finished {State}: {Added} added, {Updated} updated, {Unchanged} unchanged, {Deleted} deleted, {Failed} failed")]
    private static partial void LogFinished(ILogger logger, Guid runId, string state, long added, long updated, long unchanged, long deleted, long failed);

    [LoggerMessage(LogLevel.Information, "Run {RunId}: HNSW index check enqueued for {Profiles} embedding profiles")]
    private static partial void LogHnswChecks(ILogger logger, Guid runId, int profiles);

    [LoggerMessage(LogLevel.Information, "Run {RunId}: publish-report enqueued for collection {CollectionId}")]
    private static partial void LogPublishReport(ILogger logger, Guid runId, Guid collectionId);

    [LoggerMessage(LogLevel.Warning, "The run finalizer pass failed; it runs again at the next tick")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
