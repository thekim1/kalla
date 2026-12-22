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
            again.StatusCode.ShouldBe(HttpStatusCode.Accepted); // the profile isn't written yet: the queued command answers
            (await Json(again)).GetProperty("jobId").GetGuid().ShouldBe(jobId);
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
        (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityType == "siteprofile" && a.EntityId == $"public:{host}" && a.Action == "site-profile.create", Ct)).ShouldBe(2); // both requests audited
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
