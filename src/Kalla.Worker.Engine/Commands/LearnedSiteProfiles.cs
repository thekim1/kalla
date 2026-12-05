using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Html;
using SiteProfile = Kalla.Pipelines.SiteProfiles.SiteProfile;

namespace Kalla.Worker.Commands;

/// <summary>
/// The writes of site-profile learning (connectors design §5.6 <i>Learning</i>, <i>Applied automatically</i>; data-model §2.2):
/// a new host's learned profile is applied at once, in the job's own transaction (the completion is the fence, as for the
/// commands): the host's <c>SiteProfiles</c> row (created when absent), a <c>learned</c> version (<c>State applied</c>,
/// <c>LearnedFromRunId</c>, <c>Sample</c>, <c>CreatedBy system:worker</c>), <c>AppliedVersionId</c> moved,
/// <c>LastLearnedAt</c> and <c>NextLearnAfter</c> (<see cref="RelearnAfter"/>) set, an audit entry
/// (<c>site-profile.learn</c>, entity <c>siteprofile</c>), and the host's follow-up syncs (<see cref="SiteProfileFollowUp"/>)
/// for documents another path stored on the host meanwhile. A <b>re-learning</b> (§5.6 <i>Re-learning</i>) of a host with an
/// applied version stores the new <c>learned</c> version <c>applied</c> when its check passed (with the effects of a new version)
/// or <c>proposed</c> when it did not (an older proposal of the host is superseded), sets <c>NextLearnAfter</c> either way,
/// and writes the audit entry <c>site-profile.relearn</c>; a version equal to the applied one is not stored.
/// </summary>
public sealed class LearnedSiteProfiles(JobDatabase database, IJobQueue queue, WorkerIdentity identity, TimeProvider time)
{
    /// <summary>A host is re-learned at most weekly (connectors design §5.6 <i>Re-learning</i>).</summary>
    public static readonly TimeSpan RelearnAfter = TimeSpan.FromDays(7);

    public const string AuditAction = "site-profile.learn";
    public const string RelearnAuditAction = "site-profile.relearn";
    public const string AuditEntityType = "siteprofile";

    private const string ExistingSql = """
        SELECT p."Id", p."AppliedVersionId", v."Number"
        FROM content."SiteProfiles" p LEFT JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
        WHERE p."Classification" = $1 AND p."Host" = $2
        """;

    private const string CreateSql = """
        INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "PresetId", "UpdatedAt") VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT ("Classification", "Host") DO NOTHING
        """;

    private const string VersionSql = """
        INSERT INTO content."SiteProfileVersions"
            ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy", "LearnedFromRunId", "Sample")
        SELECT $1, $2, coalesce(max("Number"), 0) + 1, $3::jsonb, 'learned', 'applied', $4, $5, $5, $4, $6, $7::jsonb
        FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $2
        RETURNING "Number"
        """;

    private const string LearnedSql = """
        UPDATE content."SiteProfiles" SET "LastLearnedAt" = $2, "NextLearnAfter" = $3 WHERE "Id" = $1
        """;

    private const string AppliedSql = """
        SELECT p."Id", v."Id", v."Number", v."Profile"::text, (p."NextLearnAfter" IS NULL OR p."NextLearnAfter" <= $3)
        FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
        WHERE p."Classification" = $1 AND p."Host" = $2
        """;

    private const string DueSql = """
        SELECT "NextLearnAfter" IS NULL OR "NextLearnAfter" <= $2 FROM content."SiteProfiles" WHERE "Id" = $1
        """;

    private const string RelearnedVersionSql = """
        INSERT INTO content."SiteProfileVersions"
            ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy", "LearnedFromRunId", "Sample")
        SELECT $1, $2, coalesce(max("Number"), 0) + 1, $3::jsonb, 'learned', $8::text, $4::text, $5::timestamptz,
               CASE WHEN $8::text = 'applied' THEN $5::timestamptz END, CASE WHEN $8::text = 'applied' THEN $4::text END, $6, $7::jsonb
        FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $2
        RETURNING "Number"
        """;

    private const string SupersedeProposalsSql = """
        UPDATE content."SiteProfileVersions" SET "State" = 'superseded' WHERE "SiteProfileId" = $1 AND "State" = 'proposed'
        """;

    private const string DeferSql = """
        UPDATE content."SiteProfiles" SET "NextLearnAfter" = $3 WHERE "Classification" = $1 AND "Host" = $2
        """;

    private const string AuditSql = """
        INSERT INTO audit."AuditLog" ("Timestamp", "Actor", "Action", "EntityType", "EntityId", "Details", "Service", "Classification")
        VALUES ($1, $2, $3, $4, $5, $6::jsonb, $7, $8)
        """;

    /// <summary>The host's profile at <paramref name="level"/> with its applied version, or null when it has none.</summary>
    public async Task<SiteProfileLearnResult?> ExistingAsync(string level, string host, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ExistingSql, connection) { Parameters = { Db.P(level), Db.P(host) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) && Db.Nullable<Guid>(reader, 1) is { } applied
            ? new SiteProfileLearnResult
            {
                Host = host, Outcome = SiteProfileLearnOutcome.Exists, SiteProfileId = reader.GetGuid(0), VersionId = applied, Version = Db.Nullable<int>(reader, 2),
            }
            : null;
    }

