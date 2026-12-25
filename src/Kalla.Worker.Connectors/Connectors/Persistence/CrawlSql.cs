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

    /// <summary>The identity of the frontier row <c>f</c>'s address, as <c>Documents.IdentityHash</c> has it: the row's own key only in the shared part.</summary>
    public const string Identity = """sha256(convert_to(f."Url", 'UTF8'))""";

    /// <summary>
    /// The key of the document <c>d</c>'s address in the part of the frontier its content was fetched in (<see cref="Crawl.FrontierKey"/>): for
    /// a statement that goes from documents to claims.
    /// </summary>
    public const string KeyOfDocument = """CASE WHEN d."Partitioned" THEN sha256(uuid_send(d."SourceId") || d."IdentityHash") ELSE d."IdentityHash" END""";

    /// <summary>Whether the frontier row <c>f</c> is a closed source's own.</summary>
    public const string IsPartitioned = $"""(f."UrlHash" <> {Identity})""";
}
