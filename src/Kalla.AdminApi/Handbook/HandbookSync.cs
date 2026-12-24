using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Jobs;
using Kalla.Infrastructure.Persistence;
using Kalla.Infrastructure.Security;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.Handbook;

/// <summary>The bundle's <c>manifest.json</c> (admin design §19.2 "As built"): the handbook's version and per file its path, source and SHA-256.</summary>
public sealed record HandbookManifest(string Version, IReadOnlyList<HandbookManifestFile> Files);

/// <summary>One file of the bundle: its <c>path</c> in the bundle, its <c>source</c> in the repository and the SHA-256 (hex) of its bytes.</summary>
public sealed record HandbookManifestFile(string Path, string? Source, string Sha256);

/// <summary>
/// The handbook bundle (admin design §19.1, §19.4), the one reader of it that the sync and Help (<see cref="HandbookBundle"/>) share:
/// <c>Handbook:Path</c> (deployment knob; default <c>handbook/</c> beside the binaries, where the publish puts it), holding
/// <c>manifest.json</c> and the files it lists. A listed path is used only when it stays inside the folder (<see cref="Contained"/>,
/// <see cref="Resolve"/>).
/// </summary>
public static partial class HandbookSyncBundle
{
    public const string PathKey = "Handbook:Path";
    public const string ManifestName = "manifest.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The bundle's folder, as a full path: <c>Handbook:Path</c>, else <c>handbook</c> beside the binaries.</summary>
    public static string Root(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return System.IO.Path.GetFullPath(configuration[PathKey] is { Length: > 0 } path ? path : System.IO.Path.Combine(AppContext.BaseDirectory, "handbook"));
    }

    /// <summary>
    /// A manifest path that stays inside the bundle whatever the folder: relative, of plain segments (letters, digits, <c>.</c>,
    /// <c>_</c>, <c>-</c>; none empty, <c>.</c> or <c>..</c>), <c>/</c> between them and no backslash.
    /// </summary>
    public static bool Contained(string path) =>
        SafePath().IsMatch(path) && path.Split('/').All(s => s is not ("." or ".."));

    /// <summary>The full path of a contained manifest path in the bundle at <paramref name="root"/>; null for any other path.</summary>
    public static string? Resolve(string root, string path)
    {
        if (!Contained(path))
        {
            return null;
        }

        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path));
        return full.StartsWith(System.IO.Path.TrimEndingDirectorySeparator(root) + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-][A-Za-z0-9._-]*(/[A-Za-z0-9_-][A-Za-z0-9._-]*)*$")]
    private static partial Regex SafePath();

    /// <summary>The manifest of the bundle at <paramref name="root"/>; null when there is no folder or no manifest.</summary>
    public static async Task<HandbookManifest?> ReadManifestAsync(string root, CancellationToken ct)
    {
        var file = System.IO.Path.Combine(root, ManifestName);
        if (!File.Exists(file))
        {
            return null;
        }

        await using var stream = File.OpenRead(file);
        var manifest = await JsonSerializer.DeserializeAsync<HandbookManifest>(stream, Json, ct) ?? throw new JsonException("The handbook manifest is empty.");
        return manifest.Files is null || string.IsNullOrWhiteSpace(manifest.Version) ? throw new JsonException("The handbook manifest has no version or files.") : manifest;
    }

    /// <summary>
    /// A bundle path the knowledge base takes: a contained Markdown file of at most 10 segments (the upload name rules, admin design §4.5).
    /// The bundle's images are Help's, not search content.
    /// </summary>
    public static bool Ingested(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && path.Length <= UploadEndpoints.MaxFileNameLength && Contained(path)
        && path.Split('/').Length <= UploadEndpoints.MaxPathSegments;
}

/// <summary>What one sync did (<see cref="HandbookSync.SyncAsync"/>).</summary>
public enum HandbookSyncOutcome
{
    /// <summary>No bundle or no manifest: nothing to do, and no retry.</summary>
    NoBundle,

