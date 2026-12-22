using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Site profiles (admin design §4.5, connectors design §5.6; P1a item 14c): the profile is checked against
/// <c>contracts/site-profiles/v1</c>, changes are <c>edit-site-profile</c> / <c>rollback-site-profile</c> commands carrying
/// <c>decidedBy</c> (#116) with their dedup keys, and the versions are read back.
/// </summary>
[Collection(AdminDatabaseGroup6.Name)]
public sealed class SiteProfileEndpointsTests(AdminDatabaseFixture database, AdminHost shared) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonNode UmeaProfile() =>
        JsonNode.Parse(File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine("contracts", "site-profiles", "v1", "www.umea.se.profile.json"))))!;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task EnsureDepartmentAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        if (!await db.Departments.AnyAsync(Ct))
        {
            db.Departments.Add(new Department { Id = Guid.CreateVersion7(), Name = "Any", CostCenterCode = "SP" + Random.Shared.Next(100_000, 999_999), SyncedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }
    }

    [Fact]
    public async Task A_hosts_first_profile_is_an_edit_command_with_decided_by()
    {
        await EnsureDepartmentAsync();
        var host = $"www.p{Random.Shared.Next(100_000, 999_999)}.se";
        var factory = shared.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);

        var broken = UmeaProfile();
        broken["mainRoot"] = "";
        using (var invalid = await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", profile = broken }, Ct))
        {
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await Json(invalid)).GetProperty("errorCodes").GetProperty("profile.mainRoot")[0].GetProperty("code").GetString().ShouldBe("site_profile_invalid");
        }

        // #476: the identity rule runs on the non-backtracking engine (as the worker compiles it), which lacks lookarounds.
        var lookahead = UmeaProfile();
        lookahead["identityRule"]!["pattern"] = @"^/(?=\d)(?<id>\d+)\.html$";
        using (var invalid = await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", profile = lookahead }, Ct))
        {
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await invalid.Content.ReadAsStringAsync(Ct));
            (await Json(invalid)).GetProperty("errorCodes").GetProperty("profile.identityRule.pattern")[0].GetProperty("code").GetString().ShouldBe("site_profile_invalid");
        }

        using var created = await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", presetId = "sitevision", profile = UmeaProfile() }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Accepted, await created.Content.ReadAsStringAsync(Ct));
        var jobId = (await Json(created)).GetProperty("jobId").GetGuid();
        using (var again = await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", profile = UmeaProfile() }, Ct))
        {
            // The profile isn't written yet, but its command waits: the queue would drop this one.
            await CodeAsync(again, HttpStatusCode.Conflict, "site_profile_change_pending");
        }

        await using var db = TestPostgres.Context(database.Connection(null));
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct);
        (job.Class, job.Classification, job.DedupKey).ShouldBe((JobClasses.Command, "public", $"site-profile:public:{host}"));
        using var payload = JsonDocument.Parse(job.Payload);
        payload.RootElement.GetProperty("kind").GetString().ShouldBe("edit-site-profile");
        payload.RootElement.GetProperty("host").GetString().ShouldBe(host);
        payload.RootElement.GetProperty("decidedBy").GetString().ShouldBe("test-user");
        payload.RootElement.GetProperty("profile").GetProperty("cms").GetString().ShouldBe("sitevision");
        Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.EditSiteProfileCommand)).Validate(payload.RootElement).ShouldBeEmpty();
        (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityType == "siteprofile" && a.EntityId == $"public:{host}" && a.Action == "site-profile.create", Ct)).ShouldBe(1); // the refused one changed nothing
    }

    [Fact]
    public async Task Edit_and_rollback_carry_the_base_version_and_decided_by()
    {
        await EnsureDepartmentAsync();
        var host = $"www.q{Random.Shared.Next(100_000, 999_999)}.se";
        var profileId = Guid.CreateVersion7();
        var profile = UmeaProfile().ToJsonString();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var v1 = new SiteProfileVersion { SiteProfileId = profileId, Number = 1, Profile = profile, State = SiteProfileVersionStates.Superseded, CreatedBy = "system:worker", CreatedAt = DateTimeOffset.UtcNow };
            var v2 = new SiteProfileVersion { SiteProfileId = profileId, Number = 2, Profile = profile, CreatedBy = "o-admin", CreatedAt = DateTimeOffset.UtcNow, AppliedAt = DateTimeOffset.UtcNow, AppliedBy = "o-admin" };
            db.SiteProfiles.Add(new SiteProfile { Id = profileId, Classification = Classification.Public, Host = host, PresetId = "sitevision", UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            db.SiteProfileVersions.AddRange(v1, v2);
            await db.SaveChangesAsync(Ct);
            (await db.SiteProfiles.SingleAsync(p => p.Id == profileId, Ct)).AppliedVersionId = v2.Id;
            await db.SaveChangesAsync(Ct);
        }

        var factory = shared.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);

        var listed = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles?host={host.ToUpperInvariant()}", Ct))!.ShouldHaveSingleItem();
        (listed.GetProperty("appliedVersion").GetInt32(), listed.GetProperty("origin").GetString()).ShouldBe((2, "manual"));
        (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles/{profileId}/versions", Ct))!.Select(v => v.GetProperty("number").GetInt32()).ShouldBe([2, 1]);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/site-profiles/{profileId}/versions/1", Ct)).GetProperty("profile").GetProperty("cms").GetString().ShouldBe("sitevision");
        (await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", profile = UmeaProfile() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // exists

        using (var stale = await admin.PutAsJsonAsync($"/api/site-profiles/{profileId}", new { version = 1, profile = UmeaProfile() }, Ct))
        {
            stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(stale)).GetProperty("version").GetInt32().ShouldBe(2);
        }

        using (var edit = await admin.PutAsJsonAsync($"/api/site-profiles/{profileId}", new { version = 2, profile = UmeaProfile() }, Ct))
        {
            edit.StatusCode.ShouldBe(HttpStatusCode.Accepted, await edit.Content.ReadAsStringAsync(Ct));
        }

        (await admin.PostAsJsonAsync($"/api/site-profiles/{profileId}/rollback", new { toVersion = 2 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // applied

        await using var check = TestPostgres.Context(database.Connection(null));
        var editJob = await check.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == $"site-profile:{profileId}", Ct);
        using (var payload = JsonDocument.Parse(editJob.Payload))
        {
            (payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("baseVersion").GetInt32(),
                payload.RootElement.GetProperty("siteProfileId").GetGuid(), payload.RootElement.GetProperty("decidedBy").GetString())
                .ShouldBe(("edit-site-profile", 2, profileId, "test-user"));
        }

        // The edit's job holds site-profile:{id} until the worker runs it; mark it done to send the rollback.
        await check.Database.ExecuteSqlRawAsync("""UPDATE content."Jobs" SET "State" = 'succeeded' WHERE "Id" = {0}""", [editJob.Id], Ct);
        using (var rollback = await admin.PostAsJsonAsync($"/api/site-profiles/{profileId}/rollback", new { toVersion = 1 }, Ct))
        {
            rollback.StatusCode.ShouldBe(HttpStatusCode.Accepted, await rollback.Content.ReadAsStringAsync(Ct));
            var jobId = (await Json(rollback)).GetProperty("jobId").GetGuid();
            using var payload = JsonDocument.Parse((await check.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct)).Payload);
            (payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("toVersion").GetInt32(), payload.RootElement.GetProperty("decidedBy").GetString())
                .ShouldBe(("rollback-site-profile", 1, "test-user"));
        }
    }

    [Fact]
    public async Task A_host_whose_first_learning_failed_is_listed_without_a_version_and_takes_its_first_manual_profile()
    {
        await EnsureDepartmentAsync();
        var host = $"www.s{Random.Shared.Next(100_000, 999_999)}.se";
        var profileId = Guid.CreateVersion7();
        await using var db = TestPostgres.Context(database.Connection(null));
        db.SiteProfiles.Add(new SiteProfile { Id = profileId, Classification = Classification.Public, Host = host, NextLearnAfter = DateTimeOffset.UtcNow.AddDays(7), UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);

        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);
        var listed = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles?host={host}", Ct))!.ShouldHaveSingleItem();
        listed.GetProperty("id").GetGuid().ShouldBe(profileId);
        foreach (var absent in new[] { "appliedVersion", "origin", "appliedAt", "proposal" })
        {
            (listed.TryGetProperty(absent, out var value) ? value.ValueKind : JsonValueKind.Null).ShouldBe(JsonValueKind.Null, absent);
        }

        (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles/{profileId}/versions", Ct))!.ShouldBeEmpty();

        using var created = await admin.PostAsJsonAsync("/api/site-profiles", new { host, level = "public", presetId = "sitevision", profile = UmeaProfile() }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Accepted, await created.Content.ReadAsStringAsync(Ct));
        // An edit of the listed row sets it as well; the worker applies whichever command runs first and refuses the other.
        using var edited = await admin.PutAsJsonAsync($"/api/site-profiles/{profileId}", new { version = (int?)null, profile = UmeaProfile() }, Ct);
        edited.StatusCode.ShouldBe(HttpStatusCode.Accepted, await edited.Content.ReadAsStringAsync(Ct));
        foreach (var response in new[] { created, edited })
        {
            var jobId = (await Json(response)).GetProperty("jobId").GetGuid();
            using var payload = JsonDocument.Parse((await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct)).Payload);
            (payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("host").GetString()).ShouldBe(("edit-site-profile", host));
            payload.RootElement.TryGetProperty("baseVersion", out _).ShouldBeFalse("the host has no version to build on");
            Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.EditSiteProfileCommand)).Validate(payload.RootElement).ShouldBeEmpty();
        }

        // Nothing to roll back to.
        (await admin.PostAsJsonAsync($"/api/site-profiles/{profileId}/rollback", new { toVersion = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    /// <summary>A profile whose versions are numbered from 1, with the given applied and previously applied ones; the versions' ids.</summary>
    private async Task<(Guid Profile, string Host, Guid[] Versions)> ProfileAsync(int applied, int? previous, params SiteProfileVersion[] versions)
    {
        await EnsureDepartmentAsync();
        var profile = new SiteProfile { Classification = Classification.Public, Host = $"www.v{Guid.NewGuid():N}.se", PresetId = "sitevision", UpdatedAt = DateTimeOffset.UtcNow };
        await using var db = TestPostgres.Context(database.Connection(null));
        db.SiteProfiles.Add(profile);
        await db.SaveChangesAsync(Ct);
        for (var i = 0; i < versions.Length; i++)
        {
            (versions[i].SiteProfileId, versions[i].Number) = (profile.Id, i + 1);
        }

        db.SiteProfileVersions.AddRange(versions);
        profile.AppliedVersionId = versions[applied - 1].Id;
        profile.PreviousVersionId = previous is { } p ? versions[p - 1].Id : null;
        await db.SaveChangesAsync(Ct);
        return (profile.Id, profile.Host, [.. versions.Select(v => v.Id)]);
    }

    private static SiteProfileVersion Version(string origin, string state, string by = "system:worker") => new()
    {
        Profile = UmeaProfile().ToJsonString(), Origin = origin, State = state, CreatedBy = by, CreatedAt = DateTimeOffset.UtcNow,
        AppliedAt = state is SiteProfileVersionStates.Proposed or SiteProfileVersionStates.Rejected ? null : DateTimeOffset.UtcNow,
        AppliedBy = state is SiteProfileVersionStates.Proposed or SiteProfileVersionStates.Rejected ? null : by,
    };

    /// <summary>The queued rollback's payload; its job is then done, as the worker leaves it, with the pointers moved.</summary>
    private async Task<JsonElement> RolledBackAsync(HttpResponseMessage response, Guid profileId)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(Ct));
        var jobId = (await Json(response)).GetProperty("jobId").GetGuid();
        await using var db = TestPostgres.Context(database.Connection(null));
        using var payload = JsonDocument.Parse((await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct)).Payload);
        Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.RollbackSiteProfileCommand)).Validate(payload.RootElement).ShouldBeEmpty();
        var profile = await db.SiteProfiles.SingleAsync(p => p.Id == profileId, Ct);
        var to = payload.RootElement.GetProperty("toVersion").GetInt32();
        (profile.PreviousVersionId, profile.AppliedVersionId) =
            (profile.AppliedVersionId, await db.SiteProfileVersions.Where(v => v.SiteProfileId == profileId && v.Number == to).Select(v => v.Id).SingleAsync(Ct));
        await db.SaveChangesAsync(Ct);
        await db.Jobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(u => u.SetProperty(j => j.State, JobStates.Succeeded), Ct);
        return payload.RootElement.Clone();
    }

    private static async Task CodeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
        (await Json(response)).GetProperty("code").GetString().ShouldBe(code);
    }

    [Fact]
    public async Task A_rollback_without_a_version_goes_back_and_forth_between_the_last_two_applied_versions()
    {
        // Learned, then edited by hand.
        var (id, host, _) = await ProfileAsync(applied: 2, previous: 1,
            Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded), Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied, "o-admin"));
        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);
        async Task<int?> PreviousAsync()
        {
            var previous = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles?host={host}", Ct))!.ShouldHaveSingleItem().GetProperty("previousVersion");
            return previous.ValueKind == JsonValueKind.Null ? null : previous.GetInt32();
        }

        (await PreviousAsync()).ShouldBe(1);
        foreach (var (seen, to) in new[] { (2, 1), (1, 2), (2, 1) })
        {
            using var rollback = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { version = seen }, Ct);
            var payload = await RolledBackAsync(rollback, id);
            (payload.GetProperty("toVersion").GetInt32(), payload.GetProperty("baseVersion").GetInt32(), payload.GetProperty("decidedBy").GetString()).ShouldBe((to, seen, "test-user"));
            (await PreviousAsync()).ShouldBe(seen);
        }

        // Without a version seen, the worker still refuses it once another version is applied; a chosen version carries none.
        using (var bare = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { }, Ct))
        {
            (await RolledBackAsync(bare, id)).GetProperty("baseVersion").GetInt32().ShouldBe(1);
        }

        using var chosen = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { toVersion = 1 }, Ct);
        (await RolledBackAsync(chosen, id)).TryGetProperty("baseVersion", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_restore_that_names_its_version_gets_that_one_after_two_rollbacks_by_another_admin()
    {
        var (id, _, _) = await ProfileAsync(applied: 3, previous: 2, Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded),
            Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded), Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied));
        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);
        // The first admin's page says "Restore version 2, in the place of version 3". Another restores version 1, then the
        // previous one: version 3 is applied again, so the number applied is as seen, but the previous one is now version 1.
        foreach (var body in new object[] { new { toVersion = 1, version = 3 }, new { toVersion = 3, version = 1 } })
        {
            using var other = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", body, Ct);
            await RolledBackAsync(other, id);
        }

        using var confirmed = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { toVersion = 2, version = 3 }, Ct);
        var payload = await RolledBackAsync(confirmed, id);
        (payload.GetProperty("toVersion").GetInt32(), payload.GetProperty("baseVersion").GetInt32()).ShouldBe((2, 3));
    }

    [Fact]
    public async Task A_rollback_without_a_version_is_refused_when_no_previous_version_is_recorded_or_it_is_gone()
    {
        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);
        var (one, _, _) = await ProfileAsync(applied: 1, previous: null, Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Applied));
        // A profile from before the pointer was kept: it has an earlier version, which can still be named.
        var (older, _, _) = await ProfileAsync(applied: 2, previous: null,
            Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded), Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied));
        var (gone, goneHost, versions) = await ProfileAsync(applied: 2, previous: 1,
            Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded), Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied));
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.SiteProfileVersions.Where(v => v.Id == versions[0]).ExecuteDeleteAsync(Ct);
        }

        foreach (var id in new[] { one, older, gone })
        {
            using var refused = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { }, Ct);
            await CodeAsync(refused, HttpStatusCode.Conflict, "site_profile_no_previous_version");
        }

        (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles?host={goneHost}", Ct))!.ShouldHaveSingleItem()
            .GetProperty("previousVersion").ValueKind.ShouldBe(JsonValueKind.Null, "the button is offered only for a version that is there");
        using var named = await admin.PostAsJsonAsync($"/api/site-profiles/{older}/rollback", new { toVersion = 1 }, Ct);
        named.StatusCode.ShouldBe(HttpStatusCode.Accepted, await named.Content.ReadAsStringAsync(Ct));
        using var zero = await admin.PostAsJsonAsync($"/api/site-profiles/{one}/rollback", new { toVersion = 0 }, Ct);
        zero.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Two_admins_at_once_a_change_on_another_version_or_beside_a_waiting_one_is_refused()
    {
        var (id, _, _) = await ProfileAsync(applied: 2, previous: 1, Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded),
            Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied), Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Proposed));
        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);

        // The page showed version 1 as the one in use: what it called the previous version is not what would be restored.
        using (var stale = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { version = 1 }, Ct))
        {
            await CodeAsync(stale, HttpStatusCode.Conflict, "concurrent_change");
        }

        using var first = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { version = 2 }, Ct);
        first.StatusCode.ShouldBe(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync(Ct));
        // The queue holds one command per profile: a second would be dropped, and its admin told it was saved.
        using (var again = await admin.PostAsJsonAsync($"/api/site-profiles/{id}/rollback", new { version = 2 }, Ct))
        using (var edit = await admin.PutAsJsonAsync($"/api/site-profiles/{id}", new { version = 2, profile = UmeaProfile() }, Ct))
        using (var approve = await admin.PostAsync($"/api/site-profiles/{id}/versions/3/approve", null, Ct))
        {
            foreach (var refused in new[] { again, edit, approve })
            {
                await CodeAsync(refused, HttpStatusCode.Conflict, "site_profile_change_pending");
            }
        }

        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.Jobs.AsNoTracking().CountAsync(j => j.DedupKey == $"site-profile:{id}", Ct)).ShouldBe(1);
        (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityType == "siteprofile" && a.EntityId == id.ToString(), Ct)).ShouldBe(1, "a refused change is not audited as made");
    }

    [Fact]
    public async Task The_versions_say_who_made_them_what_the_check_found_and_which_run_they_came_from()
    {
        var (readable, purged, removed) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var learned = Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Superseded);
        learned.LearnedFromRunId = purged;
        var proposed = Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Proposed);
        (proposed.LearnedFromRunId, proposed.Sample) = (readable, ProposalSample());
        var rejected = Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Rejected);
        (rejected.LearnedFromRunId, rejected.Sample) = (removed, ProposalSample());
        var (id, host, _) = await ProfileAsync(applied: 2, previous: 1, learned, Version(SiteProfileOrigins.Manual, SiteProfileVersionStates.Applied, "o-anna"), proposed, rejected);
        var startedAt = new DateTimeOffset(2026, 12, 10, 1, 30, 0, TimeSpan.Zero);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                Timestamp = DateTimeOffset.UtcNow, Actor = "o-anna", ActorName = "Anna Andersson", Action = "site-profile.create", EntityType = "siteprofile",
                EntityId = $"public:{host}", Service = "rag-admin",
            });
            await db.SaveChangesAsync(Ct);
        }

        await RunAsync(readable, startedAt, host, deletedSource: false);
        await RunAsync(removed, startedAt, host, deletedSource: true);
        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);

        var text = await admin.GetStringAsync($"/api/site-profiles/{id}/versions", Ct);
        text.ShouldNotContain("https://h/", Case.Insensitive, "the sampled pages' addresses are not in the list");
        using var document = JsonDocument.Parse(text);
        var versions = document.RootElement.EnumerateArray().ToList();
        versions.Select(v => $"{v.GetProperty("number")}:{v.GetProperty("origin")}:{v.GetProperty("state")}")
            .ShouldBe(["4:learned:rejected", "3:learned:proposed", "2:manual:applied", "1:learned:superseded"]);

        var proposal = versions[1];
        proposal.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["check", "manual"]);
        var check = proposal.GetProperty("check");
        (check.GetProperty("passed").GetBoolean(), check.GetProperty("againstVersion").GetInt32(), check.GetProperty("largestLoss").GetDouble(), check.GetProperty("emptyPages").GetInt32(),
            check.GetProperty("boilerplateBefore").GetDouble(), check.GetProperty("boilerplateAfter").GetDouble()).ShouldBe((false, 1, 1.0, 1, 0.2, 0.25));
        (proposal.GetProperty("learnedFromRunId").GetGuid(), proposal.GetProperty("learnedFromRunStartedAt").GetDateTimeOffset()).ShouldBe((readable, startedAt));
        foreach (var (version, run) in new[] { (versions[0], removed), (versions[3], purged) })
        {
            version.GetProperty("learnedFromRunId").GetGuid().ShouldBe(run);
            version.GetProperty("learnedFromRunStartedAt").ValueKind.ShouldBe(JsonValueKind.Null, "a run nobody can open has no link");
        }

        var manual = versions[2];
        (manual.GetProperty("createdBy").GetString(), manual.GetProperty("createdByName").GetString(), manual.GetProperty("appliedByName").GetString())
            .ShouldBe(("o-anna", "Anna Andersson", "Anna Andersson"));
        (manual.GetProperty("check").ValueKind, manual.GetProperty("learnedFromRunId").ValueKind, manual.GetProperty("reasons").GetArrayLength())
            .ShouldBe((JsonValueKind.Null, JsonValueKind.Null, 0));

        using var department = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.DepartmentAdmin);
        (await department.GetAsync($"/api/site-profiles/{id}/versions", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_run_carries_its_site_profile_section_and_only_a_platform_admin_gets_the_profiles_ids()
    {
        var (id, host, _) = await ProfileAsync(applied: 1, previous: null, Version(SiteProfileOrigins.Learned, SiteProfileVersionStates.Applied));
        var runId = Guid.CreateVersion7();
        var code = await RunAsync(runId, DateTimeOffset.UtcNow, host, deletedSource: false);

        using var admin = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.PlatformAdmin);
        using var viewer = await AdminDatabaseFixture.UserAsync(shared.Factory, RagRoles.Viewer, code);
        foreach (var client in new[] { admin, viewer })
        {
            var section = (await client.GetFromJsonAsync<JsonElement>($"/api/runs/{runId}", Ct)).GetProperty("report").GetProperty("siteProfiles");
            section.EnumerateArray().Select(e => e.GetProperty("host").GetString()).ShouldBe([host, "gone.example.se"]);
            (section[0].GetProperty("outcome").GetString(), section[0].GetProperty("version").GetInt32()).ShouldBe(("proposed", 2));
        }

        // A link only for who can open it, and only to a profile that is there.
        (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{runId}", Ct)).GetProperty("siteProfileIds").EnumerateObject().Select(p => (p.Name, p.Value.GetGuid())).ShouldBe([(host, id)]);
        (await viewer.GetFromJsonAsync<JsonElement>($"/api/runs/{runId}", Ct)).GetProperty("siteProfileIds").EnumerateObject().ShouldBeEmpty();
    }

    /// <summary>A finished run, at the level public, of a new source whose report compared <paramref name="host"/>; its department's code.</summary>
    private async Task<string> RunAsync(Guid runId, DateTimeOffset startedAt, string host, bool deletedSource)
    {
        var code = "V" + Guid.NewGuid().ToString("N")[..8];
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Profiles " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var embedding = new EmbeddingProfile
        {
            Name = "sp-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu, CanaryText = EmbeddingCanaryText.Default,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "sp-" + code, TemplateId = "website", DepartmentId = department.Id, UpdatedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "sp-" + code.ToLowerInvariant(), Name = "Profiles " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = embedding.Id, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var source = new Source
        {
            CollectionId = collection.Id, PipelineId = pipeline.Id, Type = SourceTypes.Crawl, Name = "Site " + code, Classification = Classification.Public,
            Settings = $$"""{"startUrls":["https://{{host}}/"]}""", UpdatedAt = DateTimeOffset.UtcNow, DeletedAt = deletedSource ? DateTimeOffset.UtcNow : null,
        };
        db.AddRange(department, embedding, pipeline, collection, source);
        db.Runs.Add(new Run
        {
            Id = runId, SourceId = source.Id, Classification = Classification.Public, Kind = "sync", Trigger = "manual", State = RunStates.Succeeded, StartedAt = startedAt,
            FinishedAt = startedAt.AddHours(1),
            Report = $$"""
                {"siteProfiles":[{"host":"{{host}}","pages":17,"baselinePages":20,"drop":["emptyRoot"],"relearn":"enqueued","outcome":"proposed","version":2},
                                 {"host":"gone.example.se","pages":3,"baselinePages":0,"drop":[],"relearn":"none"}]}
                """,
        });
        await db.SaveChangesAsync(Ct);
        return code;
    }

    /// <summary>A re-learned version whose check failed, as A-46's worker stores it (connectors design §5.6).</summary>
    private static string ProposalSample() => """
        {"listed":40,"count":2,"sections":["kommun"],"fellToBody":0,"cms":"sitevision","reasons":["check","manual"],
         "pages":[{"url":"https://h/a","section":"kommun","root":"profile","words":80,"boilerplateShare":0.2},
                  {"url":"https://h/b","section":"kommun","root":"profile","words":0,"boilerplateShare":0.3}],
         "check":{"passed":false,"againstVersion":1,"largestLoss":1.0,"emptyPages":1,"boilerplateBefore":0.2,"boilerplateAfter":0.25,
                  "pages":[{"url":"https://h/a","wordsBefore":100,"wordsAfter":80,"lost":0.2,"rootBefore":"profile"},
                           {"url":"https://h/b","wordsBefore":50,"wordsAfter":0,"lost":1.0,"rootBefore":"profile"}]}}
        """;

    [Fact]
    public async Task A_proposal_is_listed_with_its_check_and_approved_or_rejected_by_a_platform_admin_only()
    {
        await EnsureDepartmentAsync();
        var host = $"www.r{Random.Shared.Next(100_000, 999_999)}.se";
        var profileId = Guid.CreateVersion7();
        var applied = UmeaProfile();
        var proposed = UmeaProfile();
        proposed["mainRoot"] = "main";
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var v1 = new SiteProfileVersion { SiteProfileId = profileId, Number = 1, Profile = applied.ToJsonString(), Origin = SiteProfileOrigins.Learned, CreatedBy = "system:worker", CreatedAt = DateTimeOffset.UtcNow, AppliedAt = DateTimeOffset.UtcNow, AppliedBy = "system:worker" };
            var v2 = new SiteProfileVersion { SiteProfileId = profileId, Number = 2, Profile = proposed.ToJsonString(), Origin = SiteProfileOrigins.Learned, State = SiteProfileVersionStates.Proposed, Sample = ProposalSample(), CreatedBy = "system:worker", CreatedAt = DateTimeOffset.UtcNow };
            var v3 = new SiteProfileVersion { SiteProfileId = profileId, Number = 3, Profile = proposed.ToJsonString(), Origin = SiteProfileOrigins.Learned, State = SiteProfileVersionStates.Rejected, Sample = ProposalSample(), CreatedBy = "system:worker", CreatedAt = DateTimeOffset.UtcNow };
            db.SiteProfiles.Add(new SiteProfile { Id = profileId, Classification = Classification.Public, Host = host, PresetId = "sitevision", UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            db.SiteProfileVersions.AddRange(v1, v2, v3);
            await db.SaveChangesAsync(Ct);
            (await db.SiteProfiles.SingleAsync(p => p.Id == profileId, Ct)).AppliedVersionId = v1.Id;
            await db.SaveChangesAsync(Ct);
        }

        var factory = shared.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);
        var listed = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/site-profiles?host={host}", Ct))!.ShouldHaveSingleItem();
        listed.GetProperty("origin").GetString().ShouldBe("learned");
        var proposal = listed.GetProperty("proposal");
        proposal.GetProperty("number").GetInt32().ShouldBe(2); // the rejected version 3 is no proposal
        proposal.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["check", "manual"]);
        var check = proposal.GetProperty("check");
        (check.GetProperty("passed").GetBoolean(), check.GetProperty("emptyPages").GetInt32(), check.GetProperty("pages").GetArrayLength()).ShouldBe((false, 1, 2));
        var change = proposal.GetProperty("changes").EnumerateArray().ShouldHaveSingleItem();
        (change.GetProperty("field").GetString(), change.GetProperty("after").GetString()).ShouldBe(("mainRoot", "\"main\""));
        change.GetProperty("before").GetString().ShouldBe(applied["mainRoot"]!.ToJsonString());
        (await admin.GetFromJsonAsync<JsonElement>($"/api/site-profiles/{profileId}/versions/2", Ct)).GetProperty("sample").GetProperty("check").GetProperty("largestLoss").GetDouble().ShouldBe(1.0);

        // Platform admins only: an Admin of a department is refused, as for every site-profile write.
        using (var department = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin))
        {
            (await department.PostAsync($"/api/site-profiles/{profileId}/versions/2/approve", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await department.PostAsync($"/api/site-profiles/{profileId}/versions/2/reject", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        // Only a proposed version: the applied one, a rejected one and one that doesn't exist are refused.
        foreach (var (version, status) in new[] { (1, HttpStatusCode.Conflict), (3, HttpStatusCode.Conflict), (9, HttpStatusCode.NotFound) })
        {
            using var refused = await admin.PostAsync($"/api/site-profiles/{profileId}/versions/{version}/approve", null, Ct);
            refused.StatusCode.ShouldBe(status, $"version {version}");
            if (status == HttpStatusCode.Conflict)
            {
                (await Json(refused)).GetProperty("code").GetString().ShouldBe("site_profile_not_proposed");
            }
        }

        await using var jobs = TestPostgres.Context(database.Connection(null));
        foreach (var (verb, kind) in new[] { ("approve", "approve-site-profile"), ("reject", "reject-site-profile") })
        {
            using var decided = await admin.PostAsync($"/api/site-profiles/{profileId}/versions/2/{verb}", null, Ct);
            decided.StatusCode.ShouldBe(HttpStatusCode.Accepted, await decided.Content.ReadAsStringAsync(Ct));
            var jobId = (await Json(decided)).GetProperty("jobId").GetGuid();
            var job = await jobs.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct);
            (job.Class, job.Classification, job.DedupKey).ShouldBe((JobClasses.Command, "public", $"site-profile:{profileId}"));
            using var payload = JsonDocument.Parse(job.Payload);
            (payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("siteProfileId").GetGuid(), payload.RootElement.GetProperty("version").GetInt32(),
                payload.RootElement.GetProperty("decidedBy").GetString()).ShouldBe((kind, profileId, 2, "test-user"));
            var type = kind == "approve-site-profile" ? typeof(Kalla.Pipelines.Jobs.ApproveSiteProfileCommand) : typeof(Kalla.Pipelines.Jobs.RejectSiteProfileCommand);
            Kalla.Pipelines.Schemas.ContractSchemas.Validator(type).Validate(payload.RootElement).ShouldBeEmpty();
            (await jobs.AuditLog.AsNoTracking().CountAsync(a => a.EntityType == "siteprofile" && a.EntityId == profileId.ToString() && a.Action == $"site-profile.{verb}", Ct)).ShouldBe(1);
            // The job holds site-profile:{id} until the worker runs it; mark it done before the next decision.
            await jobs.Database.ExecuteSqlRawAsync("""UPDATE content."Jobs" SET "State" = 'succeeded' WHERE "Id" = {0}""", [jobId], Ct);
        }
    }
}
