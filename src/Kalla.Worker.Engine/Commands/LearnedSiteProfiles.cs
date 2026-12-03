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

namespace Kalla.Worker.Commands;

/// <summary>
/// The writes of site-profile learning (connectors design §5.6 <i>Learning</i>, <i>Applied automatically</i>; data-model §2.2):
/// a new host's learned profile is applied at once, in the job's own transaction (the completion is the fence, as for the
/// commands): the host's <c>SiteProfiles</c> row (created when absent), a <c>learned</c> version (<c>State applied</c>,
/// <c>LearnedFromRunId</c>, <c>Sample</c>, <c>CreatedBy system:worker</c>), <c>AppliedVersionId</c> moved,
/// <c>LastLearnedAt</c> and <c>NextLearnAfter</c> (<see cref="RelearnAfter"/>) set, an audit entry
/// (<c>site-profile.learn</c>, entity <c>siteprofile</c>), and the host's follow-up syncs (<see cref="SiteProfileFollowUp"/>)
/// for documents another path stored on the host meanwhile.
/// </summary>
public sealed class LearnedSiteProfiles(JobDatabase database, IJobQueue queue, WorkerIdentity identity, TimeProvider time)
{
    /// <summary>A host is re-learned at most weekly (connectors design §5.6 <i>Re-learning</i>).</summary>
    public static readonly TimeSpan RelearnAfter = TimeSpan.FromDays(7);

    public const string AuditAction = "site-profile.learn";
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
