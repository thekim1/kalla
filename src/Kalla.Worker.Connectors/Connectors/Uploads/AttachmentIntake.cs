using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Worker.Connectors.Changes;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Malware;

namespace Kalla.Worker.Connectors.Uploads;

/// <summary>
/// The attachment intake of an e-mail's child document (connectors design §10 step 3): the stored part
/// (in the e-mail's <see cref="RawPlace"/>, written before its commit) gets its own ClamAV scan (§11), then the sniff and the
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

    /// <summary>The reason of a file a scan found <paramref name="signature"/> in (<c>clamav.&lt;family&gt;</c>).</summary>
    public static string FindingReason(string signature) => ClamAvProtocol.FamilyReason(signature);

    /// <summary>
    /// The part stored at <paramref name="place"/> (engine design §15), from whichever level it is stored at, in a closed source's own part or in
    /// the one that open sources share, and nothing more: it is neither scanned nor refused, because a document has it. The content has
    /// <paramref name="mediaType"/>, or the sniffed type without one; any other outcome says that the bytes can't be read at any level.
    /// </summary>
    public async Task<FetchOutcome> StoreAsync(RawPlace place, string identity, string sha256, string name, string? mediaType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        FetchOutcome? failure = null;
        Guid?[] partitions = place.Partition is null ? [null] : [place.Partition, null];
        foreach (var from in Domain.Classification.All.OrderBy(l => l == place.Level ? 0 : 1).SelectMany(l => partitions, (l, p) => new RawPlace(l, p)))
        {
            var (body, failed) = await ReadAsync(from, sha256, cancellationToken);
            if (body is null)
            {
                failure = failure is null or FetchOutcome.Failed { Reason: Missing } ? failed : failure;
                continue;
            }

            await using (body)
            {
                var key = place.Content(sha256);
                if (from != place)
                {
                    await using var stream = body.OpenRead();
                    await blobs.ForLevel(place.Level).PutAsync(key, stream, body.Length, cancellationToken);
                }

                if (mediaType is null)
                {
                    await using var stream = body.OpenRead();
                    mediaType = FileTypeSniffer.Sniff(stream, name).MediaType ?? "application/octet-stream";
                }

                return new FetchOutcome.Content(new RawContentRef(key, body.Sha256, HtmlNoiseNormalizer.RulesVersion, mediaType, body.Length), Validators.None,
                    new FetchFacts(null, identity, [], null));
            }
        }

        return failure!;
    }

    private async Task<(FetchedBody? Body, FetchOutcome? Failure)> ReadAsync(RawPlace place, string sha256, CancellationToken cancellationToken)
    {
        FetchedBody? body;
        try
        {
            await using var stream = await blobs.ForLevel(place.Level).OpenReadAsync(place.Content(sha256), null, cancellationToken);
            if (stream is null)
            {
                return (null, new FetchOutcome.Failed(Missing));
            }

            body = await FetchedBody.CaptureAsync(stream, MaxBytes, truncate: false, "application/octet-stream", null, cancellationToken);
        }
        catch (BlobIntegrityException)
        {
            return (null, new FetchOutcome.Failed(UploadConnector.BlobDamaged));
        }

        if (body is null)
        {
            return (null, new FetchOutcome.Refused(RunItemOutcome.TooLarge, TooLarge));
        }

        if (!string.Equals(body.Sha256, sha256, StringComparison.Ordinal))
        {
            await body.DisposeAsync();
            return (null, new FetchOutcome.Failed(HashMismatch));
        }

        return (body, null);
    }

    public async Task<FetchOutcome> FetchAsync(Guid sourceId, RawPlace place, string identity, string sha256, string name, string? declaredMediaType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(sha256);
        var key = place.Content(sha256);
        var store = blobs.ForLevel(place.Level);
        var (body, failure) = await ReadAsync(place, sha256, cancellationToken);
        if (body is null)
        {
            return failure!;
        }

        await using (body)
        {
            ScanResult scan;
            await using (var stream = body.OpenRead())
            {
                scan = await scanner.ScanAsync(stream, "attachment", cancellationToken);
            }

            switch (scan)
            {
                case ScanResult.Malware malware:
                    var quarantine = LevelBlobKeys.Quarantine(sourceId, body.Sha256, place.Level);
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
