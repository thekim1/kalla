using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Engine;

/// <summary>
/// One request serves every source that claims a URL (connectors design §6.2), for crawls and URL lists alike. A claim whose
/// URL's last response came at or after the claim, or within the run's freshness window, is served from that response
/// without a request: its outcome is built from the frontier row's facts and the content-addressed raw blob, written once
/// under <c>raw/{level}/{contentHash}</c>, with the media type, hash version, canonical hint and fetch mode of a live
/// document that holds the same content (this source's own first, which makes it a <c>304</c>). The job that made the
/// request then hands the URL to every other open claim's job (<see cref="ServeWaitingAsync"/>).
/// </summary>
internal sealed class FrontierShare(JobDatabase database, IJobQueue queue)
{
    /// <summary>A claim's job waits while another run's job holds the URL's request (requeued without an attempt).</summary>
    public const string Waiting = "fetch.shared_wait";

    /// <summary>How long a waiting claim's job waits before it looks again.</summary>
    public static readonly TimeSpan WaitDelay = TimeSpan.FromSeconds(2);

    // A live document of a source that claims the URL with the response's content: this source's own first.
    private const string DonorSql = """
        SELECT d."SourceId" = $4, d."MediaType", d."ContentHashVersion", d."CanonicalHint", d."FetchMode"
        FROM content."CrawlClaims" c
        JOIN content."Documents" d ON d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND d."IdentityHash" = c."UrlHash"
        WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND d."ContentHash" = $3 AND d."DeletedAt" IS NULL AND d."MediaType" IS NOT NULL
        ORDER BY d."SourceId" = $4 DESC
        LIMIT 1
        """;

    // The URL's claims of other running runs still waiting for a response, with their department (the jobs' fairness key).
    private const string WaitingSql = """
        SELECT c."SourceId", c."RunId", col."DepartmentId"
        FROM content."CrawlClaims" c
        JOIN content."Runs" r ON r."Id" = c."RunId" AND r."State" = 'running'
        JOIN config."Sources" s ON s."Id" = c."SourceId"
        JOIN config."Collections" col ON col."Id" = s."CollectionId"
        WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND c."State" = 'pending' AND c."SourceId" <> $3
        """;

    /// <summary>
    /// The outcome the frontier's last response gives the claim, or null when it cannot serve it (<see cref="FrontierRow.ServableBy"/>;
    /// no live document holds its content in <paramref name="fetchMode"/>): the claim's job then takes the request.
    /// </summary>
    public async Task<FetchOutcome?> OutcomeAsync(FrontierRow claim, TimeSpan freshness, string fetchMode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        if (!claim.ServableBy(freshness))
        {
            return null;
        }

        if (claim.LastStatus is 404 or 410)
        {
            return new FetchOutcome.Gone($"http.{claim.LastStatus}");
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(DonorSql, connection)
        {
            Parameters = { Db.P(claim.Classification), Db.P(Db.Bytes(claim.UrlHash)), Db.P(Db.Bytes(claim.ContentHash!)), Db.P(claim.SourceId) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || !string.Equals(reader.GetString(4), fetchMode, StringComparison.Ordinal))
        {
            return null;
        }

        var validators = new Validators(claim.ETag, claim.LastModified);
        if (reader.GetBoolean(0))
        {
            // This source's document already holds the content: as a 304, its kept path form becomes Documents.Url (#228).
            return new FetchOutcome.NotModified(validators, claim.FetchUrl is { } path ? new Uri(path) : null);
        }

        var raw = new RawContentRef(new BlobKey($"raw/{claim.Classification}/{claim.ContentHash}"), claim.ContentHash!, reader.GetInt16(2),
            reader.GetString(1), 0);
        return new FetchOutcome.Content(raw, validators, new FetchFacts(new Uri(claim.RequestUrl), claim.Url, [], Db.String(reader, 3))
        {
            FetchMode = reader.GetString(4),
        });
    }

    /// <summary>
    /// After the job that held a URL's request finished it (a response, or none when the host was not reached): every other
    /// running run's claim still waiting on the URL gets its job, which serves it from the response or takes the request.
    /// </summary>
    public async Task ServeWaitingAsync(string classification, string urlHash, Guid sourceId, CancellationToken cancellationToken)
    {
        var jobs = new List<JobRequest>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(WaitingSql, connection) { Parameters = { Db.P(classification), Db.P(Db.Bytes(urlHash)), Db.P(sourceId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var source = reader.GetGuid(0);
                var run = reader.GetGuid(1);
                jobs.Add(new JobRequest(JobClasses.Fetch, Db.Nullable<Guid>(reader, 2), classification,
                    ContractJson.Serialize(new FetchPayload { SourceId = source, RunId = run, UrlHash = urlHash }))
                {
                    DedupKey = JobDedupKeys.FetchUrl(source, urlHash),
                    RunId = run,
                });
            }
        }

        if (jobs.Count > 0)
        {
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }
    }
}
