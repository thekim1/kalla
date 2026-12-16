using System.Text.Json;
using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Deletion;

namespace Kalla.Worker.Engine;

/// <summary>
/// The crawl report's <c>failures</c> section (connectors design §5.5): the run's latest items that failed, per outcome and
/// reason (<see cref="ByReason"/>, most first), and the broken links apart (<see cref="BrokenLinks"/>: <c>failed</c>
/// <c>http.404</c> items of a URL that never had a document).
/// </summary>
internal sealed record FailuresSection(IReadOnlyList<FailureReasonEntry> ByReason, FailureExamples BrokenLinks);

/// <summary>An outcome and reason of <see cref="FailuresSection"/>: the exact count and up to 10 example identities, lowest item id first.</summary>
internal sealed record FailureReasonEntry(string Outcome, string? Reason, int Count, IReadOnlyList<string> Examples);

/// <summary>An exact count with up to 10 example identities, lowest item id first.</summary>
internal sealed record FailureExamples(int Count, IReadOnlyList<string> Examples);

/// <summary>The crawl report's <c>summary</c> section (connectors design §5.5): the pages a <c>lastmod</c> skip left <c>unchanged</c>.</summary>
internal sealed record SummarySection(int LastmodSkipped);

/// <summary>
/// The report sections read from the run's items, on the basis of the run's counters (<see cref="RunStore.LatestOutcomesCte"/>:
/// each document's or identity's latest item, <c>superseded</c> left out), before the reconcile commit.
/// </summary>
internal static class RunItemReport
{
    // Per outcome, reason and broken link: the exact count and the first 10 example identities (lowest item id first). The lastmod
    // skips that ended unchanged come back as one more row; a 304 on a live document has no reason and is not one of them.
    private const string FailuresSql = $"""
        WITH {RunStore.LatestOutcomesCte}
        SELECT "Outcome", "Reason",
               ("Outcome" = 'failed' AND "Reason" = '{DeletionReasons.Http404}' AND "DocumentId" IS NULL) AS "BrokenLink",
               count(*)::int AS "Count", (array_agg("Identity" ORDER BY "Id"))[1:10] AS "Examples"
        FROM latest
        WHERE "Outcome" IN ('failed', 'blocked', 'too-large', 'unsupported', 'encrypted', 'malware')
           OR ("Outcome" = 'unchanged' AND "Reason" = '{CrawlTraversal.LastmodSkip}')
        GROUP BY 1, 2, 3
        """;

    /// <summary>The <c>failures</c> and <c>summary</c> sections of the run.</summary>
    public static async Task<(FailuresSection Failures, SummarySection Summary)> ReadAsync(JobDatabase database, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var reasons = new List<FailureReasonEntry>();
        var broken = new FailureExamples(0, []);
        var lastmodSkipped = 0;
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(FailuresSql, connection) { Parameters = { Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var outcome = reader.GetString(0);
            var count = reader.GetInt32(3);
            if (outcome == "unchanged")
            {
                lastmodSkipped = count;
            }
            else if (reader.GetBoolean(2))
            {
                broken = new FailureExamples(count, reader.GetFieldValue<string[]>(4));
            }
            else
            {
                reasons.Add(new FailureReasonEntry(outcome, Db.String(reader, 1), count, reader.GetFieldValue<string[]>(4)));
            }
        }

        var ordered = reasons.OrderByDescending(r => r.Count).ThenBy(r => r.Outcome, StringComparer.Ordinal).ThenBy(r => r.Reason, StringComparer.Ordinal).ToList();
        return (new FailuresSection(ordered, broken), new SummarySection(lastmodSkipped));
    }
}

/// <summary>A deletion reason's proposals per <see cref="ProposalDecisions"/> value.</summary>
internal sealed record DeletionDecisionCounts(int Pending, int Applied, int Confirmed, int Rejected, int Dropped, int Superseded);

/// <summary>
/// The report's <c>deletions</c> section (connectors design §5.5, §13), on every source type's <c>sync</c> or <c>continue</c>
/// run: per reason, the run's proposals per decision. Written in the reconcile commit and again in the commit that changes a
/// proposal's decision (confirm, reject, supersede), from the run's whole list of proposals, so the section is replaced.
/// </summary>
internal static class DeletionReport
{
    /// <summary>The section as a JSON object to merge into <c>Runs.Report</c>, or null when the run has no proposal.</summary>
    public static string? Section(IReadOnlyList<DeletionProposal> proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        if (proposals.Count == 0)
        {
            return null;
        }

        var byReason = proposals.GroupBy(p => p.Reason, StringComparer.Ordinal).ToDictionary(g => g.Key, g =>
            new DeletionDecisionCounts(
                g.Count(p => p.Decision == ProposalDecisions.Pending),
                g.Count(p => p.Decision == ProposalDecisions.Applied),
                g.Count(p => p.Decision == ProposalDecisions.Confirmed),
                g.Count(p => p.Decision == ProposalDecisions.Rejected),
                g.Count(p => p.Decision == ProposalDecisions.Dropped),
                g.Count(p => p.Decision == ProposalDecisions.Superseded)), StringComparer.Ordinal);
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["deletions"] = byReason }, JsonSerializerOptions.Web);
    }

    /// <summary>Writes the run's section from <paramref name="proposals"/> (all of the run's), in the caller's transaction.</summary>
    public static async Task WriteAsync(Guid runId, IReadOnlyList<DeletionProposal> proposals, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        if (Section(proposals) is { } section)
        {
            await RunStore.AddReportAsync(runId, section, transaction, cancellationToken);
        }
    }
}
