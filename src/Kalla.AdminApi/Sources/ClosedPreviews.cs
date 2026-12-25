using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Sources;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// Checks and previews of websites that aren't open to everyone (Decisions "Sources that need a sign-in"): they show what the server can read
/// there, so they are for an administrator of the department that owns the closed source, never for an editor or another department, and each
/// is audited. The same holds for what an earlier one stored, also when it was made before the source was marked or its hosts were approved.
/// The worker refuses the fetch itself, whatever is asked for here; this is where the caller is told why.
/// </summary>
internal static class ClosedPreviews
{
    /// <summary>The audit action of reading what a preview of a closed source stored.</summary>
    public const string ViewAction = "preview.view";

    /// <summary>
    /// Before a check or a preview is queued: <paramref name="source"/> (null for a form that isn't saved) would fetch pages from
    /// <paramref name="hosts"/> and read the sitemaps on <paramref name="sitemaps"/>; none when stored documents are shown and nothing is fetched.
    /// </summary>
    public static async Task CheckStartAsync(AdminContext admin, Source? source, IReadOnlyList<string> hosts, IReadOnlyList<string> sitemaps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(sitemaps);
        if (source is { Closed: true } && !admin.Holds(AdminPolicies.Manage))
        {
            throw AdminFaults.Of(AdminErrorCodes.ClosedPreviewManageOnly);
        }

        SourceApprovals.RequireAnswering(source, admin.Now);
        if (hosts.Count == 0)
        {
            return;
        }

        if (source is not null)
        {
            SourceApprovals.RequireInForce(source, admin.Now);
        }

        var reservations = await SourceApprovals.ReservationsAsync(admin.Db, ct);
        var asker = source is null ? Asker.NoSource : Asker.Source(source.Id, source.Closed);
        foreach (var (host, page) in hosts.Select(h => (h, true)).Concat(sitemaps.Select(h => (h, false))))
        {
            switch (reservations.Refusal(host, asker, page, admin.Now))
            {
                case HostRefusals.Reserved:
                    throw AdminFaults.Of(AdminErrorCodes.HostReserved, new Dictionary<string, string> { ["host"] = host });
                case HostRefusals.NotApproved:
                    throw AdminFaults.Of(AdminErrorCodes.ClosedNotApproved);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="job"/> shows something of a closed source: it was for one, or its addresses are on a host that is one's now.
    /// Refuses a caller who isn't an administrator of the department of each, and everyone while the content is out of the answers. Returns that source, for the audit log; null for a job of open ones.
    /// </summary>
    public static async Task<Guid?> CheckReadAsync(AdminContext admin, Job job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(job);
        if (job.Class != JobClasses.Preview)
        {
            return null;
        }

        var (sourceId, hosts) = SubjectOf(job.Payload);
        var reservations = await SourceApprovals.ReservationsAsync(admin.Db, ct);
        var reserved = hosts.Where(reservations.IsReserved).ToList();
        var closed = sourceId is { } id && await admin.Db.Sources.AsNoTracking().AnyAsync(s => s.Id == id && s.Closed, ct);
        if (!closed && reserved.Count == 0)
        {
            return null;
        }

        // A deleted source still holds its hosts, and its department still owns what was shown of them.
        var collections = CollectionEndpoints.Scoped(admin).Select(c => c.Id);
        var own = admin.Holds(AdminPolicies.Manage)
            ? (await admin.Db.Sources.AsNoTracking().Where(s => s.Closed && collections.Contains(s.CollectionId)).ToListAsync(ct)).ToDictionary(s => s.Id)
            : [];
        if ((closed && !own.ContainsKey(sourceId!.Value)) || !reserved.TrueForAll(h => reservations.HoldersOf(h).Any(own.ContainsKey)))
        {
            throw AdminFaults.Of(AdminErrorCodes.ClosedPreviewManageOnly);
        }

        // Text of the site, stored before the day: as the site's own pages, it is shown while a source of it answers.
        bool Answers(Guid holder) => own.TryGetValue(holder, out var source) && !(source.WithheldFrom <= admin.Now);
        return (!closed || Answers(sourceId!.Value)) && reserved.TrueForAll(h => reservations.HoldersOf(h).Any(Answers))
            ? closed ? sourceId : reservations.HoldersOf(reserved[0]).First(Answers)
            : throw AdminFaults.Of(AdminErrorCodes.ClosedWithheld);
    }

    /// <summary>The source and the hosts a preview's payload names: its addresses, a checked form's settings with their sitemaps, or a sampled host.</summary>
    private static (Guid? SourceId, IReadOnlyList<string> Hosts) SubjectOf(string payload)
    {
        using var json = JsonDocument.Parse(payload);
        var root = json.RootElement;
        List<string> hosts = [.. SourceHosts.Of(root), .. SitemapsOf(root)];
        if (root.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
        {
            hosts.AddRange([.. SourceHosts.Of(settings), .. SitemapsOf(settings)]);
        }

        if (root.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String)
        {
            hosts.AddRange(SourceHosts.OfAddresses([url.GetString()!]));
        }

        return (root.TryGetProperty("sourceId", out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var source) ? source : null,
            [.. hosts.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>The hosts of the sitemaps that <paramref name="settings"/> name.</summary>
    internal static IReadOnlyList<string> SitemapsOf(JsonElement settings) =>
        settings.TryGetProperty("sitemaps", out var sitemaps) && sitemaps.ValueKind == JsonValueKind.Array
            ? SourceHosts.OfAddresses(sitemaps.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!)) : [];
}
