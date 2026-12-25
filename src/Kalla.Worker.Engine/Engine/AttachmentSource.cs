using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// The <c>fetch</c> of an e-mail attachment's child document (connectors design §10 step 3): the attachment intake on the
/// stored part (own ClamAV scan, sniff, the type check of §9.2), then the source's pipeline from the first stage after the
/// fetch, exactly as an uploaded file of that type, with its own run item in the run that processed its e-mail. A child
/// that is gone (its e-mail deleted or replaced without it since the job was queued) ends without effect. One whose source has another
/// level moves as an uploaded file does (<see cref="FileLevels"/>).
/// </summary>
internal sealed class AttachmentSource(AttachmentIntake intake, DocumentStore documents, FileLevels levels, JobDatabase database)
{
    private const string ChildSql = """
        SELECT c."CanonicalIdentity", p."Partitioned" FROM content."Documents" c JOIN content."Documents" p ON p."Id" = c."ParentDocumentId"
         WHERE c."Id" = $1 AND c."SourceId" = $2 AND c."IdentityKind" = 'attachment' AND p."DeletedAt" IS NULL
        """;

    private const string FindingSql = """
        SELECT "Signature" FROM content."QuarantinedFiles" WHERE "SourceId" = $1 AND "Sha256" = $2 ORDER BY "DetectedAt" DESC LIMIT 1
        """;

    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job,
        CancellationToken cancellationToken)
    {
        var attachment = payload.Attachment ?? throw new ArgumentException("An attachment fetch carries its attachment.", nameof(payload));
        string identity;
        bool partitioned;
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(ChildSql, connection) { Parameters = { Db.P(attachment.DocumentId), Db.P(source.SourceId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new JobResult.Success();
            }

            (identity, partitioned) = (reader.GetString(0), reader.GetBoolean(1));
        }

        // Where the e-mail is, which stored the part there: one whose source was closed after it was fetched is still in the shared part.
        var place = new RawPlace(source.Classification, partitioned ? source.SourceId : null);

        // At a new level of the source (engine design §15): a part the document answers with is stored there and not scanned again, and a
        // finding of the same bytes stands. A new upload of the e-mail, a reprocess and a retry ask the scanner again.
        var document = await levels.OfAsync(await documents.GetAsync(attachment.DocumentId, cancellationToken), source.Classification, partitioned, cancellationToken);
        var sha = Convert.FromHexString(attachment.Sha256);
        var stands = document.Behind && document.Has(sha) && document.AnswersWith(sha);
        var finding = !stands && run is { Kind: RunKinds.Sync, Trigger: not RunTriggers.Upload } ? await FindingAsync(source.SourceId, sha, cancellationToken) : null;
        var bytes = new FileBytes(
            (version, mediaType) => intake.StoreAsync(place, identity, Convert.ToHexStringLower(version), attachment.Name, mediaType, cancellationToken),
            async version =>
            {
                var stored = await intake.StoreAsync(place, identity, Convert.ToHexStringLower(version), attachment.Name, null, cancellationToken);
                return stored is FetchOutcome.Content
                    ? await intake.FetchAsync(source.SourceId, place, identity, Convert.ToHexStringLower(version), attachment.Name, null, cancellationToken)
                    : stored;
            });
        var outcome = stands || finding is not null
            ? await bytes.StoreAsync(sha, document.Row?.MediaType)
            : await intake.FetchAsync(source.SourceId, place, identity, attachment.Sha256, attachment.Name, attachment.MediaTypeDeclared, cancellationToken);
        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Attachment, identity, null) {
            DisplayName = attachment.Name, ContentHash = sha, Partitioned = partitioned,
        };
        return await levels.HandleAsync(fetch, outcome, finding, document, bytes, cancellationToken);
    }

    /// <summary>The reason of the newest finding of these bytes in the source that is still kept.</summary>
    private async Task<string?> FindingAsync(Guid sourceId, byte[] sha256, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(FindingSql, connection) { Parameters = { Db.P(sourceId), Db.P(sha256) } };
        return await command.ExecuteScalarAsync(cancellationToken) is string signature ? AttachmentIntake.FindingReason(signature) : null;
    }
}
