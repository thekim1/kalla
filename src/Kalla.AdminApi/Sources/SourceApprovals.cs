using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.Pipelines.Sources;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using SourceTypes = Kalla.Domain.Entities.SourceTypes;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// A platform admin's approval of a closed source's connection (Decisions "Sources that need a sign-in"): the hosts, the method, who can read
/// the pages and the site owner's consent, for 12 months. It reserves the hosts: no source that isn't approved for them fetches them again, so
/// the approver sees first which sources would stop, and confirms exactly those. Ending it stops the crawl as its end does; the content goes on
/// answering until its day (<see cref="Source.WithheldFrom"/>), unless the platform admin takes it out at once, then or later.
/// </summary>
public static class SourceApprovals
{
    public const string ApproveAction = "approve";
    public const string EndAction = "end-approval";
    public const string WithholdAction = "withhold";

    public static RouteGroupBuilder MapSourceApprovals(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var approval = api.MapGroup("/sources/{id:guid}/approval").WithTags("Sources").RequireAuthorization(AdminPolicies.Admin);

        approval.MapGet("", async (Guid id, AdminContext admin, CancellationToken ct) => await ReviewAsync(admin, await ClosedAsync(admin, id, ct), ct))
            .WithName("GetSourceApproval").WithSummary("What an approval of a closed source would cover, and the sources that would stop fetching its hosts (platform admins)");

        approval.MapPost("", async (Guid id, SourceApproveRequest request, AdminContext admin, CancellationToken ct) =>
                await SourceDto.LoadAsync(admin, await admin.WriteAsync(async attempt =>
                {
                    var source = await ClosedAsync(admin, id, attempt);
                    admin.ExpectVersion(source, request.Version);
                    if (!request.Checked)
                    {
                        throw AdminFaults.Field("checked", AdminErrorCodes.ClosedNotConfirmed);
                    }

                    ClosedSources.CheckOwner("", request.OwnerAgreedBy, request.OwnerAgreedOn, StockholmTime.DayOf(admin.Now));
                    var review = await ReviewAsync(admin, source, attempt);
                    if (review.Conflicts.Count > 0 && !string.Equals(review.ConflictToken, request.ConflictToken, StringComparison.Ordinal))
                    {
                        // None was confirmed, or another source fetches a host since: the approver reads the list as it is now.
                        throw AdminFaults.Of(AdminErrorCodes.HostInUse,
                            new Dictionary<string, string> { ["host"] = string.Join(", ", review.Conflicts.Select(c => c.Host).Distinct(StringComparer.Ordinal)) });
                    }

                    var before = SourceAudit.Of(source);
                    source.ApprovedAt = admin.Now;
                    source.ApprovedBy = admin.Actor;
                    source.ApprovedUntil = SourceApprovalTerms.EndOf(admin.Now);
                    source.ApprovedHosts = [.. review.Hosts];
                    source.ApprovedMethod = review.Method;
                    source.ApprovedReaders = source.Readers;
                    source.ApprovalEndedAt = null;
                    source.ApprovalEndedBy = null;
                    source.WithheldAt = null; // what was out of the answers is back at once
                    source.WithheldBy = null;
                    source.ReservedHosts = [.. source.ReservedHosts.Union(review.Hosts, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
                    source.OwnerAgreedBy = request.OwnerAgreedBy!.Trim();
                    source.OwnerAgreedOn = request.OwnerAgreedOn;
                    source.UpdatedAt = admin.Now;
                    source.UpdatedBy = admin.Actor;
                    return new AdminChange<Source>(source, ApproveAction, AuditEntityTypes.Source, source.Id, before,
                        new { source = SourceAudit.Of(source), own = IsOwn(source), stopped = review.Conflicts.Select(c => new { c.Host, c.SourceId }) })
                    {
                        DepartmentId = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt), Classification = source.Classification,
                    };
                }, ct), ct))
            .WithName("ApproveSource").WithSummary("Approve a closed source's hosts, method, readers and consent for 12 months; its hosts are then its own (platform admins)");

        approval.MapPost("/end", async (Guid id, SourceApprovalEndRequest request, AdminContext admin, CancellationToken ct) =>
                await SourceDto.LoadAsync(admin, await admin.WriteAsync(async attempt =>
                {
                    var source = await ClosedAsync(admin, id, attempt);
                    admin.ExpectVersion(source, request.Version);
                    if (source.ApprovedUntil is not { } until || until <= admin.Now)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.ClosedNotApproved);
                    }

                    var before = SourceAudit.Of(source);
                    source.ApprovedUntil = admin.Now;
                    source.ApprovalEndedAt = admin.Now;
                    source.ApprovalEndedBy = admin.Actor;
                    if (request.Withhold)
                    {
                        source.WithheldAt = admin.Now;
                        source.WithheldBy = admin.Actor;
                    }

                    source.UpdatedAt = admin.Now;
                    source.UpdatedBy = admin.Actor;
                    return new AdminChange<Source>(source, EndAction, AuditEntityTypes.Source, source.Id, before, SourceAudit.Of(source))
                    {
                        DepartmentId = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt), Classification = source.Classification,
                    };
                }, ct), ct))
            .WithName("EndSourceApproval").WithSummary("End a closed source's approval now: the crawl stops, and the content leaves the answers after 90 days or, with withhold, at once (platform admins)");

        // Afterwards: the approval has ended or run out, or there never was one, and the content still answers.
        approval.MapPost("/withhold", async (Guid id, VersionRequest request, AdminContext admin, CancellationToken ct) =>
                await SourceDto.LoadAsync(admin, await admin.WriteAsync(async attempt =>
                {
                    var source = await ClosedAsync(admin, id, attempt);
                    admin.ExpectVersion(source, request.Version);
                    RequireAnswering(source, admin.Now);
                    if (source.ApprovedUntil > admin.Now)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.ClosedApprovalInForce);
                    }

                    var before = SourceAudit.Of(source);
                    source.WithheldAt = admin.Now;
                    source.WithheldBy = admin.Actor;
                    source.UpdatedAt = admin.Now;
                    source.UpdatedBy = admin.Actor;
                    return new AdminChange<Source>(source, WithholdAction, AuditEntityTypes.Source, source.Id, before, SourceAudit.Of(source))
                    {
                        DepartmentId = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt), Classification = source.Classification,
                    };
                }, ct), ct))
            .WithName("WithholdSource").WithSummary("Take the content of a closed source without an approval in force out of the answers now, until it is approved again (platform admins)");

        return api;
    }

    /// <summary>The approval as its row holds it.</summary>
    internal static SourceApproval Of(Source source) => new(source.ApprovedHosts, source.ApprovedMethod, source.ApprovedReaders, source.ApprovedUntil, source.ClosedAt, source.WithheldAt);

    /// <summary>Where the source's approval stands now (<see cref="SourceApprovalStates"/>); null for an open source.</summary>
    internal static string? StateOf(Source source, DateTimeOffset now) => source.Closed ? Of(source).State(source.Settings, source.Readers, now) : null;

    /// <summary>A closed source fetches nothing without an approval in force: refused here, before a job is queued that would end at once.</summary>
    internal static void RequireInForce(Source source, DateTimeOffset now)
    {
        if (StateOf(source, now) is not (null or SourceApprovalStates.Approved))
        {
            throw AdminFaults.Of(AdminErrorCodes.ClosedNotApproved);
        }
    }

    /// <summary>The text of a source whose content is out of the answers is not shown here either, until the source is approved again.</summary>
    internal static async Task RequireAnsweringAsync(AdminContext admin, Guid sourceId, CancellationToken ct) =>
        RequireAnswering(await admin.Db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct), admin.Now);

    internal static void RequireAnswering(Source? source, DateTimeOffset now)
    {
        if (source is not null && StateOf(source, now) == SourceApprovalStates.Withheld)
        {
            throw AdminFaults.Of(AdminErrorCodes.ClosedWithheld);
        }
    }

    /// <summary>
    /// The sources in <paramref name="collections"/> whose content is out of the answers, deleted ones too until their documents are purged: a
    /// handful of rows, asked by the pages that show something made from documents. Each with the moment it left the answers. Null: which
    /// knowledge bases are meant is not known, so every one is.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> WithheldAsync(RagDbContext db, IReadOnlyCollection<Guid>? collections, DateTimeOffset now, CancellationToken ct) =>
        (await db.Sources.AsNoTracking().Where(s => s.Closed && (collections == null || collections.Contains(s.CollectionId))).ToListAsync(ct))
        .Where(s => s.WithheldFrom <= now).ToDictionary(s => s.Id, s => s.WithheldFrom!.Value);

    /// <summary>
    /// A change of a closed source's settings: a host that is taken out needs no approval, and one that comes back does, so the approval keeps
    /// only what the source still has. The host stays reserved until nothing of it is left.
    /// </summary>
    internal static void KeepHosts(Source source, string settings) =>
        source.ApprovedHosts = [.. source.ApprovedHosts.Intersect(SourceHosts.Of(settings), StringComparer.Ordinal)];

    /// <summary>The closed sources' hosts, read in the caller's transaction: a handful of rows, on the pages and writes of a source and on Home.</summary>
    internal static async Task<HostReservations> ReservationsAsync(RagDbContext db, CancellationToken ct) =>
        new((await db.Sources.AsNoTracking().Where(s => s.Closed)
                .Select(s => new { s.Id, s.Settings, s.Readers, s.ApprovedHosts, s.ApprovedMethod, s.ApprovedReaders, s.ApprovedUntil, s.ClosedAt, s.WithheldAt, s.ReservedHosts, Deleted = s.DeletedAt != null })
                .ToListAsync(ct))
            .Select(s => new ClosedSourceRow(s.Id, s.Settings, s.Readers, new SourceApproval(s.ApprovedHosts, s.ApprovedMethod, s.ApprovedReaders, s.ApprovedUntil, s.ClosedAt, s.WithheldAt),
                s.ReservedHosts, s.Deleted)));

    /// <summary>
    /// An open source's settings that take in a host which belongs to a closed one: it would skip the pages, so it isn't saved. A host the
    /// source had already is left to its admin, and a closed source's hosts are its own approval's.
    /// </summary>
    internal static async Task RequireFreeAsync(AdminContext admin, Source? before, string settings, CancellationToken ct)
    {
        if (before?.Closed == true)
        {
            return;
        }

        var reservations = await ReservationsAsync(admin.Db, ct);
        var had = before is null ? [] : SourceHosts.Of(before.Settings);
        if (SourceHosts.Of(settings).Except(had, StringComparer.Ordinal).FirstOrDefault(reservations.IsReserved) is { } host)
        {
            throw AdminFaults.Of(AdminErrorCodes.HostReserved, new Dictionary<string, string> { ["host"] = host });
        }
    }

    /// <summary>Whether the approver also marked the source: there may be no other platform admin, so it is allowed, and said.</summary>
    internal static bool IsOwn(Source source) => source.ApprovedBy is { } by && string.Equals(by, source.ClosedBy, StringComparison.Ordinal);

    private static async Task<Source> ClosedAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var source = await SourceEndpoints.Scoped(admin).SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        return source.Closed ? source : throw AdminFaults.Of(AdminErrorCodes.SourceNotClosed);
    }

    private static async Task<SourceApprovalReview> ReviewAsync(AdminContext admin, Source source, CancellationToken ct)
    {
        var hosts = SourceHosts.Of(source.Settings);
        var conflicts = await ConflictsAsync(admin, source.Id, hosts, ct);
        return new SourceApprovalReview(source.Id, source.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), hosts, Of(source).Uncovered(source.Settings),
            SourceMethods.ServerAddress, source.Readers!, source.OwnerAgreedBy!, source.OwnerAgreedOn!.Value, SourceApprovalTerms.EndOf(admin.Now),
            string.Equals(source.ClosedBy, admin.Actor, StringComparison.Ordinal), conflicts, conflicts.Count == 0 ? null : TokenOf(source.Id, conflicts));
    }

    /// <summary>
    /// The open website sources that fetch one of <paramref name="hosts"/> today and would stop: those whose settings name it, and those that
    /// hold a page of it by another way (a redirect). In every department, a source with public pages of the host first. None for a host that is
    /// reserved already, and no closed source: one that isn't approved fetches nothing. Read when an admin opens or gives an approval: the pages
    /// are counted over the whole crawl frontier.
    /// </summary>
    private static async Task<IReadOnlyList<ReservedHostConflict>> ConflictsAsync(AdminContext admin, Guid sourceId, IReadOnlyList<string> hosts, CancellationToken ct)
    {
        var reservations = await ReservationsAsync(admin.Db, ct);
        var byKey = hosts.Where(h => !reservations.IsReserved(h)).GroupBy(SourceHosts.ReservationKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (byKey.Count == 0)
        {
            return [];
        }

        // A frontier row's host carries its port; the reservation holds for every port, and for the www. name.
        string[] names = [.. byKey.Keys.SelectMany(k => new[] { k, "www." + k })];
        string[] ported = [.. names.Select(n => n + ":%")];
        var pages = await admin.Db.Database.SqlQuery<PagesOfHost>($"""
            SELECT d."SourceId", f."Host", count(*)::int AS "Pages"
            FROM content."CrawlFrontier" f
            JOIN content."CrawlClaims" c ON c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash"
            JOIN content."Documents" d ON d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND d."IdentityHash" = c."UrlHash" AND d."DeletedAt" IS NULL
            WHERE f."Host" = ANY ({names}) OR f."Host" LIKE ANY ({ported})
            GROUP BY d."SourceId", f."Host"
            """).ToListAsync(ct);
        var counts = pages.GroupBy(p => (p.SourceId, Key: SourceHosts.ReservationKey(WithoutPort(p.Host)))).ToDictionary(g => g.Key, g => g.Sum(p => p.Pages));
        var sources = await (from s in admin.Db.Sources.AsNoTracking()
                             join c in admin.Db.Collections.AsNoTracking() on s.CollectionId equals c.Id
                             join d in admin.Db.Departments.AsNoTracking() on c.DepartmentId equals (Guid?)d.Id
                             where s.DeletedAt == null && c.DeletedAt == null && s.Id != sourceId && !s.Closed && (s.Type == SourceTypes.Crawl || s.Type == SourceTypes.UrlList)
                             select new { s.Id, s.Name, s.Settings, s.Classification, CollectionId = c.Id, CollectionName = c.Name, CollectionLevel = c.Classification,
                                 DepartmentName = d.Name }).ToListAsync(ct);
        return
        [
            .. from s in sources
               let named = SourceHosts.Of(s.Settings).Select(SourceHosts.ReservationKey).ToHashSet(StringComparer.Ordinal)
               from key in byKey.Keys
               let held = counts.GetValueOrDefault((s.Id, key))
               where named.Contains(key) || held > 0
               let isPublic = held > 0 && s.Classification == Classification.Public && s.CollectionLevel == Classification.Public
               orderby isPublic descending, s.DepartmentName, s.CollectionName, s.Name, s.Id, key
               select new ReservedHostConflict(byKey[key], s.Id, s.Name, s.CollectionId, s.CollectionName, s.DepartmentName, held, isPublic),
        ];
    }

    private static string WithoutPort(string authority) => authority.LastIndexOf(':') is var at and > 0 && at > authority.LastIndexOf(']') ? authority[..at] : authority;

    /// <summary>The confirmation that the approver saw these conflicts: a hash of the source, and of who fetches what (not a secret). The page counts move by themselves, whether a source has public pages does not.</summary>
    private static string TokenOf(Guid sourceId, IReadOnlyList<ReservedHostConflict> conflicts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sourceId.ToString("N") + "\n" +
            string.Join('\n', conflicts.Select(c => $"{c.Host} {c.SourceId:N} {c.Public}").Order(StringComparer.Ordinal)))))[..32];

    private sealed record PagesOfHost(Guid SourceId, string Host, int Pages);
}

