using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Closed sources through the API (Decisions "Sources that need a sign-in"): who can read the pages, the confirmations, never
/// <c>public</c>, no lowered level, a mark that stays, the MCP switch, and the ways around each: another route, another role, another
/// collection, a copy, a save made on a page from before the mark, two saves at once, a move, and the time until the documents are purged.
/// </summary>
[Collection(AdminDatabaseGroup7.Name)]
public sealed class ClosedSourceTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Today => StockholmTime.DayOf(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Seed(Guid Department, string Code, Guid Other, string OtherCode, Guid Collection, Guid Public, Guid Source)
    {
        public string Path => $"/api/collections/{Collection}";
        public string SourcePath => $"/api/sources/{Source}";
    }

    /// <summary>
    /// A department with an internal and a public collection, the internal one shared with everyone and with an open website source, and
    /// another department.
    /// </summary>
    private async Task<Seed> SeedAsync(string level = Classification.Internal, string sourceLevel = Classification.Internal, string type = SourceTypes.Crawl)
    {
        var n = Guid.NewGuid().ToString("N")[..10];
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        Department NewDepartment(string prefix) => new() { Id = Guid.CreateVersion7(), Name = $"{prefix} {n}", CostCenterCode = $"{prefix[0]}{n}", SyncedAt = DateTimeOffset.UtcNow };
        var (department, other) = (NewDepartment("Personal"), NewDepartment("Teknik"));
        foreach (var template in new[] { "website", "url-list" })
        {
            if (!await db.Pipelines.AnyAsync(p => p.DepartmentId == null && p.TemplateId == template && p.PublishedVersionId != null, Ct))
            {
                var created = new Pipeline { Name = template + "-" + n, TemplateId = template, UpdatedAt = DateTimeOffset.UtcNow };
                var version = new PipelineVersion { PipelineId = created.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
                db.AddRange(created, version);
                await db.SaveChangesAsync(Ct);
                created.PublishedVersionId = version.Id;
                await db.SaveChangesAsync(Ct);
            }
        }

        Collection NewCollection(string name, string at) => new()
        {
            Slug = $"{name}-{n}", Name = $"{name} {n}", DepartmentId = department.Id, Classification = at, EmbeddingProfileId = profile,
            SharedWith = CollectionSharingLevels.Municipality, PublishedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var (collection, open) = (NewCollection("personal", level), NewCollection("webb", Classification.Public));
        var source = new Source
        {
            CollectionId = collection.Id, Type = type, Name = "Staff pages", Classification = sourceLevel, UpdatedAt = DateTimeOffset.UtcNow,
            Settings = type == SourceTypes.Upload ? "{}" : """{"startUrls":["https://staff.example/"]}""",
            PipelineId = await db.Pipelines.Where(p => p.DepartmentId == null && p.TemplateId == "website" && p.PublishedVersionId != null).Select(p => p.Id).FirstAsync(Ct),
        };
        db.AddRange(department, other, collection, open, source);
        await db.SaveChangesAsync(Ct);
        return new Seed(department.Id, department.CostCenterCode, other.Id, other.CostCenterCode, collection.Id, open.Id, source.Id);
    }

    private Task<HttpClient> AdminAsync(Seed seed) => AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);

    private Task<HttpClient> PlatformAsync() => AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);

    private static JsonObject Answers(string readers = "everyone") => new()
    {
        ["readers"] = readers, ["everyoneGetsAnswers"] = true, ["ownerAgreed"] = true, ["ownerAgreedBy"] = " Web team ", ["ownerAgreedOn"] = Today,
    };

    private static JsonObject NewSource(string address = "https://intra.example/start", JsonObject? closed = null, string level = Classification.Internal) => new()
    {
        ["type"] = "crawl", ["name"] = "Intra", ["classification"] = level, ["settings"] = new JsonObject { ["startUrls"] = new JsonArray(address) },
        ["closed"] = closed,
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string path) => await client.GetFromJsonAsync<JsonElement>(path, Ct);

    private static async Task<string> VersionAsync(HttpClient client, string path) => (await GetAsync(client, path)).GetProperty("version").GetString()!;

    private static async Task<HttpResponseMessage> CloseAsync(HttpClient client, Seed seed, JsonObject? answers = null, string? version = null) =>
        await client.PostAsJsonAsync($"{seed.SourcePath}/close", new { closed = answers ?? Answers(), version = version ?? await VersionAsync(client, seed.SourcePath) }, Ct);

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        using (response)
        {
            response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }

    /// <summary>The refusal's code: the problem's own, or <paramref name="field"/>'s.</summary>
    private static async Task RefusedAsync(HttpResponseMessage response, AdminErrorCode code, string? field = null)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            ((int)response.StatusCode).ShouldBe(field is null ? code.Status : 400, text);
            var body = JsonDocument.Parse(text).RootElement;
            (field is null ? body.GetProperty("code") : body.GetProperty("errorCodes").GetProperty(field)[0].GetProperty("code")).GetString().ShouldBe(code.Code);
        }
    }

    private static async Task<HttpResponseMessage> PutCollectionAsync(HttpClient client, Seed seed, string level, string? version = null)
    {
        var now = await GetAsync(client, seed.Path);
        return await client.PutAsJsonAsync(seed.Path, new
        {
            name = now.GetProperty("name").GetString(), classification = level, version = version ?? now.GetProperty("version").GetString(),
        }, Ct);
    }

    /// <summary>The save with the token of its impact, which another level needs, when it has one.</summary>
    private static async Task<HttpResponseMessage> PutSourceAsync(HttpClient client, Seed seed, string level, object? settings = null, object? extra = null)
    {
        settings ??= new { startUrls = new[] { "https://staff.example/" } };
        using var impact = await client.PostAsJsonAsync($"{seed.SourcePath}/impact", new { settings, classification = level }, Ct);
        var body = JsonSerializer.SerializeToNode(new
        {
            name = "Renamed", classification = level, settings, version = await VersionAsync(client, seed.SourcePath),
            impactToken = impact.IsSuccessStatusCode ? (await impact.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("impactToken").GetString() : null,
        })!.AsObject();
        foreach (var (key, value) in extra is null ? [] : JsonSerializer.SerializeToNode(extra)!.AsObject().ToList())
        {
            body[key] = value?.DeepClone();
        }

        return await client.PutAsJsonAsync(seed.SourcePath, body, Ct);
    }

    private async Task<Source?> RowAsync(Guid id)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, Ct);
    }

    private async Task<List<AuditLogEntry>> AuditAsync(Guid id, string action)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.AuditLog.AsNoTracking().Where(a => a.EntityId == id.ToString() && a.Action == action).OrderBy(a => a.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task A_source_is_added_closed_with_its_answers_once_and_its_knowledge_base_is_closed_from_then_on()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        (await GetAsync(admin, seed.Path)).GetProperty("closed").ValueKind.ShouldBe(JsonValueKind.Null);

        var created = await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: Answers()), Ct), HttpStatusCode.Created);

        var closed = created.GetProperty("closed");
        (closed.GetProperty("readers").GetString(), closed.GetProperty("ownerAgreedBy").GetString(), closed.GetProperty("ownerAgreedOn").GetString())
            .ShouldBe(("everyone", "Web team", Today));
        closed.GetProperty("closedAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        closed.GetProperty("closedBy").GetString().ShouldNotBeNullOrEmpty();
        var id = created.GetProperty("id").GetGuid();
        var row = await RowAsync(id);
        (row!.Closed, row.Readers, row.OwnerAgreedBy).ShouldBe((true, SourceReaders.Everyone, "Web team"));

        // Who, when and what, in the audit log of the source and of its knowledge base.
        var audit = (await AuditAsync(id, "create")).ShouldHaveSingleItem();
        (audit.Actor, audit.DepartmentId).ShouldBe((row.ClosedBy!, (Guid?)seed.Department));
        audit.Details!.ShouldContain("\"ownerAgreedBy\": \"Web team\"");
        (await AuditAsync(seed.Collection, ClosedSources.CloseAction)).ShouldHaveSingleItem().Details!.ShouldContain(id.ToString());

        var collection = (await GetAsync(admin, seed.Path)).GetProperty("closed");
        collection.GetProperty("hosts").EnumerateArray().Select(h => h.GetString()).ShouldBe(["intra.example"]);
        (collection.GetProperty("removing").GetBoolean(), collection.GetProperty("mcpAllowedAt").ValueKind).ShouldBe((false, JsonValueKind.Null));
        // The open source beside it stays open, and nobody is asked about it.
        var sources = (await GetAsync(admin, $"{seed.Path}/sources")).EnumerateArray().ToDictionary(s => s.GetProperty("id").GetGuid(), s => s.GetProperty("closed").GetBoolean());
        (sources[id], sources[seed.Source]).ShouldBe((true, false));
        (await GetAsync(admin, seed.SourcePath)).GetProperty("closed").ValueKind.ShouldBe(JsonValueKind.Null);

        // Another department it is shared with sees that it is closed and from where, not who answered.
        using var other = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OtherCode);
        var shared = await GetAsync(other, seed.Path);
        shared.GetProperty("shared").GetBoolean().ShouldBeTrue();
        shared.GetProperty("closed").GetProperty("hosts")[0].GetString().ShouldBe("intra.example");
        shared.GetRawText().ShouldNotContain("Web team");
    }

    public static TheoryData<string, string?, string, string> Refusals() => new()
    {
        { "readers", "\"some\"", "closed.readers", "closed_readers_some" },
        { "readers", "\"mixed\"", "closed.readers", "closed_readers_mixed" },
        { "readers", "\"nobody\"", "closed.readers", "invalid_value" },
        { "readers", null, "closed.readers", "invalid_value" },
        { "everyoneGetsAnswers", "false", "closed.everyoneGetsAnswers", "closed_not_confirmed" },
        { "everyoneGetsAnswers", null, "closed.everyoneGetsAnswers", "closed_not_confirmed" },
        { "ownerAgreed", "false", "closed.ownerAgreed", "closed_not_confirmed" },
        { "ownerAgreedBy", "\"  \"", "closed.ownerAgreedBy", "invalid_value" },
        { "ownerAgreedBy", null, "closed.ownerAgreedBy", "invalid_value" },
        { "ownerAgreedOn", "\"2999-01-01\"", "closed.ownerAgreedOn", "invalid_value" },
        { "ownerAgreedOn", null, "closed.ownerAgreedOn", "invalid_value" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task An_answer_that_is_not_accepted_saves_nothing_whether_the_source_is_new_or_not(string member, string? value, string field, string code)
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        JsonObject With()
        {
            var answers = Answers();
            answers.Remove(member);
            if (value is not null)
            {
                answers[member] = JsonNode.Parse(value);
            }

            return answers;
        }

        var expected = AdminErrorCodes.All.Single(c => c.Code == code);
        await RefusedAsync(await CloseAsync(admin, seed, With()), expected, field);
        await RefusedAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: With()), Ct), expected, field);

        (await RowAsync(seed.Source))!.Closed.ShouldBeFalse();
        (await GetAsync(admin, $"{seed.Path}/sources")).GetArrayLength().ShouldBe(1);
        (await GetAsync(admin, seed.Path)).GetProperty("closed").ValueKind.ShouldBe(JsonValueKind.Null);
        (await AuditAsync(seed.Source, ClosedSources.CloseAction)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_closed_source_is_never_public_nor_in_a_public_knowledge_base()
    {
        var seed = await SeedAsync(sourceLevel: Classification.Public);
        using var admin = await AdminAsync(seed);

        // The open source at public, in an internal knowledge base; then a new one, and a copy of one into a public knowledge base.
        await RefusedAsync(await CloseAsync(admin, seed), AdminErrorCodes.ClosedNeverPublic, "classification");
        await RefusedAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: Answers(), level: "public"), Ct), AdminErrorCodes.ClosedNeverPublic, "classification");
        await RefusedAsync(await admin.PostAsJsonAsync($"/api/collections/{seed.Public}/sources", NewSource(closed: Answers(), level: "public"), Ct),
            AdminErrorCodes.ClosedNeverPublic, "classification");
        await RefusedAsync(await admin.PostAsJsonAsync($"/api/collections/{seed.Public}/sources", NewSource(closed: Answers()), Ct),
            AdminErrorCodes.SourceAboveCollection, "classification");

        // Raised first, it can be marked, and then neither goes down again.
        await OkAsync(await PutSourceAsync(admin, seed, "internal"));
        await OkAsync(await CloseAsync(admin, seed));
        await RefusedAsync(await PutSourceAsync(admin, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
        await RefusedAsync(await PutCollectionAsync(admin, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
        using var platform = await PlatformAsync();
        await RefusedAsync(await PutCollectionAsync(platform, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
    }

    /// <summary>What a source fetched at public leaves: each alone keeps it from being marked, whatever its level is raised to.</summary>
    public static TheoryData<string> Traces() =>
        ["document", "deleted document", "old copy", "running run", "claim", "queued job", "running job", "documents job"];

    [Theory]
    [MemberData(nameof(Traces))]
    public async Task A_source_with_something_at_public_or_on_its_way_there_is_not_marked_also_when_its_level_is_raised_first(string trace)
    {
        var seed = await SeedAsync(sourceLevel: Classification.Public);
        using var admin = await AdminAsync(seed);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await (trace switch
            {
                "document" or "deleted document" => AddDocumentAsync(seed.Source, Classification.Public, deleted: trace != "document"),
                "old copy" => OldCopyAsync(seed, Classification.Public),
                "documents job" => DocumentsJobAsync(seed),
                "claim" => db.Database.ExecuteSqlAsync($"""
                    INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State")
                    VALUES ('public', sha256({seed.Source.ToByteArray()}), 'https://staff.example/', 'staff.example', 'idle');
                    INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "State", "ClaimedAt")
                    VALUES ('public', sha256({seed.Source.ToByteArray()}), {seed.Source}, {Guid.NewGuid()}, 0, false, false, false, 'idle', now())
                    """, Ct),
                "queued job" or "running job" => db.Database.ExecuteSqlAsync($$"""
                    INSERT INTO content."Jobs" ("Id", "Class", "State", "Classification", "Payload", "MaxAttempts")
                    VALUES ({{Guid.NewGuid()}}, 'sync', {{trace.Split(' ')[0]}}, 'public', jsonb_build_object('sourceId', {{seed.Source.ToString()}}), 5)
                    """, Ct),
                _ => db.Database.ExecuteSqlAsync($"""
                    INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "StartedAt")
                    VALUES ({Guid.NewGuid()}, {seed.Source}, 'public', 'sync', 'manual', {trace.Split(' ')[0] switch { "finished" => "succeeded", var state => state }}, now())
                    """, Ct),
            });
        }

        await RefusedAsync(await CloseAsync(admin, seed), AdminErrorCodes.ClosedFetchedLower); // before the level, which it says to raise
        await OkAsync(await PutSourceAsync(admin, seed, "internal"));
        await RefusedAsync(await CloseAsync(admin, seed), trace == "running run" ? AdminErrorCodes.ClosedFetchingAgain : AdminErrorCodes.ClosedFetchedLower);
        (await RowAsync(seed.Source))!.Closed.ShouldBeFalse();

        // Once nothing is left at public, it is marked.
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Database.ExecuteSqlAsync($$"""
                DELETE FROM content."Jobs" WHERE "Payload" ->> 'sourceId' = {{seed.Source.ToString()}}
                    OR "Payload" ->> 'documentId' IN (SELECT "Id"::text FROM content."Documents" WHERE "SourceId" = {{seed.Source}});
                DELETE FROM content."Documents" WHERE "SourceId" = {{seed.Source}};
                DELETE FROM content."CrawlClaims" WHERE "SourceId" = {{seed.Source}};
                UPDATE content."Runs" SET "State" = 'cancelled' WHERE "SourceId" = {{seed.Source}}
                """, Ct);
        }

        await OkAsync(await CloseAsync(admin, seed));
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("cancelled")]
    public async Task An_ended_run_at_public_keeps_no_source_from_being_marked(string state)
    {
        // Its jobs carry a level the source no longer has: they are refused (Kalla.Worker.Tests, SourceLevelRulesTests).
        var seed = await SeedAsync(sourceLevel: Classification.Public);
        using var admin = await AdminAsync(seed);
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "StartedAt")
            VALUES ({Guid.NewGuid()}, {seed.Source}, 'public', 'sync', 'manual', {state}, now())
            """, Ct);
        await OkAsync(await PutSourceAsync(admin, seed, "internal"));
        await AddDocumentAsync(seed.Source, Classification.Public);
        await RefusedAsync(await CloseAsync(admin, seed), AdminErrorCodes.ClosedFetchingAgain); // the scheduler's next pass starts its sync

        await db.Database.ExecuteSqlAsync($"""UPDATE content."Documents" SET "Classification" = 'internal' WHERE "SourceId" = {seed.Source}""", Ct);
        await OkAsync(await CloseAsync(admin, seed));
    }

    /// <summary>A document at the source's new level whose old copy at <paramref name="level"/> still answers.</summary>
    private async Task OldCopyAsync(Seed seed, string level)
    {
        await AddDocumentAsync(seed.Source, Classification.Internal);
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.Database.ExecuteSqlAsync($"""
            WITH s AS (INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash",
                                                       "StageKeys", "State", "PiiFlagged", "ChunkCount")
                SELECT {Guid.CreateVersion7()}, d."Id", {level}, s."CollectionId", {Guid.NewGuid()}, c."EmbeddingProfileId", d."IdentityHash", d."IdentityHash", jsonb_build_object(), 'live', false, 0
                  FROM content."Documents" d JOIN config."Sources" s ON s."Id" = d."SourceId" JOIN config."Collections" c ON c."Id" = s."CollectionId" WHERE d."SourceId" = {seed.Source}
                RETURNING "Id", "DocumentId")
            UPDATE content."Documents" d SET "LiveChunkSetId" = s."Id" FROM s WHERE d."Id" = s."DocumentId"
            """, Ct);
    }

    private async Task DocumentsJobAsync(Seed seed)
    {
        await AddDocumentAsync(seed.Source, Classification.Internal);
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO content."Jobs" ("Id", "Class", "State", "Classification", "Payload", "MaxAttempts")
            SELECT {Guid.NewGuid()}, 'parse', 'running', 'public', jsonb_build_object('documentId', "Id"), 5 FROM content."Documents" WHERE "SourceId" = {seed.Source}
            """, Ct);
    }

    [Fact]
    public async Task Another_host_in_a_closed_source_takes_manage_and_shuts_mcp_again_however_the_settings_name_it()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Editor, seed.Code);
        using var platform = await PlatformAsync();
        await OkAsync(await CloseAsync(admin, seed));
        async Task AllowAsync() => await OkAsync(await platform.PutAsJsonAsync($"{seed.Path}/mcp", new { allowed = true, version = await VersionAsync(admin, seed.Path) }, Ct));
        async Task<bool> AllowedAsync() => (await GetAsync(admin, seed.Path)).GetProperty("closed").GetProperty("mcpAllowedAt").ValueKind != JsonValueKind.Null;
        async Task<HttpResponseMessage> SaveAsync(HttpClient who, object settings)
        {
            using var asked = await who.PostAsJsonAsync($"{seed.SourcePath}/impact", new { settings }, Ct);
            var token = asked.IsSuccessStatusCode ? (await asked.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("impactToken").GetString() : null;
            return await PutSourceAsync(who, seed, "internal", settings, new { impactToken = token });
        }

        await AllowAsync();
        string[] start = ["https://staff.example/"];
        object[] wider =
        [
            new { startUrls = new[] { "https://staff.example/", "https://hr.example/" } },
            new { startUrls = new[] { "https://hr.example/" } },
            new { startUrls = start, extraHosts = new[] { "hr.example" } },
            new { startUrls = start, include = new[] { "staff.example/**", "https://HR.example/pages/**" } }, // a host an include names is crawled too
        ];
        foreach (var settings in wider)
        {
            await RefusedAsync(await editor.PostAsJsonAsync($"{seed.SourcePath}/impact", new { settings }, Ct), AdminErrorCodes.ClosedHostManageOnly);
            await RefusedAsync(await SaveAsync(editor, settings), AdminErrorCodes.ClosedHostManageOnly);
        }

        // Within its host the source stays an editor's, and MCP stays as it is.
        await OkAsync(await SaveAsync(editor, new { startUrls = new[] { "https://STAFF.example/other", "https://staff.example:443/" }, include = new[] { "staff.example/**", "**/x/*" } }));
        (await AllowedAsync()).ShouldBeTrue();

        foreach (var settings in wider)
        {
            await AllowAsync();
            var version = await VersionAsync(admin, seed.Path);
            var impact = await OkAsync(await admin.PostAsJsonAsync($"{seed.SourcePath}/impact", new { settings }, Ct));
            impact.GetProperty("effects").EnumerateArray().Select(e => e.GetString()).ShouldContain(SourceRules.ClosedHosts);
            await OkAsync(await SaveAsync(admin, settings));
            (await AllowedAsync()).ShouldBeFalse();
            await RefusedAsync(await platform.PutAsJsonAsync($"{seed.Path}/mcp", new { allowed = true, version }, Ct), AdminErrorCodes.ConcurrentChange);
            // Taking a host out again is an editor's, and changes nothing else.
            await AllowAsync();
            await OkAsync(await SaveAsync(admin, new { startUrls = new[] { "https://staff.example/", "https://hr.example/" } }));
            await AllowAsync();
            await OkAsync(await SaveAsync(editor, new { startUrls = start }));
            (await AllowedAsync()).ShouldBeTrue();
        }

        (await AuditAsync(seed.Collection, ClosedSources.HostsAction))[^1].Details!.ShouldContain("hr.example");
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    [InlineData("""{"readers":"everyone","everyoneGetsAnswers":true,"ownerAgreed":true,"ownerAgreedBy":"x","ownerAgreedOn":"2026-12-01"}""")]
    public async Task A_mark_sent_with_the_settings_is_refused_and_not_ignored(string value)
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        await RefusedAsync(await PutSourceAsync(admin, seed, "internal", extra: new { closed = JsonNode.Parse(value) }), AdminErrorCodes.ClosedNotInUpdate, "closed");
        (await RowAsync(seed.Source))!.Name.ShouldBe("Staff pages"); // nothing of the save is kept
        await OkAsync(await PutSourceAsync(admin, seed, "internal", extra: new { closed = (object?)null }));
    }

    [Fact]
    public async Task Neither_level_is_lowered_from_sensitive_either_but_both_can_be_raised()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        await OkAsync(await CloseAsync(admin, seed));

        await OkAsync(await PutCollectionAsync(admin, seed, "sensitive"));
        await RefusedAsync(await PutCollectionAsync(admin, seed, "internal"), AdminErrorCodes.ClosedLevelLowered, "classification");
        await OkAsync(await PutSourceAsync(admin, seed, "sensitive"));
        await RefusedAsync(await PutSourceAsync(admin, seed, "internal"), AdminErrorCodes.ClosedLevelLowered, "classification");
        await OkAsync(await PutCollectionAsync(admin, seed, "sensitive")); // a save that keeps the level
    }

    [Fact]
    public async Task The_mark_stays_through_every_other_change_of_the_source()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        await OkAsync(await CloseAsync(admin, seed));
        var answers = (await GetAsync(admin, seed.SourcePath)).GetProperty("closed").GetRawText();

        // Saved with other settings, with the mark sent as null or false, and as a setting of the source.
        await OkAsync(await PutSourceAsync(admin, seed, "internal", extra: new { closed = (object?)null, isClosed = false, readers = (string?)null }));
        await RefusedAsync(await PutSourceAsync(admin, seed, "internal", settings: new { startUrls = new[] { "https://staff.example/" }, access = new { closed = false } }),
            AdminErrorCodes.SourceSettingsInvalid, "settings.access");
        foreach (var action in new[] { "pause", "resume" })
        {
            await OkAsync(await admin.PostAsJsonAsync($"{seed.SourcePath}/{action}", new { version = await VersionAsync(admin, seed.SourcePath) }, Ct));
        }

        (await GetAsync(admin, seed.SourcePath)).GetProperty("closed").GetRawText().ShouldBe(answers);
        // Asked once: a second time is refused, and the first answers stay.
        var again = Answers();
        again["ownerAgreedBy"] = "Somebody else";
        await RefusedAsync(await CloseAsync(admin, seed, again), AdminErrorCodes.SourceAlreadyClosed);
        (await GetAsync(admin, seed.SourcePath)).GetProperty("closed").GetRawText().ShouldBe(answers);
    }

    [Fact]
    public async Task The_mark_takes_manage_in_the_owning_department()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Editor, seed.Code);
        using var other = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OtherCode);
        var version = await VersionAsync(admin, seed.SourcePath);

        (await CloseAsync(editor, seed, version: version)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await RefusedAsync(await editor.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: Answers()), Ct), AdminErrorCodes.ClosedManageOnly);
        (await CloseAsync(other, seed, version: version)).StatusCode.ShouldBe(HttpStatusCode.NotFound); // shared with it, not its own
        (await RowAsync(seed.Source))!.Closed.ShouldBeFalse();
        (await GetAsync(admin, $"{seed.Path}/sources")).GetArrayLength().ShouldBe(1);

        // An open source is an editor's to add, as before, and a closed one's settings are an editor's to change, its level included, upwards.
        await OkAsync(await editor.PostAsJsonAsync($"{seed.Path}/sources", NewSource(), Ct), HttpStatusCode.Created);
        await OkAsync(await CloseAsync(admin, seed));
        await RefusedAsync(await PutSourceAsync(editor, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
    }

    [Fact]
    public async Task Uploaded_files_are_not_a_closed_website()
    {
        var seed = await SeedAsync(type: SourceTypes.Upload);
        using var admin = await AdminAsync(seed);
        await RefusedAsync(await CloseAsync(admin, seed), AdminErrorCodes.SourceNotWebsite);
    }

    [Fact]
    public async Task A_save_made_on_a_page_from_before_the_mark_is_refused_whatever_it_saves()
    {
        var seed = await SeedAsync(level: Classification.Sensitive);
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        var (collection, source) = (await VersionAsync(admin, seed.Path), await VersionAsync(admin, seed.SourcePath));

        await OkAsync(await CloseAsync(admin, seed));

        // The knowledge base's version moved with the mark: also a change the mark would allow is made on what the page shows now.
        await RefusedAsync(await PutCollectionAsync(admin, seed, "sensitive", collection), AdminErrorCodes.ConcurrentChange);
        await RefusedAsync(await platform.PutAsJsonAsync($"{seed.Path}/mcp", new { allowed = true, version = collection }, Ct), AdminErrorCodes.ConcurrentChange);
        await RefusedAsync(await admin.PutAsJsonAsync(seed.SourcePath,
            new { name = "Old page", classification = "internal", settings = new { startUrls = new[] { "https://staff.example/" } }, version = source }, Ct), AdminErrorCodes.ConcurrentChange);
    }

    [Fact]
    public async Task A_mark_and_a_lowered_level_saved_at_the_same_time_never_leave_a_public_closed_source()
    {
        for (var i = 0; i < 5; i++)
        {
            var seed = await SeedAsync(sourceLevel: Classification.Internal);
            using var admin = await AdminAsync(seed);
            using var second = await AdminAsync(seed);
            var (collection, source) = (await VersionAsync(admin, seed.Path), await VersionAsync(admin, seed.SourcePath));
            var saves = await Task.WhenAll(
                CloseAsync(admin, seed, version: source),
                second.PutAsJsonAsync(seed.SourcePath,
                    new { name = "Lower", classification = "public", settings = new { startUrls = new[] { "https://staff.example/" } }, version = source }, Ct),
                second.PutAsJsonAsync(seed.Path, new { name = "Lower", classification = "public", version = collection }, Ct));

            await using var db = TestPostgres.Context(database.Connection(null));
            var row = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct);
            var level = await db.Collections.AsNoTracking().Where(c => c.Id == seed.Collection).Select(c => c.Classification).SingleAsync(Ct);
            var outcome = string.Join(", ", saves.Select(s => (int)s.StatusCode));
            saves.ShouldAllBe(s => (int)s.StatusCode < 500, outcome);
            saves.ShouldContain(s => s.IsSuccessStatusCode, outcome);
            (row.Closed && (row.Classification == Classification.Public || level == Classification.Public)).ShouldBeFalse(outcome);
        }
    }

    [Fact]
    public async Task The_knowledge_base_stays_closed_after_the_delete_until_the_documents_are_purged()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        await OkAsync(await CloseAsync(admin, seed));
        var second = (await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: Answers()), Ct), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await AddDocumentAsync(second);
        async Task DeleteAsync(Guid id) =>
            (await admin.DeleteAsync($"/api/sources/{id}?version={await VersionAsync(admin, $"/api/sources/{id}")}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        async Task<JsonElement> ClosedAsync()
        {
            await StepAsync();
            await RefusedAsync(await PutCollectionAsync(admin, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
            return (await GetAsync(admin, seed.Path)).GetProperty("closed");
        }

        // One of the two deleted: the other one keeps it closed.
        await AddDocumentAsync(seed.Source);
        await DeleteAsync(seed.Source);
        var closed = await ClosedAsync();
        closed.GetProperty("removing").GetBoolean().ShouldBeFalse();
        closed.GetProperty("hosts").EnumerateArray().Select(h => h.GetString()).ShouldBe(["intra.example", "staff.example"]); // the deleted one's too, until it is purged

        // Both deleted: closed until the last document is purged, and still not a platform admin's to open by lowering the level.
        await DeleteAsync(second);
        (await ClosedAsync()).GetProperty("removing").GetBoolean().ShouldBeTrue();
        // An open source added meanwhile does not change that.
        await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource("https://www.example/"), Ct), HttpStatusCode.Created);
        (await ClosedAsync()).GetProperty("removing").GetBoolean().ShouldBeTrue();

        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Documents.Where(d => d.SourceId == second || d.SourceId == seed.Source).ExecuteDeleteAsync(Ct); // the worker's purge, 14 days later
        }

        await StepAsync();
        (await GetAsync(admin, seed.Path)).GetProperty("closed").ValueKind.ShouldBe(JsonValueKind.Null);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Sources.Where(s => s.CollectionId == seed.Collection).ExecuteUpdateAsync(u => u.SetProperty(s => s.Classification, Classification.Public), Ct);
        }

        await OkAsync(await PutCollectionAsync(admin, seed, "public"));
    }

    private async Task StepAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        await db.Database.ExecuteSqlRawAsync("SELECT config.rag_retention_config_step(1000)", Ct);
    }

    private async Task AddDocumentAsync(Guid source, string level = Classification.Internal, bool deleted = false)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var hash = Guid.NewGuid().ToByteArray();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash",
                "ContentHashVersion", "ConsecutiveFailures", "FirstSeenAt", "LastSeenAt", "DeletedAt", "PurgeAfter")
            VALUES ({Guid.CreateVersion7()}, {source}, {level}, 'url', {"https://intra.example/" + source}, {hash}, 1, 0, now(), now(),
                CASE WHEN {deleted} THEN now() END, CASE WHEN {deleted} THEN now() + interval '14 days' END)
            """, Ct);
    }

    [Fact]
    public async Task Mcp_is_let_in_by_a_platform_admin_only_and_shut_again_by_the_next_closed_source()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        async Task<HttpResponseMessage> AllowAsync(HttpClient who, bool allowed) =>
            await who.PutAsJsonAsync($"{seed.Path}/mcp", new { allowed, version = await VersionAsync(admin, seed.Path) }, Ct);
        async Task<bool> AllowedAsync() => (await GetAsync(admin, seed.Path)).GetProperty("closed").GetProperty("mcpAllowedAt").ValueKind != JsonValueKind.Null;

        await RefusedAsync(await AllowAsync(platform, true), AdminErrorCodes.CollectionNotClosed); // an open one has nothing to allow
        await OkAsync(await CloseAsync(admin, seed));
        (await AllowedAsync()).ShouldBeFalse();
        foreach (var role in RagRoles.All.Where(r => r != RagRoles.PlatformAdmin))
        {
            using var user = await AdminDatabaseFixture.UserAsync(host.Factory, role, seed.Code);
            (await AllowAsync(user, true)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
        }

        // Saving the audiences stays the department's, and opens nothing by itself.
        await OkAsync(await admin.PutAsJsonAsync($"{seed.Path}/audiences",
            new { audiences = new[] { new { kind = "group", group = "staff" } }, version = await VersionAsync(admin, seed.Path) }, Ct));
        (await AllowedAsync()).ShouldBeFalse();

        await OkAsync(await AllowAsync(platform, true));
        (await AllowedAsync()).ShouldBeTrue();
        (await GetAsync(admin, seed.Path)).GetProperty("closed").GetProperty("mcpAllowedBy").GetString().ShouldNotBeNullOrEmpty();
        (await AuditAsync(seed.Collection, ClosedSources.McpAction)).ShouldHaveSingleItem().ActorRoles!.ShouldContain(RagRoles.PlatformAdmin);

        // A further closed source: the platform admin had not seen it, so MCP is off until they allow it again.
        await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource(closed: Answers()), Ct), HttpStatusCode.Created);
        (await AllowedAsync()).ShouldBeFalse();
        (await AuditAsync(seed.Collection, ClosedSources.CloseAction))[^1].Details!.ShouldContain("mcpAllowedAt");
        // An open source does not touch it.
        await OkAsync(await AllowAsync(platform, true));
        await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/sources", NewSource("https://www.example/"), Ct), HttpStatusCode.Created);
        (await AllowedAsync()).ShouldBeTrue();
        await OkAsync(await AllowAsync(platform, false));
        (await AllowedAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task A_move_to_another_department_takes_the_mark_and_the_mcp_switch_with_it()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        await OkAsync(await CloseAsync(admin, seed));
        var request = new { departmentId = seed.Other, version = await VersionAsync(platform, seed.Path) };
        var token = (await OkAsync(await platform.PostAsJsonAsync($"{seed.Path}/move/impact", request, Ct))).GetProperty("impactToken").GetString();

        var moved = await OkAsync(await platform.PostAsJsonAsync($"{seed.Path}/move", new { request.departmentId, request.version, impactToken = token }, Ct));

        moved.GetProperty("closed").GetProperty("mcpAllowedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OtherCode);
        await RefusedAsync(await PutCollectionAsync(owner, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
        await RefusedAsync(await PutSourceAsync(owner, seed, "public"), AdminErrorCodes.ClosedNeverPublic, "classification");
        (await RowAsync(seed.Source))!.Closed.ShouldBeTrue();
    }

    [Fact]
    public async Task Sharing_works_as_for_any_internal_knowledge_base()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        await OkAsync(await CloseAsync(admin, seed));
        var shared = await OkAsync(await admin.PutAsJsonAsync($"{seed.Path}/sharing",
            new { sharedWith = "selected", departmentIds = new[] { seed.Other }, version = await VersionAsync(admin, seed.Path) }, Ct));
        shared.GetProperty("sharedWith").GetString().ShouldBe("selected");
        shared.GetProperty("closed").ValueKind.ShouldBe(JsonValueKind.Object);
    }

    [Fact]
    public async Task An_assistant_says_which_hosts_it_answers_from_only_while_the_knowledge_base_is_shared_with_its_department()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var other = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OtherCode);
        await OkAsync(await CloseAsync(admin, seed));
        var name = "Personal " + seed.OtherCode;
        var assistant = (await OkAsync(await other.PostAsJsonAsync("/api/assistants", new { name, departmentId = seed.Other, classification = "internal" }, Ct),
            HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var draft = await db.AssistantVersions.SingleAsync(v => v.AssistantId == assistant, Ct);
            draft.CollectionLinks = [new CollectionLink(seed.Collection, [])];
            await db.SaveChangesAsync(Ct);
        }

        async Task<string?[][]> HostsAsync() =>
        [
            [.. (await GetAsync(other, $"/api/assistants/{assistant}")).GetProperty("closedHosts").EnumerateArray().Select(h => h.GetString())],
            [.. (await GetAsync(other, $"/api/assistants?q={Uri.EscapeDataString(name)}")).GetProperty("items")[0].GetProperty("closedHosts").EnumerateArray().Select(h => h.GetString())],
        ];

        (await HostsAsync()).ShouldAllBe(hosts => hosts.SequenceEqual(new[] { "staff.example" }));
        await OkAsync(await admin.PutAsJsonAsync($"{seed.Path}/sharing",
            new { sharedWith = "department", departmentIds = Array.Empty<Guid>(), version = await VersionAsync(admin, seed.Path) }, Ct));
        (await HostsAsync()).ShouldAllBe(hosts => hosts.Length == 0);
    }
}
