using System.Runtime.CompilerServices;
using System.Text.Json;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Changes;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Malware;

namespace Kalla.Worker.Connectors.Uploads;

/// <summary>An upload listing has one step: the batch's plan.</summary>
public sealed record UploadCheckpoint : ConnectorCheckpoint
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>
/// The <c>upload</c> source by slot (connectors design §9): the <c>sync</c> of a committed batch reads its manifest and plans
/// the slots (<see cref="UploadBatchPlanner"/>); the <c>fetch</c> stage <c>upload</c> reads the slot's blob as plaintext
/// through the envelope by the source's level (an <c>internal</c> upload is <c>URB2</c>; one that is not, or whose segment
/// fails its check, fails <see cref="BlobDamaged"/>), copies it to a local temp file (checking the plaintext's SHA-256),
/// scans the plaintext with ClamAV (fail closed; a finding is copied to <c>quarantine/{sourceId}/{sha256}.{level}</c>, encrypted by
/// the level, for the runner's row, event and tombstone of the upload blob; with <c>ClamAv:Mode = off</c> nothing is
/// scanned and <see cref="FetchFacts.ScannedAt"/> stays null), sniffs and checks the type, and returns the
/// upload blob itself as the document's raw content (no copy). The content hash is the file's SHA-256, so identical bytes
/// in a replace are <c>unchanged</c>.
/// </summary>
public sealed class UploadConnector(IBlobStore blobs, IMalwareScanner scanner, IUploadSlotReader slots, TimeProvider time)
    : IFetchConnector<UploadCheckpoint>, IIdListingConnector, IRetryFailedConnector
{
    public const string Type = SourceTypes.Upload;

    public const string ManifestMissing = "upload.manifest_missing";
    public const string BlobMissing = "upload.blob_missing";
    public const string HashMismatch = "upload.hash_mismatch";
    public const string BlobDamaged = "upload.blob_damaged";
    public const string TooLarge = "upload.too_large";

    /// <summary>The platform cap of an upload (connectors design §9.1, answered 3).</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    public string SourceType => Type;

    public Type SettingsType => typeof(UploadSettings);

    public static string IdentityOf(Guid uploadId) => "upload:" + uploadId.ToString("D");

    /// <summary>The slot of an <c>upload:&lt;slot&gt;</c> identity, or null for any other identity.</summary>
    public static Guid? SlotOf(string identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return identity.StartsWith("upload:", StringComparison.Ordinal) && Guid.TryParse(identity.AsSpan("upload:".Length), out var slot) ? slot : null;
    }

    /// <summary>
    /// The slot of an <c>upload:&lt;slot&gt;</c> identity; the hint carries only the slot id, since the fetch reads the slot's
    /// file name, hash and type again.
    /// </summary>
    public WorkItem? FromIdentity(string canonicalIdentity, FailedItem last)
    {
        ArgumentNullException.ThrowIfNull(canonicalIdentity);
        return SlotOf(canonicalIdentity) is { } slot
            ? new WorkItem(IdentityKind.Upload, canonicalIdentity, null, 0, new WorkHints(Upload: new UploadHint(slot, string.Empty, string.Empty, null)))
            : null;
    }

    public static BlobKey ManifestKey(Guid sourceId, Guid batchId) => new($"uploads/{sourceId:D}/batches/{batchId:D}.json");

    public static BlobKey BlobKeyOf(Guid sourceId, Guid uploadId, string sha256) => LevelBlobKeys.Upload(sourceId, uploadId, sha256);

    /// <summary>The batch's effect on the slots; null when the listing has no batch or its manifest is missing.</summary>
    public async Task<UploadBatchPlan?> PlanAsync(ListingContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.BatchId is not { } batchId)
        {
            return null;
        }

        await using var stream = await blobs.OpenReadAsync(ManifestKey(context.SourceId, batchId), null, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var manifest = ContractJson.Deserialize<UploadBatchManifest>(document.RootElement);
        if (manifest.SourceId != context.SourceId || manifest.BatchId != batchId)
        {
            throw new InvalidDataException("The upload manifest names another source or batch.");
        }

        return UploadBatchPlanner.Plan(manifest, context.Classification, await slots.ListAsync(context.SourceId, cancellationToken), time.GetUtcNow());
    }

    public async IAsyncEnumerable<ListingEvent<UploadCheckpoint>> ListAsync(
        ListingContext context, UploadCheckpoint from, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var plan = await PlanAsync(context, cancellationToken);
        if (plan is null)
        {
            yield return new ListingEvent<UploadCheckpoint>.Failure(context.BatchId?.ToString("D") ?? string.Empty, ManifestMissing);
            yield return new ListingEvent<UploadCheckpoint>.Checkpoint(new UploadCheckpoint { SchemaVersion = UploadCheckpoint.CurrentSchemaVersion });
            yield return new ListingEvent<UploadCheckpoint>.Done(Completeness.Partial(ManifestMissing));
            yield break;
        }

        foreach (var fetch in plan.Fetches)
        {
            yield return new ListingEvent<UploadCheckpoint>.Item(fetch);
        }

        yield return new ListingEvent<UploadCheckpoint>.Checkpoint(new UploadCheckpoint { SchemaVersion = UploadCheckpoint.CurrentSchemaVersion });
        yield return new ListingEvent<UploadCheckpoint>.Done(Completeness.Full);
    }

    /// <summary>The source's live slots (not deleted): what exists now (§2.1).</summary>
    public async IAsyncEnumerable<string> ListIdentitiesAsync(ListingContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var slot in await slots.ListAsync(context.SourceId, cancellationToken))
        {
            if (slot.DeletedAt is null)
            {
                yield return slot.Identity;
            }
        }
    }

    public async ValueTask<FetchOutcome> FetchAsync(FetchContext context, WorkItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(item);
        var upload = item.Hints.Upload ?? throw new ArgumentException("An upload item carries its slot.", nameof(item));
        // The upload and its quarantine copy are encrypted by the source's level (data-model §7): read as plaintext.
        var store = blobs.ForLevel(context.Classification);
        var (key, body, failure) = await ReadAsync(context.SourceId, upload, context.Classification, cancellationToken);
        if (body is null)
        {
            return failure ?? new FetchOutcome.Failed(BlobMissing);
        }

        await using (body)
        {

            ScanResult scan;
            await using (var stream = body.OpenRead())
            {
                scan = await scanner.ScanAsync(stream, "upload", cancellationToken);
            }

            switch (scan)
            {
                case ScanResult.Malware malware:
                    var quarantine = LevelBlobKeys.Quarantine(context.SourceId, body.Sha256, context.Classification);
                    await using (var stream = body.OpenRead())
                    {
                        // Encrypted by the source's level, which its key names (data-model §7, §9).
                        await store.PutAsync(quarantine, stream, body.Length, cancellationToken);
                    }

                    return new FetchOutcome.Quarantined(quarantine, body.Sha256, malware.Signature, malware.Reason);
                case ScanResult.TooLarge:
                    return new FetchOutcome.Refused(RunItemOutcome.TooLarge, "clamav.limit");
                case ScanResult.Unavailable unavailable:
                    return new FetchOutcome.Transient(unavailable.Reason, RawContentWriter.ScanRetry, unavailable.CountsAttempt);
            }

            // Clean, or not scanned at all with the scan off (§11): only a passed scan has a time.
            DateTimeOffset? scanned = scan is ScanResult.CleanResult ? time.GetUtcNow() : null;
            TypeVerdict verdict;
            await using (var stream = body.OpenRead())
            {
                verdict = UploadTypeCheck.Check(FileTypeSniffer.Sniff(stream, upload.FileName), upload.FileName, upload.DeclaredMediaType);
            }

            if (!verdict.Allowed)
            {
                return new FetchOutcome.Refused(RunItemOutcome.Unsupported, verdict.Reason!);
            }

            var facts = new FetchFacts(null, item.CanonicalIdentity, [], null)
            {
                Notes = verdict.DeclaredDiffers ? ["upload.declared_type_differs"] : [],
                ScannedAt = scanned,
            };
            return new FetchOutcome.Content(new RawContentRef(key, body.Sha256, HtmlNoiseNormalizer.RulesVersion, verdict.MediaType!, body.Length), Validators.None, facts);
        }
    }

    /// <summary>
    /// The upload's bytes stored at <paramref name="level"/> (engine design §15) and nothing more: they are not scanned and not refused,
    /// because what they are is known, from a document that has them or from the finding on them. The content has
    /// <paramref name="mediaType"/>, or the sniffed type without one; any other outcome says that the bytes can't be read at any level.
    /// </summary>
    public async Task<FetchOutcome> StoreAsync(Guid sourceId, UploadHint upload, string level, string? mediaType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var (key, body, failure) = await ReadAsync(sourceId, upload, level, cancellationToken);
        if (body is null)
        {
            return failure ?? new FetchOutcome.Failed(BlobMissing);
        }

        await using (body)
        {
            if (mediaType is null)
            {
                await using var stream = body.OpenRead();
                mediaType = FileTypeSniffer.Sniff(stream, upload.FileName).MediaType ?? "application/octet-stream";
            }

            return new FetchOutcome.Content(new RawContentRef(key, body.Sha256, HtmlNoiseNormalizer.RulesVersion, mediaType, body.Length), Validators.None,
                new FetchFacts(null, IdentityOf(upload.UploadId), [], null));
        }
    }

    /// <summary>
    /// The slot's bytes at <paramref name="level"/>, with the key they are stored under there. A slot whose source had another level when
    /// its file was stored (engine design §15) is read at that one and written again at this one, beside it (<see cref="LevelBlobKeys"/>):
    /// the SHA-256 says that the bytes are the slot's, at whichever level they are found.
    /// </summary>
    private async Task<(BlobKey Key, FetchedBody? Body, FetchOutcome? Failure)> ReadAsync(Guid sourceId, UploadHint upload, string level, CancellationToken cancellationToken)
    {
        var original = BlobKeyOf(sourceId, upload.UploadId, upload.Sha256);
        FetchOutcome? failure = null;
        foreach (var (key, at) in Stored())
        {
            FetchedBody? body;
            try
            {
                await using var stream = await blobs.ForLevel(at).OpenReadAsync(key, null, cancellationToken);
                if (stream is null)
                {
                    continue;
                }

                body = await FetchedBody.CaptureAsync(stream, MaxBytes, truncate: false, "application/octet-stream", null, cancellationToken);
            }
            catch (BlobIntegrityException)
            {
                // Not URB2 where the level requires it, or a segment fails its tag: no plaintext to scan or index at this level.
                failure ??= new FetchOutcome.Failed(BlobDamaged);
                continue;
            }

            if (body is null)
            {
                failure ??= new FetchOutcome.Refused(RunItemOutcome.TooLarge, TooLarge);
                continue;
            }

            if (!string.Equals(body.Sha256, upload.Sha256, StringComparison.Ordinal))
            {
                await body.DisposeAsync();
                failure ??= new FetchOutcome.Failed(HashMismatch);
                continue;
            }

            if (at == level)
            {
                return (key, body, null);
            }

            var copy = LevelBlobKeys.At(original, level);
            await using (var stream = body.OpenRead())
            {
                await blobs.ForLevel(level).PutAsync(copy, stream, body.Length, cancellationToken);
            }

            return (copy, body, null);
        }

        return (original, null, failure);

        // At the level first; then the file as the admin wrote it, at whichever level that was, and the copies of other levels.
        IEnumerable<(BlobKey Key, string Level)> Stored()
        {
            yield return (LevelBlobKeys.At(original, level), level);
            yield return (original, level);
            foreach (var other in Domain.Classification.All.Where(l => l != level))
            {
                yield return (original, other);
                yield return (LevelBlobKeys.At(original, other), other);
            }
        }
    }
}
