using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Security;
using Kalla.Pipelines.Processing;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Processing.Pii;
using Kalla.Worker.Tests.CommandJobs;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// <c>ChunkSets."PiiFlaggedAt"</c> (#175 part 4; processing design §9.5) on the test database through
/// <see cref="PiiLifecycle"/> and <see cref="PostgresChunkSetStore"/>: a flagged set gets the time of its event 5103, a
/// re-flag of the same set (swapped back after a clean set) raises the event again and keeps the first time, and a clean set
/// stays null. The same mark reopens the review (processing §9.5): a set flagged above the decided counts clears an
/// approve or a false positive, a covered set keeps it, a reject stays. The engine's fenced swap and the pending sweep are
/// covered in <see cref="PiiModeEngineTests"/>.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class PiiFlaggedAtTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeLogCollector _logs = new();
    private readonly FakeTimeProvider _clock = new(Start);

    [Fact]
    public async Task A_flagged_set_gets_its_flag_time_a_re_flag_keeps_the_first_and_a_clean_set_stays_null()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var store = new PostgresChunkSetStore(database.Database(RagDatabase.Worker));
            var lifecycle = new PiiLifecycle(store, LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(_logs))), _clock);
            var context = new PiiSwapContext(Classification.Public, seed.SourceId, null, PiiFlagRules.Default);

            var flagged = await WriteAsync(seed, document, new PiiCounts { Personnummer = 1 });
            (await lifecycle.SwapAsync(flagged, context, Ct)).ShouldBe(ChunkSetState.Held);
            (await FlaggedAtAsync(flagged)).ShouldBe(Start, "the time of the swap that raised event 5103");
            Events(flagged).ShouldBe(1);

            _clock.Advance(TimeSpan.FromHours(1));
            var clean = await WriteAsync(seed, document, new PiiCounts());
            (await lifecycle.SwapAsync(clean, context, Ct)).ShouldBe(ChunkSetState.Live);
            (await FlaggedAtAsync(clean)).ShouldBeNull("a set never flagged has no flag time");

            _clock.Advance(TimeSpan.FromHours(1));
            (await lifecycle.SwapAsync(flagged, context, Ct)).ShouldBe(ChunkSetState.Held, "swapped back: flagged again");
            Events(flagged).ShouldBe(2, "a new transition to flagged raises 5103 again");
            (await FlaggedAtAsync(flagged)).ShouldBe(Start, "a re-flag keeps the first flag time");
            (await store.GetAsync(flagged, Ct))!.PiiFlaggedAt.ShouldBe(Start);
            (await store.GetAsync(clean, Ct))!.PiiFlaggedAt.ShouldBeNull();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData(PiiDecisions.Approved, null)]
    [InlineData(PiiDecisions.FalsePositive, PiiTypes.Personnummer)]
    public async Task A_re_flag_above_the_decided_counts_reopens_the_review_and_a_covered_set_keeps_it(string decision, string? types)
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var (_, lifecycle, context) = Lifecycle(seed);
            await DecideAsync(document, decision, types, personnummer: 1);

            var covered = await WriteAsync(seed, document, new PiiCounts { Personnummer = 1 });
            (await lifecycle.SwapAsync(covered, context, Ct)).ShouldBe(ChunkSetState.Live, "no count above the decided ones: covered");
            (await DecisionAsync(document)).ShouldBe($"{decision}|{types ?? "-"}|admin-oid", "a covered set keeps the decision");

            var above = await WriteAsync(seed, document, new PiiCounts { Personnummer = 2 });
            (await lifecycle.SwapAsync(above, context, Ct)).ShouldBe(ChunkSetState.Held);
            (await DecisionAsync(document)).ShouldBe("-|-|admin-oid", "a re-flag above the decided counts reopens the review");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_re_flag_never_reopens_a_reject_and_touches_no_other_document()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        try
        {
            var rejected = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var neighbour = await CommandSeeds.DocumentAsync(database, seed, $"https://site.test/{Guid.NewGuid():N}");
            var (_, lifecycle, context) = Lifecycle(seed);
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "PiiDecision" = 'rejected', "PiiDecidedAt" = now(), "PiiDecidedBy" = 'admin-oid' WHERE "Id" = $1
                """, rejected);
            await DecideAsync(neighbour, PiiDecisions.Approved, null, personnummer: 1);

            var flagged = await WriteAsync(seed, rejected, new PiiCounts { Personnummer = 1 });
            (await lifecycle.SwapAsync(flagged, context, Ct)).ShouldBe(ChunkSetState.Held);
            Events(flagged).ShouldBe(1, "flagged: a reject has no clearance");
            (await DecisionAsync(rejected)).ShouldBe("rejected|-|admin-oid", "a reject is never reopened by a re-flag");
            (await DecisionAsync(neighbour)).ShouldBe("approved|-|admin-oid");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private (PostgresChunkSetStore Store, PiiLifecycle Lifecycle, PiiSwapContext Context) Lifecycle(SourceSeed seed)
    {
        var store = new PostgresChunkSetStore(database.Database(RagDatabase.Worker));
        var lifecycle = new PiiLifecycle(store, LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(_logs))), _clock);
        return (store, lifecycle, new PiiSwapContext(Classification.Public, seed.SourceId, null, PiiFlagRules.Default));
    }

    /// <summary>A decision as <c>clear-pii-flag</c> stores it: the clearance with the counts, the verdict, who and when.</summary>
    private Task DecideAsync(Guid document, string decision, string? types, int personnummer) =>
        Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Documents" SET "PiiClearedAt" = now(), "PiiClearedBy" = 'admin-oid', "PiiClearedCounts" = jsonb_build_object('personnummer', $2::int),
                "PiiDecision" = $3::text, "PiiDecidedAt" = now(), "PiiDecidedBy" = 'admin-oid', "PiiFalsePositiveTypes" = string_to_array($4::text, ',')
            WHERE "Id" = $1
            """, document, personnummer, decision, types ?? (object)DBNull.Value);

    private Task<string> DecisionAsync(Guid document) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce("PiiDecision", '-') || '|' || coalesce(array_to_string("PiiFalsePositiveTypes", ','), '-') || '|' || coalesce("PiiDecidedBy", '-')
            FROM content."Documents" WHERE "Id" = $1
            """, document);

    private int Events(Guid chunkSetId) =>
        _logs.GetSnapshot().Count(e => e.Category == SecurityEvents.Category && e.Id.Id == 5103 && e.Message.Contains(chunkSetId.ToString(), StringComparison.Ordinal));

    private async Task<DateTimeOffset?> FlaggedAtAsync(Guid chunkSetId)
    {
        var value = await Sql.ScalarAsync<DateTime?>(database.Connection(null), """SELECT "PiiFlaggedAt" FROM content."ChunkSets" WHERE "Id" = $1""", chunkSetId);
        return value is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null;
    }

    /// <summary>A <c>writing</c> set of the document with one chunk and <paramref name="counts"/> (flagged with a personnummer).</summary>
    private async Task<Guid> WriteAsync(SourceSeed seed, Guid document, PiiCounts counts)
    {
        var set = new ChunkSetRecord(Guid.CreateVersion7(), new ChunkSetKey(document, seed.VersionId, null, EngineKit.ProfileId, RandomNumberGenerator.GetBytes(32)),
            seed.Classification, seed.CollectionId, RandomNumberGenerator.GetBytes(32))
        {
            ChunkCount = 1,
            PiiCounts = counts,
            PiiFlagged = counts.Personnummer > 0,
        };
        var text = $"Text {Guid.NewGuid():N}";
        var chunk = new ChunkRecord(Guid.CreateVersion7(), set.Id, document, seed.CollectionId, seed.Classification, 0, new ChunkDraft
        {
            Ordinal = 0, Prefix = "x", HeadingPath = "x", Text = text, SearchText = text, OverlapChars = 0, TextHash = ProcessingJson.Sha256Hex(text),
            TokenCount = 4, DocumentType = "page",
        }, EngineKit.ProfileId, new float[EngineKit.Dimensions]) { DeletedAt = _clock.GetUtcNow() };
        await new IndexWriter(database.Database(RagDatabase.Worker)).WriteInvisibleAsync(set, [chunk], Ct);
        return set.Id;
    }
}