/// <summary>
/// What a platform admin reads before approving: the hosts (<see cref="NewHosts"/> those no approval covers yet), the method, the site's own
/// readers and the owner's consent, the end it would get, whether the approver marked the source themselves (<see cref="Own"/>), and the
/// sources that would stop, with the token that confirms them.
/// </summary>
public sealed record SourceApprovalReview(Guid SourceId, string Version, IReadOnlyList<string> Hosts, IReadOnlyList<string> NewHosts, string Method, string Readers,
    string OwnerAgreedBy, DateOnly OwnerAgreedOn, DateTimeOffset Until, bool Own, IReadOnlyList<ReservedHostConflict> Conflicts, string? ConflictToken);

/// <summary>
/// A source that would stop fetching <see cref="Host"/>: its knowledge base and department, how many of its pages come from the host now, and
/// whether they are public already (<see cref="Public"/>).
/// </summary>
public sealed record ReservedHostConflict(string Host, Guid SourceId, string SourceName, Guid CollectionId, string CollectionName, string DepartmentName, int Pages,
    bool Public);

public sealed record SourceApproveRequest : AdminRequest
{
    /// <summary>The version of the source the approver read (<see cref="SourceApprovalReview.Version"/>): another one may have other hosts.</summary>
    [Required]
    public string? Version { get; init; }

