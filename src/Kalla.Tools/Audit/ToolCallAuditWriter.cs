using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Kalla.Domain.Entities;

namespace Kalla.Tools.Audit;

/// <summary>Where audit batches go: <c>audit."ToolCallEvents"</c> in the services, a list in tests.</summary>
public interface IToolCallAuditStore
{
    Task WriteAsync(IReadOnlyList<ToolCallEvent> rows, CancellationToken cancellationToken);
}

/// <summary>
/// Binary COPY into <c>audit."ToolCallEvents"</c> with the process's own role (<c>kalla_api</c> or <c>kalla_admin</c> may
/// insert, data-model §1.2); the identity column is left to the database.
/// </summary>
public sealed class NpgsqlToolCallAuditStore(NpgsqlDataSource dataSource) : IToolCallAuditStore
{
    public async Task WriteAsync(IReadOnlyList<ToolCallEvent> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var copy = await connection.BeginBinaryImportAsync("""
            COPY audit."ToolCallEvents" ("Timestamp", "AssistantId", "ToolServerId", "ToolId", "DefinitionId", "SkillVersionId", "SubjectId",
                "ClientId", "ConversationId", "RunId", "CallIndex", "Classification", "ResultLevel", "DurationMs", "Outcome", "ErrorCode", "Truncated",
                "ArgumentsBytes", "ResultBytes", "ArgumentsHmac") FROM STDIN (FORMAT BINARY)
            """, cancellationToken);
        foreach (var row in rows)
        {
            await copy.StartRowAsync(cancellationToken);
            await copy.WriteAsync(row.Timestamp, NpgsqlDbType.TimestampTz, cancellationToken);
            await copy.WriteAsync(row.AssistantId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.ToolServerId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.ToolId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.DefinitionId, NpgsqlDbType.Uuid, cancellationToken);
            await WriteNullableAsync(copy, row.SkillVersionId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.SubjectId, NpgsqlDbType.Varchar, cancellationToken);
            await copy.WriteAsync(row.ClientId, NpgsqlDbType.Uuid, cancellationToken);
            await WriteNullableAsync(copy, row.ConversationId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.RunId, NpgsqlDbType.Uuid, cancellationToken);
            await copy.WriteAsync(row.CallIndex, NpgsqlDbType.Smallint, cancellationToken);
            await copy.WriteAsync(row.Classification, NpgsqlDbType.Varchar, cancellationToken);
            await WriteNullableAsync(copy, row.ResultLevel, NpgsqlDbType.Varchar, cancellationToken);
            await copy.WriteAsync(row.DurationMs, NpgsqlDbType.Integer, cancellationToken);
            await copy.WriteAsync(row.Outcome, NpgsqlDbType.Varchar, cancellationToken);
            await WriteNullableAsync(copy, row.ErrorCode, NpgsqlDbType.Varchar, cancellationToken);
            await copy.WriteAsync(row.Truncated, NpgsqlDbType.Boolean, cancellationToken);
            await copy.WriteAsync(row.ArgumentsBytes, NpgsqlDbType.Integer, cancellationToken);
            await WriteNullableAsync(copy, row.ResultBytes, NpgsqlDbType.Integer, cancellationToken);
            await WriteNullableAsync(copy, row.ArgumentsHmac, NpgsqlDbType.Bytea, cancellationToken);
        }

        await copy.CompleteAsync(cancellationToken);
    }

    private static Task WriteNullableAsync<T>(NpgsqlBinaryImporter copy, T? value, NpgsqlDbType type, CancellationToken cancellationToken)
        where T : class =>
        value is null ? copy.WriteNullAsync(cancellationToken) : copy.WriteAsync(value, type, cancellationToken);

    private static Task WriteNullableAsync<T>(NpgsqlBinaryImporter copy, T? value, NpgsqlDbType type, CancellationToken cancellationToken)
        where T : struct =>
        value is { } v ? copy.WriteAsync(v, type, cancellationToken) : copy.WriteNullAsync(cancellationToken);
}

