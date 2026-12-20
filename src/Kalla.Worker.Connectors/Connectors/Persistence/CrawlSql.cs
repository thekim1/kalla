namespace Kalla.Worker.Connectors.Persistence;

/// <summary>SQL fragments that more than one statement must share word for word.</summary>
public static class CrawlSql
{
    /// <summary>
    /// The URL's fetch failed for good: a fetch job <c>j</c> of the claim <c>c</c>'s URL ended failed or dead under a running run
    /// that still holds a released claim of it (a cancelled run's claim stays released, and its old job says nothing about the
    /// running runs'). The frontier releaser gives such a claim up (connectors design §6.3, FetchPayload.GiveUp); a run's fetch
    /// phase leaves it to the releaser rather than fetch it again, and a URL's fetch job that starts after it gives the claims up
    /// itself (#1584). One rule for all three, or a claim falls between them. The lookup reads <c>IX_Jobs_DedupKey_Failed</c>
    /// (#1529), not the whole table.
    /// </summary>
    public const string FetchFailedForGood = """
        j."DedupKey" = 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex')
              AND j."State" IN ('failed', 'dead')
              AND j."RunId" IN (SELECT o."RunId" FROM content."CrawlClaims" o
                                WHERE o."Classification" = c."Classification" AND o."UrlHash" = c."UrlHash" AND o."State" = 'released'
                                  AND NOT EXISTS (SELECT 1 FROM content."Runs" e WHERE e."Id" = o."RunId" AND e."State" <> 'running'))
        """;
}
