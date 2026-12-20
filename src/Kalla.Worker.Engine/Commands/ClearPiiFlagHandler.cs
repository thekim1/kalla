using System.Text.Json;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Processing;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Persistence;

namespace Kalla.Worker.Commands;

/// <summary>
/// <c>clear-pii-flag</c> (processing design §9.5; engine design §14): a person's decision on the document. With the job, the
/// decision is recorded (<c>Documents.PiiDecision</c> = the verdict, <c>PiiDecidedAt</c>, <c>PiiDecidedBy</c>, a false
/// positive's <c>PiiFalsePositiveTypes</c>), and so is the clearance (<c>Documents.PiiClearedAt</c>, <c>PiiClearedBy</c>,
/// <c>PiiClearedCounts</c> = the current set's <c>PiiCounts</c>), and a <c>held</c> current set is released to <c>live</c> with its chunks' <c>DeletedAt</c> cleared,
/// without re-processing; flag and counts stay on the set. Without a held set the clearance is still recorded and covers
/// later sets. The reason and audit event 6001 <c>pii.clear</c> are the admin's; the payload's schema requires the types of a
/// false positive and refuses them for an approve. Result <see cref="ClearPiiFlagResult"/>.
/// </summary>
internal sealed class ClearPiiFlagHandler(JobDatabase database, IJobQueue queue, TimeProvider time) : ICommandHandler
{
    public const string DocumentUnknown = "document.unknown";
    public const string DocumentDeleted = "document.deleted";

    private const string DocumentSql = """
        SELECT d."DeletedAt" IS NOT NULL, s."Id", s."State", s."PiiCounts"::text
        FROM content."Documents" d LEFT JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId"
        WHERE d."Id" = $1
        FOR UPDATE OF d
        """;

    private const string ClearanceSql = """
        UPDATE content."Documents"
        SET "PiiClearedAt" = $2, "PiiClearedBy" = $3, "PiiClearedCounts" = $4::jsonb,
            "PiiDecision" = $5, "PiiDecidedAt" = $2, "PiiDecidedBy" = $3, "PiiFalsePositiveTypes" = $6
        WHERE "Id" = $1
        """;

    public string Kind => CommandKinds.ClearPiiFlag;

    public async Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (CommandPayload.Read<ClearPiiFlagCommand>(payload) is not { } clear)
        {
            return new JobResult.FatalError(CommandJobHandler.InvalidPayload);
        }

        var now = time.GetUtcNow();
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        bool deleted;
        Guid? setId;
        string? state;
        string? counts;
        await using (var command = new NpgsqlCommand(DocumentSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(clear.DocumentId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new JobResult.FatalError(DocumentUnknown);
            }

            deleted = reader.GetBoolean(0);
            setId = Db.Nullable<Guid>(reader, 1);
            state = Db.String(reader, 2);
            counts = Db.String(reader, 3);
        }

        if (deleted)
        {
            return new JobResult.FatalError(DocumentDeleted);
        }

        await CommandCommit.ExecuteAsync(commit, ClearanceSql, cancellationToken,
            Db.P(clear.DocumentId), Db.P(now.ToUniversalTime()), Db.P(clear.DecidedBy), Db.P(counts ?? ContractJson.Serialize(new PiiCounts())),
            Db.P(clear.Verdict), Db.P(clear.FalsePositiveTypes?.ToArray()));
        Guid? released = null;
        if (state == ChunkSetState.Held && setId is { } held)
        {
            await IndexWriter.SetStateAsync(commit.Connection, commit.Transaction, held, ChunkSetState.Live, now, cancellationToken);
            released = held;
        }

        return await CommandCommit.CompleteAsync(commit, queue, context.Job, new ClearPiiFlagResult { ReleasedChunkSetId = released }, cancellationToken);
    }
}
