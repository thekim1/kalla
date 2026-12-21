using System.Text.Json;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Persistence;

namespace Kalla.Worker.Commands;

/// <summary>
/// <c>reject-pii-document</c> (processing design §9.5; engine design §14 rule 3): a person's decision that the document must
/// not be served. With the job, the decision is recorded (<c>Documents.PiiDecision = rejected</c>, <c>PiiDecidedAt</c>,
/// <c>PiiDecidedBy</c>), the clearance is dropped (<c>PiiClearedAt</c>, <c>PiiClearedBy</c>, <c>PiiClearedCounts</c> and
/// <c>PiiFalsePositiveTypes</c> NULL: a rejected document is never read as cleared), and a <c>live</c> current set is moved
/// to <c>held</c> with its chunks' <c>DeletedAt</c> set, in every collection: fail-closed. Every later set, and a kept set
/// swapped back, goes in <c>held</c> at its swap until a <c>clear-pii-flag</c> undoes the reject. The document's row is
/// locked first, as the swap's fence locks it, so a swap in flight either commits before and is held here, or reads the
/// reject. The reason and audit event 6001 <c>pii.reject</c> are the admin's. Result <see cref="RejectPiiDocumentResult"/>.
/// </summary>
internal sealed class RejectPiiDocumentHandler(JobDatabase database, IJobQueue queue, TimeProvider time) : ICommandHandler
{
    public const string DocumentUnknown = "document.unknown";
    public const string DocumentDeleted = "document.deleted";

    private const string DocumentSql = """
        SELECT d."DeletedAt" IS NOT NULL, s."Id", s."State"
        FROM content."Documents" d LEFT JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId"
        WHERE d."Id" = $1
        FOR UPDATE OF d
        """;

    private const string RejectSql = """
        UPDATE content."Documents"
        SET "PiiDecision" = 'rejected', "PiiDecidedAt" = $2, "PiiDecidedBy" = $3, "PiiFalsePositiveTypes" = NULL,
            "PiiClearedAt" = NULL, "PiiClearedBy" = NULL, "PiiClearedCounts" = NULL
        WHERE "Id" = $1
        """;

    public string Kind => CommandKinds.RejectPiiDocument;

    public async Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (CommandPayload.Read<RejectPiiDocumentCommand>(payload) is not { } reject)
        {
            return new JobResult.FatalError(CommandJobHandler.InvalidPayload);
        }

        var now = time.GetUtcNow();
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        bool deleted;
        Guid? setId;
        string? state;
        await using (var command = new NpgsqlCommand(DocumentSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(reject.DocumentId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new JobResult.FatalError(DocumentUnknown);
            }

            deleted = reader.GetBoolean(0);
            setId = Db.Nullable<Guid>(reader, 1);
            state = Db.String(reader, 2);
        }

        if (deleted)
        {
            return new JobResult.FatalError(DocumentDeleted);
        }

        await CommandCommit.ExecuteAsync(commit, RejectSql, cancellationToken, Db.P(reject.DocumentId), Db.P(now.ToUniversalTime()), Db.P(reject.DecidedBy));
        Guid? heldSet = null;
        if (state == ChunkSetState.Live && setId is { } live)
        {
            await IndexWriter.SetStateAsync(commit.Connection, commit.Transaction, live, ChunkSetState.Held, now, cancellationToken);
            heldSet = live;
        }

        return await CommandCommit.CompleteAsync(commit, queue, context.Job, new RejectPiiDocumentResult { HeldChunkSetId = heldSet }, cancellationToken);
    }
}
