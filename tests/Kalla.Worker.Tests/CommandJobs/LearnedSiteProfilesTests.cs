using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
using Kalla.TestKit;
using Kalla.Worker.Commands;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Html;
using Kalla.Worker.Tests.Engine;
using SiteProfile = Kalla.Pipelines.SiteProfiles.SiteProfile;

namespace Kalla.Worker.Tests.CommandJobs;

/// <summary>
/// The writes of site-profile learning against what other writers do meanwhile (connectors design §5.6): a re-learning never
/// replaces a version an admin edited while the host was sampled; a failed first learning's row, without an applied version, is
/// no profile to the readers and takes a first manual version; and the outcome a re-learning adds to its run's report is fenced
/// by the job's lease, survives another host's outcome written at the same time, and is nothing for a run that is gone. A
/// profile an admin rejected against the version applied now is not stored again.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class LearnedSiteProfilesTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private CommandRunner _runner = null!;

    private LearnedSiteProfiles Store => new(database.Database(RagDatabase.Worker), database.Queue(RagDatabase.Worker), TimeProvider.System);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _runner = new CommandRunner(database);
    }

    public override async ValueTask DisposeAsync()
    {
        await _runner.DisposeAsync();
        await base.DisposeAsync();
    }

    [Fact]
    public async Task A_profile_edited_by_hand_while_its_host_is_sampled_is_not_replaced_and_the_run_reports_failed()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            // Version 1 is a learned one: a re-learning that passes its check would apply itself.
            var profileId = await LearnedAsync(seed, host);
            var runId = await ReportedRunAsync(database, seed, host);
            var applied = (await Store.AppliedAsync(seed.Classification, host, Ct)).ShouldNotBeNull();
            var job = await LeaseAsync(seed);

            var edited = SitevisionPreset.Profile with { MainRoot = "main.by-hand" };
            (await _runner.RunAsync(Edit(host, profileId, 1, edited), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
            var result = await Store.RelearnAsync(job, seed.Classification, host, Learned("article", applied.Number), runId, Ct);

            result.ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:manual:applied|2");
            (await EntryAsync(runId, host)).ShouldBe("failed|2");

            // A re-learning that starts after the edit is checked against it, and only proposes.
            var next = await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, Learned("article", 2), runId, Ct);
            next.ShouldBeOfType<JobResult.Committed>();
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:manual:applied,3:learned:proposed|2");
            (await EntryAsync(runId, host)).ShouldBe("proposed|3");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_re_learning_that_would_replace_a_hand_edited_version_and_change_identity_gives_both_reasons_in_order()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            (await _runner.RunAsync(Edit(host, null, null), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
            var learned = Learned("article", 1);
            learned = learned with { Profile = learned.Profile with { IgnoreQueryParams = ["besok"] } };

            (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, learned, null, Ct)).ShouldBeOfType<JobResult.Committed>();

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT v."State" || '|' || (v."Sample" -> 'reasons')::text || '|' || (a."Details" -> 'after' -> 'reasons')::text
                FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" AND v."Number" = 2
                JOIN audit."AuditLog" a ON a."EntityId" = p."Id"::text AND a."Action" = 'site-profile.relearn' WHERE p."Host" = $1
                """, host)).ShouldBe("""proposed|["manual", "identity"]|["manual", "identity"]""");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_sampling_that_fails_after_a_manual_edit_reports_the_edited_version_and_does_not_hold_it_off()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            var runId = await ReportedRunAsync(database, seed, host);
            var applied = await Store.AppliedAsync(seed.Classification, host, Ct);
            var job = await LeaseAsync(seed);
            (await _runner.RunAsync(Edit(host, profileId, 1), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();

            await Store.FailedAsync(job, seed.Classification, host, applied, runId, Ct);

            (await EntryAsync(runId, host)).ShouldBe("failed|2");
            (await WaitsAsync(seed, host)).ShouldBeFalse();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_writer_that_waited_for_an_edit_sees_the_version_it_applied()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            // A host whose first learning failed: the admin's create and an edit of its row both build on no version.
            await Store.FailedAsync(await LeaseAsync(seed), seed.Classification, host, null, null, Ct);
            var profileId = await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."SiteProfiles" WHERE "Host" = $1""", host);
            var second = await _runner.LeaseAsync(Edit(host, null, null), seed.DepartmentId, seed.Classification);
            var versionId = Guid.CreateVersion7();
            Task<JobResult> waiting;
            await using (var connection = new NpgsqlConnection(database.Connection(null)))
            {
                await connection.OpenAsync(Ct);
                await using var transaction = await connection.BeginTransactionAsync(Ct);
                await using var first = new NpgsqlCommand("""
                    WITH v AS (
                        INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
                        VALUES ($1, $2, 1, '{"mainRoot":"main.first"}', 'manual', 'applied', 'first-admin', now(), now(), 'first-admin'))
                    UPDATE content."SiteProfiles" SET "AppliedVersionId" = $1 WHERE "Id" = $2
                    """, connection, transaction)
                {
                    Parameters = { new NpgsqlParameter { Value = versionId }, new NpgsqlParameter { Value = profileId } },
                };
                await first.ExecuteNonQueryAsync(Ct);
                waiting = _runner.RunAsync(second);
                await WaitForBlockedAsync(1, "SiteProfiles");
                await transaction.CommitAsync(Ct);
            }

            (await waiting).ShouldBe(new JobResult.FatalError(SiteProfileRows.ConflictCode));
            (await VersionsAsync(profileId)).ShouldBe("1:manual:applied|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_applied_and_an_unchanged_re_learning_report_their_outcome_in_their_own_commit()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            var runId = await ReportedRunAsync(database, seed, host);

            // A lost lease writes neither the version nor the outcome.
            var lost = await LeaseAsync(seed);
            await _runner.StealLeaseAsync(lost.Id);
            (await Store.RelearnAsync(lost, seed.Classification, host, Learned("article", 1), runId, Ct)).ShouldBeOfType<JobResult.Success>();
            (await EntryAsync(runId, host)).ShouldBe("-|-");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied|1");

            (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, Learned("article", 1), runId, Ct)).ShouldBeOfType<JobResult.Committed>();
            (await EntryAsync(runId, host)).ShouldBe("applied|2");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:learned:applied|2");

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = NULL WHERE "Id" = $1""", profileId);
            (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, Learned("article", 2), runId, Ct)).ShouldBeOfType<JobResult.Committed>();
            (await EntryAsync(runId, host)).ShouldBe("unchanged|2");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_re_learning_that_applies_records_the_version_it_replaces_and_a_first_or_a_proposed_one_does_not()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            (await PreviousAsync(profileId)).ShouldBe("-", "the host's first version");

            (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, Learned("article", 1), null, Ct)).ShouldBeOfType<JobResult.Committed>();
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:learned:applied|2");
            (await PreviousAsync(profileId)).ShouldBe("1");

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = NULL WHERE "Id" = $1""", profileId);
            var proposed = Learned("section", 2);
            proposed = proposed with { Profile = proposed.Profile with { IgnoreQueryParams = ["besok"] } };
            (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, proposed, null, Ct)).ShouldBeOfType<JobResult.Committed>();
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:learned:applied,3:learned:proposed|2");
            (await PreviousAsync(profileId)).ShouldBe("1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_failed_outcome_is_fenced_and_repeatable_and_a_run_that_is_gone_or_did_not_compare_the_host_takes_none()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            var runId = await ReportedRunAsync(database, seed, host);
            var applied = await Store.AppliedAsync(seed.Classification, host, Ct);

            var lost = await LeaseAsync(seed);
            await _runner.StealLeaseAsync(lost.Id);
            await Store.FailedAsync(lost, seed.Classification, host, applied, runId, Ct);
            (await EntryAsync(runId, host)).ShouldBe("-|-");
            (await WaitsAsync(seed, host)).ShouldBeFalse("a job that lost its lease holds nothing off");

            // The worker stopped between this write and the job's end: the job runs again and finds the host not due.
            var job = await LeaseAsync(seed);
            await Store.FailedAsync(job, seed.Classification, host, applied, runId, Ct);
            var report = await ReportAsync(runId);
            await Store.FailedAsync(job, seed.Classification, host, applied, runId, Ct);
            (await ReportAsync(runId)).ShouldBe(report);
            (await EntryAsync(runId, host)).ShouldBe("failed|1");
            (await Store.AppliedAsync(seed.Classification, host, Ct)).ShouldNotBeNull().Due.ShouldBeFalse();

            // A run that is gone, one without a report, and one whose report does not compare the host.
            await Store.FailedAsync(job, seed.Classification, host, applied, Guid.CreateVersion7(), Ct);
            var bare = await ReportedRunAsync(database, seed);
            await Store.FailedAsync(job, seed.Classification, host, applied, bare, Ct);
            (await ReportAsync(bare)).ShouldBe("""{"siteProfiles": []}""");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Runs" SET "Report" = NULL WHERE "Id" = $1""", bare);
            await Store.FailedAsync(job, seed.Classification, host, applied, bare, Ct);
            (await Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "Report" IS NULL FROM content."Runs" WHERE "Id" = $1""", bare)).ShouldBeTrue();
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Two_hosts_of_one_run_that_finish_at_the_same_time_both_keep_their_outcome()
    {
        var (a, b) = (Host(), Host());
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{a}/", $"https://{b}/" } });
        try
        {
            await LearnedAsync(seed, a);
            await LearnedAsync(seed, b);
            var runId = await ReportedRunAsync(database, seed, a, b);
            var (jobA, jobB) = (await LeaseAsync(seed), await LeaseAsync(seed));
            var appliedB = await Store.AppliedAsync(seed.Classification, b, Ct);

            // The run's row is held while both write, so both statements have read the report before either is written.
            Task<JobResult> first;
            Task second;
            await using (var connection = new NpgsqlConnection(database.Connection(null)))
            {
                await connection.OpenAsync(Ct);
                await using var transaction = await connection.BeginTransactionAsync(Ct);
                await using var hold = new NpgsqlCommand("""UPDATE content."Runs" SET "Phase" = "Phase" WHERE "Id" = $1""", connection, transaction)
                {
                    Parameters = { new NpgsqlParameter { Value = runId } },
                };
                await hold.ExecuteNonQueryAsync(Ct);
                first = Store.RelearnAsync(jobA, seed.Classification, a, Learned("article", 1), runId, Ct);
                second = Store.FailedAsync(jobB, seed.Classification, b, appliedB, runId, Ct);
                await WaitForBlockedAsync(2);
                await transaction.CommitAsync(Ct);
            }

            (await first).ShouldBeOfType<JobResult.Committed>();
            await second;
            (await EntryAsync(runId, a)).ShouldBe("applied|2");
            (await EntryAsync(runId, b)).ShouldBe("failed|1");
            using var report = JsonDocument.Parse(await ReportAsync(runId));
            report.RootElement.GetProperty("siteProfiles").EnumerateArray().Select(e => e.GetProperty("host").GetString()).ShouldBe([a, b], "their order stays");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_failed_first_learning_leaves_a_row_that_is_no_profile_and_takes_the_first_manual_version()
    {
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.example.org/" } });
        try
        {
            var (byHost, byId) = (Host(), Host());
            foreach (var host in new[] { byHost, byId })
            {
                await Store.FailedAsync(await LeaseAsync(seed), seed.Classification, host, null, null, Ct);
                (await WaitsAsync(seed, host)).ShouldBeTrue();
                // No reader takes the row for a profile: the crawl and the extraction stay on the preset, and learning finds none.
                (await new PostgresSiteProfileReader(database.Database(RagDatabase.Worker)).GetAppliedAsync(seed.Classification, host, Ct)).ShouldBeNull();
                (await new Kalla.Worker.Engine.SiteProfiles(database.Database(RagDatabase.Worker)).AppliedAsync(seed.Classification, $"https://{host}/sida", Ct)).ShouldBeNull();
                (await Store.ExistingAsync(seed.Classification, host, Ct)).ShouldBeNull();
                (await Store.AppliedAsync(seed.Classification, host, Ct)).ShouldBeNull();
            }

            // The admin API's create names the host only; an edit in the list names the row. Neither has a base version.
            var idOf = await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."SiteProfiles" WHERE "Host" = $1""", byId);
            foreach (var edit in new[] { Edit(byHost, null, null), Edit(byId, idOf, null) })
            {
                (await _runner.RunAsync(edit, seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();
                (await VersionsAsync(await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."SiteProfiles" WHERE "Host" = $1""", edit.Host)))
                    .ShouldBe("1:manual:applied|1");
            }

            // A first learning still running then fails: it does not hold off the re-learning of the profile set meanwhile.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = NULL WHERE "Host" = $1""", byHost);
            await Store.FailedAsync(await LeaseAsync(seed), seed.Classification, byHost, null, null, Ct);
            (await WaitsAsync(seed, byHost)).ShouldBeFalse();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_profile_learned_again_after_its_rejection_is_not_stored_or_proposed_and_the_run_names_the_rejected_version()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            await RejectedAsync(seed, host, profileId, Proposal("besok", 1), 2);
            var runId = await ReportedRunAsync(database, seed, host);

            // A lost lease writes neither the outcome nor the wait.
            var lost = await LeaseAsync(seed);
            await _runner.StealLeaseAsync(lost.Id);
            (await Store.RelearnAsync(lost, seed.Classification, host, Proposal("besok", 1), runId, Ct)).ShouldBeOfType<JobResult.Success>();
            (await EntryAsync(runId, host)).ShouldBe("-|-");
            (await WaitsAsync(seed, host)).ShouldBeFalse();

            var job = await LeaseAsync(seed);
            (await Store.RelearnAsync(job, seed.Classification, host, Proposal("besok", 1), runId, Ct)).ShouldBeOfType<JobResult.Committed>();

            // No version, so nothing waits as proposed, which is what Home's item is made of.
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected|1");
            (await EntryAsync(runId, host)).ShouldBe("rejectedBefore|2");
            (await WaitsAsync(seed, host)).ShouldBeTrue("the next learning is a week away, as after any outcome");
            var result = await CommandSeeds.ResultAsync(database, job.Id);
            (result.GetProperty("outcome").GetString(), result.GetProperty("version").GetInt32()).ShouldBe(("rejected-before", 2));
            result.GetProperty("versionId").GetGuid().ShouldBe(await Sql.ScalarAsync<Guid>(database.Connection(null),
                """SELECT "Id" FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1 AND "Number" = 2""", profileId));
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM audit."AuditLog" WHERE "EntityId" = $1 AND "Action" = 'site-profile.relearn'
                """, profileId.ToString("D"))).ShouldBe(1, "the proposal's own");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_rejected_profile_is_not_put_to_use_by_itself_when_its_check_passes_the_next_time()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);

            // Only the check kept it from being applied; an open proposal beside it stays open.
            var passed = Learned("article", 1);
            await RejectedAsync(seed, host, profileId, passed with { Sample = passed.Sample with { Check = passed.Sample.Check! with { Passed = false } } }, 2);
            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 1))).ShouldBe("proposed|3");

            (await RelearnedAsync(seed, host, profileId, passed)).ShouldBe("rejectedBefore|2");

            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected,3:learned:proposed|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_profile_that_differs_from_the_rejected_one_is_proposed_also_when_a_newer_proposal_replaced_it_before()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            await RejectedAsync(seed, host, profileId, Proposal("besok", 1), 2);

            (await RelearnedAsync(seed, host, profileId, Proposal("annat", 1))).ShouldBe("proposed|3");

            // A proposal that a newer one replaced was not rejected: learned again, it is proposed again.
            (await RelearnedAsync(seed, host, profileId, Proposal("tredje", 1))).ShouldBe("proposed|4");
            (await RelearnedAsync(seed, host, profileId, Proposal("annat", 1))).ShouldBe("proposed|5");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected,3:learned:superseded,4:learned:superseded,5:learned:proposed|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_rejected_profile_is_proposed_again_once_another_version_is_applied_and_not_after_a_rollback_to_the_one_it_was_rejected_against()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            await RejectedAsync(seed, host, profileId, Proposal("besok", 1), 2);
            (await _runner.RunAsync(Edit(host, profileId, 1), seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();

            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 3))).ShouldBe("proposed|4");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:learned:rejected,3:manual:applied,4:learned:proposed|3");

            (await _runner.RunAsync(new RollbackSiteProfileCommand { SiteProfileId = profileId, ToVersion = 1, DecidedBy = "admin-oid" }, seed.DepartmentId)).Result
                .ShouldBeOfType<JobResult.Committed>();
            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 1))).ShouldBe("rejectedBefore|2");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected,3:manual:superseded,4:learned:superseded|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Of_two_rejected_profiles_the_older_one_learned_again_is_not_proposed_either()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            await RejectedAsync(seed, host, profileId, Proposal("besok", 1), 2);
            await RejectedAsync(seed, host, profileId, Proposal("annat", 1), 3);

            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 1))).ShouldBe("rejectedBefore|2");
            (await RelearnedAsync(seed, host, profileId, Proposal("annat", 1))).ShouldBe("rejectedBefore|3");

            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected,3:learned:rejected|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("""NULL""")]
    [InlineData(""" "Sample" - 'check' """)]
    [InlineData("""jsonb_set("Sample", '{check,againstVersion}', '7')""")]
    public async Task A_rejected_version_without_a_check_or_checked_against_another_version_does_not_count(string sample)
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            await RejectedAsync(seed, host, profileId, Proposal("besok", 1), 2);
            await Sql.ExecuteAsync(database.Connection(null), $"""
                UPDATE content."SiteProfileVersions" SET "Sample" = {sample} WHERE "SiteProfileId" = $1 AND "Number" = 2
                """, profileId);

            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 1))).ShouldBe("proposed|3");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_rejection_that_commits_while_the_re_learning_waits_for_the_profile_counts()
    {
        var host = Host();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            var profileId = await LearnedAsync(seed, host);
            (await RelearnedAsync(seed, host, profileId, Proposal("besok", 1))).ShouldBe("proposed|2");
            await DueAsync(profileId);
            var runId = await ReportedRunAsync(database, seed, host);
            var job = await LeaseAsync(seed);

            Task<JobResult> waiting;
            await using (var connection = new NpgsqlConnection(database.Connection(null)))
            {
                await connection.OpenAsync(Ct);
                await using var transaction = await connection.BeginTransactionAsync(Ct);
                // As reject-site-profile does it: the profile's row locked, then the version rejected.
                foreach (var sql in new[]
                {
                    """SELECT 1 FROM content."SiteProfiles" WHERE "Id" = $1 FOR UPDATE""",
                    """UPDATE content."SiteProfileVersions" SET "State" = 'rejected' WHERE "SiteProfileId" = $1 AND "Number" = 2""",
                })
                {
                    await using var command = new NpgsqlCommand(sql, connection, transaction) { Parameters = { new NpgsqlParameter { Value = profileId } } };
                    await command.ExecuteNonQueryAsync(Ct);
                }

                waiting = Store.RelearnAsync(job, seed.Classification, host, Proposal("besok", 1), runId, Ct);
                await WaitForBlockedAsync(1, "SiteProfiles");
                await transaction.CommitAsync(Ct);
            }

            (await waiting).ShouldBeOfType<JobResult.Committed>();
            (await EntryAsync(runId, host)).ShouldBe("rejectedBefore|2");
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:rejected|1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>A finished run of the source whose report compares <paramref name="hosts"/>, each with a re-learning enqueued.</summary>
    internal static async Task<Guid> ReportedRunAsync(RagDatabaseFixture database, SourceSeed seed, params string[] hosts)
    {
        var runId = Guid.CreateVersion7();
        var report = new JsonObject
        {
            ["siteProfiles"] = new JsonArray([.. hosts.Select(h => (JsonNode)new JsonObject { ["host"] = h, ["pages"] = 17, ["drop"] = new JsonArray("emptyRoot"), ["relearn"] = "enqueued" })]),
        }.ToJsonString();
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Worker), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "StartedAt", "FinishedAt",
                                       "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd", "Report")
            VALUES ($1, $2, $3, 'sync', 'manual', 'done', 'succeeded', now() - interval '1 hour', now(), 0, 0, 0, 0, 0, 0, 0, $4::jsonb)
            """, runId, seed.SourceId, seed.Classification, report);
        return runId;
    }

    private static string Host() => $"h{Guid.NewGuid():N}.example.se";

    private static EditSiteProfileCommand Edit(string host, Guid? siteProfileId, int? baseVersion, SiteProfile? profile = null) => new()
    {
        SiteProfileId = siteProfileId, Host = host, BaseVersion = baseVersion, PresetId = "sitevision", Profile = profile ?? SitevisionPreset.Profile, DecidedBy = "admin-oid",
    };

    /// <summary>The preset with another root, whose check against version <paramref name="against"/> passed.</summary>
    private static LearnedSiteProfile Learned(string mainRoot, int against) => new(SitevisionPreset.Profile with { MainRoot = mainRoot }, "sitevision", null, new SiteProfileSample
    {
        Listed = 17, Count = 17, Sections = ["/"], FellToBody = 0, Cms = "sitevision", Pages = [],
        Check = new SiteProfileCheck { Passed = true, AgainstVersion = against, LargestLoss = 0, EmptyPages = 0, BoilerplateBefore = 0.4, BoilerplateAfter = 0.4, Pages = [] },
    });

    /// <summary>The host's profile learned as version 1, due for a re-learning.</summary>
    private async Task<Guid> LearnedAsync(SourceSeed seed, string host)
    {
        (await Store.ApplyNewAsync(await LeaseAsync(seed), seed.Classification, host, Learned("main", 1), null, Ct)).ShouldBeOfType<JobResult.Committed>();
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = NULL WHERE "Host" = $1""", host);
        return await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."SiteProfiles" WHERE "Host" = $1""", host);
    }

    /// <summary>A learned profile that ignores <paramref name="parameter"/>: it changes identity, so it is proposed and never applied by itself.</summary>
    private static LearnedSiteProfile Proposal(string parameter, int against)
    {
        var learned = Learned("main", against);
        return learned with { Profile = learned.Profile with { IgnoreQueryParams = [parameter] } };
    }

    private Task DueAsync(Guid profileId) =>
        Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = NULL WHERE "Id" = $1""", profileId);

    /// <summary>The <c>outcome|version</c> a re-learning of the host, made due, adds to a run of its own.</summary>
    private async Task<string> RelearnedAsync(SourceSeed seed, string host, Guid profileId, LearnedSiteProfile learned)
    {
        await DueAsync(profileId);
        var runId = await ReportedRunAsync(database, seed, host);
        (await Store.RelearnAsync(await LeaseAsync(seed), seed.Classification, host, learned, runId, Ct)).ShouldBeOfType<JobResult.Committed>();
        return await EntryAsync(runId, host);
    }

    /// <summary><paramref name="learned"/> proposed as version <paramref name="number"/> and rejected by an admin; the host is due again.</summary>
    private async Task RejectedAsync(SourceSeed seed, string host, Guid profileId, LearnedSiteProfile learned, int number)
    {
        (await RelearnedAsync(seed, host, profileId, learned)).ShouldBe($"proposed|{number}");
        (await _runner.RunAsync(new RejectSiteProfileCommand { SiteProfileId = profileId, Version = number, DecidedBy = "admin-oid" }, seed.DepartmentId)).Result
            .ShouldBeOfType<JobResult.Committed>();
        await DueAsync(profileId);
    }

    private async Task<LeasedJob> LeaseAsync(SourceSeed seed)
    {
        var request = new JobRequest(JobClasses.Preview, seed.DepartmentId, seed.Classification,
            ContractJson.Serialize(new SiteProfileLearnPayload { Url = "https://www.example.org/" }));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([request], null, Ct)).ShouldContain(request.Id);
        return (await database.Queue(RagDatabase.Worker).DequeueAsync(
            new DequeueRequest(JobClasses.Preview, seed.DepartmentId, _runner.Identity.InstanceId, TimeSpan.FromMinutes(5)), Ct)).ShouldNotBeNull();
    }

    private async Task WaitForBlockedAsync(int sessions, string table = "Runs")
    {
        for (var i = 0; ; i++)
        {
            if (await Sql.ScalarAsync<long>(database.Connection(null), """
                    SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%content."' || $1 || '"%'
                    """, table) >= sessions)
            {
                return;
            }

            i.ShouldBeLessThan(200, $"the writers never waited for the row of {table}");
            await Task.Delay(50, Ct);
        }
    }

    private Task<string> VersionsAsync(Guid profileId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg(v."Number" || ':' || v."Origin" || ':' || v."State", ',' ORDER BY v."Number") || '|' || max(v."Number") FILTER (WHERE v."Id" = p."AppliedVersionId")
        FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = $1
        """, profileId);

    /// <summary>The number of the version applied before the current one, or a dash.</summary>
    private Task<string> PreviousAsync(Guid profileId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(max(v."Number")::text, '-')
        FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."PreviousVersionId" WHERE p."Id" = $1
        """, profileId);

    private Task<bool> WaitsAsync(SourceSeed seed, string host) => Sql.ScalarAsync<bool>(database.Connection(null), """
        SELECT coalesce((SELECT "NextLearnAfter" > now() + interval '6 days' FROM content."SiteProfiles" WHERE "Classification" = $1 AND "Host" = $2), false)
        """, seed.Classification, host);

    private Task<string> ReportAsync(Guid runId) => Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Report"::text FROM content."Runs" WHERE "Id" = $1""", runId);

    /// <summary>The host's <c>outcome|version</c> in the run's report, a dash for each it does not have.</summary>
    private Task<string> EntryAsync(Guid runId, string host) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(e ->> 'outcome', '-') || '|' || coalesce(e ->> 'version', '-')
        FROM content."Runs" r, jsonb_array_elements(r."Report" -> 'siteProfiles') AS e WHERE r."Id" = $1 AND e ->> 'host' = $2
        """, runId, host);
}
