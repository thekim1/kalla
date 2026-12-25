using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Infrastructure.Config;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// Closed sources as the engine's tests need them: the admin's writes of the mark and of the approval, and a server with two hosts,
/// <c>site.test</c> and <c>closed.test</c>, whose requests are counted by host.
/// </summary>
internal sealed class ClosedKit : IAsyncDisposable
{
    public const string ClosedHost = "closed.test";

    private TestSite? _site;

    /// <summary>Pages by host and path: the paths each links to, relative ones on its own host.</summary>
    public ConcurrentDictionary<string, string[]> Pages { get; } = new(StringComparer.Ordinal);

    /// <summary>Statuses that pages answer with instead, by host and path.</summary>
    public ConcurrentDictionary<string, int> Statuses { get; } = new(StringComparer.Ordinal);

    /// <summary>Pages that answer with something of their own, by host and path.</summary>
    public ConcurrentDictionary<string, Func<HttpContext, IResult>> Answers { get; } = new(StringComparer.Ordinal);

    /// <summary>The pages asked for on condition (<c>If-None-Match</c>); those with an <c>ETag</c> that is still theirs answer 304.</summary>
    public ConcurrentQueue<string> Conditional { get; } = new();

    /// <summary>What every page says besides its name: a change of it changes each page and its <c>ETag</c>.</summary>
    public volatile string Text = "text";

    /// <summary>Asked before a page is answered: a test holds a request here.</summary>
    public Func<string, Task> Before { get; set; } = _ => Task.CompletedTask;

    /// <summary>The pages asked for, as host and path; robots.txt and the guessed sitemaps are left out.</summary>
    public ConcurrentQueue<string> Hits { get; } = new();

    /// <summary>Every request to the closed host, whatever it was for.</summary>
    public ConcurrentQueue<string> ClosedHits { get; } = new();

    public TestSite Site => _site ?? throw new InvalidOperationException("Not started.");

    public string Open(string path) => Site.Url(path).AbsoluteUri;

    public string Closed(string path) => $"http://{ClosedHost}:{Site.Port}{path}";

    public static async Task<ClosedKit> StartAsync()
    {
        var kit = new ClosedKit();
        kit._site = await TestSite.StartAsync(app => app.MapFallback("{*path}", async (HttpContext context) =>
        {
            var key = context.Request.Host.Host + context.Request.Path;
            if (context.Request.Host.Host == ClosedHost)
            {
                kit.ClosedHits.Enqueue(context.Request.Path);
            }

            if (!kit.Pages.TryGetValue(key, out var links))
            {
                if (!kit.Answers.TryGetValue(key, out var own))
                {
                    return Results.NotFound();
                }

                kit.Hits.Enqueue(key);
                await kit.Before(key);
                return own(context);
            }

            kit.Hits.Enqueue(key);
            await kit.Before(key);
            if (kit.Statuses.TryGetValue(key, out var status))
            {
                return Results.StatusCode(status);
            }

            var tag = $"\"{kit.Text}{string.Join('-', links.Select(l => l.Length))}\"";
            context.Response.Headers.ETag = tag;
            if (context.Request.Headers.IfNoneMatch.ToString() is { Length: > 0 } sent)
            {
                kit.Conditional.Enqueue(key);
                if (sent == tag)
                {
                    return Results.StatusCode(StatusCodes.Status304NotModified);
                }
            }

            return EngineKit.Html(EngineKit.Page("sidan " + key + " " + kit.Text, string.Concat(links.Select(l => $"<a href=\"{l}\">länk</a> "))));
        }));
        return kit;
    }

    public Task<WorkerHost> StartWorkerAsync(RagDatabaseFixture database, FakeGatewayFactory gateway, DirectoryInfo blobs, Action<IServiceCollection>? services = null,
        IReadOnlyDictionary<string, string?>? settings = null) =>
        EngineKit.StartWorkerAsync(database, Site, gateway, blobs, settings: settings, services: s =>
        {
            s.AddSingleton<IDnsResolver>(Site.Resolver().Add(ClosedHost, "127.0.0.1"));
            var policy = new FixedCrawlPolicy(TestSite.Host);
            policy.Overrides[TestSite.Host] = FixedCrawlPolicy.Budget(500);
            policy.Overrides[ClosedHost] = FixedCrawlPolicy.Budget(500);
            s.AddSingleton<ICrawlPolicySource>(policy);
            services?.Invoke(s);
        });

