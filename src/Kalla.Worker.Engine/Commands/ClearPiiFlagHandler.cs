using System.Text.Json;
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
/// later sets. The document's row is locked before its set is read (<see cref="PiiDecisionDocument"/>), and a command made
/// before the document's last decision (<c>PiiDecidedAt</c>) is stale and changes nothing: the queue does not keep a
/// document's decisions in order. The reason and audit event 6001 <c>pii.clear</c> are the admin's; the payload's schema requires the types of a
/// false positive and refuses them for an approve. Result <see cref="ClearPiiFlagResult"/>.
/// </summary>
internal sealed class ClearPiiFlagHandler(JobDatabase database, IJobQueue queue, TimeProvider time) : ICommandHandler
{
    public const string DocumentUnknown = "document.unknown";
    public const string DocumentDeleted = "document.deleted";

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
        if (await PiiDecisionDocument.LockAsync(commit, clear.DocumentId, cancellationToken) is not { } document)
        {
            return new JobResult.FatalError(DocumentUnknown);
        }

        if (document.Deleted)
        {
            return new JobResult.FatalError(DocumentDeleted);
        }

        if (document.IsNewerThan(clear.DecidedAt))
        {
            return await CommandCommit.CompleteAsync(commit, queue, context.Job, new ClearPiiFlagResult { Stale = true }, cancellationToken);
        }

        await CommandCommit.ExecuteAsync(commit, ClearanceSql, cancellationToken,
            Db.P(clear.DocumentId), Db.P(PiiDecisionDocument.Stored(clear.DecidedAt)), Db.P(clear.DecidedBy),
            Db.P(document.SetPiiCounts ?? ContractJson.Serialize(new PiiCounts())), Db.P(clear.Verdict), Db.P(clear.FalsePositiveTypes?.ToArray()));
        Guid? released = null;
        if (document.SetState == ChunkSetState.Held && document.SetId is { } held)
        {
            await IndexWriter.SetStateAsync(commit.Connection, commit.Transaction, held, ChunkSetState.Live, now, cancellationToken);
            released = held;
        }

        return await CommandCommit.CompleteAsync(commit, queue, context.Job, new ClearPiiFlagResult { ReleasedChunkSetId = released }, cancellationToken);
    }
}
