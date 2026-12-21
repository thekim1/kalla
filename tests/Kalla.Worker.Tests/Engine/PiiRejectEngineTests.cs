using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing.Pii;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// <c>reject-pii-document</c> in a running worker (K-34; processing design §9.5, engine design §14 rule 3): a reject holds a
/// page at once in a <c>public</c> and in an <c>internal</c> collection; the page stays held after its collection is made
/// non-public, for a new version of it (even one with a personnummer, which a non-public collection never blocks), for a
/// kept set swapped back when its content returns, and for the drift sweep's swap-back; a clear undoes it.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class PiiRejectEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    // Letters only (hex digits mapped to g–p): the marker can never read as a phone number or personnummer.
    private readonly string _marker = string.Concat(Guid.NewGuid().ToString("N").Select(c => char.IsAsciiDigit(c) ? (char)('g' + (c - '0')) : c));

    [Fact]
    public async Task A_rejected_page_stays_held_in_every_collection_through_new_versions_swap_backs_and_the_drift_sweep_until_a_clear()
    {
        // Round 1 and 3: the same clean text; round 2: a personnummer on every page.
        var round = 1;
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page($"sida {name} {_marker}", round switch
        {
            2 => "Sökande: Tolvan Tolvansson, personnummer 19121212-1212. Öppettider vardagar.",
            _ => "Öppettider vardagar klockan åtta till fem.",
        }))));
        var open = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/rejected"), site.Url("/p/control")], Classification.Public);
        var closed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/internal")], Classification.Internal);
        await EngineKit.PauseOtherSourcesAsync(database, open, closed);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, open))).Added.ShouldBe(2);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, closed))).Added.ShouldBe(1);
            var rejected = await DocumentAsync(open, "/p/rejected");
            var control = await DocumentAsync(open, "/p/control");
            var internalPage = await DocumentAsync(closed, "/p/internal");
            var first = (Rejected: await LiveSetAsync(rejected), Internal: await LiveSetAsync(internalPage));
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Live);
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Live);

            // The reject, in a public and in an internal collection: held at once.
            await CommandAsync(open, new RejectPiiDocumentCommand { DocumentId = rejected, DecidedBy = "admin-oid", DecidedAt = DateTimeOffset.UtcNow });
            await CommandAsync(closed, new RejectPiiDocumentCommand { DocumentId = internalPage, DecidedBy = "admin-oid", DecidedAt = DateTimeOffset.UtcNow });
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Held, "public collection");
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Held, "internal collection: a reject is the one exception to never blocking");
            (await ServedChunksAsync(rejected)).ShouldBe(0);
            (await ServedChunksAsync(internalPage)).ShouldBe(0);
            (await ServedChunksAsync(control)).ShouldBeGreaterThan(0, "the other page of the source is untouched");

            // The public collection is made non-public, and every page gets a new version with a personnummer.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Collections" SET "Classification" = 'internal' WHERE "Id" = $1""", open.CollectionId);
            round = 2;
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, open))).Updated.ShouldBe(2);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, closed))).Updated.ShouldBe(1);
            var second = (Rejected: await LiveSetAsync(rejected), Internal: await LiveSetAsync(internalPage));
            second.Rejected.ShouldNotBe(first.Rejected, "a new version was swapped in");
            (await StateAsync(control)).ShouldBe(ChunkSetStates.Live, "the collection is non-public now: a personnummer does not block the control page");
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Held, "the rejected page's new version stays held after the collection was made non-public");
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Held, "and in the internal collection");
            (await ServedChunksAsync(rejected)).ShouldBe(0);
            (await ServedChunksAsync(internalPage)).ShouldBe(0);
            (await ReasonAsync(await LastRunAsync(open), rejected)).ShouldBe(PiiLifecycle.RejectedReason);
            (await ReasonAsync(await LastRunAsync(closed), internalPage)).ShouldBe(PiiLifecycle.RejectedReason);
            (await DecisionAsync(rejected)).ShouldBe("rejected|not cleared", "a re-flag never reopens a reject");

            // The content returns to round 1's: the kept set of that key is swapped back, still held.
            round = 3;
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, open))).Updated.ShouldBe(2);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, closed))).Updated.ShouldBe(1);
            (await LiveSetAsync(rejected)).ShouldBe(first.Rejected, "the kept round-1 set is swapped back");
            (await LiveSetAsync(internalPage)).ShouldBe(first.Internal);
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Held, "a swap-back of a rejected document stays held");
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Held);
            (await ServedChunksAsync(rejected)).ShouldBe(0);
            (await ServedChunksAsync(internalPage)).ShouldBe(0);

            // The drift sweep: the documents' content is round 2's again but no run swapped it (a lost swap), so the sweep
            // swaps the kept round-2 sets back, held.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" d SET "ContentHash" = s."ContentHash" FROM content."ChunkSets" s WHERE s."Id" = ANY($1) AND d."Id" = s."DocumentId"
                """, new[] { second.Rejected, second.Internal });
            var drift = await worker.Services.GetRequiredService<DriftSweep>().RunAsync(Ct);
            drift.SwappedBack.ShouldBeGreaterThanOrEqualTo(2);
            (await LiveSetAsync(rejected)).ShouldBe(second.Rejected, "the drift sweep swapped the kept set back");
            (await LiveSetAsync(internalPage)).ShouldBe(second.Internal);
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Held, "the drift sweep does not release a reject");
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Held);
            (await ServedChunksAsync(rejected)).ShouldBe(0);
            (await ServedChunksAsync(internalPage)).ShouldBe(0);

            // A clear undoes the reject, in either collection, flagged set or not.
            await CommandAsync(open, new ClearPiiFlagCommand { DocumentId = rejected, DecidedBy = "admin-oid", DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved });
            await CommandAsync(closed, new ClearPiiFlagCommand { DocumentId = internalPage, DecidedBy = "admin-oid", DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved });
            (await StateAsync(rejected)).ShouldBe(ChunkSetStates.Live);
            (await StateAsync(internalPage)).ShouldBe(ChunkSetStates.Live);
            (await ServedChunksAsync(rejected)).ShouldBeGreaterThan(0);
            (await ServedChunksAsync(internalPage)).ShouldBeGreaterThan(0);
            (await DecisionAsync(rejected)).ShouldBe("approved|cleared");
        }
        finally
        {
            await EngineKit.PauseAsync(database, open);
            await EngineKit.PauseAsync(database, closed);
        }
    }

    /// <summary>Runs a command through the worker, as the admin's endpoint enqueues it.</summary>
    private async Task CommandAsync<T>(SourceSeed seed, T command)
    {
        var job = new JobRequest(JobClasses.Command, seed.DepartmentId, seed.Classification, ContractJson.Serialize(command));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        await Commands.WaitForStateAsync(database, job.Id, JobStates.Succeeded);
    }

    /// <summary>The document's decision and whether it reads as cleared (<c>PiiClearedAt</c>).</summary>
    private Task<string> DecisionAsync(Guid document) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce("PiiDecision", '-') || '|' || CASE WHEN "PiiClearedAt" IS NULL THEN 'not cleared' ELSE 'cleared' END
            FROM content."Documents" WHERE "Id" = $1
            """, document);

    private Task<Guid> DocumentAsync(SourceSeed seed, string path) =>
        Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."Documents" WHERE "SourceId" = $1 AND "Url" LIKE '%' || $2""",
            seed.SourceId, path);

    private Task<Guid> LiveSetAsync(Guid document) =>
        Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "LiveChunkSetId" FROM content."Documents" WHERE "Id" = $1""", document);

    private Task<string> StateAsync(Guid document) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT s."State" FROM content."ChunkSets" s JOIN content."Documents" d ON d."LiveChunkSetId" = s."Id" WHERE d."Id" = $1
            """, document);

    /// <summary>The document's searchable chunks: in its current set, not deleted.</summary>
    private Task<long> ServedChunksAsync(Guid document) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId"
            WHERE d."Id" = $1 AND c."DeletedAt" IS NULL
            """, document);

    private Task<string?> ReasonAsync(Guid runId, Guid document) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT "Reason" FROM content."RunItems" WHERE "RunId" = $1 AND "DocumentId" = $2 AND "Outcome" = 'updated'
            """, runId, document);

    private Task<Guid> LastRunAsync(SourceSeed seed) =>
        Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."Runs" WHERE "SourceId" = $1 ORDER BY "StartedAt" DESC LIMIT 1""", seed.SourceId);
}