    /// <summary>
    /// The host's applied version for a re-learning: the profile row, the version's id, number and profile, and whether the
    /// host is due (<c>NextLearnAfter</c> unset or past); null when the host has no applied version.
    /// </summary>
    public async Task<AppliedSiteProfile?> AppliedAsync(string level, string host, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(AppliedSql, connection) { Parameters = { Db.P(level), Db.P(host), Db.P(time.GetUtcNow().ToUniversalTime()) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        using var profile = JsonDocument.Parse(reader.GetString(3));
        return new AppliedSiteProfile(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2), ContractJson.Deserialize<SiteProfile>(profile.RootElement),
            reader.GetBoolean(4));
    }

    /// <summary>A re-learning that could not sample the host waits a week like one that ran (at most weekly per host).</summary>
    public async Task DeferAsync(string level, string host, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(DeferSql, connection)
        {
            Parameters = { Db.P(level), Db.P(host), Db.P(time.GetUtcNow().ToUniversalTime() + RelearnAfter) },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Stores a re-learned version of a host with an applied one (see the type's summary) and completes the job with the
    /// result: <c>applied</c> when <paramref name="learned"/>'s check passed, <c>proposed</c> when not, <c>unchanged</c> when it
    /// equals the applied profile, <c>notDue</c> when the host's <c>NextLearnAfter</c> has not passed (checked again under
    /// the row lock).
    /// </summary>
    public async Task<JobResult> RelearnAsync(LeasedJob job, string level, string host, LearnedSiteProfile learned, Guid? runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(learned);
        var check = learned.Sample.Check ?? throw new ArgumentException("A re-learned version carries its check.", nameof(learned));
        var now = time.GetUtcNow().ToUniversalTime();
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        if (await SiteProfileRows.LockAsync(commit, level, host, cancellationToken) is not { AppliedVersionId: { } appliedId } profile)
        {
            // The host lost its profile meanwhile (nothing removes one today); a first learning is not this path.
            return new JobResult.FatalError(SiteProfileRows.UnknownCode);
        }

        SiteProfileLearnResult Result(SiteProfileLearnOutcome outcome, Guid versionId, int? number) => new()
        {
            Host = host, Outcome = outcome, SiteProfileId = profile.Id, VersionId = versionId, Version = number,
            Sampled = outcome is SiteProfileLearnOutcome.Applied or SiteProfileLearnOutcome.Proposed ? learned.Sample.Count : null,
            FellToBody = outcome is SiteProfileLearnOutcome.Applied or SiteProfileLearnOutcome.Proposed ? learned.Sample.FellToBody : null,
        };

        if (await CommandCommit.ScalarAsync(commit, DueSql, cancellationToken, Db.P(profile.Id), Db.P(now)) is not true)
        {
            return await CommandCommit.CompleteAsync(commit, queue, job, identity, Result(SiteProfileLearnOutcome.NotDue, appliedId, profile.AppliedNumber), cancellationToken);
        }

        if (profile.AppliedNumber != check.AgainstVersion)
        {
            // An admin applied another version while the host was sampled: the check is against a version no longer applied.
            return new JobResult.FatalError(SiteProfileRows.ConflictCode);
        }

        await CommandCommit.ExecuteAsync(commit, LearnedSql, cancellationToken, Db.P(profile.Id), Db.P(now), Db.P(now + RelearnAfter));
        var applied = await SiteProfileFollowUp.ProfileAsync(commit, appliedId, cancellationToken);
        var relearned = ContractJson.Serialize(learned.Profile);
        if (applied is not null && ContractJson.Serialize(applied) == relearned)
        {
            return await CommandCommit.CompleteAsync(commit, queue, job, identity, Result(SiteProfileLearnOutcome.Unchanged, appliedId, profile.AppliedNumber), cancellationToken);
        }

        var state = check.Passed ? "applied" : "proposed";
        // A newer proposal replaces an older one (an applied version supersedes it in SiteProfileRows.ApplyAsync too).
        await CommandCommit.ExecuteAsync(commit, SupersedeProposalsSql, cancellationToken, Db.P(profile.Id));
        var versionId = Guid.CreateVersion7();
        var number = (int)(await CommandCommit.ScalarAsync(commit, RelearnedVersionSql, cancellationToken,
            Db.P(versionId), Db.P(profile.Id), Db.P(relearned), Db.P(DeletionProposalLifecycle.System), Db.P(now), Db.P(runId),
            Db.P(ContractJson.Serialize(learned.Sample)), Db.P(state)))!;
        if (check.Passed)
        {
            await SiteProfileRows.ApplyAsync(commit, profile, versionId, learned.PresetId, now, cancellationToken);
            await SiteProfileFollowUp.EnqueueAsync(commit, queue, level, host, SiteProfileFollowUp.ChangesCrawl(applied, learned.Profile), cancellationToken);
        }

        var details = new JsonObject
        {
            ["before"] = new JsonObject { ["host"] = host, ["version"] = profile.AppliedNumber },
            ["after"] = new JsonObject
            {
                ["host"] = host, ["version"] = number, ["origin"] = "learned", ["state"] = state, ["sampled"] = learned.Sample.Count,
                ["largestLoss"] = check.LargestLoss, ["emptyPages"] = check.EmptyPages,
                ["boilerplateBefore"] = check.BoilerplateBefore, ["boilerplateAfter"] = check.BoilerplateAfter,
            },
        }.ToJsonString();
        await CommandCommit.ExecuteAsync(commit, AuditSql, cancellationToken, Db.P(now), Db.P(DeletionProposalLifecycle.System), Db.P(RelearnAuditAction),
            Db.P(AuditEntityType), Db.P(profile.Id.ToString("D")), Db.P(details), Db.P(ParseRuleRows.AuditService), Db.P(level));
        return await CommandCommit.CompleteAsync(commit, queue, job, identity,
            Result(check.Passed ? SiteProfileLearnOutcome.Applied : SiteProfileLearnOutcome.Proposed, versionId, number), cancellationToken);
    }

    /// <summary>
    /// Applies <paramref name="learned"/> as the first version of a host without an applied profile and completes the job
    /// with the result; a host that got a profile meanwhile is left as it is (outcome <c>exists</c>).
    /// </summary>
    public async Task<JobResult> ApplyNewAsync(LeasedJob job, string level, string host, LearnedSiteProfile learned, Guid? runId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(learned);
        var now = time.GetUtcNow().ToUniversalTime();
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        var profile = await SiteProfileRows.LockAsync(commit, level, host, cancellationToken);
        if (profile?.AppliedVersionId is { } applied)
        {
            return await CommandCommit.CompleteAsync(commit, queue, job, identity, new SiteProfileLearnResult
            {
                Host = host, Outcome = SiteProfileLearnOutcome.Exists, SiteProfileId = profile.Id, VersionId = applied, Version = profile.AppliedNumber,
            }, cancellationToken);
        }

        if (profile is null)
        {
            var created = Guid.CreateVersion7();
            if (await CommandCommit.ExecuteAsync(commit, CreateSql, cancellationToken, Db.P(created), Db.P(level), Db.P(host), Db.P(learned.PresetId), Db.P(now)) == 0)
            {
                // Another writer created the host's row first; the retry meets its profile.
                return new JobResult.TransientError(EditSiteProfileHandler.ConcurrentCreate, TimeSpan.FromSeconds(1), CountsAttempt: false);
            }

            profile = new LockedProfile(created, level, host, null, null);
        }

        var versionId = Guid.CreateVersion7();
        var sample = ContractJson.Serialize(learned.Sample);
        var number = (int)(await CommandCommit.ScalarAsync(commit, VersionSql, cancellationToken,
            Db.P(versionId), Db.P(profile.Id), Db.P(ContractJson.Serialize(learned.Profile)), Db.P(DeletionProposalLifecycle.System), Db.P(now),
            Db.P(runId), Db.P(sample)))!;
        await SiteProfileRows.ApplyAsync(commit, profile, versionId, learned.PresetId, now, cancellationToken);
        await CommandCommit.ExecuteAsync(commit, LearnedSql, cancellationToken, Db.P(profile.Id), Db.P(now), Db.P(now + RelearnAfter));
        var details = new JsonObject
        {
            ["before"] = null,
            ["after"] = new JsonObject { ["host"] = host, ["version"] = number, ["origin"] = "learned", ["presetId"] = learned.PresetId, ["sampled"] = learned.Sample.Count },
        }.ToJsonString();
        await CommandCommit.ExecuteAsync(commit, AuditSql, cancellationToken, Db.P(now), Db.P(DeletionProposalLifecycle.System), Db.P(AuditAction),
            Db.P(AuditEntityType), Db.P(profile.Id.ToString("D")), Db.P(details), Db.P(ParseRuleRows.AuditService), Db.P(level));
        await SiteProfileFollowUp.EnqueueAsync(commit, queue, level, host, SiteProfileFollowUp.ChangesCrawl(null, learned.Profile), cancellationToken);
        return await CommandCommit.CompleteAsync(commit, queue, job, identity, new SiteProfileLearnResult
        {
            Host = host, Outcome = SiteProfileLearnOutcome.Applied, SiteProfileId = profile.Id, VersionId = versionId, Version = number,
            Sampled = learned.Sample.Count, FellToBody = learned.Sample.FellToBody,
        }, cancellationToken);
    }
}

/// <summary>A host's applied site-profile version, as a re-learning reads it (<see cref="LearnedSiteProfiles.AppliedAsync"/>).</summary>
public sealed record AppliedSiteProfile(Guid SiteProfileId, Guid VersionId, int Number, SiteProfile Profile, bool Due);
