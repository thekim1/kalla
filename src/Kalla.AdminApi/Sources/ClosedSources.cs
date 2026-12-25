using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.Pipelines.Jobs;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using SourceHosts = Kalla.Pipelines.Sources.SourceHosts;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// Closed sources (Decisions "Sources that need a sign-in"): a website that isn't open to everyone, whose text must not reach further
/// than its own readers. This is the one place that marks a source, so every rule of the mark is checked here: who can read the pages,
/// the confirmations, the levels, and that the collection's MCP switch is off again. What must hold afterwards is also held by the
/// database (<c>config.rag_closed_source_guard</c>, <c>config.rag_closed_collection_guard</c>), and MCP by the access policy.
/// </summary>
public static class ClosedSources
{
    public const string CloseAction = "close";
    public const string HostsAction = "close-hosts";
    public const string McpAction = "mcp-allowed";

    public static RouteGroupBuilder MapClosedSources(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapPost("/sources/{id:guid}/close", async (Guid id, SourceCloseRequest request, AdminContext admin, CancellationToken ct) =>
                await SourceDto.LoadAsync(admin, await admin.WriteAsync(async attempt =>
                {
                    var source = await SourceEndpoints.Scoped(admin).SingleOrDefaultAsync(s => s.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                    admin.ExpectVersion(source, request.Version);
                    var collection = await admin.Db.Collections.SingleAsync(c => c.Id == source.CollectionId, attempt);
                    var before = SourceAudit.Of(source);
                    var also = await MarkAsync(admin, collection, source, request.Closed, attempt);
                    source.UpdatedAt = admin.Now;
                    source.UpdatedBy = admin.Actor;
                    return new AdminChange<Source>(source, CloseAction, AuditEntityTypes.Source, source.Id, before, SourceAudit.Of(source))
                    {
                        DepartmentId = collection.DepartmentId, Classification = source.Classification, Also = [also],
                    };
                }, ct), ct))
            .RequireAuthorization(AdminPolicies.Manage).WithTags("Sources").WithName("CloseSource")
            .WithSummary("Mark a source's website as not open to everyone, with who can read it and the confirmations; it can't be taken back");

        api.MapPut("/collections/{id:guid}/mcp", async (Guid id, CollectionMcpRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var saved = await admin.WriteAsync(async attempt =>
                {
                    var collection = await CollectionEndpoints.LoadAsync(admin, id, attempt);
                    admin.ExpectVersion(collection, request.Version);
                    if (!await IsClosedAsync(admin.Db, id, attempt))
                    {
                        throw AdminFaults.Of(AdminErrorCodes.CollectionNotClosed);
                    }

                    var before = CollectionAudit.Of(collection);
                    collection.McpAllowedAt = request.Allowed!.Value ? admin.Now : null;
                    collection.McpAllowedBy = request.Allowed!.Value ? admin.Actor : null;
                    collection.UpdatedAt = admin.Now;
                    collection.UpdatedBy = admin.Actor;
                    return new AdminChange<Collection>(collection, McpAction, AuditEntityTypes.Collection, collection.Id, before, CollectionAudit.Of(collection))
                    {
                        DepartmentId = collection.DepartmentId, Classification = collection.Classification,
                    };
                }, ct);
                return await CollectionEndpoints.DetailAsync(admin, saved, ct);
            })
            .RequireAuthorization(AdminPolicies.Admin).WithTags("Collections").WithName("SetCollectionMcp")
            .WithSummary("Let MCP clients search a knowledge base with a website that isn't open to everyone, or stop them (platform admins)");

        return api;
    }

    /// <summary>
    /// Marks <paramref name="source"/> (new, or open until now) closed in the caller's write: the answers checked and stored, and the
    /// tracked <paramref name="collection"/> stamped. The stamp moves its version, so a save made on a page from before the mark is a
    /// <c>concurrent_change</c>, and the MCP switch is off again: whoever turned it on had not seen this source. Returns the
    /// collection's audit entry.
    /// </summary>
    internal static async Task<AuditAlso> MarkAsync(AdminContext admin, Collection collection, Source source, ClosedAnswers? answers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(source);
        if (source.Closed)
        {
            throw AdminFaults.Of(AdminErrorCodes.SourceAlreadyClosed);
        }

        if (source.Type is not (SourceTypes.Crawl or SourceTypes.UrlList))
        {
            throw AdminFaults.Of(AdminErrorCodes.SourceNotWebsite);
        }

        Check(answers, StockholmTime.DayOf(admin.Now));
        // Before the level: a source that has been fetched is told what raising it does first.
        if (await FetchedBelowAsync(admin.Db, source.Id, source.Classification == Classification.Public ? Classification.Internal : source.Classification, ct))
        {
            throw AdminFaults.Of(await FetchingAgainAsync(admin.Db, source, ct) ? AdminErrorCodes.ClosedFetchingAgain : AdminErrorCodes.ClosedFetchedLower);
        }

        if (source.Classification == Classification.Public || collection.Classification == Classification.Public)
        {
            throw AdminFaults.Field("classification", AdminErrorCodes.ClosedNeverPublic);
        }

        var before = new ClosedCollectionAudit(await IsClosedAsync(admin.Db, collection.Id, ct), collection.McpAllowedAt, null);
        source.Closed = true;
        source.Readers = answers!.Readers;
        source.ClosedAt = admin.Now;
        source.ClosedBy = admin.Actor;
        source.OwnerAgreedBy = answers.OwnerAgreedBy!.Trim();
        source.OwnerAgreedOn = answers.OwnerAgreedOn;
        ShutMcp(admin, collection);
        return new AuditAlso(CloseAction, AuditEntityTypes.Collection, collection.Id, before, new ClosedCollectionAudit(true, null, source.Id))
        {
            Classification = collection.Classification,
        };
    }

    /// <summary>
    /// Whether the collection is closed: a source with the mark is left in it, deleted or not. A deleted source's row goes once its last
    /// document is purged (<c>config.rag_retention_config_step</c>), and the collection is open again with it.
    /// </summary>
    internal static Task<bool> IsClosedAsync(RagDbContext db, Guid collectionId, CancellationToken ct) =>
        db.Sources.AnyAsync(s => s.CollectionId == collectionId && s.Closed, ct);

    /// <summary>The level rule of a closed source or collection: never <c>public</c>, and never lower than now.</summary>
    internal static void CheckLevel(string now, string requested)
    {
        if (Levels.Rank(requested) < Levels.Rank(now))
        {
            throw AdminFaults.Field("classification", requested == Classification.Public ? AdminErrorCodes.ClosedNeverPublic : AdminErrorCodes.ClosedLevelLowered);
        }
    }

    /// <summary>What the pages say about <paramref name="collectionIds"/> that are closed; an open one is absent.</summary>
    internal static async Task<Dictionary<Guid, ClosedState>> OfAsync(RagDbContext db, IReadOnlyCollection<Guid> collectionIds, CancellationToken ct)
    {
        var rows = await db.Sources.AsNoTracking().Where(s => s.Closed && collectionIds.Contains(s.CollectionId))
            .Select(s => new { s.CollectionId, s.Settings, Deleted = s.DeletedAt != null }).ToListAsync(ct);
        return rows.GroupBy(r => r.CollectionId).ToDictionary(g => g.Key, g => new ClosedState(
            [.. g.SelectMany(r => SourceHosts.Of(r.Settings)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], g.All(r => r.Deleted)));
    }

    /// <summary>
    /// <see cref="OfAsync"/> for the collections an assistant links, only those the caller may see: a draft can name any collection, and
    /// one that isn't shared with the caller's departments tells nothing, as for its name.
    /// </summary>
    internal static async Task<Dictionary<Guid, ClosedState>> VisibleAsync(AdminContext admin, IReadOnlyCollection<Guid> collectionIds, CancellationToken ct) =>
        await OfAsync(admin.Db, await CollectionSharing.Visible(admin).Where(c => collectionIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct), ct);

    /// <summary>The hosts of the closed ones among <paramref name="links"/>' collections, from <see cref="OfAsync"/>.</summary>
    internal static IReadOnlyList<string> HostsOf(IReadOnlyDictionary<Guid, ClosedState> closed, IReadOnlyList<CollectionLink> links) =>
        [.. links.Select(l => closed.GetValueOrDefault(l.CollectionId)).OfType<ClosedState>().SelectMany(c => c.Hosts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// A change of a closed source's settings that takes in another host (<see cref="SourceHosts"/>): the confirmations were given for the
    /// hosts it had, so it takes <c>Manage</c> as the mark does. Returns the hosts gained; none for an open source.
    /// </summary>
    internal static IReadOnlyList<string> CheckHosts(AdminContext admin, Source source, string settings)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(source);
        if (!source.Closed)
        {
            return [];
        }

        string[] gained = [.. SourceHosts.Of(settings).Except(SourceHosts.Of(source.Settings), StringComparer.Ordinal)];
        return gained.Length == 0 || admin.Holds(AdminPolicies.Manage)
            ? gained
            : throw AdminFaults.Of(AdminErrorCodes.ClosedHostManageOnly, new Dictionary<string, string> { ["host"] = string.Join(", ", gained) });
    }

    /// <summary>The write of <see cref="CheckHosts"/>'s hosts: the collection's MCP switch is off again, as for a further closed source. Its audit entry.</summary>
    internal static async Task<AuditAlso> AddHostsAsync(AdminContext admin, Source source, IReadOnlyList<string> gained, CancellationToken ct)
    {
        var collection = await admin.Db.Collections.SingleAsync(c => c.Id == source.CollectionId, ct);
        var before = new ClosedCollectionAudit(true, collection.McpAllowedAt, null);
        ShutMcp(admin, collection);
        return new AuditAlso(HostsAction, AuditEntityTypes.Collection, collection.Id, before, new ClosedCollectionAudit(true, null, source.Id) { Hosts = gained })
        {
            Classification = collection.Classification,
        };
    }

    /// <summary>
    /// MCP off, and the collection stamped: its version moves, so a platform admin's <i>Allow</i> made on a page from before is a
    /// <c>concurrent_change</c>.
    /// </summary>
    private static void ShutMcp(AdminContext admin, Collection collection)
    {
        collection.McpAllowedAt = null;
        collection.McpAllowedBy = null;
        collection.UpdatedAt = admin.Now;
        collection.UpdatedBy = admin.Actor;
    }

    /// <summary>
    /// Whether anything of the source is stored below <paramref name="level"/>, or may still be on its way there
    /// (<c>config.rag_source_fetched_below</c>, which the mark's trigger asks too).
    /// </summary>
    private static Task<bool> FetchedBelowAsync(RagDbContext db, Guid sourceId, string level, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""SELECT config.rag_source_fetched_below({sourceId}, {level}) AS "Value" """).SingleAsync(ct);

    /// <summary>
    /// Whether the source's pages are on their way to its level (engine design §15): a run or a sync of it is going or waiting, or the
    /// scheduler's next pass starts one, since the newest sync was at another level.
    /// </summary>
    private static async Task<bool> FetchingAgainAsync(RagDbContext db, Source source, CancellationToken ct)
    {
        if (source.Classification == Classification.Public || source.State != SourceStates.Active)
        {
            return false;
        }

        var sync = JobDedupKeys.Sync(source.Id);
        return await db.Runs.AnyAsync(r => r.SourceId == source.Id && r.State == RunStates.Running, ct)
            || await db.Jobs.AnyAsync(j => j.DedupKey == sync && (j.State == JobStates.Queued || j.State == JobStates.Running), ct)
            || await db.Runs.Where(r => r.SourceId == source.Id && r.Kind == RunKinds.Sync).OrderByDescending(r => r.StartedAt).Select(r => r.Classification)
                .FirstOrDefaultAsync(ct) is { } newest && newest != source.Classification;
    }

    /// <summary>The answer to who can read the pages, then the confirmations; each refusal names its field.</summary>
    private static void Check(ClosedAnswers? answers, DateOnly today)
    {
        switch (answers?.Readers)
        {
            case SourceReaders.Everyone:
                break;
            case SourceReaders.Some:
                throw AdminFaults.Field("closed.readers", AdminErrorCodes.ClosedReadersSome);
            case SourceReaders.Mixed:
                throw AdminFaults.Field("closed.readers", AdminErrorCodes.ClosedReadersMixed);
            default:
                throw AdminFaults.Field("closed.readers", AdminErrorCodes.InvalidValue);
        }

        if (!answers.EveryoneGetsAnswers)
        {
            throw AdminFaults.Field("closed.everyoneGetsAnswers", AdminErrorCodes.ClosedNotConfirmed);
        }

        if (!answers.OwnerAgreed)
        {
            throw AdminFaults.Field("closed.ownerAgreed", AdminErrorCodes.ClosedNotConfirmed);
        }

        CheckOwner("closed.", answers.OwnerAgreedBy, answers.OwnerAgreedOn, today);
    }

    /// <summary>Who agreed for the site's owner, and a day that has been; the fields are named after <paramref name="prefix"/>.</summary>
    internal static void CheckOwner(string prefix, string? agreedBy, DateOnly? agreedOn, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(agreedBy))
        {
            throw AdminFaults.Field(prefix + "ownerAgreedBy", AdminErrorCodes.InvalidValue);
        }

        if (agreedOn is not { } day || day > today)
        {
            throw AdminFaults.Field(prefix + "ownerAgreedOn", AdminErrorCodes.InvalidValue);
        }
    }
}

/// <summary>
/// The answers that mark a source closed: who can read the pages at the site today (<see cref="SourceReaders"/>), and the two
/// confirmations, given once: everyone who can use the knowledge base gets answers from every page the server can open, and the site's
/// owner has agreed that the pages are read, by whom and when.
/// </summary>
public sealed record ClosedAnswers : AdminRequest
{
    [Required, StringLength(20)]
    public string Readers { get; init; } = "";

    public bool EveryoneGetsAnswers { get; init; }

    public bool OwnerAgreed { get; init; }

    [StringLength(200)]
    public string? OwnerAgreedBy { get; init; }

    public DateOnly? OwnerAgreedOn { get; init; }
}

public sealed record SourceCloseRequest : AdminRequest
{
    [Required]
    public ClosedAnswers? Closed { get; init; }

    [Required]
    public string? Version { get; init; }
}

public sealed record CollectionMcpRequest : AdminRequest
{
    [Required]
    public bool? Allowed { get; init; }

    [Required]
    public string? Version { get; init; }
}

/// <summary>A closed source's answers as its page shows them; <see cref="ClosedByName"/>: the name the audit log recorded, else null.</summary>
public sealed record ClosedSourceDto(string Readers, DateTimeOffset ClosedAt, string ClosedBy, string OwnerAgreedBy, DateOnly OwnerAgreedOn)
{
    public string? ClosedByName { get; init; }

    /// <summary>A platform admin's approval of its connection, without which nothing is fetched.</summary>
    public required SourceApprovalDto Approval { get; init; }
}

/// <summary>
/// A closed collection: the hosts its closed sources come from, and <see cref="Removing"/> when all of them are deleted and their
/// documents are not yet purged.
/// </summary>
public sealed record ClosedState(IReadOnlyList<string> Hosts, bool Removing)
{
    /// <summary>When and by whom MCP clients were let in; null: they are not. Only on the owner's detail.</summary>
    public DateTimeOffset? McpAllowedAt { get; init; }

    public string? McpAllowedBy { get; init; }

    public string? McpAllowedByName { get; init; }
}

/// <summary>The audit of a mark on its collection: closed or not, the MCP switch it turned off, and the source.</summary>
public sealed record ClosedCollectionAudit(bool Closed, DateTimeOffset? McpAllowedAt, Guid? SourceId)
{
    /// <summary>The hosts a change of a closed source's settings added; null for the mark itself.</summary>
    public IReadOnlyList<string>? Hosts { get; init; }
}