    /// <summary>The knowledge base cannot be made yet (no default embedding profile, no platform upload pipeline, the slug taken): retried.</summary>
    NotReady,

    /// <summary>Another replica holds the sync's lock: retried.</summary>
    Busy,

    /// <summary>An upload sync of the handbook's source is queued or running, so its files are not yet stored: retried.</summary>
    Pending,

    /// <summary>The stored files match the manifest, or the batches that make them match are enqueued.</summary>
    Synced,
}

/// <summary>One sync's outcome, the files it adds, replaces and removes, and the batches it enqueued.</summary>
public sealed record HandbookSyncResult(HandbookSyncOutcome Outcome, int Added = 0, int Replaced = 0, int Removed = 0)
{
    public IReadOnlyList<Guid> Batches { get; init; } = [];
}

/// <summary>
/// The handbook's knowledge base kept in step with the bundle the release carries (admin design §19.1): on start, and every
/// <see cref="RetryInterval"/> while a precondition is missing, kalla-admin creates the built-in collection and its system-managed upload
/// source when they are missing (with the default embedding profile), compares the manifest with the source's stored files and enqueues
/// ordinary upload batches (connectors design §9.1; replace by name, §5.5.7) for the new and changed files and the deletes of the files no
/// longer listed. Unchanged files cost nothing, and a second start with the same manifest enqueues nothing. Each step holds
/// <c>pg_try_advisory_xact_lock</c> in its own transaction, so two replicas never sync at once. This is the narrow path that writes the
/// handbook; every request is refused by <see cref="HandbookGuard"/>. It runs whatever <c>Settings.AdminAssistant.Handbook</c> says: the
/// setting hides the search, not the content.
/// </summary>
public sealed partial class HandbookSync(IServiceScopeFactory scopes, IConfiguration configuration, IBlobEnvelope envelope, IBlobStore blobs, IJobQueue jobs,
    TimeProvider time, ConfigLockMetrics lockMetrics, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _logger = loggers.CreateLogger<HandbookSync>();
    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);

    public const string SystemActor = "system:handbook-sync";

    /// <summary>The advisory lock of the sync (kalla-admin's keys are <c>0x5241_4730_001x</c>).</summary>
    public const long LockKey = 0x5241_4730_0014;

    /// <summary>How long a sync that could not finish waits before it tries again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            HandbookSyncOutcome? outcome = null;
            try
            {
                outcome = (await SyncAsync(stoppingToken)).Outcome;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogFailed(_logger, ex);
            }

            if (outcome is HandbookSyncOutcome.NoBundle or HandbookSyncOutcome.Synced)
            {
                return;
            }

            try
            {
                await Task.Delay(RetryInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One sync: the bundle, then the knowledge base and its source, then the comparison and the batches.</summary>
    public async Task<HandbookSyncResult> SyncAsync(CancellationToken ct)
    {
        var root = HandbookSyncBundle.Root(configuration);
        var manifest = await HandbookSyncBundle.ReadManifestAsync(root, ct);
        if (manifest is null)
        {
            LogNoBundle(_logger, root);
            return new HandbookSyncResult(HandbookSyncOutcome.NoBundle);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        var (outcome, collection, source) = await EnsureAsync(db, ct);
        if (collection is null || source is null)
        {
            return new HandbookSyncResult(outcome);
        }

        var result = await CompareAsync(db, root, manifest, collection, source, ct);
        LogSynced(_logger, manifest.Version, result.Outcome, result.Added, result.Replaced, result.Removed);
        return result;
    }

    /// <summary>
    /// The collection and its source, made under the config version lock when missing (audited as <see cref="SystemActor"/>): fixed ids,
    /// no department, <c>public</c>, unpublished (only kalla-admin's handbook search reads it, never the data plane), the default embedding
    /// profile, the first platform upload pipeline.
    /// </summary>
    private async Task<(HandbookSyncOutcome Outcome, Collection? Collection, Source? Source)> EnsureAsync(RagDbContext db, CancellationToken ct)
    {
        var collection = await db.Collections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == HandbookKnowledgeBase.Id, ct);
        var source = await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == HandbookKnowledgeBase.SourceId, ct);
        if (collection is not null && source is not null)
        {
            return (HandbookSyncOutcome.Synced, collection, source);
        }

        var made = await db.ExecuteConfigWriteAsync(async (_, attempt) =>
        {
            db.ChangeTracker.Clear();
            if (!await TryLockAsync(db, attempt))
            {
                return new Made(HandbookSyncOutcome.Busy, null, null, []);
            }

            var now = time.GetUtcNow();
            var audits = new List<AuditLogEntry>();
            var collection = await db.Collections.SingleOrDefaultAsync(c => c.Id == HandbookKnowledgeBase.Id, attempt);
            if (collection is null)
            {
                var profile = await db.EmbeddingProfiles.AsNoTracking().Where(p => p.IsDefault && p.State == EmbeddingProfileStates.Active)
                    .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(attempt);
                if (profile is not { } profileId)
                {
                    LogNoProfile(_logger);
                    return new Made(HandbookSyncOutcome.NotReady, null, null, []);
                }

                if (await db.Collections.AnyAsync(c => c.Slug == HandbookKnowledgeBase.Slug && c.DeletedAt == null, attempt))
                {
                    LogSlugTaken(_logger, HandbookKnowledgeBase.Slug);
                    return new Made(HandbookSyncOutcome.NotReady, null, null, []);
                }

                collection = new Collection
                {
                    Id = HandbookKnowledgeBase.Id, Slug = HandbookKnowledgeBase.Slug, Name = HandbookKnowledgeBase.Name, DepartmentId = null,
                    Kind = CollectionKinds.Handbook, Classification = Classification.Public, EmbeddingProfileId = profileId,
                    SharedWith = CollectionSharingLevels.Department, UpdatedAt = now, UpdatedBy = SystemActor,
                };
                db.Collections.Add(collection);
                audits.Add(Audit(now, "create", AuditEntityTypes.Collection, collection.Id, CollectionAudit.Of(collection)));
            }

            var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == HandbookKnowledgeBase.SourceId, attempt);
            if (source is null)
            {
                var pipeline = await SourceRules.Default(SourceRules.Candidates(db, null, Kalla.Domain.Entities.SourceTypes.Upload)).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(attempt);
                if (pipeline is not { } pipelineId)
                {
                    LogNoPipeline(_logger);
                    return new Made(HandbookSyncOutcome.NotReady, null, null, []);
                }

                source = new Source
                {
                    Id = HandbookKnowledgeBase.SourceId, CollectionId = collection.Id, Type = Kalla.Domain.Entities.SourceTypes.Upload, Name = HandbookKnowledgeBase.SourceName,
                    Classification = Classification.Public, PipelineId = pipelineId, ContainsThirdPartyText = false,
                    // The published documentation, written by the platform team: a personal-data flag is reported, not held (processing design §9.5).
                    Settings = ContractJson.Serialize(new UploadSettings { PiiMode = PiiMode.Report }),
                    UpdatedAt = now, UpdatedBy = SystemActor,
                };
                db.Sources.Add(source);
                audits.Add(Audit(now, "create", AuditEntityTypes.Source, source.Id, SourceAudit.Of(source)));
            }

            await db.SaveChangesAsync(attempt);
            var version = await db.ConfigVersion.AsNoTracking().Select(v => v.Version).SingleAsync(attempt);
            foreach (var audit in audits)
            {
                audit.ConfigVersion = version;
                db.AuditLog.Add(audit);
            }

            await db.SaveChangesAsync(attempt);
            return new Made(HandbookSyncOutcome.Synced, collection, source, audits);
        }, ct, lockMetrics);

        foreach (var audit in made.Audits)
        {
            SecurityEvents.AdminChange(_security, audit.Actor, audit.Action, audit.EntityType, audit.EntityId);
        }

        db.ChangeTracker.Clear();
        return (made.Outcome, made.Collection, made.Source);
    }

    /// <summary>
    /// The manifest against the source's live upload slots, by path: a new path is an add, another hash a replace of the same slot (the
    /// document keeps its id), a stored path no longer listed a delete. The changed files' bytes go to their slot keys (checked against
    /// the manifest's hash; a file that does not match is left out and logged), each batch of at most 100 entries gets its manifest, and
    /// the batches' syncs and audit entries are written in the transaction that holds the lock.
    /// </summary>
    private Task<HandbookSyncResult> CompareAsync(RagDbContext db, string root, HandbookManifest manifest, Collection collection, Source source,
        CancellationToken cancellationToken) =>
        // The retrying strategy runs the whole transaction again after a transient failure; a retried attempt writes its blobs again
        // (slot keys are write-once per hash, a batch's manifest is a new key) and enqueues only in the attempt that commits.
        db.Database.CreateExecutionStrategy().ExecuteAsync(ct => CompareOnceAsync(db, root, manifest, collection, source, ct), cancellationToken);

    private async Task<HandbookSyncResult> CompareOnceAsync(RagDbContext db, string root, HandbookManifest manifest, Collection collection, Source source,
        CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await TryLockAsync(db, ct))
        {
            return new HandbookSyncResult(HandbookSyncOutcome.Busy);
        }

        if (await PendingAsync(db, ct))
        {
            return new HandbookSyncResult(HandbookSyncOutcome.Pending);
        }

        var stored = (await db.Uploads.AsNoTracking().Where(u => u.SourceId == source.Id && u.DeletedAt == null).OrderBy(u => u.UploadedAt).ThenBy(u => u.Id)
                .Select(u => new { u.Id, u.FileName, u.Sha256 }).ToListAsync(ct))
            .GroupBy(u => u.FileName, StringComparer.Ordinal).ToList();
        var slots = stored.ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var listed = manifest.Files.Where(f => HandbookSyncBundle.Ingested(f.Path)).GroupBy(f => f.Path, StringComparer.Ordinal).Select(g => g.First()).ToList();
        // A page put back is found in the store: the worker's purge takes none of them until the syncs' jobs are written.
        await UploadSlotLock.HoldAsync((NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction(), slots.Values.Select(s => s.Id), ct);
        var entries = new List<UploadManifestEntry>();
        int added = 0, replaced = 0;
        foreach (var file in listed)
        {
            var slot = slots.GetValueOrDefault(file.Path);
            if (slot is not null && string.Equals(Convert.ToHexStringLower(slot.Sha256), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(Path.Combine(root, file.Path), ct);
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(sha256, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                LogHashMismatch(_logger, file.Path);
                continue;
            }

            var uploadId = slot?.Id ?? Guid.CreateVersion7();
            var key = UploadEndpoints.SlotKey(source.Id, uploadId, sha256);
            if (!await blobs.ExistsAsync(key, ct))
            {
                await envelope.PutAsync(key, source.Classification, new MemoryStream(bytes), bytes.Length, ct);
            }

            entries.Add(new UploadManifestEntry
            {
                Operation = slot is null ? UploadOperation.Add : UploadOperation.Replace, UploadId = uploadId, FileName = file.Path,
                DeclaredMediaType = "text/markdown", Bytes = bytes.Length, Sha256 = sha256,
            });
            if (slot is null)
            {
                added++;
            }
            else
            {
                replaced++;
            }
        }

        // Paths no longer listed, and a second live slot of one path (none is made here), leave the knowledge base.
        var paths = listed.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var deletes = stored.SelectMany(g => paths.Contains(g.Key) ? g.Skip(1) : g).Select(u => u.Id).ToList();
        entries.AddRange(deletes.Select(id => new UploadManifestEntry { Operation = UploadOperation.Delete, UploadId = id }));
        if (entries.Count == 0)
        {
            return new HandbookSyncResult(HandbookSyncOutcome.Synced);
        }

        var now = time.GetUtcNow();
        var version = await db.ConfigVersion.AsNoTracking().Select(v => v.Version).SingleAsync(ct);
        var requests = new List<JobRequest>();
        var batches = new List<Guid>();
        foreach (var chunk in entries.Chunk(UploadEndpoints.MaxFilesPerBatch))
        {
            var batchId = Guid.CreateVersion7();
            var batch = new UploadBatchManifest { BatchId = batchId, SourceId = source.Id, CommittedBy = SystemActor, CommittedAt = now, Entries = chunk };
            await blobs.PutAsync(UploadEndpoints.ManifestKey(source.Id, batchId), new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(batch, ContractJson.Options)), null, ct);
            requests.Add(UploadEndpoints.SyncJob(collection, source, batchId));
            batches.Add(batchId);
            var audit = Audit(now, "upload-commit", AuditEntityTypes.Source, source.Id, new
            {
                batchId, handbookVersion = manifest.Version,
                entries = chunk.Select(e => new { operation = e.Operation.ToString().ToLowerInvariant(), e.UploadId, e.FileName, e.Bytes, e.Sha256 }),
            });
            audit.ConfigVersion = version;
            db.AuditLog.Add(audit);
        }

        await db.SaveChangesAsync(ct);
        await jobs.EnqueueAsync(requests, transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        return new HandbookSyncResult(HandbookSyncOutcome.Synced, added, replaced, deletes.Count) { Batches = batches };
    }

    /// <summary>An upload sync of the handbook's source that is queued or running, or a run of it that is: its files are not all stored yet.</summary>
    private static Task<bool> PendingAsync(RagDbContext db, CancellationToken ct)
    {
        var source = HandbookKnowledgeBase.SourceId.ToString("D");
        return db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM content."Jobs" j
                           WHERE j."Class" = {JobClasses.Sync} AND j."State" IN ({JobStates.Queued}, {JobStates.Running}) AND j."Payload" ->> 'sourceId' = {source})
                OR EXISTS (SELECT 1 FROM content."Runs" r WHERE r."SourceId" = {HandbookKnowledgeBase.SourceId} AND r."State" = {RunStates.Running}) AS "Value"
            """).SingleAsync(ct);
    }

    private static Task<bool> TryLockAsync(RagDbContext db, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock({LockKey}) AS "Value" """).SingleAsync(ct);

    private static AuditLogEntry Audit(DateTimeOffset now, string action, string entityType, Guid entityId, object after) => new()
    {
        Timestamp = now, Actor = SystemActor, Action = action, EntityType = entityType, EntityId = entityId.ToString(), Service = AdminContext.ServiceName,
        Classification = Classification.Public, Details = JsonSerializer.Serialize(new AuditDetails(null, after), AuditJson.Options),
    };

    private sealed record Made(HandbookSyncOutcome Outcome, Collection? Collection, Source? Source, IReadOnlyList<AuditLogEntry> Audits);

    [LoggerMessage(LogLevel.Information, "No handbook bundle at {Root}: the handbook's knowledge base is not synced.")]
    private static partial void LogNoBundle(ILogger logger, string root);

    [LoggerMessage(LogLevel.Information, "The handbook waits for the default embedding profile; the sync tries again.")]
    private static partial void LogNoProfile(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "No published platform pipeline for upload sources: the handbook's source cannot be made yet; the sync tries again.")]
    private static partial void LogNoPipeline(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "A knowledge base already has the slug {Slug}: the handbook's cannot be made until it is renamed; the sync tries again.")]
    private static partial void LogSlugTaken(ILogger logger, string slug);

    [LoggerMessage(LogLevel.Warning, "The handbook file {Path} does not match its manifest hash and is left out.")]
    private static partial void LogHashMismatch(ILogger logger, string path);

    [LoggerMessage(LogLevel.Information, "Handbook {Version}: {Outcome}, {Added} added, {Replaced} replaced, {Removed} removed.")]
    private static partial void LogSynced(ILogger logger, string version, HandbookSyncOutcome outcome, int added, int replaced, int removed);

    [LoggerMessage(LogLevel.Warning, "The handbook sync failed; it tries again.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
