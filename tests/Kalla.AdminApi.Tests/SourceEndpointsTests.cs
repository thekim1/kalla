using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Sources and runs (admin design §4.5, §4.6 V1, V25; §4.7 sync and cancel-run; P1a item 14b): settings checked against
/// the J3 schemas, the impact token for scope changes, sync now with dedup and the running run, runs and items by keyset,
/// and cancel-run.
/// </summary>
[Collection(AdminDatabaseGroup5.Name)]
public sealed class SourceEndpointsTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    /// <summary>A department, the platform url-list pipeline (as the migrator seeds it) and an internal collection.</summary>
    private async Task<(Guid Collection, string Code)> CollectionAsync()
    {
        var code = "S" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Src " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        db.Departments.Add(department);
        if (!await db.Pipelines.AnyAsync(p => p.DepartmentId == null && p.TemplateId == "url-list" && p.PublishedVersionId != null, Ct))
        {
            var pipeline = new Pipeline { Name = "url-list", TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
            var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
            db.Pipelines.Add(pipeline);
            db.PipelineVersions.Add(version);
            await db.SaveChangesAsync(Ct);
            pipeline.PublishedVersionId = version.Id;
        }

        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "src-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.EmbeddingProfiles.Add(created);
            profile = created.Id;
        }

        var collection = new Collection
        {
            Slug = "src-" + code.ToLowerInvariant(), Name = "Källor " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Collections.Add(collection);
        await db.SaveChangesAsync(Ct);
        return (collection.Id, code);
    }

    private static object UrlList(params string[] urls) => new { urls };

    /// <summary>The platform's files processing, which an upload source takes.</summary>
    private async Task FilesPipelineAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        if (!await db.Pipelines.AnyAsync(p => p.DepartmentId == null && p.TemplateId == "files" && p.PublishedVersionId != null, Ct))
        {
            var pipeline = new Pipeline { Name = "files", TemplateId = "files", UpdatedAt = DateTimeOffset.UtcNow };
            var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
            db.Pipelines.Add(pipeline);
            db.PipelineVersions.Add(version);
            await db.SaveChangesAsync(Ct);
            pipeline.PublishedVersionId = version.Id;
            await db.SaveChangesAsync(Ct);
        }
    }

    [Fact]
    public async Task The_first_website_source_turns_on_age_decay_for_pdfs_unless_recency_is_set()
    {
        // weakness review §3, admin design §5.4 step 3: half-life 730 days, weight 0.15, PDFs; audited on the collection.
        var (collection, code) = await CollectionAsync();
        var (keptOff, _) = await CollectionAsync();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            if (!await db.Pipelines.AnyAsync(p => p.DepartmentId == null && p.TemplateId == "website" && p.PublishedVersionId != null, Ct))
            {
                var pipeline = new Pipeline { Name = "website", TemplateId = "website", UpdatedAt = DateTimeOffset.UtcNow };
                var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
                db.Pipelines.Add(pipeline);
                db.PipelineVersions.Add(version);
                await db.SaveChangesAsync(Ct);
                pipeline.PublishedVersionId = version.Id;
                await db.SaveChangesAsync(Ct);
            }

            await db.Collections.Where(c => c.Id == keptOff).ExecuteUpdateAsync(c => c.SetProperty(x => x.RetrievalSettings, """{"recency": null}"""), Ct);
            await db.Departments.Where(d => d.Id == db.Collections.Where(c => c.Id == keptOff).Select(c => c.DepartmentId).Single())
                .ExecuteUpdateAsync(d => d.SetProperty(x => x.CostCenterCode, code + "B"), Ct);
        }

        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin, code);
        object Crawl(string host) => new { type = "crawl", name = host, classification = "internal", settings = new { startUrls = new[] { $"https://{host}/" } } };
        async Task<string> SettingsAsync(Guid id)
        {
            await using var db = TestPostgres.Context(database.Connection(null));
            return await db.Collections.AsNoTracking().Where(c => c.Id == id).Select(c => c.RetrievalSettings).SingleAsync(Ct);
        }

        using (var first = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources", Crawl("www.a.se"), Ct))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(Ct));
        }

        using (var settings = JsonDocument.Parse(await SettingsAsync(collection)))
        {
            var recency = settings.RootElement.GetProperty("recency");
            (recency.GetProperty("halfLifeDays").GetInt32(), recency.GetProperty("weight").GetDouble(), recency.GetProperty("kinds")[0].GetString())
                .ShouldBe((730, 0.15, "pdf"));
        }

        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var audit = await db.AuditLog.AsNoTracking().Where(a => a.EntityId == collection.ToString() && a.Action == "retrieval-settings").ToListAsync(Ct);
            audit.ShouldHaveSingleItem().Details!.ShouldContain("first-website-source");
        }

        // An editor's change survives a second website source; an explicit null stays off.
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Collections.Where(c => c.Id == collection).ExecuteUpdateAsync(c => c.SetProperty(x => x.RetrievalSettings, """{"recency": {"halfLifeDays": 365, "weight": 0.3, "kinds": ["pdf"]}}"""), Ct);
        }

        using (var second = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources", Crawl("www.b.se"), Ct))
        {
            second.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await SettingsAsync(collection)).ShouldContain("365");
        using (var off = await admin.PostAsJsonAsync($"/api/collections/{keptOff}/sources", Crawl("www.c.se"), Ct))
        {
            off.StatusCode.ShouldBe(HttpStatusCode.Created, await off.Content.ReadAsStringAsync(Ct));
        }

        (await SettingsAsync(keptOff)).ShouldNotContain("730");
    }

    /// <summary>#488: the selector check refuses what isn't CSS, not modern CSS the browser and the normaliser understand.</summary>
    [Fact]
    public async Task Deleting_a_source_queues_the_workers_delete_source_with_it()
    {
        // Decisions "Deleting knowledge bases, sources and assistants"; admin design §4.5: the worker takes its content out
        // of the index (A-36), so the delete and the command commit together.
        var (collection, code) = await CollectionAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Borttagen", classification = "internal", settings = UrlList("https://a.se/x") }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var source = await Json(created);
        var id = source.GetProperty("id").GetGuid();

        using var deleted = await admin.DeleteAsync($"/api/sources/{id}?version={source.GetProperty("version").GetString()}", Ct);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using var db = TestPostgres.Context(database.Connection(null));
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == $"delete-source:{id}", Ct);
        (job.Class, job.Classification).ShouldBe((JobClasses.Command, Classification.Internal));
        using var payload = JsonDocument.Parse(job.Payload);
        Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.DeleteSourceCommand)).Validate(payload.RootElement)
            .ShouldBeEmpty(job.Payload);
        payload.RootElement.GetProperty("sourceId").GetGuid().ShouldBe(id);
        (await db.Sources.AsNoTracking().SingleAsync(s => s.Id == id, Ct)).DeletedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Valid_css_selectors_are_accepted()
    {
        var (collection, code) = await CollectionAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);

        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources", new
        {
            type = "url-list", name = "Selectors", classification = "internal",
            settings = new
            {
                urls = new[] { "https://a.se/s" }, fetchMode = "browser", readySelector = "main:has(h1), #app [data-loaded=\"true\"]",
                noiseSelectors = new[] { ":is(.cookie, .banner)", "li:nth-child(2n+1)", "div:not(.a, .b) > p" },
            },
        }, Ct);

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_source_is_validated_against_the_contract_and_a_scope_change_needs_the_impact_token()
    {
        var (collection, code) = await CollectionAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);
        var path = $"/api/collections/{collection}/sources";

        async Task<string> Refused(object body, string field)
        {
            using var response = await admin.PostAsJsonAsync(path, body, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
            var codes = JsonDocument.Parse(text).RootElement.GetProperty("errorCodes");
            codes.TryGetProperty(field, out _).ShouldBeTrue(text);
            return codes.GetProperty(field)[0].GetProperty("code").GetString()!;
        }

        (await Refused(new { type = "url-list", name = "A", classification = "internal", settings = new { urls = Array.Empty<string>() } }, "settings.urls"))
            .ShouldBe("source_settings_invalid");
        (await Refused(new { type = "url-list", name = "A", classification = "internal", settings = new { urls = new[] { "https://a.se/x" }, colour = "red" } }, "settings.colour"))
            .ShouldBe("source_settings_invalid");
        (await Refused(new { type = "url-list", name = "A", classification = "internal", settings = UrlList("https://a.se/x", "https://a.se/x") }, "settings.urls"))
            .ShouldBe("source_settings_invalid");
        // #476: re: patterns run on the non-backtracking engine, which lacks lookarounds, backreferences and atomic groups.
        foreach (var unsupported in new[] { "re:^/(?=a)a", @"re:^/(a)\1", "re:^/(?>a+)b" })
        {
            (await Refused(new { type = "crawl", name = "A", classification = "internal", settings = new { startUrls = new[] { "https://a.se/" }, include = new[] { unsupported } } },
                "settings.include.0")).ShouldBe("source_settings_invalid");
        }

        // #488: a selector that isn't CSS is refused on save, not on every render (readySelector) or silently skipped (noiseSelectors).
        foreach (var bad in new[] { "<h1>", "div[", "#", "text=Foo" })
        {
            (await Refused(new { type = "url-list", name = "A", classification = "internal", settings = new { urls = new[] { "https://a.se/x" }, fetchMode = "browser", readySelector = bad } },
                "settings.readySelector")).ShouldBe("source_settings_invalid");
        }

        (await Refused(new { type = "crawl", name = "A", classification = "internal", settings = new { startUrls = new[] { "https://a.se/" }, noiseSelectors = new[] { ".cookie", "div[" } } },
            "settings.noiseSelectors.1")).ShouldBe("source_settings_invalid");
        (await Refused(new { type = "crawl", name = "A", classification = "internal", settings = new { startUrls = new[] { "https://a.se/" }, readySelector = "<main>" } },
            "settings.readySelector")).ShouldBe("source_settings_invalid");

        (await Refused(new { type = "url-list", name = "A", classification = "sensitive", settings = UrlList("https://a.se/x") }, "classification"))
            .ShouldBe("source_above_collection");
        (await Refused(new { type = "url-list", name = "A", classification = "internal", settings = UrlList("https://a.se/x"), containsThirdPartyText = false }, "containsThirdPartyText"))
            .ShouldBe("admin_only");

        using var created = await admin.PostAsJsonAsync(path, new { type = "url-list", name = "Taxor", classification = "internal", settings = UrlList("https://a.se/x") }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var source = await Json(created);
        var id = source.GetProperty("id").GetGuid();
        source.GetProperty("containsThirdPartyText").GetBoolean().ShouldBeTrue();
        var version = source.GetProperty("version").GetString();

        // A behaviour change saves directly; a scope change (the URL list) needs the impact token of exactly that change.
        using (var behaviour = await admin.PutAsJsonAsync($"/api/sources/{id}",
                   new { name = "Taxor", classification = "internal", settings = new { urls = new[] { "https://a.se/x" }, timeoutSeconds = 60 }, version }, Ct))
        {
            behaviour.StatusCode.ShouldBe(HttpStatusCode.OK, await behaviour.Content.ReadAsStringAsync(Ct));
            version = (await Json(behaviour)).GetProperty("version").GetString();
        }

        var scope = new { urls = new[] { "https://a.se/x", "https://a.se/y" }, timeoutSeconds = 60 };
        using (var unconfirmed = await admin.PutAsJsonAsync($"/api/sources/{id}", new { name = "Taxor", classification = "internal", settings = scope, version }, Ct))
        {
            unconfirmed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(unconfirmed)).GetProperty("code").GetString().ShouldBe("impact_not_confirmed");
        }

        using var impact = await admin.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings = scope }, Ct);
        var report = await Json(impact);
        report.GetProperty("effects").EnumerateArray().Select(e => e.GetString()).ShouldContain("scope");
        report.GetProperty("liveDocuments").GetInt32().ShouldBe(0);
        var token = report.GetProperty("impactToken").GetString();
        token.ShouldNotBeNullOrEmpty();

        using (var confirmed = await admin.PutAsJsonAsync($"/api/sources/{id}", new { name = "Taxor", classification = "internal", settings = scope, version, impactToken = token }, Ct))
        {
            confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync(Ct));
            (await Json(confirmed)).GetProperty("settings").GetProperty("urls").GetArrayLength().ShouldBe(2);
        }

        (await admin.GetFromJsonAsync<JsonElement[]>($"/api/collections/{collection}/sources", Ct))!.ShouldHaveSingleItem().GetProperty("name").GetString().ShouldBe("Taxor");

        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.AuditLog.AsNoTracking().Where(a => a.EntityType == "source" && a.EntityId == id.ToString()).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync(Ct))
            .ShouldBe(["create", "update", "update"]);
    }

    [Fact]
    public async Task Another_level_is_confirmed_by_its_impact_and_the_source_says_how_many_documents_are_left_at_the_old_one()
    {
        var (collection, code) = await CollectionAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code);
        var settings = UrlList("https://a.se/x");
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources", new { type = "url-list", name = "Taxor", classification = "public", settings }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var source = await Json(created);
        var id = source.GetProperty("id").GetGuid();
        source.GetProperty("documentsAtOldLevel").GetInt32().ShouldBe(0);
        await using var db = TestPostgres.Context(database.Connection(null));
        foreach (var n in Enumerable.Range(0, 3))
        {
            // Two live documents and a deleted one, all stored as public.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt", "DeletedAt", "PurgeAfter")
                VALUES ({Guid.CreateVersion7()}, {id}, 'public', 'url', {"https://a.se/" + n}, {Guid.NewGuid().ToByteArray()}, 1, now(), now(),
                        CASE WHEN {n} = 2 THEN now() END, CASE WHEN {n} = 2 THEN now() + interval '14 days' END)
                """, Ct);
        }

        async Task<HttpResponseMessage> SaveAsync(string level, string? token) => await admin.PutAsJsonAsync($"/api/sources/{id}",
            new { name = "Taxor", classification = level, settings, version = source.GetProperty("version").GetString(), impactToken = token }, Ct);
        using (var unconfirmed = await SaveAsync("internal", null))
        {
            (unconfirmed.StatusCode, (await Json(unconfirmed)).GetProperty("code").GetString()).ShouldBe((HttpStatusCode.Conflict, "impact_not_confirmed"));
        }

        using var same = await admin.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings, classification = "public" }, Ct);
        (await Json(same)).GetProperty("impactToken").ValueKind.ShouldBe(JsonValueKind.Null, "the level it has is no change");
        using var above = await admin.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings, classification = "sensitive" }, Ct);
        (await Json(above)).GetProperty("errorCodes").GetProperty("classification")[0].GetProperty("code").GetString().ShouldBe("source_above_collection", "refused before it says what it does");
        using var asked = await admin.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings, classification = "internal" }, Ct);
        var impact = await Json(asked);
        impact.GetProperty("effects").EnumerateArray().Select(e => e.GetString()).ShouldBe(["level"]);
        impact.GetProperty("liveDocuments").GetInt32().ShouldBe(2);
        var token = impact.GetProperty("impactToken").GetString();
        using var saved = await SaveAsync("internal", token);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        (await Json(saved)).GetProperty("documentsAtOldLevel").GetInt32().ShouldBe(2);

        await db.Database.ExecuteSqlAsync($"""UPDATE content."Documents" SET "Classification" = 'internal' WHERE "SourceId" = {id} AND "CanonicalIdentity" = 'https://a.se/0'""", Ct);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}", Ct)).GetProperty("documentsAtOldLevel").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task A_fetch_mode_change_reports_refetch_on_the_impact_and_saves_without_a_token()
    {
        var (collection, code) = await CollectionAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Appen", classification = "internal", settings = UrlList("https://a.se/app") }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var source = await Json(created);
        var id = source.GetProperty("id").GetGuid();
        var version = source.GetProperty("version").GetString();

        async Task<string?[]> EffectsAsync(object settings)
        {
            using var impact = await admin.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings }, Ct);
            impact.StatusCode.ShouldBe(HttpStatusCode.OK, await impact.Content.ReadAsStringAsync(Ct));
            var report = await Json(impact);
            report.GetProperty("impactToken").ValueKind.ShouldBe(JsonValueKind.Null);
            return [.. report.GetProperty("effects").EnumerateArray().Select(e => e.GetString())];
        }

        var browser = new { urls = new[] { "https://a.se/app" }, fetchMode = "browser", readySelector = "#app h1", scrollToLoad = true };
        (await EffectsAsync(browser)).ShouldBe(["behaviour", "refetch"]);
        (await EffectsAsync(new { urls = new[] { "https://a.se/app" }, timeoutSeconds = 60 })).ShouldBe(["behaviour"], "other behaviour changes fetch nothing again");
        (await EffectsAsync(new { urls = new[] { "https://a.se/app" }, fetchMode = "http" })).ShouldBeEmpty("the default written out is no change");

        using (var saved = await admin.PutAsJsonAsync($"/api/sources/{id}", new { name = "Appen", classification = "internal", settings = browser, version }, Ct))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
            var settings = (await Json(saved)).GetProperty("settings");
            (settings.GetProperty("fetchMode").GetString(), settings.GetProperty("readySelector").GetString(), settings.GetProperty("scrollToLoad").GetBoolean())
                .ShouldBe(("browser", "#app h1", true));
        }

        using var refused = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Fel", classification = "internal", settings = new { urls = new[] { "https://a.se/x" }, fetchMode = "chrome" } }, Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Json(refused)).GetProperty("errorCodes").GetProperty("settings.fetchMode")[0].GetProperty("code").GetString().ShouldBe("source_settings_invalid");
    }

    [Fact]
    public async Task A_source_has_its_own_schedule_or_the_default_and_says_when_it_next_runs()
    {
        // Engine design §9.6: Sources.Schedule overrides the type's default; the source answers the cron in force and the
        // next scheduled run (jitter included), none while paused.
        var (collection, code) = await CollectionAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code);
        var path = $"/api/collections/{collection}/sources";

        using (var refused = await admin.PostAsJsonAsync(path, new { type = "url-list", name = "A", classification = "internal", settings = UrlList("https://a.se/x"), schedule = "0 2 * * * *" }, Ct))
        {
            var text = await refused.Content.ReadAsStringAsync(Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
            JsonDocument.Parse(text).RootElement.GetProperty("errors").TryGetProperty("schedule", out _).ShouldBeTrue(text);
        }

        // Read before the request: the product's own "now" is at or after it, so its next run is too (#1438).
        var asked = DateTimeOffset.UtcNow;
        using var created = await admin.PostAsJsonAsync(path, new { type = "url-list", name = "Nightly", classification = "internal", settings = UrlList("https://a.se/x"), schedule = "30 3 * * *" }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var body = await Json(created);
        var id = body.GetProperty("id").GetGuid();
        (body.GetProperty("schedule").GetString(), body.GetProperty("scheduleInForce").GetString()).ShouldBe(("30 3 * * *", "30 3 * * *"));
        var next = body.GetProperty("nextRunAt").GetDateTimeOffset();
        next.ShouldBeGreaterThan(asked);
        next.ShouldBeLessThan(asked.AddDays(2));
        // 03:30 Stockholm plus a jitter below the setting (default 90 minutes; other tests may change it, so a day's bound).
        TimeZoneInfo.ConvertTime(next, StockholmTime.Zone).TimeOfDay.ShouldBeGreaterThanOrEqualTo(new TimeSpan(3, 30, 0));

        using var back = await admin.PutAsJsonAsync($"/api/sources/{id}",
            new { name = "Nightly", classification = "internal", settings = UrlList("https://a.se/x"), schedule = (string?)null, version = body.GetProperty("version").GetString() }, Ct);
        back.StatusCode.ShouldBe(HttpStatusCode.OK, await back.Content.ReadAsStringAsync(Ct));
        var reverted = await Json(back);
        reverted.GetProperty("schedule").ValueKind.ShouldBe(JsonValueKind.Null);
        reverted.GetProperty("scheduleInForce").ValueKind.ShouldBe(JsonValueKind.String);

        using var paused = await admin.PostAsJsonAsync($"/api/sources/{id}/pause", new { version = reverted.GetProperty("version").GetString() }, Ct);
        paused.StatusCode.ShouldBe(HttpStatusCode.OK, await paused.Content.ReadAsStringAsync(Ct));
        (await Json(paused)).GetProperty("nextRunAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Pausing_an_upload_source_is_refused_and_leaves_it_active()
    {
        var (collection, code) = await CollectionAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Files", classification = "internal", settings = UrlList("https://a.se/") }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var body = await Json(created);
        var id = body.GetProperty("id").GetGuid();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Sources.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Type, SourceTypes.Upload), Ct);
        }

        // Paused, it would take a batch whose sync job the worker then drops (#1007): it has no schedule to pause.
        using var refused = await admin.PostAsJsonAsync($"/api/sources/{id}/pause", new { version = body.GetProperty("version").GetString() }, Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Json(refused)).GetProperty("code").GetString().ShouldBe("source_not_pausable");
        (await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}", Ct)).GetProperty("state").GetString().ShouldBe("active");
    }

    [Fact]
    public async Task Sync_now_enqueues_once_answers_the_running_run_and_runs_are_listed_and_cancelled()
    {
        var (collection, code) = await CollectionAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "OTHER" + code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Sidor", classification = "internal", settings = UrlList("https://a.se/x") }, Ct);
        var id = (await Json(created)).GetProperty("id").GetGuid();

        Guid firstJob;
        using (var sync = await admin.PostAsync($"/api/sources/{id}/sync", null, Ct))
        {
            firstJob = (await Json(sync)).GetProperty("jobId").GetGuid();
        }

        using (var queued = await admin.PostAsync($"/api/sources/{id}/sync", null, Ct)) // dedup sync:{id}: the queued job is answered
        {
            var body = await Json(queued);
            (body.GetProperty("jobId").GetGuid(), body.GetProperty("alreadyRunning").GetBoolean(), body.GetProperty("kind").GetString()).ShouldBe((firstJob, true, "sync"));
        }
        (await stranger.PostAsync($"/api/sources/{id}/sync", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using var db = TestPostgres.Context(database.Connection(null));
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == $"sync:{id}", Ct);
        (job.Class, job.Priority).ShouldBe((JobClasses.Sync, (short)10));
        using (var payload = JsonDocument.Parse(job.Payload))
        {
            (payload.RootElement.GetProperty("sourceId").GetGuid(), payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("trigger").GetString())
                .ShouldBe((id, "sync", "manual"));
        }

        // The worker opened two runs; the newer is running with three items.
        var now = DateTimeOffset.UtcNow;
        var old = new Run { SourceId = id, Classification = "internal", Kind = "sync", Trigger = "manual", State = RunStates.Succeeded, StartedAt = now.AddHours(-1), FinishedAt = now.AddMinutes(-50), Report = """{"traversal":"complete"}""" };
        var running = new Run { SourceId = id, Classification = "internal", Kind = "sync", Trigger = "manual", State = RunStates.Running, StartedAt = now };
        db.Runs.AddRange(old, running);
        await db.SaveChangesAsync(Ct);
        db.RunItems.AddRange(
            new RunItem { RunId = running.Id, CreatedAt = now, Classification = "internal", Identity = "https://a.se/x", Outcome = "added" },
            new RunItem { RunId = running.Id, CreatedAt = now, Classification = "internal", Identity = "https://a.se/y", Outcome = "failed", Reason = "http_404" },
            new RunItem { RunId = running.Id, CreatedAt = now, Classification = "internal", Identity = "https://a.se/z", Outcome = "failed", Reason = "http_404" });
        await db.SaveChangesAsync(Ct);

        using (var again = await admin.PostAsync($"/api/sources/{id}/sync", null, Ct))
        {
            var body = await Json(again);
            (body.GetProperty("alreadyRunning").GetBoolean(), body.GetProperty("runId").GetGuid()).ShouldBe((true, running.Id));
        }

        var first = await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1", Ct);
        first.GetProperty("items")[0].GetProperty("id").GetGuid().ShouldBe(running.Id);
        var next = first.GetProperty("next").GetGuid();
        var second = await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1&after={next}", Ct);
        second.GetProperty("items")[0].GetProperty("id").GetGuid().ShouldBe(old.Id);
        second.GetProperty("next").ValueKind.ShouldBe(JsonValueKind.Null);

        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{old.Id}", Ct);
        detail.GetProperty("report").GetProperty("traversal").GetString().ShouldBe("complete");
        var failed = await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{running.Id}/items?outcome=failed&limit=1", Ct);
        failed.GetProperty("items")[0].GetProperty("reason").GetString().ShouldBe("http_404");
        var rest = await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{running.Id}/items?outcome=failed&after={failed.GetProperty("next").GetInt64()}", Ct);
        rest.GetProperty("items").GetArrayLength().ShouldBe(1);
        (await stranger.GetAsync($"/api/runs/{running.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // #803: while it runs, the counters are derived from the items so far (the finalizer writes them only at the end),
        // and a crawl run shows its frontier: admitted, still waiting, the page limit and the start addresses.
        detail.GetProperty("run").GetProperty("progress").ValueKind.ShouldBe(JsonValueKind.Null);
        var live = (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{running.Id}", Ct)).GetProperty("run");
        (live.GetProperty("added").GetInt32(), live.GetProperty("failed").GetInt32(), live.GetProperty("progress").GetProperty("processed").GetInt32())
            .ShouldBe((1, 2, 3));
        live.GetProperty("progress").GetProperty("admitted").ValueKind.ShouldBe(JsonValueKind.Null, "a run without a crawl row has no frontier");

        db.CrawlRuns.Add(new CrawlRun { RunId = running.Id, Classification = "internal", SourceId = id, Admitted = 5, MaxPages = 100, MaxDepth = 3, Seeds = 2, SeedsFailed = 1 });
        void Row(string url, string state, Guid runId)
        {
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url));
            db.CrawlFrontier.Add(new CrawlFrontierEntry { Classification = "internal", UrlHash = hash, Url = url, Host = "a.se", State = state });
            db.CrawlClaims.Add(new CrawlClaim { Classification = "internal", UrlHash = hash, SourceId = id, RunId = runId, State = state });
        }

        Row("https://a.se/p1", CrawlFrontierStates.Pending, running.Id);
        Row("https://a.se/p2", CrawlFrontierStates.Released, running.Id);
        Row("https://a.se/x", CrawlFrontierStates.Idle, running.Id);
        Row("https://a.se/old", CrawlFrontierStates.Pending, old.Id);
        await db.SaveChangesAsync(Ct);
        var progress = (await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1", Ct)).GetProperty("items")[0].GetProperty("progress");
        (progress.GetProperty("admitted").GetInt32(), progress.GetProperty("waiting").GetInt32(), progress.GetProperty("maxPages").GetInt32(),
            progress.GetProperty("seeds").GetInt32(), progress.GetProperty("seedsFailed").GetInt32(), progress.GetProperty("limitHit").GetBoolean())
            .ShouldBe((5, 2, 100, 2, 1, false), "waiting counts this run's open claims only");
        progress.GetProperty("windowOpensAt").ValueKind.ShouldBe(JsonValueKind.Null, "a manual run keeps to no window");

        // Connectors §6.5: a scheduled crawl in its fetch phase whose window is closed, with pages waiting and none being
        // fetched, is waiting for the window, and says when it opens. A URL list keeps to no window.
        // TimeOnly arithmetic wraps at midnight and keeps no UTC offset, so a daylight-saving night changes nothing.
        var opens = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Domain.StockholmTime.Zone).DateTime).AddHours(2);
        running.Trigger = RunTriggers.Schedule;
        running.Phase = RunPhases.Fetch;
        await db.SaveChangesAsync(Ct);
        await db.CrawlClaims.Where(c => c.RunId == running.Id && c.State == CrawlFrontierStates.Released)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.State, CrawlFrontierStates.Pending), Ct);
        JsonElement Window(JsonElement page) => page.GetProperty("items")[0].GetProperty("progress").GetProperty("windowOpensAt");
        Window(await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1", Ct)).ValueKind
            .ShouldBe(JsonValueKind.Null, "a URL list keeps to no window");

        var source = await db.Sources.SingleAsync(s => s.Id == id, Ct);
        source.Type = SourceTypes.Crawl;
        source.Settings = $$"""{"startUrls":["https://a.se/"],"crawlWindow":"{{opens:HH:mm}}-{{opens.AddHours(1):HH:mm}}"}""";
        await db.SaveChangesAsync(Ct);
        var at = Window(await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1", Ct)).GetDateTimeOffset();
        TimeZoneInfo.ConvertTime(at, Domain.StockholmTime.Zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(opens.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        at.ShouldBeGreaterThan(now);
        at.ShouldBeLessThan(now.AddHours(4));

        await db.CrawlClaims.Where(c => c.RunId == running.Id && c.State == CrawlFrontierStates.Pending)
            .Take(1).ExecuteUpdateAsync(u => u.SetProperty(c => c.State, CrawlFrontierStates.Released), Ct);
        Window(await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}/runs?limit=1", Ct)).ValueKind
            .ShouldBe(JsonValueKind.Null, "a released page is being fetched: the run is not waiting");

        (await admin.PostAsync($"/api/runs/{running.Id}/cancel", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var ended = await admin.PostAsync($"/api/runs/{old.Id}/cancel", null, Ct))
        {
            ended.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(ended)).GetProperty("code").GetString().ShouldBe("run_not_active");
        }

        var cancel = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == $"cancel:{running.Id}", Ct);
        (cancel.Class, cancel.RunId).ShouldBe((JobClasses.Command, running.Id));

        // A paused source is not synced (the worker would start no run): 409 source_paused, no implicit resume.
        var current = (await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{id}", Ct)).GetProperty("version").GetString();
        (await admin.PostAsJsonAsync($"/api/sources/{id}/pause", new { version = current }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var paused = await admin.PostAsync($"/api/sources/{id}/sync", null, Ct);
        paused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Json(paused)).GetProperty("code").GetString().ShouldBe("source_paused");
    }

    [Fact]
    public async Task An_upload_source_gets_another_name_and_level_and_refuses_what_its_page_does_not_offer()
    {
        var (collection, code) = await CollectionAsync();
        await FilesPipelineAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Editor, code);
        using var created = await editor.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "upload", name = "Files", classification = "public", settings = new { maxFileSizeMb = 20 } }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var source = await Json(created);
        var id = source.GetProperty("id").GetGuid();
        await using var db = TestPostgres.Context(database.Connection(null));
        async Task<Guid> AddAsync(string kind, string identity, Guid? parent = null, bool deleted = false)
        {
            var document = Guid.CreateVersion7();
            var depth = parent is null ? 0 : 1;
            int? ordinal = parent is null ? null : 0;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt",
                                                 "ParentDocumentId", "AttachmentOrdinal", "Depth", "DeletedAt", "PurgeAfter")
                VALUES ({document}, {id}, 'public', {kind}, {identity}, {Guid.NewGuid().ToByteArray()}, 1, now(), now(), {parent}, {ordinal}, {depth},
                        CASE WHEN {deleted} THEN now() END, CASE WHEN {deleted} THEN now() + interval '14 days' END)
                """, Ct);
            return document;
        }

        // An e-mail with an attachment, and a deleted file, all stored as public.
        await AddAsync("attachment", "upload:email#att/0", await AddAsync("upload", "upload:email"));
        await AddAsync("upload", "upload:gone", deleted: true);

        var kept = new { maxFileSizeMb = 20 };
        async Task<(HttpStatusCode Status, JsonElement Body)> SaveAsync(HttpClient client, string name, string level, object settings, string? token = null, string? version = null)
        {
            using var response = await client.PutAsJsonAsync($"/api/sources/{id}",
                new { name, classification = level, settings, version = version ?? source.GetProperty("version").GetString(), impactToken = token }, Ct);
            return (response.StatusCode, await Json(response));
        }

        async Task<(HttpStatusCode Status, JsonElement Body)> ImpactAsync(HttpClient client, string level, object settings)
        {
            using var response = await client.PostAsJsonAsync($"/api/sources/{id}/impact", new { settings, classification = level }, Ct);
            return (response.StatusCode, await Json(response));
        }

        static string? Refused(JsonElement body, string field) => body.GetProperty("errorCodes").GetProperty(field)[0].GetProperty("code").GetString();

        // A name and the personal-data choice need no token: no file is processed again for them.
        var renamed = await SaveAsync(editor, "Riktlinjer", "public", kept);
        (renamed.Status, renamed.Body.GetProperty("name").GetString()).ShouldBe((HttpStatusCode.OK, "Riktlinjer"));
        var stale = source.GetProperty("version").GetString();
        source = renamed.Body;
        var choice = await ImpactAsync(editor, "public", new { maxFileSizeMb = 20, piiMode = "report" });
        choice.Body.GetProperty("effects").EnumerateArray().Select(e => e.GetString()).ShouldBe(["cosmetic"]);
        choice.Body.GetProperty("impactToken").ValueKind.ShouldBe(JsonValueKind.Null);

        // What a website has, an upload source has not; a level above its knowledge base's is refused, before it says what it does.
        var website = await SaveAsync(editor, "Riktlinjer", "public", UrlList("https://a.se/"));
        (website.Status, Refused(website.Body, "settings.urls")).ShouldBe((HttpStatusCode.BadRequest, "source_settings_invalid"));
        Refused((await ImpactAsync(editor, "public", UrlList("https://a.se/"))).Body, "settings.urls").ShouldBe("source_settings_invalid");

        Refused((await ImpactAsync(editor, "sensitive", kept)).Body, "classification").ShouldBe("source_above_collection");
        Refused((await SaveAsync(editor, "Riktlinjer", "sensitive", kept)).Body, "classification").ShouldBe("source_above_collection");

        // Another level: an e-mail's attachment is not a file of its own in the impact, but it is a document to bring over.
        var unconfirmed = await SaveAsync(editor, "Riktlinjer", "internal", kept);
        (unconfirmed.Status, unconfirmed.Body.GetProperty("code").GetString()).ShouldBe((HttpStatusCode.Conflict, "impact_not_confirmed"));
        var (_, impact) = await ImpactAsync(editor, "internal", kept);
        (string.Join(',', impact.GetProperty("effects").EnumerateArray().Select(e => e.GetString())), impact.GetProperty("liveDocuments").GetInt32()).ShouldBe(("level", 1));
        var token = impact.GetProperty("impactToken").GetString();
        token.ShouldNotBeNullOrEmpty();

        // Someone else saved meanwhile: refused whatever the token, and the token is for the version it was asked at.
        var late = await SaveAsync(editor, "Files", "internal", kept, token, stale);
        (late.Status, late.Body.GetProperty("code").GetString()).ShouldBe((HttpStatusCode.Conflict, "concurrent_change"));
        source = (await SaveAsync(editor, "Riktlinjer HR", "public", kept)).Body;
        (await SaveAsync(editor, "Riktlinjer HR", "internal", kept, token)).Body.GetProperty("code").GetString().ShouldBe("impact_not_confirmed");

        // Only for whoever may edit it, in its own department.
        using var reader = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, code);
        using var stranger = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, "OTHER" + code);
        foreach (var (client, status) in new[] { (reader, HttpStatusCode.Forbidden), (stranger, HttpStatusCode.NotFound) })
        {
            (await ImpactAsync(client, "internal", kept)).Status.ShouldBe(status);
            (await SaveAsync(client, "Tagen", "public", kept)).Status.ShouldBe(status);
        }

        token = (await ImpactAsync(editor, "internal", kept)).Body.GetProperty("impactToken").GetString();
        var raised = await SaveAsync(editor, "Riktlinjer HR", "internal", kept, token);
        raised.Status.ShouldBe(HttpStatusCode.OK, raised.Body.GetRawText());
        (raised.Body.GetProperty("name").GetString(), raised.Body.GetProperty("classification").GetString(), raised.Body.GetProperty("documentsAtOldLevel").GetInt32(),
            raised.Body.GetProperty("settings").GetRawText(), raised.Body.GetProperty("scheduleInForce").ValueKind).ShouldBe(("Riktlinjer HR", "internal", 2, """{"maxFileSizeMb":20}""", JsonValueKind.Null));
    }

    [Fact]
    public async Task An_upload_run_s_items_carry_the_file_name_and_are_found_by_it()
    {
        var (collection, code) = await CollectionAsync();
        await FilesPipelineAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "upload", name = "Dokument", classification = "internal", settings = new { } }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var id = (await Json(created)).GetProperty("id").GetGuid();
        using var other = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "upload", name = "Annat", classification = "internal", settings = new { } }, Ct);
        var otherId = (await Json(other)).GetProperty("id").GetGuid();

        // An upload's item carries upload:<id>; the page shows the file's name (the issue's Document column).
        await using var db = TestPostgres.Context(database.Connection(null));
        var now = DateTimeOffset.UtcNow;
        var upload = new Upload
        {
            SourceId = id, Classification = "internal", BatchId = Guid.CreateVersion7(), FileName = "HR/Semesterregler.pdf", Bytes = 10,
            Sha256 = new byte[32], State = UploadStates.Indexed, UploadedBy = "test", UploadedAt = now,
        };
        var foreign = new Upload
        {
            SourceId = otherId, Classification = "internal", BatchId = Guid.CreateVersion7(), FileName = "Annan.pdf", Bytes = 10,
            Sha256 = new byte[32], State = UploadStates.Indexed, UploadedBy = "test", UploadedAt = now,
        };
        db.Uploads.AddRange(upload, foreign);
        var run = new Run { SourceId = id, Classification = "internal", Kind = RunKinds.Sync, Trigger = RunTriggers.Upload, State = RunStates.Succeeded, StartedAt = now, FinishedAt = now };
        db.Runs.Add(run);
        await db.SaveChangesAsync(Ct);
        db.RunItems.AddRange(
            new RunItem { RunId = run.Id, CreatedAt = now, Classification = "internal", Identity = $"upload:{upload.Id:D}", Outcome = "added" },
            new RunItem { RunId = run.Id, CreatedAt = now, Classification = "internal", Identity = $"upload:{upload.Id:D}#att/1", Outcome = "added" },
            new RunItem { RunId = run.Id, CreatedAt = now, Classification = "internal", Identity = $"upload:{foreign.Id:D}", Outcome = "failed", Reason = "upload.gone" });
        await db.SaveChangesAsync(Ct);

        var items = (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{run.Id}/items", Ct)).GetProperty("items");
        items.EnumerateArray().Select(i => (i.GetProperty("identity").GetString(), i.GetProperty("name").GetString()))
            .ShouldBe([($"upload:{upload.Id:D}", "HR/Semesterregler.pdf"), ($"upload:{upload.Id:D}#att/1", "HR/Semesterregler.pdf"), ($"upload:{foreign.Id:D}", null)],
                "an attachment carries its e-mail's name; another source's upload is not named");
        var found = (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{run.Id}/items?q=semester", Ct)).GetProperty("items");
        found.EnumerateArray().Select(i => i.GetProperty("identity").GetString()).ShouldBe([$"upload:{upload.Id:D}", $"upload:{upload.Id:D}#att/1"],
            "the search finds an upload and its attachments by the file name");
        (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{run.Id}/items?q=annan", Ct)).GetProperty("items").GetArrayLength()
            .ShouldBe(0, "another source's file name finds nothing");
    }

    [Fact]
    public async Task Continue_is_offered_on_the_latest_crawl_run_that_left_pages_and_enqueues_a_continue_sync()
    {
        var (collection, code) = await CollectionAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "OTHER" + code);
        using var created = await admin.PostAsJsonAsync($"/api/collections/{collection}/sources",
            new { type = "url-list", name = "Webbplats", classification = "internal", settings = UrlList("https://a.se/") }, Ct);
        var id = (await Json(created)).GetProperty("id").GetGuid();

        // Two finished runs; the latest failed one left a page whose fetch failed and one that was fetched.
        await using var db = TestPostgres.Context(database.Connection(null));
        var now = DateTimeOffset.UtcNow;
        var old = new Run { SourceId = id, Classification = "internal", Kind = "sync", Trigger = "manual", State = RunStates.Failed, StartedAt = now.AddHours(-2), FinishedAt = now.AddHours(-2) };
        var latest = new Run { SourceId = id, Classification = "internal", Kind = "sync", Trigger = "manual", State = RunStates.Failed, StartedAt = now.AddHours(-1), FinishedAt = now.AddMinutes(-50) };
        db.Runs.AddRange(old, latest);
        await db.SaveChangesAsync(Ct);
        void Row(string url, string state, Guid runId)
        {
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url));
            db.CrawlFrontier.Add(new CrawlFrontierEntry { Classification = "internal", UrlHash = hash, Url = url, Host = "a.se", State = state });
            db.CrawlClaims.Add(new CrawlClaim { Classification = "internal", UrlHash = hash, SourceId = id, RunId = runId, State = state });
        }

        Row("https://a.se/", CrawlFrontierStates.Idle, latest.Id);
        Row("https://a.se/ok", CrawlFrontierStates.Idle, latest.Id);
        Row("https://a.se/older", CrawlFrontierStates.Pending, old.Id);
        db.RunItems.AddRange(
            new RunItem { RunId = latest.Id, CreatedAt = now.AddMinutes(-55), Classification = "internal", Identity = "https://a.se/", Outcome = "failed", Reason = "http.403" },
            new RunItem { RunId = latest.Id, CreatedAt = now.AddMinutes(-55), Classification = "internal", Identity = "https://a.se/ok", Outcome = "added" });
        await db.SaveChangesAsync(Ct);

        async Task<bool> CanContinueAsync(Guid run) => (await admin.GetFromJsonAsync<JsonElement>($"/api/runs/{run}", Ct)).GetProperty("canContinue").GetBoolean();
        (await CanContinueAsync(latest.Id)).ShouldBeFalse("a URL list has no traversal to continue");

        await db.Sources.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Type, SourceTypes.Crawl), Ct);
        (await CanContinueAsync(latest.Id)).ShouldBeTrue();
        (await CanContinueAsync(old.Id)).ShouldBeFalse("only the latest run can be continued");
        // A paused source is not offered Continue, which the API refuses with source_paused (admin design §5.5.3).
        await db.Sources.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.State, SourceStates.Paused), Ct);
        (await CanContinueAsync(latest.Id)).ShouldBeFalse("a paused source is not offered Continue");
        using (var paused = await admin.PostAsync($"/api/runs/{latest.Id}/continue", null, Ct))
        {
            paused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(paused)).GetProperty("code").GetString().ShouldBe("source_paused");
        }

        await db.Sources.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.State, SourceStates.Active), Ct);
        (await CanContinueAsync(latest.Id)).ShouldBeTrue("resumed, the run can be continued again");
        using (var refused = await admin.PostAsync($"/api/runs/{old.Id}/continue", null, Ct))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(refused)).GetProperty("code").GetString().ShouldBe("run_not_continuable");
        }

        (await stranger.PostAsync($"/api/runs/{latest.Id}/continue", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Guid jobId;
        using (var started = await admin.PostAsync($"/api/runs/{latest.Id}/continue", null, Ct))
        {
            started.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await Json(started);
            (body.GetProperty("alreadyRunning").GetBoolean(), body.GetProperty("kind").GetString()).ShouldBe((false, "continue"));
            jobId = body.GetProperty("jobId").GetGuid();
        }

        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == $"sync:{id}", Ct);
        (job.Id, job.Class, job.Priority).ShouldBe((jobId, JobClasses.Sync, (short)10));
        using (var payload = JsonDocument.Parse(job.Payload))
        {
            (payload.RootElement.GetProperty("kind").GetString(), payload.RootElement.GetProperty("trigger").GetString(),
                payload.RootElement.GetProperty("continuesRunId").GetGuid()).ShouldBe(("continue", "manual", latest.Id));
        }

        using (var again = await admin.PostAsync($"/api/runs/{latest.Id}/continue", null, Ct)) // dedup sync:{id}: the queued job is answered
        {
            var body = await Json(again);
            (body.GetProperty("jobId").GetGuid(), body.GetProperty("alreadyRunning").GetBoolean(), body.GetProperty("kind").GetString()).ShouldBe((jobId, true, "continue"));
        }

        // Once the fetched page's later item supersedes the failure, nothing is left to continue.
        await db.Jobs.Where(j => j.Id == jobId).ExecuteDeleteAsync(Ct);
        db.RunItems.Add(new RunItem { RunId = latest.Id, CreatedAt = now.AddMinutes(-52), Classification = "internal", Identity = "https://a.se/", Outcome = "added" });
        await db.SaveChangesAsync(Ct);
        (await CanContinueAsync(latest.Id)).ShouldBeFalse();
    }
}