    /// <summary>The approver has checked the hosts, who can read the pages and that the site's owner agrees.</summary>
    public bool Checked { get; init; }

    [StringLength(200)]
    public string? OwnerAgreedBy { get; init; }

    public DateOnly? OwnerAgreedOn { get; init; }

    /// <summary><see cref="SourceApprovalReview.ConflictToken"/>, when other sources would stop.</summary>
    [StringLength(64)]
    public string? ConflictToken { get; init; }
}

/// <summary>The approval ends now; <see cref="Withhold"/>: the content leaves the answers now too, instead of after its 90 days.</summary>
public sealed record SourceApprovalEndRequest : AdminRequest
{
    [Required]
    public string? Version { get; init; }

    public bool Withhold { get; init; }
}

/// <summary>
/// A closed source's approval on its page. <see cref="State"/>: see <see cref="SourceApprovalStates"/>; everything about an approval is null
/// until there was one. <see cref="WithheldFrom"/>: the day the content leaves the answers, or left them; <see cref="WithheldAt"/> when a platform
/// admin took it out. <see cref="NewHosts"/>: hosts of the source that wait for one. <see cref="Own"/>: given by whoever marked the source.
/// </summary>
public sealed record SourceApprovalDto(string State, IReadOnlyList<string> Hosts, IReadOnlyList<string> NewHosts, string Method, DateTimeOffset? ApprovedAt, string? ApprovedBy,
    DateTimeOffset? Until, DateTimeOffset? WithheldFrom, DateTimeOffset? EndedAt, string? EndedBy, bool Own)
{
    public string? ApprovedByName { get; init; }

    public string? EndedByName { get; init; }

    public DateTimeOffset? WithheldAt { get; init; }

    public string? WithheldBy { get; init; }

    public string? WithheldByName { get; init; }

    internal static SourceApprovalDto Of(Source source, IReadOnlyDictionary<string, string> names, DateTimeOffset now)
    {
        var approval = SourceApprovals.Of(source);
        return new SourceApprovalDto(approval.State(source.Settings, source.Readers, now), SourceHosts.Of(source.Settings), approval.Uncovered(source.Settings),
            SourceMethods.ServerAddress, source.ApprovedAt, source.ApprovedBy, source.ApprovedUntil, approval.WithheldFrom, source.ApprovalEndedAt, source.ApprovalEndedBy,
            SourceApprovals.IsOwn(source))
        {
            ApprovedByName = names.Name(source.ApprovedBy), EndedByName = names.Name(source.ApprovalEndedBy),
            WithheldAt = source.WithheldAt, WithheldBy = source.WithheldBy, WithheldByName = names.Name(source.WithheldBy),
        };
    }
}
