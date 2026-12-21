using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Processing;
using Kalla.Worker.Commands;
using Kalla.Worker.Jobs;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.CommandJobs;

/// <summary>
/// <c>reject-pii-document</c> (K-34; processing design §9.5, engine design §14 rule 3): the decision is recorded and the
/// clearance dropped, so a document that was cleared before reads as not cleared; the live set is held at once (state
/// <c>held</c>, its chunks' <c>DeletedAt</c> set), in a <c>public</c> and in an <c>internal</c> collection alike, and
/// nothing else changes; a clear undoes it although no set is flagged; unknown and deleted documents are refused; a job
/// that lost its lease holds nothing.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class PiiRejectCommandTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const string Admin = "admin-oid";

    private CommandRunner _runner = null!;

    public override async ValueTask InitializeAsync()
    {
        // After the reset: it disposes the data sources the runner's queue and database use.
        await base.InitializeAsync();
        _runner = new CommandRunner(database);
    }

    public override async ValueTask DisposeAsync()
    {
        await _runner.DisposeAsync();
        await base.DisposeAsync();
    }

    [Theory]
    [InlineData(Classification.Public)]
    [InlineData(Classification.Internal)]
    public async Task A_reject_holds_the_live_set_at_once_in_any_collection_and_changes_nothing_else(string level)
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], level);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var old = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live, earlier: true);
            var live = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live, chunks: 3);
            var neighbour = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var neighbourLive = await CommandSeeds.SetAsync(database, seed, neighbour, ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, live)).ShouldBe(3);

            var reject = await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin }, seed.DepartmentId, level);

            reject.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, reject.Job.Id)).GetProperty("heldChunkSetId").GetGuid().ShouldBe(live);
            (await CommandSeeds.SetStateAsync(database, live)).ShouldBe(ChunkSetStates.Held, $"held in a {level} collection too");
            (await CommandSeeds.VisibleChunksAsync(database, live)).ShouldBe(0, "the document's content stops being served at once");
            (await DecisionAsync(document)).ShouldBe($"rejected|{Admin}|not cleared");
            (await CommandSeeds.SetStateAsync(database, old)).ShouldBe(ChunkSetStates.Superseded);
            (await CommandSeeds.VisibleChunksAsync(database, old)).ShouldBe(0);
            (await CommandSeeds.SetStateAsync(database, neighbourLive)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, neighbourLive)).ShouldBe(2, "no other document changes");

            // A second reject (the dedup key is per document) finds the set held already and holds nothing new.
            var again = await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "other-oid" }, seed.DepartmentId, level);
            again.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, again.Job.Id)).TryGetProperty("heldChunkSetId", out _).ShouldBeFalse();
            (await DecisionAsync(document)).ShouldBe("rejected|other-oid|not cleared");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_rejected_document_that_was_cleared_before_reads_as_not_cleared_and_a_clear_undoes_the_reject()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var set = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Held, new PiiCounts { Personnummer = 1 });
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, Verdict = PiiDecisions.FalsePositive, FalsePositiveTypes = [PiiTypes.Personnummer] },
                seed.DepartmentId, Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            (await DecisionAsync(document)).ShouldBe($"false_positive|{Admin}|cleared");
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Live);

            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "other-oid" }, seed.DepartmentId, Classification.Public))
                .Result.ShouldBeOfType<JobResult.Committed>();

            (await DecisionAsync(document)).ShouldBe("rejected|other-oid|not cleared", "PiiCleared* are NULL: a rejected document is never read as cleared");
            (await Sql.ScalarAsync<bool>(database.Connection(null), """
                SELECT "PiiClearedBy" IS NULL AND "PiiClearedCounts" IS NULL AND "PiiFalsePositiveTypes" IS NULL FROM content."Documents" WHERE "Id" = $1
                """, document)).ShouldBeTrue("the false positive's types go with it");
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Held);
            (await CommandSeeds.VisibleChunksAsync(database, set)).ShouldBe(0);

            // The undo: an approve releases the held set and records the clearance.
            var clear = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
                Classification.Public);
            clear.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, clear.Job.Id)).GetProperty("releasedChunkSetId").GetGuid().ShouldBe(set);
            (await DecisionAsync(document)).ShouldBe($"approved|{Admin}|cleared");
            (await CommandSeeds.VisibleChunksAsync(database, set)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_clear_undoes_a_reject_in_an_internal_collection_where_no_set_is_flagged()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Internal);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var set = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live);
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin }, seed.DepartmentId, Classification.Internal))
                .Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Held);

            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
                Classification.Internal)).Result.ShouldBeOfType<JobResult.Committed>();

            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, set)).ShouldBe(2);
            (await DecisionAsync(document)).ShouldBe($"approved|{Admin}|cleared");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Unknown_and_deleted_documents_are_refused_and_a_lost_lease_holds_nothing()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var live = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live);
            var deleted = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "DeletedAt" = now() WHERE "Id" = $1""", deleted);

            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = Guid.NewGuid(), DecidedBy = Admin }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(RejectPiiDocumentHandler.DocumentUnknown));
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = deleted, DecidedBy = Admin }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(RejectPiiDocumentHandler.DocumentDeleted));
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "" }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));

            var job = await _runner.LeaseAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin }, seed.DepartmentId, Classification.Public);
            await _runner.StealLeaseAsync(job.Id);
            (await _runner.RunAsync(job)).ShouldBeOfType<JobResult.Success>();
            (await CommandSeeds.SetStateAsync(database, live)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, live)).ShouldBe(2);
            (await DecisionAsync(document)).ShouldBe("-|-|not cleared");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>Decision, who decided and whether the document reads as cleared (<c>PiiClearedAt</c>).</summary>
    private Task<string> DecisionAsync(Guid document) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce("PiiDecision", '-') || '|' || coalesce("PiiDecidedBy", '-') || '|' || CASE WHEN "PiiClearedAt" IS NULL THEN 'not cleared' ELSE 'cleared' END
            FROM content."Documents" WHERE "Id" = $1
            """, document);
}
