using Npgsql;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// A closed source fetches only while a platform admin's approval of it is in force (Decisions "Sources that need a sign-in"): asked of its
/// row when a <c>sync</c> job starts and for each page, so a run that is going stops within the page it is at. The run ends
/// <c>cancelled</c> and never reaches its reconcile, so nothing is deleted for it, and what is stored goes on answering. The fetchers refuse
/// each request besides (<see cref="HostReservations.Refusal"/>).
/// </summary>
internal sealed partial class ApprovalGate(RunStore runs, HostReservationSource reservations, TimeProvider time)
{
    /// <summary>The reason of a run or a job that ended because its source has no approval in force.</summary>
    public const string NotApproved = "source.not_approved";

    /// <summary>The worker has not read the approval yet that the source's row has.</summary>
    public const string Behind = "source.approval_unread";

    private const string CancelledResult = """{"cancelled":"source.not_approved"}""";

    /// <summary>Longer than a worker takes to hear of a change of the configuration.</summary>
    private static readonly TimeSpan BehindDelay = TimeSpan.FromSeconds(3);

    // Runs that fetch, of a closed source. A reprocess reads what is stored.
    private const string RunningSql = """
        SELECT r."Id", r."SourceId" FROM content."Runs" r JOIN config."Sources" s ON s."Id" = r."SourceId"
         WHERE r."State" = 'running' AND r."Kind" <> 'reprocess' AND s."Closed"
        """;

    private const string ReservedItemsSql = $"""
        SELECT count(DISTINCT "Identity") FROM content."RunItems" WHERE "RunId" = $1 AND "Reason" = '{HostRefusals.Reserved}'
        """;

    /// <summary>
    /// <c>hostReserved</c> in the run's report: how many addresses the run skipped because their host is reserved for another source. Asked only
    /// while some host is reserved, and absent for none.
    /// </summary>
    public async Task ReportAsync(Guid runId, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (reservations.Current.Hosts.Count == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand(ReservedItemsSql, transaction.Connection, transaction) { Parameters = { Db.P(runId) } };
        if (await command.ExecuteScalarAsync(cancellationToken) is long and > 0 and var pages)
        {
            await RunStore.AddReportAsync(runId, $$"""{"hostReserved":{{pages}}}""", transaction, cancellationToken);
        }
    }

    /// <summary>
    /// Null when <paramref name="source"/> may fetch. Else its run <paramref name="runId"/> has ended and the job is done; or, for an approval
    /// given a moment ago, the job comes back when the worker's fetchers know of it.
    /// </summary>
    public async Task<JobResult?> StopAsync(SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.Closed)
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (!source.MayFetch(now))
        {
            await runs.CancelAsync(runId, cancellationToken);
            return new JobResult.Success(CancelledResult);
        }

        return reservations.Current.Refusal(source.Approval!.Hosts[0], source.Asker, page: true, now) is null
            ? null
            : new JobResult.TransientError(Behind, BehindDelay, CountsAttempt: false);
    }

    /// <summary>
    /// <paramref name="candidates"/> without what the run could not ask about: a page on a host reserved for another source is kept, however long
    /// it has been unseen, until this source's admin takes the host out; and after a stop, a page's age counts from the new approval.
    /// </summary>
    public IEnumerable<DeletionCandidate> Kept(SourceContext source, IReadOnlyList<SourceDocument> documents, IReadOnlyList<DeletionCandidate> candidates, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);
        var current = reservations.Current;
        if (!source.Closed && current.Hosts.Count == 0)
        {
            return candidates;
        }

        var addresses = documents.ToDictionary(d => d.Id, d => d.CanonicalIdentity);
        bool Reserved(Guid document) => Uri.TryCreate(addresses.GetValueOrDefault(document), UriKind.Absolute, out var url)
            && url.Host.Length > 0 && current.Refusal(SourceHosts.HostOf(url), source.Asker, page: true, now) is not null;
        // Unseen, for a reason that is not the source's own settings: those are its admin's.
        bool Unseen(DeletionCandidate c) => c.Reason is DeletionReasons.NotSeen or DeletionReasons.PersistentFailure
            || (c.Reason == DeletionReasons.IdentityChanged && source.Type == Domain.Entities.SourceTypes.Crawl);
        return candidates.Where(c => !(Unseen(c) && Reserved(c.DocumentId))
            && !(c.Reason == DeletionReasons.PersistentFailure && now - source.ApprovedAt < DeletionCandidates.PersistentFailureAge));
    }

    /// <summary>
    /// Ends the runs of closed sources without an approval in force: one whose jobs are all done, or wait for the night, meets no other check.
    /// Returns how many.
    /// </summary>
    public static async Task<int> EndRunsAsync(NpgsqlTransaction transaction, RunStore runs, HostReservations reservations, DateTimeOffset now, ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(reservations);
        var going = new List<(Guid Run, Guid Source)>();
        await using (var command = new NpgsqlCommand(RunningSql, transaction.Connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                going.Add((reader.GetGuid(0), reader.GetGuid(1)));
            }
        }

        var ended = 0;
        foreach (var (run, source) in going.Where(r => !reservations.MayFetch(r.Source, now)))
        {
            ended += await runs.CancelAsync(run, cancellationToken) ? 1 : 0;
            LogEnded(logger, run, source);
        }

        return ended;
    }

    [LoggerMessage(LogLevel.Information, "Run {RunId} ended: its source {SourceId} has no approval in force")]
    private static partial void LogEnded(ILogger logger, Guid runId, Guid sourceId);
}
