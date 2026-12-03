using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// The <c>fetch</c> of an e-mail attachment's child document (connectors design §10 step 3): the attachment intake on the
/// stored part (own ClamAV scan, sniff, the type check of §9.2), then the source's pipeline from the first stage after the
/// fetch, exactly as an uploaded file of that type, with its own run item in the run that processed its e-mail. A child
/// that is gone (its e-mail deleted or replaced without it since the job was queued) ends without effect.
/// </summary>
internal sealed class AttachmentSource(AttachmentIntake intake, DocumentIngest ingest, JobDatabase database)
{
    private const string ChildSql = """
        SELECT c."CanonicalIdentity" FROM content."Documents" c JOIN content."Documents" p ON p."Id" = c."ParentDocumentId"
         WHERE c."Id" = $1 AND c."SourceId" = $2 AND c."IdentityKind" = 'attachment' AND p."DeletedAt" IS NULL
        """;

    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job,
        CancellationToken cancellationToken)
    {
        var attachment = payload.Attachment ?? throw new ArgumentException("An attachment fetch carries its attachment.", nameof(payload));
        string? identity;
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(ChildSql, connection) { Parameters = { Db.P(attachment.DocumentId), Db.P(source.SourceId) } })
        {
            identity = await command.ExecuteScalarAsync(cancellationToken) as string;
        }

        if (identity is null)
        {
            return new JobResult.Success();
        }

        var outcome = await intake.FetchAsync(source.SourceId, source.Classification, identity, attachment.Sha256, attachment.Name,
            attachment.MediaTypeDeclared, cancellationToken);
        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Attachment, identity, null)
        {
            DisplayName = attachment.Name,
            ContentHash = Convert.FromHexString(attachment.Sha256),
        };
        return await ingest.HandleAsync(fetch, outcome, cancellationToken);
    }
}