    /// <summary>The mark, as the admin's page writes it.</summary>
    public static Task MarkAsync(RagDatabaseFixture database, SourceSeed seed) => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """
        UPDATE config."Sources" SET "Closed" = true, "Readers" = 'everyone', "ClosedAt" = now(), "ClosedBy" = 'admin', "OwnerAgreedBy" = 'Site owner',
            "OwnerAgreedOn" = current_date WHERE "Id" = $1
        """, seed.SourceId);

    /// <summary>A platform admin's approval of <paramref name="hosts"/> from <paramref name="at"/> (now) to <paramref name="until"/> (12 months on).</summary>
    public static async Task ApproveAsync(RagDatabaseFixture database, SourceSeed seed, string[] hosts, DateTimeOffset? at = null, DateTimeOffset? until = null)
    {
        var from = (at ?? DateTimeOffset.UtcNow).ToUniversalTime();
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """
            UPDATE config."Sources" SET "ApprovedAt" = $2, "ApprovedBy" = 'platform', "ApprovedUntil" = $3, "ApprovedHosts" = $4, "ApprovedMethod" = 'server-address',
                "ApprovedReaders" = 'everyone', "ApprovalEndedAt" = NULL, "ApprovalEndedBy" = NULL, "WithheldAt" = NULL, "WithheldBy" = NULL,
                "ReservedHosts" = ARRAY(SELECT DISTINCT unnest("ReservedHosts" || $4) ORDER BY 1) WHERE "Id" = $1
            """, seed.SourceId, from, (until ?? from.AddMonths(12)).ToUniversalTime(), hosts);
    }

    /// <summary>A platform admin ends the approval now.</summary>
    public static Task EndAsync(RagDatabaseFixture database, SourceSeed seed) => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """
        UPDATE config."Sources" SET "ApprovedUntil" = now(), "ApprovalEndedAt" = now(), "ApprovalEndedBy" = 'platform' WHERE "Id" = $1
        """, seed.SourceId);

    /// <summary>A platform admin takes the content out of the answers now.</summary>
    public static Task WithholdAsync(RagDatabaseFixture database, SourceSeed seed) => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """
        UPDATE config."Sources" SET "WithheldAt" = now(), "WithheldBy" = 'platform' WHERE "Id" = $1
        """, seed.SourceId);

    /// <summary>The source's documents that are not deleted: address, content, live set, its searchable chunks and the failure count.</summary>
    public static Task<string> DocumentsAsync(RagDatabaseFixture database, SourceSeed seed) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(string_agg(d."CanonicalIdentity" || ' ' || encode(d."ContentHash", 'hex') || ' ' || d."LiveChunkSetId" || ' ' || d."ConsecutiveFailures" || ' ' ||
                          (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId" AND c."DeletedAt" IS NULL), E'\n' ORDER BY d."CanonicalIdentity"), '')
        FROM content."Documents" d WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL
        """, seed.SourceId);

    /// <summary>The run's latest item of each address, but those that are as before.</summary>
    public static Task<string> ItemsAsync(RagDatabaseFixture database, Guid runId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(string_agg(x."Identity" || ' ' || x."Outcome" || ' ' || coalesce(x."Reason", '-'), E'\n' ORDER BY x."Identity" COLLATE "C"), '') FROM (
            SELECT DISTINCT ON ("Identity") * FROM content."RunItems" WHERE "RunId" = $1 ORDER BY "Identity", "CreatedAt" DESC, "Id" DESC) x
        WHERE x."Outcome" <> 'unchanged'
        """, runId);

    /// <summary>Waits until the worker has read the config version the database has now.</summary>
    public static async Task HeardAsync(RagDatabaseFixture database, WorkerHost worker)
    {
        var version = await Sql.ScalarAsync<long>(database.Connection(null), """SELECT "Version" FROM config."ConfigVersion" """);
        await Commands.WaitUntilAsync(() => Task.FromResult(worker.Services.GetRequiredService<ConfigVersionState>().Version >= version), TimeSpan.FromSeconds(30));
    }

    public async ValueTask DisposeAsync()
    {
        if (_site is not null)
        {
            await _site.DisposeAsync();
        }
    }
}
