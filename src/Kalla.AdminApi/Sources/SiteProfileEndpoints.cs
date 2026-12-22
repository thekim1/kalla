using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Schemas;
using SiteProfileCheck = Kalla.Pipelines.SiteProfiles.SiteProfileCheck;
using SiteProfileSample = Kalla.Pipelines.SiteProfiles.SiteProfileSample;
using ProfileContract = Kalla.Pipelines.SiteProfiles.SiteProfile;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// Site profiles (admin design §4.5 "Site profiles", connectors design §5.6; P1a item 14c): read the hosts' profiles and
/// versions, create a host's first profile, edit (a new <c>manual</c> version), roll back. <c>content."SiteProfiles"</c> is
/// the worker's, so changes are <c>command</c> jobs (<c>edit-site-profile</c>, <c>rollback-site-profile</c>, J3) carrying
/// <c>decidedBy</c> = the admin's actor (#116); the worker writes the version and re-processes the host's sources. Platform
/// admins only in P1a (the platform team sets the pilot up, admin design §12). From P2 (B-101) the list carries each host's
/// open proposal, and a platform admin approves or rejects it (<c>approve-site-profile</c>, <c>reject-site-profile</c>).
/// </summary>
public static class SiteProfileEndpoints
{
    public static RouteGroupBuilder MapSiteProfiles(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var profiles = api.MapGroup("/site-profiles").WithTags("Site profiles");

        profiles.MapGet("", async (string? host, string? level, AdminContext admin, CancellationToken ct) =>
            {
                var query = admin.Db.SiteProfiles.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(host))
                {
                    var wanted = host.Trim().ToLowerInvariant(); // stored hosts are lower case
                    query = query.Where(p => p.Host == wanted);
                }

                if (!string.IsNullOrWhiteSpace(level))
                {
                    query = query.Where(p => p.Classification == level);
                }

                var rows = await (from p in query
                                  join v in admin.Db.SiteProfileVersions.AsNoTracking() on p.AppliedVersionId equals v.Id into applied
                                  from v in applied.DefaultIfEmpty()
                                  orderby p.Host, p.Classification
                                  select new { p.Id, p.Classification, p.Host, p.PresetId, Number = v == null ? (int?)null : v.Number, Origin = v == null ? null : v.Origin,
                                      AppliedAt = v == null ? (DateTimeOffset?)null : v.AppliedAt, AppliedProfile = v == null ? null : v.Profile, p.UpdatedAt })
                    .ToListAsync(ct);
                var ids = rows.Select(r => r.Id).ToList();
                // The open proposal of each profile (connectors design §5.6): its newest proposed version, if any.
                var proposals = (await admin.Db.SiteProfileVersions.AsNoTracking()
                        .Where(v => ids.Contains(v.SiteProfileId) && v.State == SiteProfileVersionStates.Proposed)
                        .Select(v => new { v.SiteProfileId, v.Number, v.CreatedAt, v.Profile, v.Sample }).ToListAsync(ct))
                    .GroupBy(v => v.SiteProfileId).ToDictionary(g => g.Key, g => g.MaxBy(v => v.Number)!);
                return rows.Select(r => new SiteProfileSummary(r.Id, r.Classification, r.Host, r.PresetId, r.Number, r.Origin, r.AppliedAt, r.UpdatedAt,
                        proposals.TryGetValue(r.Id, out var p)
                            ? Proposal(p.Number, p.CreatedAt, p.Sample, FieldChanges(r.AppliedProfile, p.Profile))
                            : null))
                    .ToList();
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("ListSiteProfiles").WithSummary("The hosts' site profiles with their applied version");

        profiles.MapGet("/{id:guid}/versions", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                _ = await admin.Db.SiteProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                return await admin.Db.SiteProfileVersions.AsNoTracking().Where(v => v.SiteProfileId == id).OrderByDescending(v => v.Number)
                    .Select(v => new SiteProfileVersionSummary(v.Number, v.Origin, v.State, v.CreatedBy, v.CreatedAt, v.AppliedAt, v.AppliedBy)).ToListAsync(ct);
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("ListSiteProfileVersions").WithSummary("A site profile's versions, newest first");

        profiles.MapGet("/{id:guid}/versions/{number}", async (Guid id, string number, AdminContext admin, CancellationToken ct) =>
            {
                var n = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw AdminFaults.Of(AdminErrorCodes.NotFound);
                var version = await admin.Db.SiteProfileVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SiteProfileId == id && v.Number == n, ct)
                    ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                using var profile = JsonDocument.Parse(version.Profile);
                using var sample = version.Sample is null ? null : JsonDocument.Parse(version.Sample);
                return new SiteProfileVersionDto(version.Number, version.Origin, version.State, profile.RootElement.Clone(), version.CreatedBy, version.CreatedAt,
                    version.AppliedAt, version.AppliedBy, sample?.RootElement.Clone());
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("GetSiteProfileVersion").WithSummary("One version with its profile JSON and, for a learned one, its sample and check");

        profiles.MapPost("", async (SiteProfileCreateRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var profile = Profile(request.Profile);
                var host = request.Host.Trim().ToLowerInvariant();
                return Results.Accepted(value: await admin.WriteAsync(async attempt =>
                {
                    // A row without an applied version is a host whose first learning failed: this is its first version.
                    if (await admin.Db.SiteProfiles.AsNoTracking().AnyAsync(p => p.Classification == request.Level && p.Host == host && p.AppliedVersionId != null, attempt))
                    {
                        throw AdminFaults.Field("host", AdminErrorCodes.AlreadyExists);
                    }

                    var command = new EditSiteProfileCommand { Host = host, PresetId = request.PresetId, Profile = profile, DecidedBy = admin.Actor };
                    var dedup = JobDedupKeys.SiteProfileHost(request.Level, host);
                    // A second create before the first command ran is deduplicated: answer the queued job, not one never written.
                    var queued = await admin.Db.Jobs.AsNoTracking().Where(j => j.DedupKey == dedup && (j.State == JobStates.Queued || j.State == JobStates.Running))
                        .Select(j => (Guid?)j.Id).FirstOrDefaultAsync(attempt);
                    var job = new JobRequest(JobClasses.Command, await DepartmentForAsync(admin, host, attempt), request.Level, ContractJson.Serialize(command))
                    {
                        DedupKey = dedup,
                    };
                    return new AdminChange<SiteProfileJob>(new SiteProfileJob(queued ?? job.Id, null), "site-profile.create", AuditEntityTypes.SiteProfile, $"{request.Level}:{host}",
                        null, new { request.Level, host, request.PresetId, profile }) { Classification = request.Level, Jobs = queued is null ? [job] : [] };
                }, ct));
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("CreateSiteProfile").WithSummary("A host's first profile (command edit-site-profile)");

        profiles.MapPut("/{id:guid}", async (Guid id, SiteProfileEditRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var profile = Profile(request.Profile);
                return Results.Accepted(value: await admin.WriteAsync(async attempt =>
                {
                    var (current, applied) = await LoadAsync(admin, id, attempt);
                    // The optimistic check is the applied version's number (the worker refuses a stale base: site_profile.version_conflict).
                    if (applied?.Number != request.Version)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.ConcurrentChange, extensions: new Dictionary<string, object?> { ["version"] = applied?.Number });
                    }

                    var command = new EditSiteProfileCommand
                    {
                        SiteProfileId = current.Id, Host = current.Host, BaseVersion = applied?.Number, PresetId = request.PresetId ?? current.PresetId, Profile = profile,
                        DecidedBy = admin.Actor,
                    };
                    var job = new JobRequest(JobClasses.Command, await DepartmentForAsync(admin, current.Host, attempt), current.Classification, ContractJson.Serialize(command))
                    {
                        DedupKey = JobDedupKeys.SiteProfile(current.Id),
                    };
                    return new AdminChange<SiteProfileJob>(new SiteProfileJob(job.Id, current.Id), "site-profile.edit", AuditEntityTypes.SiteProfile, current.Id,
                        new { version = applied?.Number }, new { baseVersion = applied?.Number, command.PresetId, profile })
                    {
                        Classification = current.Classification, Jobs = [job],
                    };
                }, ct));
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("EditSiteProfile").WithSummary("A new manual version of a host's profile (command edit-site-profile)");

        profiles.MapPost("/{id:guid}/rollback", async (Guid id, SiteProfileRollbackRequest request, AdminContext admin, CancellationToken ct) =>
                Results.Accepted(value: await admin.WriteAsync(async attempt =>
                {
                    var (current, applied) = await LoadAsync(admin, id, attempt);
                    if (!await admin.Db.SiteProfileVersions.AsNoTracking().AnyAsync(v => v.SiteProfileId == id && v.Number == request.ToVersion, attempt))
                    {
                        throw AdminFaults.Field("toVersion", AdminErrorCodes.InvalidValue);
                    }

                    if (applied?.Number == request.ToVersion)
                    {
                        throw AdminFaults.Field("toVersion", AdminErrorCodes.SiteProfileVersionApplied);
                    }

                    var command = new RollbackSiteProfileCommand { SiteProfileId = id, ToVersion = request.ToVersion, DecidedBy = admin.Actor };
                    var job = new JobRequest(JobClasses.Command, await DepartmentForAsync(admin, current.Host, attempt), current.Classification, ContractJson.Serialize(command))
                    {
                        DedupKey = JobDedupKeys.SiteProfile(id),
                    };
                    return new AdminChange<SiteProfileJob>(new SiteProfileJob(job.Id, id), "site-profile.rollback", AuditEntityTypes.SiteProfile, id,
                        new { version = applied?.Number }, new { toVersion = request.ToVersion }) { Classification = current.Classification, Jobs = [job] };
                }, ct)))
            .RequireAuthorization(AdminPolicies.Admin).WithName("RollbackSiteProfile").WithSummary("Apply an earlier version again (command rollback-site-profile)");

        profiles.MapPost("/{id:guid}/versions/{number}/approve", (Guid id, string number, AdminContext admin, CancellationToken ct) =>
                DecideAsync(admin, id, number, approve: true, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("ApproveSiteProfileVersion")
            .WithSummary("Apply a proposed (re-learned) version (command approve-site-profile)");

        profiles.MapPost("/{id:guid}/versions/{number}/reject", (Guid id, string number, AdminContext admin, CancellationToken ct) =>
                DecideAsync(admin, id, number, approve: false, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("RejectSiteProfileVersion")
            .WithSummary("Reject a proposed (re-learned) version; the applied one stays (command reject-site-profile)");

        return api;
    }

    /// <summary>
    /// A platform admin's decision on a <c>proposed</c> version (connectors design §5.6 <i>Applied automatically</i>; admin
    /// design §4.5): 409 <c>site_profile_not_proposed</c> for any other version, else the command is queued with the admin as
    /// <c>decidedBy</c> and audited. The worker checks the state again when it runs (<c>site_profile.not_proposed</c>).
    /// </summary>
    private static async Task<IResult> DecideAsync(AdminContext admin, Guid id, string number, bool approve, CancellationToken ct)
    {
        var n = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : throw AdminFaults.Of(AdminErrorCodes.NotFound);
        return Results.Accepted(value: await admin.WriteAsync(async attempt =>
        {
            var (current, applied) = await LoadAsync(admin, id, attempt);
            var version = await admin.Db.SiteProfileVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SiteProfileId == id && v.Number == n, attempt)
                ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            if (version.State != SiteProfileVersionStates.Proposed)
            {
                throw AdminFaults.Of(AdminErrorCodes.SiteProfileNotProposed, extensions: new Dictionary<string, object?> { ["state"] = version.State });
            }

            string payload = approve
                ? ContractJson.Serialize(new ApproveSiteProfileCommand { SiteProfileId = id, Version = n, DecidedBy = admin.Actor })
                : ContractJson.Serialize(new RejectSiteProfileCommand { SiteProfileId = id, Version = n, DecidedBy = admin.Actor });
            var job = new JobRequest(JobClasses.Command, await DepartmentForAsync(admin, current.Host, attempt), current.Classification, payload)
            {
                DedupKey = JobDedupKeys.SiteProfile(id),
            };
            return new AdminChange<SiteProfileJob>(new SiteProfileJob(job.Id, id), approve ? "site-profile.approve" : "site-profile.reject", AuditEntityTypes.SiteProfile, id,
                new { version = applied?.Number }, new { proposedVersion = n }) { Classification = current.Classification, Jobs = [job] };
        }, ct));
    }

    /// <summary>A proposal with its sample's check against the applied version and the reasons it was not applied.</summary>
    private static SiteProfileProposal Proposal(int number, DateTimeOffset createdAt, string? sample, IReadOnlyList<SiteProfileFieldChange> changes)
    {
        if (sample is null)
        {
            return new SiteProfileProposal(number, createdAt, null, [], changes);
        }

        using var document = JsonDocument.Parse(sample);
        var stored = ContractJson.Deserialize<SiteProfileSample>(document.RootElement);
        return new SiteProfileProposal(number, createdAt, stored.Check, stored.Reasons ?? [], changes);
    }

    /// <summary>The profile's top-level fields that differ between the applied version and the proposal, each as compact JSON (null when absent).</summary>
    internal static IReadOnlyList<SiteProfileFieldChange> FieldChanges(string? applied, string proposed)
    {
        var before = applied is null ? new JsonObject() : JsonNode.Parse(applied) as JsonObject ?? [];
        var after = JsonNode.Parse(proposed) as JsonObject ?? [];
        return before.Select(p => p.Key).Union(after.Select(p => p.Key), StringComparer.Ordinal)
            .Where(field => !JsonNode.DeepEquals(before[field], after[field]))
            .Select(field => new SiteProfileFieldChange(field, before[field]?.ToJsonString(), after[field]?.ToJsonString()))
            .ToList();
    }

    private static async Task<(SiteProfile Profile, SiteProfileVersion? Applied)> LoadAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var profile = await admin.Db.SiteProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var applied = profile.AppliedVersionId is { } v ? await admin.Db.SiteProfileVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == v, ct) : null;
        return (profile, applied);
    }

    /// <summary>The profile checked against <c>contracts/site-profiles/v1</c> (J3); 400 <c>site_profile_invalid</c> at the first problem.</summary>
    private static ProfileContract Profile(JsonElement profile)
    {
        if (profile.ValueKind != JsonValueKind.Object)
        {
            throw AdminFaults.Field("profile", AdminErrorCodes.SiteProfileInvalid, new Dictionary<string, string> { ["field"] = "profile", ["problem"] = "must be an object" });
        }

        var errors = ContractSchemas.Validator(typeof(ProfileContract)).Validate(profile);
        if (errors.Count > 0)
        {
            var problem = errors[0].Message.Contains("Boolean false", StringComparison.Ordinal) ? "not a profile field" : errors[0].Message;
            var field = errors[0].InstanceLocation.TrimStart('/');
            throw AdminFaults.Field("profile" + (field.Length > 0 ? "." + field.Replace('/', '.') : ""), AdminErrorCodes.SiteProfileInvalid,
                new Dictionary<string, string> { ["field"] = field.Length > 0 ? field : "profile", ["problem"] = problem });
        }

        var contract = ContractJson.Deserialize<ProfileContract>(profile);
        if (contract.IdentityRule is { Pattern: { Length: > 0 } pattern })
        {
            // The worker compiles the identity rule with the non-backtracking engine (#471): a construct it lacks would make
            // the rule silently ignored, so refuse it at save (#476).
            try
            {
                _ = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw AdminFaults.Field("profile.identityRule.pattern", AdminErrorCodes.SiteProfileInvalid,
                    new Dictionary<string, string> { ["field"] = "identityRule/pattern", ["problem"] = "the regular expression does not compile with the non-backtracking engine: " + ex.Message });
            }
        }

        return contract;
    }

    /// <summary>
    /// The department a site-profile command is queued for (fairness only, data-model §4.2): the department of a live source
    /// whose settings name the host, else the first department. A site profile is a platform object of no department.
    /// </summary>
    private static async Task<Guid> DepartmentForAsync(AdminContext admin, string host, CancellationToken ct)
    {
        // Settings is jsonb: matched as text. A validated host holds only letters, digits, '-' and '.', so nothing to escape.
        var pattern = $"%//{host}%";
        var department = await admin.Db.Database.SqlQuery<Guid?>($"""
            SELECT c."DepartmentId" AS "Value"
            FROM config."Sources" s JOIN config."Collections" c ON c."Id" = s."CollectionId"
            WHERE s."DeletedAt" IS NULL AND s."Settings"::text ILIKE {pattern}
            ORDER BY s."CreatedAt" LIMIT 1
            """).FirstOrDefaultAsync(ct);
        return department
            ?? await admin.Db.Departments.AsNoTracking().OrderBy(d => d.Id).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NoDepartment);
    }
}

/// <summary>
/// A host's profile with its applied version and its open <see cref="Proposal"/> (admin design §4.5: "open proposal"). No applied
/// version (<see cref="AppliedVersion"/>, <see cref="Origin"/>, <see cref="AppliedAt"/> null): the host's first learning failed.
/// </summary>
public sealed record SiteProfileSummary(Guid Id, string Level, string Host, string? PresetId, int? AppliedVersion, string? Origin, DateTimeOffset? AppliedAt,
    DateTimeOffset UpdatedAt, SiteProfileProposal? Proposal);

/// <summary>
/// A re-learned version stored <c>proposed</c> (connectors design §5.6): its number, when it was learned, the check (words lost
/// per sample page, empty pages, boilerplate share), why it was not applied (<c>check</c>, <c>manual</c>, <c>identity</c>) and
/// the fields it changes.
/// </summary>
public sealed record SiteProfileProposal(int Number, DateTimeOffset CreatedAt, SiteProfileCheck? Check, IReadOnlyList<string> Reasons,
    IReadOnlyList<SiteProfileFieldChange> Changes);

/// <summary>A top-level profile field as compact JSON under the applied version and the proposal (null where the field is absent).</summary>
public sealed record SiteProfileFieldChange(string Field, string? Before, string? After);

public sealed record SiteProfileVersionSummary(int Number, string Origin, string State, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? AppliedAt,
    string? AppliedBy);

/// <summary>One version; <see cref="Sample"/> is a learned version's sample with its check (<c>contracts/site-profiles/v1</c>), null for a manual one.</summary>
public sealed record SiteProfileVersionDto(int Number, string Origin, string State, JsonElement Profile, string CreatedBy, DateTimeOffset CreatedAt,
    DateTimeOffset? AppliedAt, string? AppliedBy, JsonElement? Sample);

/// <summary>The command enqueued; the worker writes the version (poll <c>GET /api/jobs/{jobId}</c> or the versions).</summary>
public sealed record SiteProfileJob(Guid JobId, Guid? SiteProfileId);

public sealed record SiteProfileCreateRequest : AdminRequest, IValidatableObject
{
    /// <summary>The coded members' allowed values by JSON name: what <see cref="Validate"/> accepts and the OpenAPI <c>enum</c>s.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedValues { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["level"] = Classification.All,
    };

    [Required, StringLength(253), RegularExpression(@"^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?)*$")]
    public string Host { get; init; } = "";

    [Required]
    public string Level { get; init; } = "";

    [RegularExpression("^[a-z][a-z0-9-]{0,49}$")]
    public string? PresetId { get; init; }

    public JsonElement Profile { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Classification.IsValid(Level))
        {
            yield return new ValidationResult($"The level must be one of {string.Join(", ", Classification.All)}.", [nameof(Level)]);
        }
    }
}

public sealed record SiteProfileEditRequest : AdminRequest
{
    /// <summary>The number of the applied version the edit is based on (null when the host has none applied).</summary>
    public int? Version { get; init; }

    [RegularExpression("^[a-z][a-z0-9-]{0,49}$")]
    public string? PresetId { get; init; }

    public JsonElement Profile { get; init; }
}

public sealed record SiteProfileRollbackRequest : AdminRequest
{
    [Range(1, int.MaxValue)]
    public int ToVersion { get; init; }
}
