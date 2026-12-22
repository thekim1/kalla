using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.Pipelines.Definitions;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Pipeline publish (admin design §6.6, §6.7; P1b item 9c; #256): copy on write for a department on a platform pipeline,
/// V24, the plan (publish-plan job), confirm refused while the plan is not ready or after the pipeline changed, publish
/// with one reprocess sync per source, and rollback.
/// </summary>
[Collection(AdminDatabaseGroup4.Name)]
public sealed class PipelinePublishTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    /// <summary>
    /// A worker instance (<c>WorkerInstances</c>, <c>WorkerNodeSupport</c>) that runs every stage version of
    /// <paramref name="template"/> in every job class that hosts it, except <paramref name="withoutClass"/>; removed on dispose.
    /// </summary>
    private static async Task<IAsyncDisposable> LiveWorkerAsync(RagDbContext db, PipelineTemplate template, TimeSpan? heartbeatAge = null, string? withoutClass = null)
    {
        var instance = new WorkerInstance
        {
            InstanceId = Guid.CreateVersion7(), BuildVersion = "test", StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            LastHeartbeatAt = DateTimeOffset.UtcNow - (heartbeatAge ?? TimeSpan.Zero),
            Classes = template.Stages.Keys.SelectMany(s => Stages.Find(s)!.HostClasses).Distinct().Where(c => c != withoutClass).ToArray(),
        };
        db.WorkerInstances.Add(instance);
        db.WorkerNodeSupport.AddRange(template.Stages.Select(s => new WorkerNodeSupport { InstanceId = instance.InstanceId, NodeType = s.Key, TypeVersion = s.Value }));
        await db.SaveChangesAsync(Ct);
        return new Removal(() => db.WorkerInstances.Where(w => w.InstanceId == instance.InstanceId).ExecuteDeleteAsync(Ct));
    }

    private sealed class Removal(Func<Task<int>> remove) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await remove();
    }

    [Fact]
    public async Task A_department_plans_on_a_copy_confirms_after_the_plan_and_rolls_back()
    {
        var code = "U" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var template = TemplateCatalog.BuiltIn.All.Where(t => t.Template.SourceType == SourceTypes.UrlList).MaxBy(t => t.Template.Version)!.Template;
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Pub " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct) ?? Guid.Empty;
        if (profile == Guid.Empty)
        {
            var created = new EmbeddingProfile
            {
                Name = "pub-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.EmbeddingProfiles.Add(created);
            await db.SaveChangesAsync(Ct);
            profile = created.Id;
        }

        var collection = new Collection
        {
            Slug = "pub-" + code.ToLowerInvariant(), Name = "Publicering " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var platform = new Pipeline { Name = template.Name + "-" + code.ToLowerInvariant(), TemplateId = template.Name, UpdatedAt = DateTimeOffset.UtcNow };
        db.AddRange(department, collection, platform);
        await db.SaveChangesAsync(Ct);
        var published = new PipelineVersion
        {
            PipelineId = platform.Id, Number = 1, State = PipelineVersionStates.Published, PublishedAt = DateTimeOffset.UtcNow,
            Definition = JsonSerializer.Serialize(new { schema = PipelineDefinition.CurrentSchema, template = template.Name, templateVersion = template.Version, @params = new { } }),
        };
        db.Add(published);
        await db.SaveChangesAsync(Ct);
        platform.PublishedVersionId = published.Id;
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Public, PipelineId = platform.Id,
            Settings = """{"urls":["https://www.umea.se/a"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(source);
        await db.SaveChangesAsync(Ct);

        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, code);
        var version = (await admin.GetFromJsonAsync<JsonElement>($"/api/pipelines/{platform.Id}", Ct)).GetProperty("version").GetString();

        // A platform pipeline: only through a collection (copy on write).
        using (var direct = await admin.PostAsJsonAsync($"/api/pipelines/{platform.Id}/publications", new { parameters = new { }, version }, Ct))
        {
            direct.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await Json(direct)).GetProperty("code").GetString().ShouldBe("admin_only");
        }

        using (var invalid = await admin.PostAsJsonAsync($"/api/pipelines/{platform.Id}/publications",
                   new { parameters = new { notAParameter = 1 }, version, collectionId = collection.Id }, Ct))
        {
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await invalid.Content.ReadAsStringAsync(Ct));
            JsonSerializer.Serialize(await Json(invalid)).ShouldContain("pipeline_params_invalid");
        }

        // V24 / engine §4 rule 4 (B-22): refused while no live worker runs the template version's stages in their job classes.
        async Task ShouldBeUnsupportedAsync()
        {
            using var refused = await admin.PostAsJsonAsync($"/api/pipelines/{platform.Id}/publications", new { parameters = new { }, version, collectionId = collection.Id }, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await refused.Content.ReadAsStringAsync(Ct));
            var problem = await Json(refused);
            problem.GetProperty("code").GetString().ShouldBe("template_unsupported");
            problem.GetProperty("params").GetProperty("type").GetString().ShouldBe(SourceTypes.UrlList);
        }

        await ShouldBeUnsupportedAsync();
        await using (await LiveWorkerAsync(db, template, heartbeatAge: TimeSpan.FromMinutes(2)))
        {
            await ShouldBeUnsupportedAsync(); // a silent instance's support does not count
        }

        var firstClass = template.Stages.Keys.SelectMany(s => Stages.Find(s)!.HostClasses).Distinct().Order(StringComparer.Ordinal).First();
        await using (await LiveWorkerAsync(db, template, withoutClass: firstClass))
        {
            await ShouldBeUnsupportedAsync(); // checked per job class
        }

        (await db.Pipelines.AsNoTracking().CountAsync(p => p.DepartmentId == department.Id, Ct)).ShouldBe(0); // no copy left behind

        await using var worker = await LiveWorkerAsync(db, template);
        using var planned = await admin.PostAsJsonAsync($"/api/pipelines/{platform.Id}/publications", new { parameters = new { }, version, collectionId = collection.Id }, Ct);
        planned.StatusCode.ShouldBe(HttpStatusCode.Accepted, await planned.Content.ReadAsStringAsync(Ct));
        var plan = await Json(planned);
        plan.GetProperty("copiedOnWrite").GetBoolean().ShouldBeTrue();
        var copyId = plan.GetProperty("pipelineId").GetGuid();
        var publicationId = plan.GetProperty("publicationId").GetGuid();
        copyId.ShouldNotBe(platform.Id);
        (await db.Sources.AsNoTracking().SingleAsync(s => s.Id == source.Id, Ct)).PipelineId.ShouldBe(copyId);
        var copy = await db.Pipelines.AsNoTracking().SingleAsync(p => p.Id == copyId, Ct);
        copy.DepartmentId.ShouldBe(department.Id);
        var planJob = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == publicationId, Ct);
        Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.PublishPlanPayload))
            .Validate(JsonDocument.Parse(planJob.Payload).RootElement).ShouldBeEmpty();

        // Confirm: refused while the plan runs, refused with the version from before the plan, accepted after.
        var publication = await admin.GetFromJsonAsync<JsonElement>($"/api/publications/{publicationId}", Ct);
        var current = publication.GetProperty("version").GetString();
        using (var early = await admin.PostAsJsonAsync($"/api/publications/{publicationId}/confirm", new { version = current }, Ct))
        {
            (await Json(early)).GetProperty("code").GetString().ShouldBe("publication_not_ready");
        }

        await db.Jobs.Where(j => j.Id == publicationId).ExecuteUpdateAsync(u => u.SetProperty(j => j.State, JobStates.Succeeded)
            .SetProperty(j => j.Result, $$"""{"pipelineVersionId":"{{plan.GetProperty("draftVersionId").GetGuid()}}","documents":1,"sources":[{"sourceId":"{{source.Id}}","documents":1}]}"""), Ct);
        // #298 review: a second plan (other parameters, the same draft row) makes the first stale, even with a fresh version.
        var older = publicationId;
        using (var replanned = await admin.PostAsJsonAsync($"/api/pipelines/{copyId}/publications",
                   new { parameters = new { }, version = (await admin.GetFromJsonAsync<JsonElement>($"/api/pipelines/{copyId}", Ct)).GetProperty("version").GetString() }, Ct))
        {
            replanned.StatusCode.ShouldBe(HttpStatusCode.Accepted, await replanned.Content.ReadAsStringAsync(Ct));
            publicationId = (await Json(replanned)).GetProperty("publicationId").GetGuid();
        }

        var olderView = await admin.GetFromJsonAsync<JsonElement>($"/api/publications/{older}", Ct);
        olderView.GetProperty("superseded").GetBoolean().ShouldBeTrue();
        using (var stalePlan = await admin.PostAsJsonAsync($"/api/publications/{older}/confirm", new { version = olderView.GetProperty("version").GetString() }, Ct))
        {
            (await Json(stalePlan)).GetProperty("code").GetString().ShouldBe("publication_stale");
        }

        await db.Jobs.Where(j => j.Id == publicationId).ExecuteUpdateAsync(u => u.SetProperty(j => j.State, JobStates.Succeeded), Ct);
        current = (await admin.GetFromJsonAsync<JsonElement>($"/api/publications/{publicationId}", Ct)).GetProperty("version").GetString();
        using (var stale = await admin.PostAsJsonAsync($"/api/publications/{publicationId}/confirm", new { version = "1" }, Ct))
        {
            stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(stale)).GetProperty("code").GetString().ShouldBe("publication_stale");
        }

        using (var confirmed = await admin.PostAsJsonAsync($"/api/publications/{publicationId}/confirm", new { version = current }, Ct))
        {
            confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync(Ct));
        }

        var versions = await db.PipelineVersions.AsNoTracking().Where(v => v.PipelineId == copyId).OrderBy(v => v.Number).Select(v => v.State).ToListAsync(Ct);
        versions.ShouldBe([PipelineVersionStates.Superseded, PipelineVersionStates.Published]);
        async Task<List<string>> TriggersAsync() => await db.Database.SqlQuery<string>($"""
            SELECT "Payload"::jsonb ->> 'trigger' AS "Value" FROM content."Jobs" WHERE "Class" = 'sync' AND "Payload"::jsonb ->> 'sourceId' = {source.Id.ToString("D")}
              AND "Payload"::jsonb ->> 'kind' = 'reprocess' ORDER BY "EnqueuedAt"
            """).ToListAsync(Ct);
        (await TriggersAsync()).ShouldBe(["publish"]);

        // Rollback to version 1: it is published again and the source re-processed with trigger rollback.
        var first = await db.PipelineVersions.AsNoTracking().SingleAsync(v => v.PipelineId == copyId && v.Number == 1, Ct);
        var copyVersion = (await admin.GetFromJsonAsync<JsonElement>($"/api/pipelines/{copyId}", Ct)).GetProperty("version").GetString();
        (await admin.PostAsJsonAsync($"/api/pipelines/{copyId}/rollback", new { versionId = first.Id, version = copyVersion }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await db.PipelineVersions.AsNoTracking().Where(v => v.PipelineId == copyId).OrderBy(v => v.Number).Select(v => v.State).ToListAsync(Ct))
            .ShouldBe([PipelineVersionStates.Published, PipelineVersionStates.Superseded]);
        // Both, in either order: EnqueuedAt is the database's clock, which can step back between the two (#1579). The audit
        // log's ids below show that the publish came first.
        (await TriggersAsync()).ShouldBe(["publish", "rollback"], ignoreOrder: true);
        (await db.AuditLog.AsNoTracking().Where(a => a.EntityType == "pipeline" && a.EntityId == copyId.ToString()).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync(Ct))
            .ShouldBe(["plan", "plan", "publish", "rollback"]);
    }

    [Fact]
    public async Task A_preview_runs_the_published_version_or_the_draft_on_urls_or_documents()
    {
        var code = "W" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var template = TemplateCatalog.BuiltIn.All.Where(t => t.Template.SourceType == SourceTypes.UrlList).MaxBy(t => t.Template.Version)!.Template;
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Prv " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "prv-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.EmbeddingProfiles.Add(created);
            await db.SaveChangesAsync(Ct);
            profile = created.Id;
        }

        var collection = new Collection
        {
            Slug = "prv-" + code.ToLowerInvariant(), Name = "Förhandsgranskning " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = template.Name + "-" + code.ToLowerInvariant(), TemplateId = template.Name, DepartmentId = department.Id, UpdatedAt = DateTimeOffset.UtcNow };
        db.AddRange(department, collection, pipeline);
        await db.SaveChangesAsync(Ct);
        var published = new PipelineVersion
        {
            PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, PublishedAt = DateTimeOffset.UtcNow,
            Definition = JsonSerializer.Serialize(new { schema = PipelineDefinition.CurrentSchema, template = template.Name, templateVersion = template.Version, @params = new { } }),
        };
        db.Add(published);
        await db.SaveChangesAsync(Ct);
        pipeline.PublishedVersionId = published.Id;
        await db.SaveChangesAsync(Ct);

        var factory = host.Factory;
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, code);
        var path = $"/api/pipelines/{pipeline.Id}/preview";

        (await editor.PostAsJsonAsync(path, new { collectionId = collection.Id }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, documentIds = new[] { Guid.CreateVersion7() } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Without a draft: the published version (a new source's form), on URLs fetched live.
        using var started = await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a", "https://www.umea.se/b" } }, Ct);
        started.StatusCode.ShouldBe(HttpStatusCode.Accepted, await started.Content.ReadAsStringAsync(Ct));
        var jobId = (await Json(started)).GetProperty("jobId").GetGuid();
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct);
        using var payload = JsonDocument.Parse(job.Payload);
        Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.StagePreviewPayload)).Validate(payload.RootElement).ShouldBeEmpty();
        payload.RootElement.GetProperty("pipelineVersionId").GetGuid().ShouldBe(published.Id);
        payload.RootElement.GetProperty("urls").GetArrayLength().ShouldBe(2);

        payload.RootElement.TryGetProperty("sitemaps", out _).ShouldBeFalse("an address list sends none");

        // A crawl's unsaved sitemaps, also an empty list, go with the preview; they are checked as a saved source's are.
        foreach (var bad in new[] { ["www.umea.se/sitemap.xml"], ["ftp://www.umea.se/sitemap.xml"], Enumerable.Range(0, 21).Select(i => $"https://www.umea.se/{i}.xml").ToArray() })
        {
            (await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a" }, sitemaps = bad }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        foreach (var sitemaps in new[] { [], new[] { "https://www.umea.se/egen.xml" } })
        {
            using var crawl = await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a" }, sitemaps }, Ct);
            crawl.StatusCode.ShouldBe(HttpStatusCode.Accepted, await crawl.Content.ReadAsStringAsync(Ct));
            var crawlId = (await Json(crawl)).GetProperty("jobId").GetGuid();
            using var sent = JsonDocument.Parse((await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == crawlId, Ct)).Payload);
            Kalla.Pipelines.Schemas.ContractSchemas.Validator(typeof(Kalla.Pipelines.Jobs.StagePreviewPayload)).Validate(sent.RootElement).ShouldBeEmpty();
            sent.RootElement.GetProperty("sitemaps").EnumerateArray().Select(s => s.GetString()).ShouldBe(sitemaps);
        }

        // The level chosen in the source's form is the job's: at most the knowledge base's, which is used when none is sent.
        job.Classification.ShouldBe(collection.Classification);
        foreach (var bad in new object[]
        {
            new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a" }, classification = "sensitive" },
            new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a" }, classification = "secret" },
        })
        {
            (await editor.PostAsJsonAsync(path, bad, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using var below = await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, urls = new[] { "https://www.umea.se/a" }, classification = "public" }, Ct);
        below.StatusCode.ShouldBe(HttpStatusCode.Accepted, await below.Content.ReadAsStringAsync(Ct));
        var belowId = (await Json(below)).GetProperty("jobId").GetGuid();
        (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == belowId, Ct)).Classification.ShouldBe("public");

        // A saved source is previewed at its own level, which is not the caller's to choose.
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Below", Classification = "public", PipelineId = pipeline.Id,
            Settings = """{"urls":["https://www.umea.se/a"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(source);
        await db.SaveChangesAsync(Ct);
        (await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, sourceId = source.Id, urls = new[] { "https://www.umea.se/a" }, classification = "public" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var ofSource = await editor.PostAsJsonAsync(path, new { collectionId = collection.Id, sourceId = source.Id, urls = new[] { "https://www.umea.se/a" } }, Ct);
        ofSource.StatusCode.ShouldBe(HttpStatusCode.Accepted, await ofSource.Content.ReadAsStringAsync(Ct));
        var ofSourceId = (await Json(ofSource)).GetProperty("jobId").GetGuid();
        (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == ofSourceId, Ct)).Classification.ShouldBe("public");

        // The pipelines a new source of the type can use (the drawer's preview runs on the default): the department's own
        // is listed; the default, when there is one, is a platform pipeline and comes first.
        using var listed = await viewer.GetAsync($"/api/pipelines?collectionId={collection.Id}&sourceType={SourceTypes.UrlList}", Ct);
        listed.StatusCode.ShouldBe(HttpStatusCode.OK, await listed.Content.ReadAsStringAsync(Ct));
        var list = (await Json(listed)).EnumerateArray().ToList();
        list.ShouldContain(p => p.GetProperty("id").GetGuid() == pipeline.Id && !p.GetProperty("isDefault").GetBoolean());
        var defaults = list.Where(p => p.GetProperty("isDefault").GetBoolean()).ToList();
        defaults.Count.ShouldBeLessThanOrEqualTo(1);
        if (defaults.Count == 1)
        {
            list[0].GetProperty("isDefault").GetBoolean().ShouldBeTrue();
            list[0].GetProperty("departmentId").ValueKind.ShouldBe(JsonValueKind.Null);
        }

        (await viewer.GetAsync($"/api/pipelines?collectionId={collection.Id}&sourceType={SourceTypes.Crawl}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await viewer.GetAsync($"/api/pipelines?collectionId={Guid.CreateVersion7()}&sourceType={SourceTypes.UrlList}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
