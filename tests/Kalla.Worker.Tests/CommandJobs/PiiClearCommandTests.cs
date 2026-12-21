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
/// <c>clear-pii-flag</c> (P1b item 8; processing design §9.5, engine design §14): the clearance is recorded with the held
/// set's counts and the held set becomes searchable (state <c>live</c>, its chunks' <c>DeletedAt</c> cleared) and nothing
/// else changes; each verdict is stored as the document's decision (a false positive with its types, which it needs); without a held set only the clearance is recorded; unknown and deleted documents are refused; a job that
/// lost its lease releases nothing.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class PiiClearCommandTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const string Admin = "admin-oid";

    private static readonly PiiCounts Flagged = new() { Personnummer = 1, Email = 2 };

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

    [Fact]
    public async Task Clearing_releases_the_held_set_to_searchable_and_changes_nothing_else()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var old = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live, earlier: true);
            var held = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Held, Flagged, chunks: 3);
            var neighbour = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var neighbourHeld = await CommandSeeds.SetAsync(database, seed, neighbour, ChunkSetStates.Held, Flagged);
            (await CommandSeeds.VisibleChunksAsync(database, held)).ShouldBe(0);
            var before = await SnapshotAsync(seed, document);

            var clear = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId, Classification.Public);

            clear.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, clear.Job.Id)).GetProperty("releasedChunkSetId").GetGuid().ShouldBe(held);
            (await CommandSeeds.SetStateAsync(database, held)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, held)).ShouldBe(3);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "PiiClearedBy" || '|' || ("PiiClearedCounts" ->> 'personnummer') || '|' || ("PiiClearedCounts" ->> 'email') || '|' || ("PiiClearedAt" IS NOT NULL)::text
                FROM content."Documents" WHERE "Id" = $1
                """, document)).ShouldBe($"{Admin}|1|2|true");
            (await Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "PiiFlagged" FROM content."ChunkSets" WHERE "Id" = $1""", held))
                .ShouldBeTrue("flag and counts stay on the set");
            (await CommandSeeds.SetStateAsync(database, old)).ShouldBe(ChunkSetStates.Superseded);
            (await CommandSeeds.VisibleChunksAsync(database, old)).ShouldBe(0);
            (await CommandSeeds.SetStateAsync(database, neighbourHeld)).ShouldBe(ChunkSetStates.Held);
            (await CommandSeeds.VisibleChunksAsync(database, neighbourHeld)).ShouldBe(0);
            (await SnapshotAsync(seed, document)).ShouldBe(before, "no other document, set or job changed");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Without_a_held_set_the_clearance_is_recorded_and_wrong_documents_are_refused()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var live = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live);
            var deleted = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "DeletedAt" = now() WHERE "Id" = $1""", deleted);

            var clear = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId, Classification.Public);

            clear.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, clear.Job.Id)).TryGetProperty("releasedChunkSetId", out _).ShouldBeFalse();
            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "PiiClearedBy" FROM content."Documents" WHERE "Id" = $1""", document)).ShouldBe(Admin);
            (await CommandSeeds.VisibleChunksAsync(database, live)).ShouldBe(2);
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = Guid.NewGuid(), DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(ClearPiiFlagHandler.DocumentUnknown));
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = deleted, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(ClearPiiFlagHandler.DocumentDeleted));
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = "", DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Each_verdict_is_stored_as_the_decision_beside_the_clearance_and_a_false_positive_needs_its_types()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var approved = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var approvedSet = await CommandSeeds.SetAsync(database, seed, approved, ChunkSetStates.Held, Flagged);
            var wrong = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var wrongSet = await CommandSeeds.SetAsync(database, seed, wrong, ChunkSetStates.Held, Flagged);

            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = approved, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
                Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            (await _runner.RunAsync(new ClearPiiFlagCommand
            {
                DocumentId = wrong, DecidedBy = "other-oid", DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.FalsePositive, FalsePositiveTypes = [PiiTypes.Email, PiiTypes.Personnummer],
            }, seed.DepartmentId, Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();

            (await DecisionAsync(approved)).ShouldBe($"approved|-|{Admin}|same time as the clearance|1");
            (await DecisionAsync(wrong)).ShouldBe("false_positive|email,personnummer|other-oid|same time as the clearance|1");
            (await CommandSeeds.SetStateAsync(database, approvedSet)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.SetStateAsync(database, wrongSet)).ShouldBe(ChunkSetStates.Live, "a false positive clears as an approve does");

            // A later approve of the false positive replaces its decision and drops its types.
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = wrong, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId,
                Classification.Public)).Result.ShouldBeOfType<JobResult.Committed>();
            (await DecisionAsync(wrong)).ShouldBe($"approved|-|{Admin}|same time as the clearance|1");

            // The contract refuses a false positive without its types, and an approve with types.
            var held = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var heldSet = await CommandSeeds.SetAsync(database, seed, held, ChunkSetStates.Held, Flagged);
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = held, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.FalsePositive }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = held, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.FalsePositive, FalsePositiveTypes = [] },
                seed.DepartmentId)).Result.ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = held, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved, FalsePositiveTypes = [PiiTypes.Email] },
                seed.DepartmentId)).Result.ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));
            (await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = held, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Rejected }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload), "a reject is not a clear");
            (await DecisionAsync(held)).ShouldBe("-|-|-|not cleared|0");
            (await CommandSeeds.SetStateAsync(database, heldSet)).ShouldBe(ChunkSetStates.Held);

            // The database refuses a false positive with no types, null or empty, and types beside any other decision.
            foreach (var (decision, types) in new[] { ("'false_positive'", "NULL"), ("'false_positive'", "'{}'::text[]"), ("'approved'", "ARRAY['email']"), ("NULL", "ARRAY['email']") })
            {
                var refused = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(database.Connection(null),
                    $"""UPDATE content."Documents" SET "PiiDecision" = {decision}, "PiiFalsePositiveTypes" = {types} WHERE "Id" = $1""", held));
                refused.ConstraintName.ShouldBe("CK_Documents_PiiFalsePositiveTypes", $"{decision} with {types}");
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_clear_that_waits_for_a_swap_releases_the_held_set_the_swap_moved_in()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var old = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Live);
            var next = await CommandSeeds.WrittenSetAsync(database, seed, document, new PiiCounts { Personnummer = 1 }, chunks: 3, earlier: true); // another version
            var job = await _runner.LeaseAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved },
                seed.DepartmentId, Classification.Public);

            // A swap holds the document's row: the new set is held and LiveChunkSetId points at it, not yet committed.
            await using var connection = new NpgsqlConnection(database.Connection(null));
            await connection.OpenAsync(Ct);
            await using var swap = await connection.BeginTransactionAsync(Ct);
            await IndexWriter.SwapInAsync(connection, swap, document, next, ChunkSetStates.Held, seed.VersionId, DateTimeOffset.UtcNow, Ct);
            var clear = _runner.RunAsync(job);
            await CommandSeeds.WaitForLockWaitAsync(database);
            await swap.CommitAsync(Ct);

            (await clear).ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, job.Id)).GetProperty("releasedChunkSetId").GetGuid().ShouldBe(next, "the set the swap moved in, read after the wait");
            (await CommandSeeds.SetStateAsync(database, next)).ShouldBe(ChunkSetStates.Live);
            (await CommandSeeds.VisibleChunksAsync(database, next)).ShouldBe(3);
            (await CommandSeeds.SetStateAsync(database, old)).ShouldBe(ChunkSetStates.Superseded);
            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "PiiClearedCounts" ->> 'personnummer' FROM content."Documents" WHERE "Id" = $1""", document))
                .ShouldBe("1", "the clearance takes the new set's counts");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_clearance_whose_lease_was_lost_keeps_the_set_held_and_its_retry_releases_it()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var held = await CommandSeeds.SetAsync(database, seed, document, ChunkSetStates.Held, Flagged);
            var job = await _runner.LeaseAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId, Classification.Public);
            await _runner.StealLeaseAsync(job.Id);

            (await _runner.RunAsync(job)).ShouldBeOfType<JobResult.Success>();
            (await CommandSeeds.SetStateAsync(database, held)).ShouldBe(ChunkSetStates.Held);
            (await CommandSeeds.VisibleChunksAsync(database, held)).ShouldBe(0);
            (await Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "PiiClearedAt" IS NULL FROM content."Documents" WHERE "Id" = $1""", document)).ShouldBeTrue();

            var retry = await _runner.RunAsync(new ClearPiiFlagCommand { DocumentId = document, DecidedBy = Admin, DecidedAt = DateTimeOffset.UtcNow, Verdict = PiiDecisions.Approved }, seed.DepartmentId, Classification.Public);
            retry.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.VisibleChunksAsync(database, held)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>Decision, false-positive types, who decided, whether it was stamped with the clearance, and the cleared personnummer count.</summary>
    private Task<string> DecisionAsync(Guid document) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce("PiiDecision", '-') || '|' || coalesce(array_to_string("PiiFalsePositiveTypes", ','), '-') || '|' || coalesce("PiiDecidedBy", '-')
                || '|' || CASE WHEN "PiiClearedAt" IS NULL THEN 'not cleared' WHEN "PiiDecidedAt" = "PiiClearedAt" AND "PiiDecidedBy" = "PiiClearedBy"
                               THEN 'same time as the clearance' ELSE 'apart' END
                || '|' || coalesce("PiiClearedCounts" ->> 'personnummer', '0')
            FROM content."Documents" WHERE "Id" = $1
            """, document);

    /// <summary>Every document, set and chunk of the source except <paramref name="cleared"/>'s, and the non-command jobs.</summary>
    private Task<string> SnapshotAsync(SourceSeed seed, Guid cleared) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce((SELECT string_agg(d."Id"::text || coalesce(d."PiiClearedBy", '-') || coalesce(d."LiveChunkSetId"::text, '-') || coalesce(d."HeldBy", '-'), ',' ORDER BY d."Id")
                             FROM content."Documents" d WHERE d."SourceId" = $1 AND d."Id" <> $2), '')
                || '#' || coalesce((SELECT string_agg(s."Id"::text || s."State" || (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = s."Id" AND c."DeletedAt" IS NULL)::text, ',' ORDER BY s."Id")
                             FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId" WHERE d."SourceId" = $1 AND d."Id" <> $2), '')
                || '#' || (SELECT count(*) FROM content."Jobs" WHERE "Class" <> 'command')::text
            """, seed.SourceId, cleared);
}
