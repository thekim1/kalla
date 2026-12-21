using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Processing;
using Kalla.Worker.Commands;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Tests.Engine;
using Npgsql;

namespace Kalla.Worker.Tests.CommandJobs;

/// <summary>
/// <c>reject-pii-document</c> (K-34; processing design §9.5, engine design §14 rule 3): the decision is recorded and the
/// clearance dropped, so a document that was cleared before reads as not cleared; the live set is held at once (state
/// <c>held</c>, its chunks' <c>DeletedAt</c> set), in a <c>public</c> and in an <c>internal</c> collection alike, and
/// nothing else changes; a clear undoes it although no set is flagged; a reject that waits for a swap holds the set the swap
/// moved in; a decision made before the recorded one is stale; unknown and deleted documents are refused; a job that lost its
/// lease holds nothing.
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

            var reject = await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId, level);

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
            var again = await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "other-oid", DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId, level);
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
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.FalsePositive, FalsePositiveTypes = [PiiTypes.Personnummer] },
                seed.DepartmentId, Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            (await DecisionAsync(document)).ShouldBe($"false_positive|{Admin}|cleared");
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Live);

            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "other-oid", DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId, Classification.Public))
                .Result.ShouldBeOfType<JobResult.Committed>();

            (await DecisionAsync(document)).ShouldBe("rejected|other-oid|not cleared", "PiiCleared* are NULL: a rejected document is never read as cleared");
            (await Sql.ScalarAsync<bool>(database.Connection(null), """
                SELECT "PiiClearedBy" IS NULL AND "PiiClearedCounts" IS NULL AND "PiiFalsePositiveTypes" IS NULL FROM content."Documents" WHERE "Id" = $1
                """, document)).ShouldBeTrue("the false positive's types go with it");
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Held);
            (await CommandSeeds.VisibleChunksAsync(database, set)).ShouldBe(0);

            // The undo: an approve releases the held set and records the clearance.
            var clear = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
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
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId, Classification.Internal))
                .Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.SetStateAsync(database, set)).ShouldBe(ChunkSetStates.Held);

            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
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
    public async Task A_reject_that_waits_for_a_swap_holds_the_set_the_swap_moved_in()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var old = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live);
            var next = await CommandSeeds.WrittenSetAsync(database, seed, document, chunks: 3, earlier: true); // another version: its own key
            var job = await _runner.LeaseAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow },
                seed.DepartmentId, Classification.Public);

            // A swap holds the document's row: the new set is live and LiveChunkSetId points at it, not yet committed.
            await using var connection = new NpgsqlConnection(database.Connection(null));
            await connection.OpenAsync(Ct);
            await using var swap = await connection.BeginTransactionAsync(Ct);
            await IndexWriter.SwapInAsync(connection, swap, document, next, ChunkSetStates.Live, seed.VersionId, DateTimeOffset.UtcNow, Ct);
            var reject = _runner.RunAsync(job);
            await CommandSeeds.WaitForLockWaitAsync(database);
            await swap.CommitAsync(Ct);

            (await reject).ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, job.Id)).GetProperty("heldChunkSetId").GetGuid().ShouldBe(next, "the set the swap moved in, read after the wait");
            (await CommandSeeds.SetStateAsync(database, next)).ShouldBe(ChunkSetStates.Held);
            (await CommandSeeds.VisibleChunksAsync(database, next)).ShouldBe(0);
            (await CommandSeeds.SetStateAsync(database, old)).ShouldBe(ChunkSetStates.Superseded);
            (await DecisionAsync(document)).ShouldBe($"rejected|{Admin}|not cleared");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_decision_made_before_the_recorded_one_is_stale_and_changes_nothing_while_a_retry_of_the_last_one_runs()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var first = DateTimeOffset.UtcNow.AddMinutes(-2);
            var second = first.AddMinutes(1);

            // An approve, then a reject a minute later; the queue runs the reject first: the approve is stale.
            var rejected = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var rejectedSet = await CommandSeeds.SetAsync(database, seed, rejected, ChunkSetStates.Live);
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = rejected, DecidedBy = "other-oid", DecidedAt = second }, seed.DepartmentId,
                Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            var staleClear = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = rejected, DecidedBy = Admin, DecidedAt = first, Verdict = PiiDecisions.Approved },
                seed.DepartmentId, Classification.Public);
            staleClear.Result.ShouldBeOfType<JobResult.Committed>();
            var clearResult = await CommandSeeds.ResultAsync(database, staleClear.Job.Id);
            clearResult.GetProperty("stale").GetBoolean().ShouldBeTrue();
            clearResult.TryGetProperty("releasedChunkSetId", out _).ShouldBeFalse();
            (await CommandSeeds.SetStateAsync(database, rejectedSet)).ShouldBe(ChunkSetStates.Held, "an older approve never releases a later reject");
            (await DecisionAsync(rejected)).ShouldBe("rejected|other-oid|not cleared");

            // A reject, then an approve a minute later; the queue runs the approve first: the reject is stale.
            var approved = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var approvedSet = await CommandSeeds.SetAsync(database, seed, approved, ChunkSetStates.Held, new PiiCounts { Personnummer = 1 });
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = approved, DecidedBy = Admin, DecidedAt = second, Verdict = PiiDecisions.Approved },
                seed.DepartmentId, Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            var staleReject = await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = approved, DecidedBy = "other-oid", DecidedAt = first }, seed.DepartmentId,
                Classification.Public);
            staleReject.Result.ShouldBeOfType<JobResult.Committed>();
            var rejectResult = await CommandSeeds.ResultAsync(database, staleReject.Job.Id);
            rejectResult.GetProperty("stale").GetBoolean().ShouldBeTrue();
            rejectResult.TryGetProperty("heldChunkSetId", out _).ShouldBeFalse();
            (await CommandSeeds.SetStateAsync(database, approvedSet)).ShouldBe(ChunkSetStates.Live);
            (await DecisionAsync(approved)).ShouldBe($"approved|{Admin}|cleared");

            // A retry of the command that decided last (the same time) is not stale.
            var retry = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = approved, DecidedBy = Admin, DecidedAt = second, Verdict = PiiDecisions.Approved },
                seed.DepartmentId, Classification.Public);
            (await CommandSeeds.ResultAsync(database, retry.Job.Id)).TryGetProperty("stale", out _).ShouldBeFalse();
            (await Sql.ScalarAsync<DateTime>(database.Connection(null), """SELECT "PiiDecidedAt" FROM content."Documents" WHERE "Id" = $1""", approved))
                .ShouldBe(PiiDecisionDocument.Stored(second).UtcDateTime, "the decision's time is the admin's, not the worker's");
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

            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = Guid.NewGuid(), DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(RejectPiiDocumentHandler.DocumentUnknown));
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = deleted, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(RejectPiiDocumentHandler.DocumentDeleted));
            (await _runner.RunAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = "", DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));

            var job = await _runner.LeaseAsync(new RejectPiiDocumentCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow }, seed.DepartmentId, Classification.Public);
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
