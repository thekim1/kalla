using Kalla.Domain;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Commands;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Html;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.CommandJobs;

/// <summary>
/// <c>edit-site-profile</c> and <c>rollback-site-profile</c> (P1a item 10; connectors design §5.6): the first edit creates the
/// host's profile, every edit is a new applied <c>manual</c> version behind the <c>baseVersion</c> check, a rollback applies
/// an earlier version, and each new applied version enqueues a <c>reprocess</c> sync only for the sources with live HTML
/// documents on that host at that level. Writes commit with the job or not at all. <c>approve-site-profile</c> applies a
/// re-learned <c>proposed</c> version with the same effects, and <c>reject-site-profile</c> rejects one and keeps the applied
/// version (A-46).
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class SiteProfileCommandTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const string Umea = "www.umea.se";

    private CommandRunner _runner = null!;

    public override async ValueTask InitializeAsync()
    {
        // After the reset: it disposes the data sources the runner's queue and database use.
        await base.InitializeAsync();
        _runner = new CommandRunner(database);
    }

    public override async ValueTask DisposeAsync()
    {
        await _runner.DisposeAsync();
        await base.DisposeAsync();
    }

    [Fact]
    public async Task The_first_edit_of_a_host_creates_its_profile_and_applies_version_1()
    {
        var host = Host();
        var run = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());

        run.Result.ShouldBeOfType<JobResult.Committed>();
        var result = await CommandSeeds.ResultAsync(database, run.Job.Id);
        var profileId = result.GetProperty("siteProfileId").GetGuid();
        result.GetProperty("appliedVersion").GetInt32().ShouldBe(1);
        (await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "AppliedVersionId" FROM content."SiteProfiles" WHERE "Id" = $1""", profileId))
            .ShouldBe(result.GetProperty("appliedVersionId").GetGuid());
        (await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT p."Classification" || '|' || p."Host" || '|' || p."PresetId" || '|' || v."Origin" || '|' || v."State" || '|' || v."CreatedBy" || '|' || v."AppliedBy"
                   || '|' || (v."Profile" ->> 'mainRoot')
            FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId" WHERE p."Id" = $1
            """, profileId)).ShouldBe($"internal|{host}|sitevision|manual|applied|admin-oid|admin-oid|{SitevisionPreset.Profile.MainRoot}");
    }

    [Fact]
    public async Task An_edit_of_the_umea_se_profile_enqueues_reprocess_work_only_for_the_hosts_html_documents()
    {
        // A: HTML and a PDF on the host; B: HTML on another host; C: only a PDF on the host; D: HTML on the host at another level;
        // E: the host's HTML, but soft-deleted.
        var a = await EngineKit.SeedUrlListAsync(database, []);
        var b = await EngineKit.SeedUrlListAsync(database, []);
        var c = await EngineKit.SeedUrlListAsync(database, []);
        var d = await EngineKit.SeedUrlListAsync(database, [], Classification.Public);
        var e = await EngineKit.SeedUrlListAsync(database, []);
        try
        {
            await CommandSeeds.DocumentAsync(database, a, $"https://{Umea}/bygga/{Guid.NewGuid():N}");
            await CommandSeeds.DocumentAsync(database, a, $"https://{Umea}/{Guid.NewGuid():N}.pdf", "application/pdf");
            await CommandSeeds.DocumentAsync(database, b, $"https://www.example.org/{Guid.NewGuid():N}");
            await CommandSeeds.DocumentAsync(database, c, $"https://{Umea}/{Guid.NewGuid():N}.pdf", "application/pdf");
            await CommandSeeds.DocumentAsync(database, d, $"https://{Umea}/{Guid.NewGuid():N}");
            var deleted = await CommandSeeds.DocumentAsync(database, e, $"https://{Umea}/{Guid.NewGuid():N}");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "DeletedAt" = now() WHERE "Id" = $1""", deleted);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = $1""", Umea);
            var umea = UmeaProfile();
            var first = await _runner.RunAsync(Edit(Umea, null, null) with { Profile = umea }, a.DepartmentId);
            first.Result.ShouldBeOfType<JobResult.Committed>();
            var profileId = (await CommandSeeds.ResultAsync(database, first.Job.Id)).GetProperty("siteProfileId").GetGuid();
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");

            var edit = await _runner.RunAsync(Edit(Umea, profileId, 1) with { Profile = umea with { LastmodReliable = true } }, a.DepartmentId);

            edit.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, edit.Job.Id)).GetProperty("appliedVersion").GetInt32().ShouldBe(2);
            (await CommandSeeds.SyncJobsAsync(database, a.SourceId)).ShouldBe(1);
            foreach (var other in new[] { b, c, d, e })
            {
                (await CommandSeeds.SyncJobsAsync(database, other.SourceId)).ShouldBe(0);
            }

            var payload = await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "Payload"::text || '|' || "DedupKey" || '|' || "Classification" || '|' || "DepartmentId"::text FROM content."Jobs" WHERE "Class" = 'sync'
                """);
            var parts = payload.Split('|');
            var sync = SyncJobsRead(parts[0]);
            (sync.SourceId, sync.Kind, sync.Trigger, sync.RunId).ShouldBe((a.SourceId, SyncKind.Reprocess, RunTrigger.SiteProfile, (Guid?)null));
            parts[1..].ShouldBe([JobDedupKeys.Sync(a.SourceId), a.Classification, a.DepartmentId.ToString()]);
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."Jobs" WHERE "Class" <> 'command'""")).ShouldBe(1);
        }
        finally
        {
            foreach (var seed in new[] { a, b, c, d, e })
            {
                await EngineKit.PauseAsync(database, seed);
            }
        }
    }

    [Fact]
    public async Task An_edit_on_a_stale_base_version_is_a_conflict_and_writes_nothing()
    {
        var host = Host();
        var created = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());
        var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
        (await _runner.RunAsync(Edit(host, profileId, 1), Guid.NewGuid())).Result.ShouldBeOfType<JobResult.Committed>();

        var stale = await _runner.RunAsync(Edit(host, profileId, 1), Guid.NewGuid());
        var noBase = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());

        stale.Result.ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
        noBase.Result.ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
        (await VersionsAsync(profileId)).ShouldBe(2);
        (await AppliedNumberAsync(profileId)).ShouldBe(2);
    }

    [Fact]
    public async Task An_unknown_profile_or_a_profile_of_another_host_is_refused()
    {
        var host = Host();
        var created = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());
        var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();

        (await _runner.RunAsync(Edit(host, Guid.NewGuid(), 1), Guid.NewGuid())).Result.ShouldBe(new JobResult.FatalError(SiteProfileRows.UnknownCode));
        (await _runner.RunAsync(Edit(Host(), profileId, 1), Guid.NewGuid())).Result.ShouldBe(new JobResult.FatalError(EditSiteProfileHandler.HostMismatch));
        (await _runner.RunAsync(Edit(host, profileId, 1), Guid.NewGuid(), Classification.Public)).Result
            .ShouldBe(new JobResult.FatalError(EditSiteProfileHandler.HostMismatch));
        (await _runner.RunAsync(Edit("Not A Host", null, null), Guid.NewGuid())).Result.ShouldBe(new JobResult.FatalError(CommandJobHandler.InvalidPayload));
        (await VersionsAsync(profileId)).ShouldBe(1);
    }

    [Fact]
    public async Task An_edit_whose_lease_was_lost_writes_nothing_and_its_retry_applies_once()
    {
        var host = Host();
        var department = Guid.NewGuid();
        var job = await _runner.LeaseAsync(Edit(host, null, null), department, Classification.Internal);
        await _runner.StealLeaseAsync(job.Id);

        (await _runner.RunAsync(job)).ShouldBeOfType<JobResult.Success>();
        (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."SiteProfiles" WHERE "Host" = $1""", host)).ShouldBe(0);

        var retry = await _runner.RunAsync(Edit(host, null, null), department);
        retry.Result.ShouldBeOfType<JobResult.Committed>();
        var profileId = (await CommandSeeds.ResultAsync(database, retry.Job.Id)).GetProperty("siteProfileId").GetGuid();
        (await VersionsAsync(profileId)).ShouldBe(1);
    }

    [Fact]
    public async Task A_rollback_applies_the_earlier_version_and_reprocesses_the_hosts_sources()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, []);
        try
        {
            var host = Host();
            await CommandSeeds.DocumentAsync(database, seed, $"https://{host}/sida");
            var created = await _runner.RunAsync(Edit(host, null, null), seed.DepartmentId);
            var first = await CommandSeeds.ResultAsync(database, created.Job.Id);
            var profileId = first.GetProperty("siteProfileId").GetGuid();
            (await _runner.RunAsync(Edit(host, profileId, 1), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");

            var rollback = await _runner.RunAsync(Rollback(profileId, 1), seed.DepartmentId);

            rollback.Result.ShouldBeOfType<JobResult.Committed>();
            var result = await CommandSeeds.ResultAsync(database, rollback.Job.Id);
            result.GetProperty("appliedVersionId").GetGuid().ShouldBe(first.GetProperty("appliedVersionId").GetGuid());
            (await AppliedNumberAsync(profileId)).ShouldBe(1);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("Number" || ':' || "State" || ':' || coalesce("AppliedBy", '-'), ',' ORDER BY "Number") FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1
                """, profileId)).ShouldBe("1:applied:admin-oid,2:superseded:admin-oid");
            (await CommandSeeds.SyncJobsAsync(database, seed.SourceId)).ShouldBe(1);

            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");
            var again = await _runner.RunAsync(Rollback(profileId, 1), seed.DepartmentId);
            again.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.SyncJobsAsync(database, seed.SourceId)).ShouldBe(0, "the version was applied already");
            (await _runner.RunAsync(Rollback(profileId, 7), seed.DepartmentId)).Result.ShouldBe(new JobResult.FatalError(RollbackSiteProfileHandler.VersionUnknown));
            (await _runner.RunAsync(Rollback(Guid.NewGuid(), 1), seed.DepartmentId)).Result.ShouldBe(new JobResult.FatalError(SiteProfileRows.UnknownCode));
            (await VersionsAsync(profileId)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_edit_that_changes_excluded_types_syncs_the_hosts_crawl_sources_and_reprocesses_the_rest()
    {
        // A: a crawl source with only a PDF on the host; B: a URL list with HTML on the host.
        var a = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.example.org/" } });
        var b = await EngineKit.SeedUrlListAsync(database, []);
        try
        {
            var host = Host();
            await CommandSeeds.DocumentAsync(database, a, $"https://{host}/{Guid.NewGuid():N}.pdf", "application/pdf");
            await CommandSeeds.DocumentAsync(database, b, $"https://{host}/{Guid.NewGuid():N}");
            var created = await _runner.RunAsync(Edit(host, null, null), a.DepartmentId);
            var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");
            var excluding = SitevisionPreset.Profile with { ExcludedTypes = [.. SitevisionPreset.Profile.ExcludedTypes, "application/pdf"] };

            (await _runner.RunAsync(Edit(host, profileId, 1) with { Profile = excluding }, a.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();

            (await SyncKindsAsync()).ShouldBe([$"{a.SourceId}:{SyncKind.Sync}", $"{b.SourceId}:{SyncKind.Reprocess}"], ignoreOrder: true);

            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");
            (await _runner.RunAsync(Edit(host, profileId, 2) with { Profile = excluding with { LastmodReliable = true } }, a.DepartmentId)).Result
                .ShouldBeOfType<JobResult.Committed>();

            (await SyncKindsAsync()).ShouldBe([$"{b.SourceId}:{SyncKind.Reprocess}"], "no scope change: only HTML is re-processed");
        }
        finally
        {
            await EngineKit.PauseAsync(database, a);
            await EngineKit.PauseAsync(database, b);
        }
    }

    [Fact]
    public async Task Approving_a_proposal_applies_it_and_reprocesses_the_hosts_sources_and_rejecting_one_keeps_the_applied_version()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, []);
        try
        {
            var host = Host();
            await CommandSeeds.DocumentAsync(database, seed, $"https://{host}/sida");
            var created = await _runner.RunAsync(Edit(host, null, null), seed.DepartmentId);
            var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
            await ProposeAsync(profileId, 2);
            await ProposeAsync(profileId, 3);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'sync'""");

            // Rejecting one: it is rejected, the applied version stays, nothing is enqueued.
            var rejected = await _runner.RunAsync(new RejectSiteProfileCommand { SiteProfileId = profileId, Version = 3, DecidedBy = "admin-oid" }, seed.DepartmentId);
            rejected.Result.ShouldBeOfType<JobResult.Committed>();
            (await CommandSeeds.ResultAsync(database, rejected.Job.Id)).GetProperty("appliedVersion").GetInt32().ShouldBe(1);
            (await AppliedNumberAsync(profileId)).ShouldBe(1);
            (await CommandSeeds.SyncJobsAsync(database, seed.SourceId)).ShouldBe(0);

            // Approving one: applied as the admin, the version it replaces superseded, the host's source re-processed.
            var approved = await _runner.RunAsync(new ApproveSiteProfileCommand { SiteProfileId = profileId, Version = 2, DecidedBy = "admin-oid" }, seed.DepartmentId);
            approved.Result.ShouldBeOfType<JobResult.Committed>();
            var result = await CommandSeeds.ResultAsync(database, approved.Job.Id);
            result.GetProperty("appliedVersion").GetInt32().ShouldBe(2);
            (await AppliedNumberAsync(profileId)).ShouldBe(2);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("Number" || ':' || "State" || ':' || coalesce("AppliedBy", '-'), ',' ORDER BY "Number") FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1
                """, profileId)).ShouldBe("1:superseded:admin-oid,2:applied:admin-oid,3:rejected:-");
            (await SyncKindsAsync()).ShouldBe([$"{seed.SourceId}:{SyncKind.Reprocess}"]);

            // Neither decides a version that is not proposed, or one that does not exist.
            (await _runner.RunAsync(new ApproveSiteProfileCommand { SiteProfileId = profileId, Version = 2 }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(SiteProfileProposals.NotProposed));
            (await _runner.RunAsync(new RejectSiteProfileCommand { SiteProfileId = profileId, Version = 1 }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(SiteProfileProposals.NotProposed));
            (await _runner.RunAsync(new ApproveSiteProfileCommand { SiteProfileId = profileId, Version = 9 }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(RollbackSiteProfileHandler.VersionUnknown));
            (await _runner.RunAsync(new RejectSiteProfileCommand { SiteProfileId = Guid.NewGuid(), Version = 2 }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(SiteProfileRows.UnknownCode));
            (await AppliedNumberAsync(profileId)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_proposal_checked_against_an_older_version_is_stale_and_an_edit_supersedes_open_proposals()
    {
        var seed = await EngineKit.SeedUrlListAsync(database, []);
        try
        {
            var host = Host();
            var created = await _runner.RunAsync(Edit(host, null, null), seed.DepartmentId);
            var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
            (await _runner.RunAsync(Edit(host, profileId, 1), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
            // Checked against version 1, while version 2 is applied now.
            await ProposeAsync(profileId, 3, againstVersion: 1);

            (await _runner.RunAsync(new ApproveSiteProfileCommand { SiteProfileId = profileId, Version = 3 }, seed.DepartmentId)).Result
                .ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
            (await AppliedNumberAsync(profileId)).ShouldBe(2);

            // An edit applies a new version: the open proposal is superseded, so nobody approves it later.
            (await _runner.RunAsync(Edit(host, profileId, 2), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "State" FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1 AND "Number" = 3
                """, profileId)).ShouldBe("superseded");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_edit_an_approval_and_a_rollback_record_the_version_they_replace_and_nothing_else_does()
    {
        var host = Host();
        var department = Guid.NewGuid();
        var created = await _runner.RunAsync(Edit(host, null, null), department);
        var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
        (await PointersAsync(profileId)).ShouldBe("1|-", "a host's first version replaces none");

        await CommittedAsync(Edit(host, profileId, 1));
        (await PointersAsync(profileId)).ShouldBe("2|1");

        await ProposeAsync(profileId, 3, againstVersion: 2);
        await CommittedAsync(new ApproveSiteProfileCommand { SiteProfileId = profileId, Version = 3, DecidedBy = "admin-oid" });
        (await PointersAsync(profileId)).ShouldBe("3|2");

        // The one-click rollback goes back and forth between the last two applied versions.
        await CommittedAsync(Rollback(profileId, 2) with { BaseVersion = 3 });
        (await PointersAsync(profileId)).ShouldBe("2|3");
        await CommittedAsync(Rollback(profileId, 3) with { BaseVersion = 2 });
        (await PointersAsync(profileId)).ShouldBe("3|2");

        // A chosen older version: the way back is to the version it replaced, not to the one numbered before it.
        await CommittedAsync(Rollback(profileId, 1));
        (await PointersAsync(profileId)).ShouldBe("1|3");

        // Applying what is applied, a refused command and a rejected proposal move neither pointer.
        await CommittedAsync(Rollback(profileId, 1));
        (await _runner.RunAsync(Edit(host, profileId, 3), department)).Result.ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
        await ProposeAsync(profileId, 4);
        await CommittedAsync(new RejectSiteProfileCommand { SiteProfileId = profileId, Version = 4, DecidedBy = "admin-oid" });
        (await PointersAsync(profileId)).ShouldBe("1|3");

        // A version that was never applied, chosen by its number: what it replaces is recorded all the same.
        await CommittedAsync(Rollback(profileId, 4));
        (await PointersAsync(profileId)).ShouldBe("4|1");

        async Task CommittedAsync<T>(T command) where T : JobPayload => (await _runner.RunAsync(command, department)).Result.ShouldBeOfType<JobResult.Committed>();
    }

    [Fact]
    public async Task A_rollback_while_a_proposal_waits_supersedes_it_and_keeps_the_way_back()
    {
        var host = Host();
        var created = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());
        var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
        (await _runner.RunAsync(Edit(host, profileId, 1), Guid.NewGuid())).Result.ShouldBeOfType<JobResult.Committed>();
        await ProposeAsync(profileId, 3, againstVersion: 2);

        (await _runner.RunAsync(Rollback(profileId, 1) with { BaseVersion = 2 }, Guid.NewGuid())).Result.ShouldBeOfType<JobResult.Committed>();

        (await PointersAsync(profileId)).ShouldBe("1|2", "the proposal was never applied, so it is no version to go back to");
        (await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT string_agg("Number" || ':' || "State", ',' ORDER BY "Number") FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1
            """, profileId)).ShouldBe("1:applied,2:superseded,3:superseded");
    }

    [Fact]
    public async Task A_rollback_that_waited_for_another_admins_edit_is_a_conflict_and_leaves_the_edit_applied()
    {
        var host = Host();
        var created = await _runner.RunAsync(Edit(host, null, null), Guid.NewGuid());
        var profileId = (await CommandSeeds.ResultAsync(database, created.Job.Id)).GetProperty("siteProfileId").GetGuid();
        (await _runner.RunAsync(Edit(host, profileId, 1), Guid.NewGuid())).Result.ShouldBeOfType<JobResult.Committed>();
        // Asked for on version 2; another admin's version 3 commits while the rollback waits for the profile's row.
        var job = await _runner.LeaseAsync(Rollback(profileId, 1) with { BaseVersion = 2 }, Guid.NewGuid(), Classification.Internal);
        Task<JobResult> waiting;
        await using (var connection = new Npgsql.NpgsqlConnection(database.Connection(null)))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await using var edit = new Npgsql.NpgsqlCommand("""
                WITH v AS (
                    INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
                    VALUES ($1, $2, 3, '{"mainRoot":"main.other"}', 'manual', 'applied', 'other-admin', now(), now(), 'other-admin'))
                UPDATE content."SiteProfiles" SET "PreviousVersionId" = "AppliedVersionId", "AppliedVersionId" = $1 WHERE "Id" = $2
                """, connection, transaction)
            {
                Parameters = { new Npgsql.NpgsqlParameter { Value = Guid.CreateVersion7() }, new Npgsql.NpgsqlParameter { Value = profileId } },
            };
            await edit.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            waiting = _runner.RunAsync(job);
            await BlockedAsync();
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        (await waiting).ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
        (await PointersAsync(profileId)).ShouldBe("3|2");

        async Task BlockedAsync()
        {
            for (var i = 0; await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%content."SiteProfiles"%'
                """) == 0; i++)
            {
                i.ShouldBeLessThan(200, "the rollback never waited for the profile's row");
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>The numbers of the applied version and the one applied before it, <c>applied|previous</c>, a dash for none.</summary>
    private Task<string> PointersAsync(Guid profileId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(a."Number"::text, '-') || '|' || coalesce(b."Number"::text, '-')
        FROM content."SiteProfiles" p LEFT JOIN content."SiteProfileVersions" a ON a."Id" = p."AppliedVersionId"
        LEFT JOIN content."SiteProfileVersions" b ON b."Id" = p."PreviousVersionId" WHERE p."Id" = $1
        """, profileId);

    /// <summary>A re-learned version stored <c>proposed</c> (as a failed check leaves it): the umea.se profile, unlike the applied preset.</summary>
    private Task ProposeAsync(Guid profileId, int number, int againstVersion = 1) => Sql.ExecuteAsync(database.Connection(null), """
        INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "Sample")
        VALUES ($1, $2, $3, $4::jsonb, 'learned', 'proposed', 'system:worker', now(), jsonb_build_object('check', jsonb_build_object('againstVersion', $5::int)))
        """, Guid.CreateVersion7(), profileId, number, ContractJson.Serialize(UmeaProfile()), againstVersion);

    /// <summary>The queued syncs as <c>sourceId:kind</c>.</summary>
    private async Task<List<string>> SyncKindsAsync()
    {
        var kinds = new List<string>();
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand("""SELECT "Payload"::text FROM content."Jobs" WHERE "Class" = 'sync' ORDER BY "Id" """, connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            var sync = SyncJobsRead(reader.GetString(0));
            sync.Trigger.ShouldBe(RunTrigger.SiteProfile);
            kinds.Add($"{sync.SourceId}:{sync.Kind}");
        }

        return kinds;
    }

    private static EditSiteProfileCommand Edit(string host, Guid? siteProfileId, int? baseVersion) => new()
    {
        SiteProfileId = siteProfileId,
        Host = host,
        BaseVersion = baseVersion,
        PresetId = "sitevision",
        Profile = SitevisionPreset.Profile,
        DecidedBy = "admin-oid",
    };

    private static RollbackSiteProfileCommand Rollback(Guid siteProfileId, int toVersion) =>
        new() { SiteProfileId = siteProfileId, ToVersion = toVersion, DecidedBy = "admin-oid" };

    private static Pipelines.SiteProfiles.SiteProfile UmeaProfile()
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Processing.UmeaCorpusTests.ProfilePath));
        return ContractJson.Deserialize<Pipelines.SiteProfiles.SiteProfile>(document.RootElement);
    }

    private static string Host() => $"h{Guid.NewGuid():N}.example.se";

    private static SyncPayload SyncJobsRead(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return ContractJson.Deserialize<SyncPayload>(document.RootElement);
    }

    private Task<long> VersionsAsync(Guid profileId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1""", profileId);

    private Task<int> AppliedNumberAsync(Guid profileId) =>
        Sql.ScalarAsync<int>(database.Connection(null), """
            SELECT v."Number" FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId" WHERE p."Id" = $1
            """, profileId);
}
