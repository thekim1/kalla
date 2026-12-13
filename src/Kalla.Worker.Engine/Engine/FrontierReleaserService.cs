using System.Text.Json;
using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Engine;

/// <summary>
/// The frontier releaser's tick leader (connectors design §6.3): every second one instance, by
/// <c>pg_try_advisory_xact_lock</c> held for the tick (engine design §9.6), runs <see cref="FrontierReleaser.TickAsync"/>.
/// Nothing the next tick needs is kept here.
/// </summary>
internal sealed partial class FrontierReleaserService(JobDatabase database, FrontierReleaser releaser, TimeProvider time, ILogger<FrontierReleaserService> logger)
    : BackgroundService
{
    /// <summary>The releaser's tick (§6.3).</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private const long LockKey = 0x5241_4731_0007;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex);
            }
        }
    }

    /// <summary>One tick when this instance leads; returns the <c>fetch</c> jobs enqueued (0 when another instance leads).</summary>
    public async Task<int> TickAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock($1)", connection, transaction) { Parameters = { Db.P(LockKey) } })
        {
            if (await lockCommand.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return 0;
            }
        }

        var released = await releaser.TickAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return released;
    }

    [LoggerMessage(LogLevel.Warning, "Frontier releaser tick failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>
/// The running runs the releaser may release claims of: the source's department, whether the run is manual, and the night
/// window a crawl run that is not manual keeps to (connectors design §6.5); a URL list keeps to none (§4).
/// </summary>
internal sealed class EngineReleaseRuns(JobDatabase database) : IReleaseRuns
{
    private const string RunningSql = """
        SELECT r."Id", r."SourceId", c."DepartmentId", r."Trigger", s."Type", s."Settings"::text
        FROM content."Runs" r
        JOIN config."Sources" s ON s."Id" = r."SourceId"
        JOIN config."Collections" c ON c."Id" = s."CollectionId"
        WHERE r."Id" = ANY($1) AND r."State" = 'running'
          -- A paused or deleted source's run gets nothing released or enqueued again: its claims wait, its jobs drain, and the
          -- finalizer then finds it idle and its sync job cancels it (source.paused).
          AND s."State" = 'active' AND s."DeletedAt" IS NULL
        """;

    public async Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RunningSql, connection) { Parameters = { Db.P(runIds.ToArray()) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var running = new List<ReleaseRun>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var manual = reader.GetString(3) == Domain.Entities.RunTriggers.Manual;
            string? window = null;
            if (!manual && reader.GetString(4) == SourceTypes.Crawl)
            {
                try
                {
                    using var settings = JsonDocument.Parse(reader.GetString(5));
                    window = ContractJson.Deserialize<CrawlSettings>(settings.RootElement).CrawlWindow;
                }
                catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
                {
                    // Settings that cannot be read (validated on save, so not expected): the run sends no request of its own,
                    // its claims are served with the other sources' requests, and every other run is released as before.
                    window = ReleaseRun.Unreadable;
                }
            }

            running.Add(new ReleaseRun(reader.GetGuid(0), reader.GetGuid(1), Db.Nullable<Guid>(reader, 2), manual, window));
        }

        return running;
    }
}
