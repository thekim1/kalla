using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// #1610 (connectors design §4): a URL list's sync sends the stored validators, but a forced one, as a restored backup's
/// first sync is, sends none: the site answers with the page instead of a 304 onto a raw blob that the backup did not hold.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class UrlListForceTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string ETag = "\"v1\"";
    private readonly ConcurrentQueue<string> _validators = new();

    [Fact]
    public async Task A_forced_sync_sends_no_validators_and_stores_the_raw_content_again()
    {
        var tag = Guid.NewGuid().ToString("N");
        await using var site = await EngineKit.SiteAsync((_, context) =>
        {
            var sent = context.Request.Headers.IfNoneMatch.ToString();
            _validators.Enqueue(sent);
            context.Response.Headers.ETag = ETag;
            return Task.FromResult(sent == ETag ? Results.StatusCode(StatusCodes.Status304NotModified) : EngineKit.Html(EngineKit.Page("skola " + tag)));
        });
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            Sent().ShouldBe([""]);

            // The next sync is conditional.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Unchanged.ShouldBe(1);
            Sent().ShouldBe([ETag]);

            // The backup has the database but not the derived blobs.
            var raw = Path.Combine(BlobRoot.FullName, "raw", seed.Classification, Convert.ToHexStringLower(await Sql.ScalarAsync<byte[]>(database.Connection(null),
                """SELECT "ContentHash" FROM content."Documents" WHERE "SourceId" = $1""", seed.SourceId)));
            File.Exists(raw).ShouldBeTrue();
            File.Delete(raw);

            var forced = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, force: true));
            (forced.State, forced.Failed).ShouldBe((RunStates.Succeeded, 0));
            Sent().ShouldBe([""], "a forced sync fetches the page in full");
            File.Exists(raw).ShouldBeTrue("the raw content is stored again");

            // Only that run: the one after it is conditional again.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Unchanged.ShouldBe(1);
            Sent().ShouldBe([ETag]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>The <c>If-None-Match</c> of each request since the last call.</summary>
    private string[] Sent()
    {
        var sent = _validators.ToArray();
        _validators.Clear();
        return sent;
    }
}
