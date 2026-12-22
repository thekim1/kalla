using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Documents;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// Runs and the crawl report (admin design §4.5 "Sources, runs, uploads", P1a item 14b): a source's runs and a run's items
/// by keyset, a run with its <c>Report</c>, and <c>cancel-run</c>. A run is in scope when its source is.
/// </summary>
public static class RunEndpoints
{
    public static RouteGroupBuilder MapRuns(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/sources/{id:guid}/runs", (Guid id, Guid? after, int? limit, AdminContext admin, CancellationToken ct) => ListAsync(admin, id, after, limit, ct))
            .RequireAuthorization(AdminPolicies.Read).WithTags("Runs").WithName("ListRuns").WithSummary("A source's runs, newest first (keyset)");

        var runs = api.MapGroup("/runs").WithTags("Runs");

        runs.MapGet("/{id:guid}", (Guid id, AdminContext admin, CancellationToken ct) => ReadAsync(admin, id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetRun").WithSummary("A run with its crawl report");

        runs.MapPost("/{id:guid}/continue", (Guid id, AdminContext admin, CancellationToken ct) => RunContinuation.ContinueAsync(id, admin, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("ContinueRun")
            .WithSummary("Continue a crawl run from the pages it left open or failed (#804); answers the running run or queued sync when there is one");

        runs.MapGet("/{id:guid}/items", async (Guid id, long? after, int? limit, string? outcome, string? reason, string? q, AdminContext admin, CancellationToken ct) =>
            {
                var run = await ReadableRunAsync(admin, id, ct);
                var take = Keyset.Take(limit);
                // RunItems is partitioned by day: bound the scan to the run's days.
                var from = run.StartedAt.UtcDateTime.Date;
                var query = admin.Db.RunItems.AsNoTracking().Where(i => i.RunId == id && i.CreatedAt >= from);
                if (run.FinishedAt is { } finished)
                {
                    var to = finished.UtcDateTime.Date.AddDays(1);
                    query = query.Where(i => i.CreatedAt < to);
                }

                if (!string.IsNullOrWhiteSpace(outcome))
                {
                    query = query.Where(i => i.Outcome == outcome);
                }

                if (!string.IsNullOrWhiteSpace(reason))
                {
                    query = query.Where(i => i.Reason == reason);
                }

                if (!string.IsNullOrWhiteSpace(q))
                {
                    // An upload's item is found by its file name too, the name the page shows.
                    var pattern = Like.Contains(q.Trim());
                    // The matching uploads are read once, then compared as a list: a subquery under the OR would run per item.
                    var named = await admin.Db.Uploads.AsNoTracking()
                        .Where(u => u.SourceId == run.SourceId && EF.Functions.ILike(u.FileName, pattern, Like.EscapeCharacter))
                        .Select(u => UploadIdentityPrefix + u.Id.ToString()).ToListAsync(ct);
                    // An e-mail's attachment carries its upload's identity and #att/<n>: its first characters are the upload's.
                    query = named.Count == 0
                        ? query.Where(i => EF.Functions.ILike(i.Identity, pattern, Like.EscapeCharacter))
                        : query.Where(i => EF.Functions.ILike(i.Identity, pattern, Like.EscapeCharacter) || named.Contains(i.Identity.Substring(0, UploadIdentityLength)));
                }

                if (after is { } last)
                {
                    query = query.Where(i => i.Id > last);
                }

                var rows = await query.OrderBy(i => i.Id).Take(take + 1)
                    .Select(i => new RunItemDto(i.Id, i.CreatedAt, i.DocumentId, i.Identity, null, i.Outcome, i.Reason, i.Strategy, i.DurationMs, i.CostUsd))
                    .ToListAsync(ct);
                var names = await UploadNamesAsync(admin, run.SourceId, rows.Select(i => i.Identity), ct);
                return KeysetPage.From(rows.Select(i => names.TryGetValue(i.Identity, out var name) ? i with { Name = name } : i).ToList(), take, i => i.Id);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListRunItems").WithSummary("A run's items (keyset; outcome, reason, q)");

        runs.MapPost("/{id:guid}/cancel", (Guid id, AdminContext admin, CancellationToken ct) => CancelAsync(admin, id, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("CancelRun").WithSummary("Cancel a running run (command cancel-run)");

        runs.MapGet("/{id:guid}/deletions", async (Guid id, string? format, Guid? after, int? limit, AdminContext admin, CancellationToken ct) =>
            {
                var run = await ReadableRunAsync(admin, id, ct);
                var proposals = admin.Db.DeletionProposals.AsNoTracking().Where(p => p.RunId == run.Id);
                IQueryable<DeletionProposalDto> Rows(IQueryable<DeletionProposal> source) =>
                    from p in source.OrderBy(p => p.DocumentId)
                    join d in admin.Db.Documents.AsNoTracking() on p.DocumentId equals d.Id
                    select new DeletionProposalDto(p.DocumentId, d.Title, d.Url ?? d.DisplayName, p.Reason, p.Exempt, p.Decision, d.LastSeenAt);
                if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
                {
                    var all = (await Rows(proposals).ToListAsync(ct)).OrderBy(p => p.DocumentId).ToList();
                    return Results.Text(Csv.Of(["documentId", "title", "url", "reason", "exempt", "decision", "lastSeenAt"],
                        all.Select(p => new[] { p.DocumentId.ToString(), p.Title, p.Url, p.Reason, p.Exempt ? "true" : "false", p.Decision,
                            p.LastSeenAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture) })), "text/csv; charset=utf-8");
                }

                var take = Keyset.Take(limit);
                if (after is { } last)
                {
                    proposals = proposals.Where(p => p.DocumentId.CompareTo(last) > 0);
                }

                var rows = (await Rows(proposals.OrderBy(p => p.DocumentId).Take(take + 1)).ToListAsync(ct)).OrderBy(p => p.DocumentId).ToList();
                // The guard's limits for the card's explanation (§5.5.3): every reader, not only the platform admin of Settings.
                var settings = await admin.Db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new PlatformSettings();
                var (items, next) = KeysetPage.From(rows, take, p => p.DocumentId);
                return Results.Ok(new DeletionProposalPage(items, next,
                    new DeletionGuardLimits(settings.DeletionGuardPercent, settings.DeletionGuardMinCount, settings.DeletionGuardMaxCount)));
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListDeletionProposals").WithSummary("A run's deletion proposals (keyset, or format=csv for all)");

        runs.MapPost("/{id:guid}/deletions/confirm", (Guid id, DeletionDecisionRequest request, AdminContext admin, CancellationToken ct) =>
                DecideAsync(id, confirm: true, request, admin, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("ConfirmDeletions").WithSummary("Delete the proposed documents (V28; command confirm-deletion)");

        runs.MapPost("/{id:guid}/deletions/reject", (Guid id, DeletionDecisionRequest request, AdminContext admin, CancellationToken ct) =>
                DecideAsync(id, confirm: false, request, admin, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("RejectDeletions").WithSummary("Keep the proposed documents, held (V28; command reject-deletion)");

        return api;
    }

    /// <summary>The identity an upload's run item carries: this prefix and the upload's id (the worker's <c>UploadConnector.IdentityOf</c>).</summary>
    private const string UploadIdentityPrefix = "upload:";

    /// <summary>The length of an upload's identity: the prefix and a <see cref="Guid"/> in its 36-character form.</summary>
    private const int UploadIdentityLength = 43;

    /// <summary>What an e-mail attachment's identity adds to its upload's (the worker's <c>AttachmentChildren.Identity</c>).</summary>
    private const string AttachmentSuffix = "#att/";

    /// <summary>
    /// The file names of the source's uploads among <paramref name="identities"/>, by identity (admin design §5.5.7: a file is
    /// shown by its name, never its id); an e-mail attachment's item gets its e-mail's file name, the page adds which
    /// attachment. A removed upload keeps its name.
    /// </summary>
    private static async Task<Dictionary<string, string>> UploadNamesAsync(AdminContext admin, Guid sourceId, IEnumerable<string> identities, CancellationToken ct)
    {
        var byIdentity = identities.Distinct(StringComparer.Ordinal).Select(i => (Identity: i, Upload: UploadOf(i))).Where(x => x.Upload is not null).ToList();
        if (byIdentity.Count == 0)
        {
            return [];
        }

        var ids = byIdentity.Select(x => x.Upload!.Value).Distinct().ToList();
        var uploads = await admin.Db.Uploads.AsNoTracking().Where(u => u.SourceId == sourceId && ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FileName, ct);
        return byIdentity.Where(x => uploads.ContainsKey(x.Upload!.Value)).ToDictionary(x => x.Identity, x => uploads[x.Upload!.Value], StringComparer.Ordinal);

        // upload:<id>, or an attachment's upload:<id>#att/<n>: the upload's id.
        static Guid? UploadOf(string identity)
        {
            if (!identity.StartsWith(UploadIdentityPrefix, StringComparison.Ordinal))
            {
                return null;
            }

            var rest = identity.AsSpan(UploadIdentityPrefix.Length);
            var hash = rest.IndexOf(AttachmentSuffix, StringComparison.Ordinal);
            return Guid.TryParse(hash < 0 ? rest : rest[..hash], out var id) ? id : null;
        }
    }

    /// <summary>
    /// The caller's source <paramref name="sourceId"/>'s runs newest first by start, then id, at most <paramref name="limit"/>
    /// (<see cref="Keyset.Take"/>) after the run <paramref name="after"/>; 404 outside the caller's departments, 400 for a cursor
    /// that is not one of the source's runs. The query of <c>GET /api/sources/{id}/runs</c> and of the admin assistant's
    /// <c>list_runs</c> (admin design §18.3).
    /// </summary>
    internal static async Task<KeysetPage<RunSummary, Guid?>> ListAsync(AdminContext admin, Guid sourceId, Guid? after, int? limit, CancellationToken ct)
    {
        _ = await SourceEndpoints.Readable(admin).AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var take = Keyset.Take(limit);
        // Newest first by start, then id; the keyset continues after the last run seen.
        var query = admin.Db.Runs.AsNoTracking().Where(r => r.SourceId == sourceId);
        if (after is { } last)
        {
            var start = await admin.Db.Runs.AsNoTracking().Where(r => r.Id == last && r.SourceId == sourceId).Select(r => (DateTimeOffset?)r.StartedAt)
                .SingleOrDefaultAsync(ct) ?? throw AdminFaults.Field("after", AdminErrorCodes.InvalidValue);
            query = query.Where(r => r.StartedAt < start || (r.StartedAt == start && r.Id.CompareTo(last) < 0));
        }

        var page = await query.OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Take(take + 1)
            .Select(r => new { Summary = RunSummary.Of(r), r.Classification }).ToListAsync(ct);
        var rows = new List<RunSummary>(page.Count);
        foreach (var run in page)
        {
            // A running run's counters are derived on read (#803); a finished run keeps the finalizer's.
            rows.Add(await RunLive.WithProgressAsync(admin, run.Summary, run.Classification, sourceId, ct));
        }

        return KeysetPage.From(rows, take, r => r.Id);
    }

    /// <summary>
    /// One run of the caller's sources with its report, its live counters while it runs and whether it can be continued; 404
    /// outside the caller's departments. The query of <c>GET /api/runs/{id}</c> and of the admin assistant's <c>get_run</c>
    /// (admin design §18.3).
    /// </summary>
    internal static async Task<RunDto> ReadAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var run = await ReadableRunAsync(admin, id, ct);
        var dto = RunDto.Of(run);
        return dto with
        {
            Run = await RunLive.WithProgressAsync(admin, dto.Run, run.Classification, run.SourceId, ct),
            CanContinue = await RunContinuation.CanContinueAsync(admin, run, ct),
            SiteProfileIds = await SiteProfileIdsAsync(admin, run.Classification, dto.Report, ct),
        };
    }

    /// <summary>
    /// The profiles of the hosts in the report's <c>siteProfiles</c>, by host, for the links to Settings; empty for anyone but a
    /// platform admin, who alone can open them. A host whose profile is gone has none.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, Guid>> SiteProfileIdsAsync(AdminContext admin, string level, JsonElement? report, CancellationToken ct)
    {
        if (!admin.IsPlatformAdmin || report is not { ValueKind: JsonValueKind.Object } sections
            || !sections.TryGetProperty("siteProfiles", out var section) || section.ValueKind != JsonValueKind.Array)
        {
            return new Dictionary<string, Guid>();
        }

        var hosts = section.EnumerateArray()
            .Select(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("host", out var host) && host.ValueKind == JsonValueKind.String ? host.GetString() : null)
            .OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return hosts.Count == 0 ? new Dictionary<string, Guid>()
            : await admin.Db.SiteProfiles.AsNoTracking().Where(p => p.Classification == level && hosts.Contains(p.Host)).ToDictionaryAsync(p => p.Host, p => p.Id, ct);
    }

    /// <summary>
    /// Cancel a run (command <c>cancel-run</c>, dedup <c>cancel:{runId}</c>): the write of <c>POST /api/runs/{id}/cancel</c> and
    /// the change of the admin assistant's <c>cancel_run</c> (admin design §18.12). A run has no version of its own (the worker
    /// writes its counters as it goes), so the tool's <paramref name="expectedState"/> is the state its preview saw: a run that
    /// has moved to another active state since is <c>concurrent_change</c> for the tool (null: not checked); an ended one is the
    /// route's <c>run_not_active</c> for both.
    /// </summary>
    internal static Task<CancelStarted> CancelAsync(AdminContext admin, Guid id, CancellationToken ct, string? expectedState = null) =>
        admin.WriteAsync(async attempt =>
        {
            var run = await CheckCancelAsync(admin, id, attempt);
            if (expectedState is not null && !string.Equals(expectedState, run.State, StringComparison.Ordinal))
            {
                throw AdminFaults.Of(AdminErrorCodes.ConcurrentChange);
            }

            var source = await admin.Db.Sources.AsNoTracking().SingleAsync(s => s.Id == run.SourceId, attempt);
            var department = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt);
            var job = CommandJobs.CancelRunJob(run.Id, department, run.Classification);
            return new AdminChange<CancelStarted>(new CancelStarted(job.Id, run.Id), "cancel", AuditEntityTypes.Run, run.Id, null, new { jobId = job.Id })
            {
                DepartmentId = department, Classification = run.Classification, Jobs = [job],
            };
        }, ct);

    /// <summary>
    /// The checks of a cancel before it writes, which save nothing: the caller's run <paramref name="id"/> (404 outside the
    /// caller's departments), still running or waiting for its deletion decision (else <c>run_not_active</c>). The preview half
    /// of <see cref="CancelAsync"/>, which runs them again in its transaction.
    /// </summary>
    internal static async Task<Run> CheckCancelAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var run = await ScopedRunAsync(admin, id, ct);
        if (run.State is not (RunStates.Running or RunStates.AwaitingDeletionConfirmation))
        {
            throw AdminFaults.Of(AdminErrorCodes.RunNotActive, new Dictionary<string, string> { ["state"] = run.State });
        }

        return run;
    }

    /// <summary>
    /// V28 (admin design §4.6, connectors §13.3): only while the run waits for the decision, and only on the proposal the
    /// user saw (<c>proposedCount</c>); a newer run takes over by superseding this one, so either check failing answers
    /// <c>deletion_superseded</c>. The worker re-validates each proposal when the job runs.
    /// </summary>
    private static async Task<CommandStarted> DecideAsync(Guid id, bool confirm, DeletionDecisionRequest request, AdminContext admin, CancellationToken ct) =>
        await admin.WriteAsync(async attempt =>
        {
            var run = await ScopedRunAsync(admin, id, attempt);
            if (run.State != RunStates.AwaitingDeletionConfirmation || run.ProposedDeletions != request.ProposedCount)
            {
                throw AdminFaults.Of(AdminErrorCodes.DeletionSuperseded);
            }

            var source = await admin.Db.Sources.AsNoTracking().SingleAsync(s => s.Id == run.SourceId, attempt);
            var department = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt);
            var job = CommandJobs.DeletionDecisionJob(confirm, run.Id, admin.Actor, department, run.Classification);
            return new AdminChange<CommandStarted>(new CommandStarted(job.Id), confirm ? "confirm-deletion" : "reject-deletion", AuditEntityTypes.Run, run.Id,
                null, new { jobId = job.Id, proposedCount = request.ProposedCount })
            {
                DepartmentId = department, Classification = run.Classification, Jobs = [job],
            };
        }, ct);

    /// <summary>A run of a source in the caller's scope of change (never the handbook's), or 404.</summary>
    private static Task<Run> ScopedRunAsync(AdminContext admin, Guid id, CancellationToken ct) => RunOfAsync(SourceEndpoints.Scoped(admin), admin, id, ct);

    /// <summary>A run the caller may read (for a platform admin also the handbook's source's), or 404.</summary>
    private static Task<Run> ReadableRunAsync(AdminContext admin, Guid id, CancellationToken ct) => RunOfAsync(SourceEndpoints.Readable(admin), admin, id, ct);

    private static async Task<Run> RunOfAsync(IQueryable<Source> scope, AdminContext admin, Guid id, CancellationToken ct)
    {
        var sources = scope.Select(s => s.Id);
        return await admin.Db.Runs.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && sources.Contains(r.SourceId), ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }
}

/// <summary>The decision on a run's deletion proposal: the number of proposals the user saw (V28).</summary>
public sealed record DeletionDecisionRequest : AdminRequest
{
    [System.ComponentModel.DataAnnotations.Range(0, int.MaxValue)]
    public int ProposedCount { get; init; } = -1;
}

public sealed record DeletionProposalDto(Guid DocumentId, string? Title, string? Url, string Reason, bool Exempt, string? Decision, DateTimeOffset LastSeenAt);

/// <summary>CSV for downloads: RFC 4180 quoting, and cells starting with <c>= + - @</c> prefixed with <c>'</c> (formula injection).</summary>
public static class Csv
{
    /// <summary>
    /// The rows as CSV with <paramref name="delimiter"/> (<c>,</c>; the cost report's <c>;</c> as the gateway's
    /// <c>ReportService.ExportCsvAsync</c>, admin design §8.6), a cell starting with a formula character prefixed with <c>'</c>.
    /// </summary>
    public static string Of(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows, char delimiter = ',')
    {
        var text = new System.Text.StringBuilder();
        text.AppendJoin(delimiter, header.Select(h => Cell(h, delimiter))).Append("\r\n");
        foreach (var row in rows)
        {
            text.AppendJoin(delimiter, row.Select(c => Cell(c, delimiter))).Append("\r\n");
        }

        return text.ToString();
    }

    private static string Cell(string? value, char delimiter)
    {
        var v = value ?? "";
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            v = "'" + v;
        }

        return v.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }
}

/// <summary>The configured deletion guard (<c>Settings.DeletionGuard*</c>, connectors §13.2).</summary>
public sealed record DeletionGuardLimits(int Percent, int MinCount, int MaxCount);

/// <summary>A page of a run's deletion proposals with the guard's limits (admin §5.5.3).</summary>
public sealed record DeletionProposalPage(IReadOnlyList<DeletionProposalDto> Items, Guid? Next, DeletionGuardLimits Guard);

/// <summary>A run's state and counters; <see cref="Progress"/> only while it is <c>running</c> (#803, <see cref="RunLive"/>).</summary>
public sealed record RunSummary(
    Guid Id, string Kind, string Trigger, string State, string? Phase, int Added, int Updated, int Unchanged, int Deleted, int Failed, int ProposedDeletions,
    decimal CostUsd, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, RunProgress? Progress = null)
{
    public static RunSummary Of(Run r) => new(r.Id, r.Kind, r.Trigger, r.State, r.Phase, r.Added, r.Updated, r.Unchanged, r.Deleted, r.Failed,
        r.ProposedDeletions, r.CostUsd, r.StartedAt, r.FinishedAt);
}

/// <summary>
/// A run with its <c>Report</c> (the crawl report: traversal, site-profile version, extraction quality, failures by reason,
/// traps, the hosts compared with their site profile (<c>siteProfiles</c>); a continue run's <c>continued</c> section; any source
/// type's <c>deletions</c>), the compared hosts' site profiles for a platform admin (<see cref="SiteProfileIds"/>), the run a <c>continue</c> run goes
/// on from, and whether this run can be continued now (<see cref="RunContinuation.CanContinueAsync"/>; only on
/// <c>GET /api/runs/{id}</c>).
/// </summary>
public sealed record RunDto(RunSummary Run, Guid SourceId, Guid? PipelineVersionId, DateTimeOffset? ScheduledFor, JsonElement? Report,
    Guid? ContinuesRunId = null, bool CanContinue = false, IReadOnlyDictionary<string, Guid>? SiteProfileIds = null)
{
    public static RunDto Of(Run r)
    {
        ArgumentNullException.ThrowIfNull(r);
        JsonElement? report = null;
        if (!string.IsNullOrEmpty(r.Report))
        {
            using var json = JsonDocument.Parse(r.Report);
            report = json.RootElement.Clone();
        }

        return new(RunSummary.Of(r), r.SourceId, r.PipelineVersionId, r.ScheduledFor, report, r.ContinuesRunId);
    }
}

/// <summary>
/// A run's item; <see cref="Name"/>: an upload's file name (with its folder), for an e-mail attachment its e-mail's; null for
/// any other item, which shows its <see cref="Identity"/>.
/// </summary>
public sealed record RunItemDto(long Id, DateTimeOffset CreatedAt, Guid? DocumentId, string Identity, string? Name, string Outcome, string? Reason, string? Strategy,
    int? DurationMs, decimal? CostUsd);

public sealed record CancelStarted(Guid JobId, Guid RunId);