/// <summary>
/// The tool-call audit (tools design §9.1), as the gateway's <c>UsageWriter</c> channel pattern: every hub call queues one
/// row without waiting, a single reader writes batches of at most 500 rows or what arrived within 1 s, a batch is tried
/// 3 times and then dropped (<c>rag.tools.audit.dropped</c>, logged). A full queue drops the row too: the call's result is
/// never held back by the audit. Rows carry metadata and the keyed argument hash only, never arguments or results.
/// </summary>
public sealed partial class ToolCallAuditWriter : BackgroundService
{
    public const int Capacity = 10_000;
    public const int MaxBatch = 500;
    public const int Attempts = 3;
    private static readonly TimeSpan BatchWindow = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly Channel<ToolCallEvent> _channel = Channel.CreateBounded<ToolCallEvent>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    private readonly IToolCallAuditStore _store;
    private readonly ToolMetrics _metrics;
    private readonly TimeProvider _time;
    private readonly ILogger<ToolCallAuditWriter> _logger;
    private int _inFlight;

    /// <remarks>
    /// <see cref="ToolAuditHmac"/> is taken here so <c>Security:ToolAuditKey</c> is read, and a key that is too short refused,
    /// when the host starts its hosted services rather than at the first tool call.
    /// </remarks>
    public ToolCallAuditWriter(IToolCallAuditStore store, ToolMetrics metrics, TimeProvider time, ILogger<ToolCallAuditWriter> logger, ToolAuditHmac hmac)
    {
        ArgumentNullException.ThrowIfNull(hmac);
        _store = store;
        _metrics = metrics;
        _time = time;
        _logger = logger;
    }

    /// <summary>Queues a row; false (and dropped, counted) when the queue is full.</summary>
    public bool Enqueue(ToolCallEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_channel.Writer.TryWrite(row))
        {
            return true;
        }

        _metrics.AuditDropped(1);
        LogQueueFull(_logger);
        return false;
    }

    /// <summary>Waits until every queued row is written or dropped (tests, shutdown).</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (ExecuteTask is null)
        {
            throw new InvalidOperationException("The audit writer is not running, so nothing drains its queue.");
        }

        while ((_channel.Reader.Count > 0 || Volatile.Read(ref _inFlight) > 0) && !ExecuteTask.IsCompleted)
        {
            await Task.Delay(10, cancellationToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (ExecuteTask is null)
        {
            // Never started: nothing would drain the queue.
            return;
        }

        try
        {
            await FlushAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            LogShutdownDropped(_logger, _channel.Reader.Count);
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<ToolCallEvent>(MaxBatch);
        while (await _channel.Reader.WaitToReadAsync(stoppingToken))
        {
            Interlocked.Increment(ref _inFlight);
            try
            {
                // Up to 500 rows, or what arrives within the window after the first one.
                using var window = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                window.CancelAfter(BatchWindow);
                while (batch.Count < MaxBatch)
                {
                    if (_channel.Reader.TryRead(out var row))
                    {
                        batch.Add(row);
                        continue;
                    }

                    try
                    {
                        if (!await _channel.Reader.WaitToReadAsync(window.Token))
                        {
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                }

                await WriteAsync(batch, stoppingToken);
            }
            finally
            {
                batch.Clear();
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }

    private async Task WriteAsync(List<ToolCallEvent> batch, CancellationToken stoppingToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await _store.WriteAsync(batch, stoppingToken);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (attempt >= Attempts)
                {
                    _metrics.AuditDropped(batch.Count);
                    LogBatchDropped(_logger, batch.Count, Attempts, e.GetType().Name);
                    return;
                }

                LogBatchFailed(_logger, batch.Count, attempt, e.GetType().Name);
                await Task.Delay(RetryDelay, _time, stoppingToken);
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "The tool-call audit queue is full; a row was dropped")]
    private static partial void LogQueueFull(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "A tool-call audit batch of {Count} rows failed (attempt {Attempt}, {Error}); trying again")]
    private static partial void LogBatchFailed(ILogger logger, int count, int attempt, string error);

    [LoggerMessage(LogLevel.Error, "A tool-call audit batch of {Count} rows was dropped after {Attempts} attempts ({Error})")]
    private static partial void LogBatchDropped(ILogger logger, int count, int attempts, string error);

    [LoggerMessage(LogLevel.Warning, "Shutdown: {Count} tool-call audit rows were not written")]
    private static partial void LogShutdownDropped(ILogger logger, int count);
}
