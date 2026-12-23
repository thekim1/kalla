using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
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
/// applied version stores the new <c>learned</c> version <c>applied</c> (with the effects of a new version) when its check passed,
/// the applied version was not edited by hand and neither identity nor scope change, else <c>proposed</c> with the reasons in its
/// sample (<see cref="SiteProfileProposalReasons"/>; an older proposal of the host is superseded), sets <c>NextLearnAfter</c>
/// either way, and writes the audit entry <c>site-profile.relearn</c>; a version equal to the applied one, or to one an admin
/// rejected against the applied one, is not stored. A
/// learning that <b>fails</b> (<see cref="FailedAsync"/>) holds the next one off for a week, a host's first one with a row
/// without an applied version. A re-learning set off by a run adds its outcome (<see cref="RelearnOutcomes"/>) and the version it
/// is about to the host's entry of that run's report.
/// </summary>
public sealed class LearnedSiteProfiles(JobDatabase database, IJobQueue queue, TimeProvider time)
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

    // Not a rejected version without a check, or checked against another version than $2: that admin's decision was about another.
    private const string RejectedSql = """
        SELECT "Id", "Number", "Profile"::text FROM content."SiteProfileVersions"
        WHERE "SiteProfileId" = $1 AND "State" = 'rejected' AND "Sample" #> '{check,againstVersion}' = to_jsonb($2::int)
        ORDER BY "Number" DESC
        """;

    // The host's row waits until $5; a first learning that failed creates it, without an applied version. Not when the host's
    // applied version is no longer the one the learning started from ($6, null for none): an admin set a profile meanwhile.
    private const string DeferSql = """
        INSERT INTO content."SiteProfiles" AS p ("Id", "Classification", "Host", "UpdatedAt", "NextLearnAfter") VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT ("Classification", "Host") DO UPDATE SET "NextLearnAfter" = excluded."NextLearnAfter"
        WHERE p."AppliedVersionId" IS NOT DISTINCT FROM $6::uuid
        """;

    private const string OriginSql = """SELECT "Origin" FROM content."SiteProfileVersions" WHERE "Id" = $1""";

    // Only the host's entry of the array changes, computed from the row as this statement locks it, so re-learnings of two hosts
    // of one run that finish together both stay. A run that is gone, or whose report has no entry of the host, is left as it is.
    private const string OutcomeSql = """
        UPDATE content."Runs" r
           SET "Report" = jsonb_set(r."Report", '{siteProfiles}', (
               SELECT jsonb_agg(CASE WHEN e.entry ->> 'host' = $2 THEN e.entry || $3::jsonb ELSE e.entry END ORDER BY e.n)
               FROM jsonb_array_elements(r."Report" -> 'siteProfiles') WITH ORDINALITY AS e(entry, n)))
         WHERE r."Id" = $1 AND r."Report" @> jsonb_build_object('siteProfiles', jsonb_build_array(jsonb_build_object('host', $2::text)))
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

    /// <summary>
    /// A learning that failed (too small a sample, or its last attempt threw) waits a week like one that ran: the host's row
    /// gets its <c>NextLearnAfter</c>, created without an applied version when the host had none, and a re-learning's run
    /// (<paramref name="relearnedForRunId"/>) gets the outcome <c>failed</c> with the version applied now, which an admin may have
    /// changed since the learning started. One transaction under the job's lease; the caller ends the job as failed afterwards.
    /// When the job runs again in between, a re-learning finds the host not due and leaves the outcome, while a first learning
    /// samples the host again: only a crawl's first-sync trigger reads a first learning's week.
    /// </summary>
    public async Task FailedAsync(LeasedJob job, string level, string host, AppliedSiteProfile? applied, Guid? relearnedForRunId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var now = time.GetUtcNow().ToUniversalTime();
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        var current = await SiteProfileRows.LockAsync(commit, level, host, cancellationToken);
        await CommandCommit.ExecuteAsync(commit, DeferSql, cancellationToken, Db.P(Guid.CreateVersion7()), Db.P(level), Db.P(host), Db.P(now),
            Db.P(now + RelearnAfter), Db.P(applied?.VersionId));
        await OutcomeAsync(commit, relearnedForRunId, host, RelearnOutcomes.Failed, current?.AppliedNumber, cancellationToken);
        if (await commit.HoldJobAsync(job, cancellationToken))
        {
            await commit.CommitAsync(cancellationToken);
        }
    }

    /// <summary>The outcome of a re-learning in its host's entry of the report of the run that set it off, in <paramref name="commit"/>.</summary>
    private static async Task OutcomeAsync(EngineCommit commit, Guid? runId, string host, string outcome, int? version, CancellationToken cancellationToken)
    {
        if (runId is { } run)
        {
            var entry = new JsonObject { ["outcome"] = outcome, ["version"] = version }.ToJsonString();
            await CommandCommit.ExecuteAsync(commit, OutcomeSql, cancellationToken, Db.P(run), Db.P(host), Db.P(entry));
        }
    }

    /// <summary>
    /// Stores a re-learned version of a host with an applied one (see the type's summary) and completes the job with the
    /// result: <c>applied</c> when <paramref name="learned"/>'s check passed and nothing else asks for a decision, <c>proposed</c>
    /// with the reasons when something does, <c>unchanged</c> when it equals the applied profile, <c>rejectedBefore</c> with the
    /// rejected version when it equals one an admin rejected against the applied one, <c>notDue</c> when the host's
    /// <c>NextLearnAfter</c> has not passed. Everything that decides it is read under the row lock, so a profile an admin edits
    /// while the host is sampled is never replaced: the re-learning then fails with <c>site_profile.version_conflict</c>.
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
            return await CommandCommit.CompleteAsync(commit, queue, job, Result(SiteProfileLearnOutcome.NotDue, appliedId, profile.AppliedNumber), cancellationToken);
        }

        if (profile.AppliedNumber != check.AgainstVersion)
        {
            // An admin applied another version while the host was sampled: the check is against a version no longer applied.
            await OutcomeAsync(commit, runId, host, RelearnOutcomes.Failed, profile.AppliedNumber, cancellationToken);
            if (await commit.HoldJobAsync(job, cancellationToken))
            {
                await commit.CommitAsync(cancellationToken);
            }

            return new JobResult.FatalError(SiteProfileRows.ConflictCode);
        }

        await CommandCommit.ExecuteAsync(commit, LearnedSql, cancellationToken, Db.P(profile.Id), Db.P(now), Db.P(now + RelearnAfter));
        var applied = await SiteProfileFollowUp.ProfileAsync(commit, appliedId, cancellationToken);
        var relearned = ContractJson.Serialize(learned.Profile);
        if (applied is not null && ContractJson.Serialize(applied) == relearned)
        {
            await OutcomeAsync(commit, runId, host, RelearnOutcomes.Unchanged, profile.AppliedNumber, cancellationToken);
            return await CommandCommit.CompleteAsync(commit, queue, job, Result(SiteProfileLearnOutcome.Unchanged, appliedId, profile.AppliedNumber), cancellationToken);
        }

        if (await RejectedAsync(commit, profile.Id, check.AgainstVersion, relearned, cancellationToken) is { } rejected)
        {
            await OutcomeAsync(commit, runId, host, RelearnOutcomes.RejectedBefore, rejected.Number, cancellationToken);
            return await CommandCommit.CompleteAsync(commit, queue, job, Result(SiteProfileLearnOutcome.RejectedBefore, rejected.VersionId, rejected.Number), cancellationToken);
        }

        var reasons = new List<string>();
        if (!check.Passed)
        {
            reasons.Add(SiteProfileProposalReasons.Check);
        }

        if (await CommandCommit.ScalarAsync(commit, OriginSql, cancellationToken, Db.P(appliedId)) is SiteProfileOrigins.Manual)
        {
            reasons.Add(SiteProfileProposalReasons.Manual);
        }

        if (SiteProfileFollowUp.ChangesCrawl(applied, learned.Profile))
        {
            reasons.Add(SiteProfileProposalReasons.Identity);
        }

        var applies = reasons.Count == 0;
        var state = applies ? SiteProfileVersionStates.Applied : SiteProfileVersionStates.Proposed;
        var sample = learned.Sample with { Reasons = applies ? null : reasons };
        // A newer proposal replaces an older one (an applied version supersedes it in SiteProfileRows.ApplyAsync too).
        await CommandCommit.ExecuteAsync(commit, SupersedeProposalsSql, cancellationToken, Db.P(profile.Id));
        var versionId = Guid.CreateVersion7();
        var number = (int)(await CommandCommit.ScalarAsync(commit, RelearnedVersionSql, cancellationToken,
            Db.P(versionId), Db.P(profile.Id), Db.P(relearned), Db.P(DeletionProposalLifecycle.System), Db.P(now), Db.P(runId),
            Db.P(ContractJson.Serialize(sample)), Db.P(state)))!;
        await OutcomeAsync(commit, runId, host, applies ? RelearnOutcomes.Applied : RelearnOutcomes.Proposed, number, cancellationToken);
        if (applies)
        {
            await SiteProfileRows.ApplyAsync(commit, profile, versionId, learned.PresetId, now, cancellationToken);
            // Neither scope nor identity changes here (that is only proposed), so stored content is re-processed without a crawl.
            await SiteProfileFollowUp.EnqueueAsync(commit, queue, level, host, crawlSync: false, cancellationToken);
        }

        var details = new JsonObject
        {
            ["before"] = new JsonObject { ["host"] = host, ["version"] = profile.AppliedNumber },
            ["after"] = new JsonObject
            {
                ["host"] = host, ["version"] = number, ["origin"] = "learned", ["state"] = state, ["sampled"] = learned.Sample.Count,
                ["largestLoss"] = check.LargestLoss, ["emptyPages"] = check.EmptyPages,
                ["boilerplateBefore"] = check.BoilerplateBefore, ["boilerplateAfter"] = check.BoilerplateAfter,
                ["reasons"] = new JsonArray([.. reasons.Select(r => (JsonNode)r)]),
            },
        }.ToJsonString();
        await CommandCommit.ExecuteAsync(commit, AuditSql, cancellationToken, Db.P(now), Db.P(DeletionProposalLifecycle.System), Db.P(RelearnAuditAction),
            Db.P(AuditEntityType), Db.P(profile.Id.ToString("D")), Db.P(details), Db.P(ParseRuleRows.AuditService), Db.P(level));
        return await CommandCommit.CompleteAsync(commit, queue, job,
            Result(applies ? SiteProfileLearnOutcome.Applied : SiteProfileLearnOutcome.Proposed, versionId, number), cancellationToken);
    }

    /// <summary>
    /// The newest version of the profile an admin rejected against version <paramref name="againstVersion"/> whose profile is
    /// <paramref name="relearned"/> (compared as with the applied one), or null. Read after the row lock, in a statement of its
    /// own, so a rejection that committed while the re-learning waited for the lock counts.
    /// </summary>
    private static async Task<(Guid VersionId, int Number)?> RejectedAsync(EngineCommit commit, Guid siteProfileId, int againstVersion, string relearned,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(RejectedSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(siteProfileId), Db.P(againstVersion) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var profile = JsonDocument.Parse(reader.GetString(2));
            if (ContractJson.Serialize(ContractJson.Deserialize<SiteProfile>(profile.RootElement)) == relearned)
            {
                return (reader.GetGuid(0), reader.GetInt32(1));
            }
        }

        return null;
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
            return await CommandCommit.CompleteAsync(commit, queue, job, new SiteProfileLearnResult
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
        return await CommandCommit.CompleteAsync(commit, queue, job, new SiteProfileLearnResult
        {
            Host = host, Outcome = SiteProfileLearnOutcome.Applied, SiteProfileId = profile.Id, VersionId = versionId, Version = number,
            Sampled = learned.Sample.Count, FellToBody = learned.Sample.FellToBody,
        }, cancellationToken);
    }
}

/// <summary>A host's applied site-profile version, as a re-learning reads it (<see cref="LearnedSiteProfiles.AppliedAsync"/>).</summary>
public sealed record AppliedSiteProfile(Guid SiteProfileId, Guid VersionId, int Number, SiteProfile Profile, bool Due);

/// <summary>
/// What a re-learning did, as <c>outcome</c> in its host's entry of the run report's <c>siteProfiles</c> (connectors design §5.6).
/// The entry's <c>version</c> is the new version's number (<see cref="Applied"/>, <see cref="Proposed"/>), the one that stays
/// applied (<see cref="Unchanged"/>, <see cref="Failed"/>) or the rejected one the result equals (<see cref="RejectedBefore"/>).
/// </summary>
internal static class RelearnOutcomes
{
    public const string Applied = "applied";
    public const string Proposed = "proposed";
    public const string Unchanged = "unchanged";
    public const string RejectedBefore = "rejectedBefore";
    public const string Failed = "failed";
}
