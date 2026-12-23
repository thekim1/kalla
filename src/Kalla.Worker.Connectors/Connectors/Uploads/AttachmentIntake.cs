using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Worker.Connectors.Changes;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Malware;

namespace Kalla.Worker.Connectors.Uploads;

/// <summary>
/// The attachment intake of an e-mail's child document (connectors design §10 step 3): the stored part
/// (<c>raw/{level}/{sha256}</c>, written before the e-mail's commit) gets its own ClamAV scan (§11), then the sniff and the
/// type check of §9.2 exactly as an uploaded file of that type, with no exceptions for attachments: an archive is
/// <c>unsupported</c> <c>upload.archive</c>, a picture goes to OCR. A finding is quarantined under the source like an upload's
/// (<c>quarantine/{sourceId}/{sha256}.{level}</c>) and the child is never parsed. The name is the parser's sanitised one: data
/// only, used for the extension check, never as a path.
/// </summary>
public sealed class AttachmentIntake(IBlobStore blobs, IMalwareScanner scanner, TimeProvider time)
{
    /// <summary>The scanner's stream limit (§11: <c>StreamMaxLength 60M</c>); a larger part is <c>too-large</c>.</summary>
    public const long MaxBytes = 60L * 1024 * 1024;

    public const string Missing = "attachment.missing";
    public const string HashMismatch = "attachment.hash_mismatch";
    public const string TooLarge = "attachment.too_large";

    public static BlobKey KeyOf(string classification, string sha256) => new($"raw/{classification}/{sha256}");

    public async Task<FetchOutcome> FetchAsync(Guid sourceId, string classification, string identity, string sha256, string name, string? declaredMediaType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sha256);
        var key = KeyOf(classification, sha256);
        var store = blobs.ForLevel(classification);
        FetchedBody? body;
        try
        {
            await using var stream = await store.OpenReadAsync(key, null, cancellationToken);
            if (stream is null)
            {
                return new FetchOutcome.Failed(Missing);
            }

            body = await FetchedBody.CaptureAsync(stream, MaxBytes, truncate: false, "application/octet-stream", null, cancellationToken);
        }
        catch (BlobIntegrityException)
        {
            return new FetchOutcome.Failed(UploadConnector.BlobDamaged);
        }

        if (body is null)
        {
            return new FetchOutcome.Refused(RunItemOutcome.TooLarge, TooLarge);
        }

        await using (body)
        {
            if (!string.Equals(body.Sha256, sha256, StringComparison.Ordinal))
            {
                return new FetchOutcome.Failed(HashMismatch);
            }

            ScanResult scan;
            await using (var stream = body.OpenRead())
            {
                scan = await scanner.ScanAsync(stream, "attachment", cancellationToken);
            }

            switch (scan)
            {
                case ScanResult.Malware malware:
                    var quarantine = LevelBlobKeys.Quarantine(sourceId, body.Sha256, classification);
                    await using (var stream = body.OpenRead())
                    {
                        await store.PutAsync(quarantine, stream, body.Length, cancellationToken);
                    }

                    return new FetchOutcome.Quarantined(quarantine, body.Sha256, malware.Signature, malware.Reason);
                case ScanResult.TooLarge:
                    return new FetchOutcome.Refused(RunItemOutcome.TooLarge, "clamav.limit");
                case ScanResult.Unavailable unavailable:
                    return new FetchOutcome.Transient(unavailable.Reason, RawContentWriter.ScanRetry, unavailable.CountsAttempt);
            }

            DateTimeOffset? scanned = scan is ScanResult.CleanResult ? time.GetUtcNow() : null;
            TypeVerdict verdict;
            await using (var stream = body.OpenRead())
            {
                verdict = UploadTypeCheck.Check(FileTypeSniffer.Sniff(stream, name), name, declaredMediaType);
            }

            if (!verdict.Allowed)
            {
                return new FetchOutcome.Refused(RunItemOutcome.Unsupported, verdict.Reason!);
            }

            var facts = new FetchFacts(null, identity, [], null)
            {
                Notes = verdict.DeclaredDiffers ? ["upload.declared_type_differs"] : [],
                ScannedAt = scanned,
            };
            return new FetchOutcome.Content(new RawContentRef(key, body.Sha256, HtmlNoiseNormalizer.RulesVersion, verdict.MediaType!, body.Length), Validators.None, facts);
        }
    }
}
