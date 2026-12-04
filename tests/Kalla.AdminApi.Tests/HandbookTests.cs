using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The handbook's built-in knowledge base (admin design §19.1, §19.5; data-model §2.1): the sync from a bundle the test writes (a first
/// start ingests the manifest, a second enqueues nothing, a changed file is replaced and a removed one goes); the database's invariant;
/// read-only for every mutating route (one guard, checked over every route of the endpoint data source) and for links; seen by platform
/// admins only.
/// </summary>
[Collection(AdminDatabaseGroup2.Name)]
public sealed class HandbookTests(AdminDatabaseFixture database, HandbookTests.Host host) : IClassFixture<HandbookTests.Host>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The mutating routes that may act on the handbook, by endpoint name, each because it changes neither the knowledge base nor its
    /// source. A new exception is added here on purpose.
    /// </summary>
    private static readonly HashSet<string> AllowedOnHandbook = new(StringComparer.Ordinal)
    {
        // An evaluation run reads the knowledge base and writes only run rows: the handbook is evaluated (admin design §19.5; M-24).
        "RunEvaluation",
        // The retrieval test stores nothing; the handbook search mirrors its core (admin design §19.3).
        "TestRetrieval",
    };

    /// <summary>The class's admin host on a bundle folder, a blob store and a key directory of its own; the sync runs only when a test calls it.</summary>
    public sealed class Host(AdminDatabaseFixture database) : AdminHost(database)
    {
        public string Bundle { get; } = Directory.CreateTempSubdirectory("kalla-handbook-").FullName;

        public string Blobs { get; } = Directory.CreateTempSubdirectory("kalla-handbook-blobs-").FullName;

        private string Keys => Blobs + "-keys";

        protected override WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> host)
        {
            Directory.CreateDirectory(Keys);
            File.WriteAllText(Path.Combine(Keys, "rag-blob-internal"), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + "\n");
            return host.WithWebHostBuilder(web =>
            {
                web.UseSetting(HandbookSyncBundle.PathKey, Bundle);
                web.UseSetting("BlobStore:Root", Blobs);
                web.UseSetting("KeyProvider:Directory", Keys);
                web.ConfigureTestServices(services =>
                {
                    foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                                 d.ImplementationFactory?.Method.ReturnType == typeof(HandbookSync)).ToList())
                    {
                        services.Remove(descriptor);
                    }
                });
            });
        }

        protected override ValueTask CleanupAsync()
        {
            foreach (var dir in new[] { Bundle, Blobs, Keys })
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }

            return default;
        }
    }

    private const string Page = """
        ---
        title: Knowledge bases
        kind: page
        route: collections
        policy: Read
        topics: [knowledge-bases, sources]
        also: [kunskapsbas]
        since: 0.0.0
        generated: false
        ---

        # Knowledge bases

        ## What it is for

        The list of knowledge bases.
        """;

    private const string Operations = """
        # Runbook

        ## Restore

        Restore the database.
        """;

    public async ValueTask InitializeAsync() => await RemoveHandbookAsync();

    public async ValueTask DisposeAsync() => await RemoveHandbookAsync();

    [Fact]
    public async Task A_first_start_ingests_every_file_of_the_manifest_and_a_second_enqueues_nothing()
    {
        await PrerequisitesAsync();
        WriteBundle(("pages/collections.md", Page), ("operations/runbook.md", Operations), ("images/map.png", "not text"));

        var first = await SyncAsync();
        (first.Outcome, first.Added, first.Replaced, first.Removed).ShouldBe((HandbookSyncOutcome.Synced, 2, 0, 0));
        var batch = await ManifestAsync(first.Batches.ShouldHaveSingleItem());
        batch.Entries.Select(e => (e.Operation, e.FileName)).OrderBy(e => e.FileName)
            .ShouldBe([(UploadOperation.Add, "operations/runbook.md"), (UploadOperation.Add, "pages/collections.md")]);

        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var collection = await db.Collections.AsNoTracking().SingleAsync(c => c.Id == HandbookKnowledgeBase.Id, Ct);
            (collection.Kind, collection.DepartmentId, collection.Slug, collection.Name, collection.Classification, collection.PublishedAt, collection.SharedWith, collection.GatewayKeyId)
                .ShouldBe((CollectionKinds.Handbook, (Guid?)null, HandbookKnowledgeBase.Slug, HandbookKnowledgeBase.Name, Classification.Public, (DateTimeOffset?)null,
                    CollectionSharingLevels.Department, (Guid?)null));
            var source = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == HandbookKnowledgeBase.SourceId, Ct);
            (source.Type, source.Name, source.CollectionId, source.Classification).ShouldBe((SourceTypes.Upload, HandbookKnowledgeBase.SourceName, HandbookKnowledgeBase.Id, Classification.Public));
            // The handbook's jobs have no department: their own fairness bucket (rule 2 of the brief, as its usage rows).
            var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == JobDedupKeys.SyncUpload(first.Batches[0]), Ct);
            (job.Class, job.DepartmentId, job.Classification).ShouldBe((JobClasses.Sync, (Guid?)null, Classification.Public));
        }

        // The files' bytes are at their slot keys, as an upload commit leaves them.
        var blobs = host.Factory.Services.GetRequiredService<IBlobStore>();
        foreach (var entry in batch.Entries)
        {
            (await blobs.ExistsAsync(UploadEndpoints.SlotKey(HandbookKnowledgeBase.SourceId, entry.UploadId, entry.Sha256!), Ct)).ShouldBeTrue();
        }

        // Before the worker has stored them, a second start waits; after, it finds nothing to do.
        (await SyncAsync()).Outcome.ShouldBe(HandbookSyncOutcome.Pending);
        await ProcessAsync(first.Batches);
        var second = await SyncAsync();
        (second.Outcome, second.Batches.Count).ShouldBe((HandbookSyncOutcome.Synced, 0));
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var source = HandbookKnowledgeBase.SourceId.ToString();
            (await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM content."Jobs" WHERE "Payload" ->> 'sourceId' = {source}""").SingleAsync(Ct)).ShouldBe(0);
        }
    }

    [Fact]
    public async Task A_changed_file_is_replaced_and_a_removed_one_goes()
    {
        await PrerequisitesAsync();
        WriteBundle(("pages/collections.md", Page), ("operations/runbook.md", Operations));
        var first = await SyncAsync();
        await ProcessAsync(first.Batches);
        var slots = (await ManifestAsync(first.Batches[0])).Entries.ToDictionary(e => e.FileName!, e => e.UploadId);

        WriteBundle(("pages/collections.md", Page + "\nA new paragraph.\n"));
        var next = await SyncAsync();
        (next.Outcome, next.Added, next.Replaced, next.Removed).ShouldBe((HandbookSyncOutcome.Synced, 0, 1, 1));
        var batch = await ManifestAsync(next.Batches.ShouldHaveSingleItem());
        batch.Entries.Select(e => (e.Operation, e.UploadId)).OrderBy(e => e.Operation)
            .ShouldBe([(UploadOperation.Replace, slots["pages/collections.md"]), (UploadOperation.Delete, slots["operations/runbook.md"])]);
    }

    [Fact]
    public async Task Without_a_manifest_the_sync_does_nothing()
    {
        WriteBundle();
        File.Delete(Path.Combine(host.Bundle, HandbookSyncBundle.ManifestName));
        (await SyncAsync()).Outcome.ShouldBe(HandbookSyncOutcome.NoBundle);
        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.Collections.AnyAsync(c => c.Id == HandbookKnowledgeBase.Id, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_database_holds_one_handbook_and_no_other_collection_without_a_department()
    {
        await HandbookAsync();
        await using var db = TestPostgres.Context(database.Connection(null));
        var profile = await db.EmbeddingProfiles.Where(p => p.IsDefault).Select(p => p.Id).FirstAsync(Ct);
        db.Collections.Add(new Collection
        {
            Slug = "no-department-" + Guid.NewGuid().ToString("N")[..8], Name = "No department", DepartmentId = null, Classification = Classification.Public,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        });
        var noDepartment = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        noDepartment.InnerException.ShouldBeOfType<PostgresException>().ConstraintName.ShouldBe("CK_Collections_Department");

        db.ChangeTracker.Clear();
        db.Collections.Add(new Collection
        {
            Slug = "second-handbook", Name = "Second", DepartmentId = null, Kind = CollectionKinds.Handbook, Classification = Classification.Public,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        });
        var second = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        second.InnerException.ShouldBeOfType<PostgresException>().ConstraintName.ShouldBe("IX_Collections_Handbook");
    }

    [Fact]
    public async Task Every_mutating_route_on_the_knowledge_base_or_its_source_refuses_the_handbook()
    {
        // The architecture test of the guard: every POST, PUT, PATCH and DELETE whose route names a collection or a source, called on the
        // handbook as a platform admin, answers collection_built_in, but for the named exceptions. A new route without the guard fails here.
        await HandbookAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        var routes = Routes().ToList();
        routes.Count.ShouldBeGreaterThanOrEqualTo(25); // 15 under a collection, 10 under a source (2026-12-02)
        var unguarded = new List<string>();
        foreach (var (method, url, name) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), url) { Content = JsonContent.Create(new { }) };
            using var response = await admin.SendAsync(request, Ct);
            var code = await CodeAsync(response);
            if (AllowedOnHandbook.Contains(name))
            {
                code.ShouldNotBe(AdminErrorCodes.CollectionBuiltIn.Code, $"{method} {url} ({name}) is allowed on the handbook");
            }
            else if (response.StatusCode != HttpStatusCode.Conflict || code != AdminErrorCodes.CollectionBuiltIn.Code)
            {
                unguarded.Add($"{method} {url} ({name}): {(int)response.StatusCode} {code}");
            }
        }

        unguarded.ShouldBeEmpty();
        // Each exception is still a route: a renamed one must leave the list too.
        AllowedOnHandbook.ShouldBeSubsetOf(routes.Select(r => r.Name));

        // Someone who is not a platform admin is told nothing about it: 404.
        var code0 = "H" + Random.Shared.Next(100_000, 999_999);
        await DepartmentAsync(code0);
        using var department = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, code0);
        using var publish = await department.PostAsJsonAsync($"/api/collections/{HandbookKnowledgeBase.Id}/publish", new { version = "1" }, Ct);
        publish.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_source_refuses_edit_pause_and_delete_and_the_knowledge_base_sharing_publishing_and_linking()
    {
        await HandbookAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        var source = $"/api/sources/{HandbookKnowledgeBase.SourceId}";
        var collection = $"/api/collections/{HandbookKnowledgeBase.Id}";
        await RefusedAsync(admin.PutAsJsonAsync(source, new { name = "Mine", classification = "public", settings = new { }, version = "1" }, Ct));
        await RefusedAsync(admin.PostAsJsonAsync(source + "/pause", new { version = "1" }, Ct));
        await RefusedAsync(admin.DeleteAsync(source + "?version=1", Ct));
        await RefusedAsync(admin.PostAsJsonAsync(source + "/upload-batches", new { }, Ct));
        await RefusedAsync(admin.PutAsJsonAsync(collection + "/sharing", new { sharedWith = "municipality", departmentIds = Array.Empty<Guid>(), version = "1" }, Ct));
        await RefusedAsync(admin.PostAsJsonAsync(collection + "/publish", new { version = "1" }, Ct));
        await RefusedAsync(admin.PutAsJsonAsync(collection, new { name = "Mine", classification = "public", version = "1" }, Ct));
        await RefusedAsync(admin.DeleteAsync(collection + "?version=1", Ct));

        // Linking: an assistant's draft that names the handbook is refused, as a platform admin's too.
        var code = "H" + Random.Shared.Next(100_000, 999_999);
        var department = await DepartmentAsync(code);
        Guid assistant;
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var created = new Assistant { Slug = "hb-" + code.ToLowerInvariant(), Name = "Handbook linker " + code, DepartmentId = department, Classification = Classification.Public, UpdatedAt = DateTimeOffset.UtcNow };
            db.Assistants.Add(created);
            await db.SaveChangesAsync(Ct);
            assistant = created.Id;
        }

        using var draft = await admin.PutAsJsonAsync($"/api/assistants/{assistant}/draft",
            new { systemPrompt = "", collectionLinks = new[] { new { collectionId = HandbookKnowledgeBase.Id } } }, Ct);
        draft.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await draft.Content.ReadAsStringAsync(Ct));
        (await draft.Content.ReadAsStringAsync(Ct)).ShouldContain(AdminErrorCodes.CollectionBuiltIn.Code);
    }

    [Fact]
    public async Task A_platform_admin_sees_it_read_only_and_no_department_role_sees_it_at_all()
    {
        await HandbookAsync();
        using (var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin))
        {
            foreach (var view in new[] { "mine", "all" })
            {
                var page = await admin.GetFromJsonAsync<JsonElement>($"/api/collections?view={view}&pageSize=200&q=handbook", Ct);
                var row = page.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == HandbookKnowledgeBase.Id);
                (row.GetProperty("kind").GetString(), row.GetProperty("departmentId").ValueKind, row.GetProperty("shared").GetBoolean())
                    .ShouldBe((CollectionKinds.Handbook, JsonValueKind.Null, false));
            }

            var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/collections/{HandbookKnowledgeBase.Id}", Ct);
            detail.GetProperty("kind").GetString().ShouldBe(CollectionKinds.Handbook);
            var sources = await admin.GetFromJsonAsync<JsonElement>($"/api/collections/{HandbookKnowledgeBase.Id}/sources", Ct);
            sources.EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(HandbookKnowledgeBase.SourceId);
            var source = await admin.GetFromJsonAsync<JsonElement>($"/api/sources/{HandbookKnowledgeBase.SourceId}", Ct);
            source.GetProperty("builtIn").GetBoolean().ShouldBeTrue();
            using var files = await admin.GetAsync($"/api/sources/{HandbookKnowledgeBase.SourceId}/files", Ct);
            files.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var code = "H" + Random.Shared.Next(100_000, 999_999);
        await DepartmentAsync(code);
        foreach (var role in new[] { RagRoles.DepartmentAdmin, RagRoles.Editor, RagRoles.Viewer, RagRoles.Reviewer })
        {
            using var user = await AdminDatabaseFixture.UserAsync(host.Factory, role, code);
            foreach (var view in new[] { "mine", "shared", "all" })
            {
                var page = await user.GetFromJsonAsync<JsonElement>($"/api/collections?view={view}&pageSize=200", Ct);
                page.GetProperty("items").EnumerateArray().ShouldNotContain(r => r.GetProperty("id").GetGuid() == HandbookKnowledgeBase.Id, $"{role} {view}");
            }

            foreach (var url in new[]
                     {
                         $"/api/collections/{HandbookKnowledgeBase.Id}", $"/api/collections/{HandbookKnowledgeBase.Id}/sources",
                         $"/api/sources/{HandbookKnowledgeBase.SourceId}", $"/api/sources/{HandbookKnowledgeBase.SourceId}/files",
                     })
            {
                using var response = await user.GetAsync(url, Ct);
                response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{role} {url}");
            }
        }
    }

    [Fact]
    public async Task A_knowledge_base_is_not_created_without_a_department_and_the_evaluation_run_stays_allowed()
    {
        await HandbookAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        using (var created = await admin.PostAsJsonAsync("/api/collections", new { name = "Without a department", classification = "public" }, Ct))
        {
            created.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await created.Content.ReadAsStringAsync(Ct)).ShouldContain("departmentId");
        }

        // The run reads the knowledge base and writes run rows only: no set yet, so the run's own refusal, not the guard's.
        using var run = await admin.PostAsJsonAsync($"/api/collections/{HandbookKnowledgeBase.Id}/evaluation/run", new { }, Ct);
        (await CodeAsync(run)).ShouldBe(AdminErrorCodes.NoEvaluationSet.Code);
    }

    [Fact]
    public async Task The_handbook_setting_is_on_by_default_and_a_stored_off_stays_off()
    {
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        var current = await admin.GetFromJsonAsync<JsonElement>("/api/settings/admin-assistant", Ct);
        var version = current.GetProperty("version").GetString();
        var limits = current.GetProperty("limits");
        using var saved = await admin.PutAsJsonAsync("/api/settings/admin-assistant",
            new { model = "", ceiling = "", limits, writes = "off", handbook = "off", version }, Ct);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        (await Json(saved)).GetProperty("handbook").GetString().ShouldBe(AdminAssistantHandbook.Off);
        var back = await admin.GetFromJsonAsync<JsonElement>("/api/settings/admin-assistant", Ct);
        back.GetProperty("handbook").GetString().ShouldBe(AdminAssistantHandbook.Off);
        // Left out of a save, it is on: the request's default, as for a group that never had it.
        using var restored = await admin.PutAsJsonAsync("/api/settings/admin-assistant",
            new { model = "", ceiling = "", limits, writes = "off", version = back.GetProperty("version").GetString() }, Ct);
        (await Json(restored)).GetProperty("handbook").GetString().ShouldBe(AdminAssistantHandbook.On);
        // admin design §19.1: on where the group has no value, off only when stored off.
        AdminAssistantConfig.Parse(null).Handbook.ShouldBeTrue();
        AdminAssistantConfig.Parse("").Handbook.ShouldBeTrue();
        AdminAssistantConfig.Parse("""{"model":"m","ceiling":"Eu"}""").Handbook.ShouldBeTrue();
        AdminAssistantConfig.Parse("""{"handbook":"on"}""").Handbook.ShouldBeTrue();
        AdminAssistantConfig.Parse("""{"handbook":"off"}""").Handbook.ShouldBeFalse();
        AdminAssistantSettings.Of(new PlatformSettings { UpdatedAt = DateTimeOffset.UnixEpoch }).Handbook.ShouldBe(AdminAssistantHandbook.On);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (text.Length == 0 || text[0] != '{')
        {
            return null;
        }

        using var json = JsonDocument.Parse(text);
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task RefusedAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(Ct));
        (await CodeAsync(response)).ShouldBe(AdminErrorCodes.CollectionBuiltIn.Code);
    }

    /// <summary>Every mutating route whose path is under a collection's or a source's id, with the handbook's ids in it.</summary>
    private IEnumerable<(string Method, string Url, string Name)> Routes()
    {
        var sources = host.Factory.Services.GetRequiredService<EndpointDataSource>();
        foreach (var endpoint in sources.Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? "";
            var target = pattern.StartsWith("/api/collections/{id", StringComparison.Ordinal) ? HandbookKnowledgeBase.Id
                : pattern.StartsWith("/api/sources/{id", StringComparison.Ordinal) ? HandbookKnowledgeBase.SourceId
                : (Guid?)null;
            if (target is null)
            {
                continue;
            }

            var url = "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
            {
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart { Name: "id" } => target.Value.ToString(),
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart => Guid.CreateVersion7().ToString(),
                _ => "",
            }))));
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? pattern;
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
            {
                if (method is "POST" or "PUT" or "PATCH" or "DELETE")
                {
                    yield return (method, url, name);
                }
            }
        }
    }

    private Task<HandbookSyncResult> SyncAsync() => host.Factory.Services.GetRequiredService<HandbookSync>().SyncAsync(Ct);

    /// <summary>The handbook made by a sync of a one-file bundle, its batch stored as the worker would.</summary>
    private async Task HandbookAsync()
    {
        await PrerequisitesAsync();
        WriteBundle(("pages/collections.md", Page));
        var result = await SyncAsync();
        result.Outcome.ShouldBe(HandbookSyncOutcome.Synced);
        await ProcessAsync(result.Batches);
    }

    /// <summary>A bundle of <paramref name="files"/> (LF line ends) and its manifest, as <c>generate.py --bundle</c> writes it.</summary>
    private void WriteBundle(params (string Path, string Text)[] files)
    {
        if (Directory.Exists(host.Bundle))
        {
            Directory.Delete(host.Bundle, recursive: true);
        }

        Directory.CreateDirectory(host.Bundle);
        var listed = new List<object>();
        foreach (var (path, text) in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            var bytes = Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"));
            var file = Path.Combine(host.Bundle, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
            listed.Add(new { path, source = path, sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
        }

        File.WriteAllText(Path.Combine(host.Bundle, HandbookSyncBundle.ManifestName), JsonSerializer.Serialize(new { version = "9.9.9-test", files = listed }));
    }

    private async Task<UploadBatchManifest> ManifestAsync(Guid batchId)
    {
        var blobs = host.Factory.Services.GetRequiredService<IBlobStore>();
        await using var stream = await blobs.OpenReadAsync(UploadEndpoints.ManifestKey(HandbookKnowledgeBase.SourceId, batchId), null, Ct) ?? throw new InvalidOperationException("No manifest.");
        return (await JsonSerializer.DeserializeAsync<UploadBatchManifest>(stream, ContractJson.Options, Ct))!;
    }

    /// <summary>What the worker's upload sync does to the slots (connectors design §9.1), and its jobs done.</summary>
    private async Task ProcessAsync(IReadOnlyList<Guid> batches)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var now = DateTimeOffset.UtcNow;
        foreach (var batchId in batches)
        {
            foreach (var entry in (await ManifestAsync(batchId)).Entries)
            {
                var slot = await db.Uploads.SingleOrDefaultAsync(u => u.Id == entry.UploadId, Ct);
                switch (entry.Operation)
                {
                    case UploadOperation.Add:
                        db.Uploads.Add(new Upload
                        {
                            Id = entry.UploadId, SourceId = HandbookKnowledgeBase.SourceId, Classification = Classification.Public, BatchId = batchId, FileName = entry.FileName!,
                            Bytes = entry.Bytes ?? 0, Sha256 = Convert.FromHexString(entry.Sha256!), State = UploadStates.Indexed, UploadedBy = HandbookSync.SystemActor, UploadedAt = now,
                        });
                        break;
                    case UploadOperation.Replace:
                        slot!.Sha256 = Convert.FromHexString(entry.Sha256!);
                        slot.ReplacedAt = now;
                        break;
                    default:
                        slot!.DeletedAt = now;
                        break;
                }
            }

            await db.Jobs.Where(j => j.DedupKey == JobDedupKeys.SyncUpload(batchId)).ExecuteDeleteAsync(Ct);
        }

        await db.SaveChangesAsync(Ct);
    }

    /// <summary>The default embedding profile and a published platform pipeline for uploads, as a deployment has them after setup.</summary>
    private async Task PrerequisitesAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        if (!await db.EmbeddingProfiles.AnyAsync(p => p.IsDefault, Ct))
        {
            db.EmbeddingProfiles.Add(new EmbeddingProfile
            {
                Name = "handbook-" + Guid.NewGuid().ToString("N")[..8], GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.EmbeddingProfiles.Where(p => p.IsDefault).ExecuteUpdateAsync(p => p.SetProperty(x => x.State, EmbeddingProfileStates.Active), Ct);
        if (!await db.Pipelines.AnyAsync(p => p.DepartmentId == null && p.TemplateId == "files" && p.PublishedVersionId != null, Ct))
        {
            var pipeline = new Pipeline { Name = "files-handbook", TemplateId = "files", UpdatedAt = DateTimeOffset.UtcNow };
            var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
            db.Pipelines.Add(pipeline);
            db.PipelineVersions.Add(version);
            await db.SaveChangesAsync(Ct);
            pipeline.PublishedVersionId = version.Id;
        }

        await db.SaveChangesAsync(Ct);
    }

    private async Task<Guid> DepartmentAsync(string code)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Handbook " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        db.Departments.Add(department);
        await db.SaveChangesAsync(Ct);
        return department.Id;
    }

    /// <summary>The handbook and what its syncs left, so the other classes of the database never see it (they run one after another).</summary>
    private async Task RemoveHandbookAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var source = HandbookKnowledgeBase.SourceId.ToString();
        await db.Database.ExecuteSqlAsync($"""DELETE FROM content."Jobs" WHERE "Payload" ->> 'sourceId' = {source}""", Ct);
        await db.Uploads.Where(u => u.SourceId == HandbookKnowledgeBase.SourceId).ExecuteDeleteAsync(Ct);
        await db.Sources.Where(s => s.Id == HandbookKnowledgeBase.SourceId).ExecuteDeleteAsync(Ct);
        await db.Collections.Where(c => c.Id == HandbookKnowledgeBase.Id).ExecuteDeleteAsync(Ct);
    }
}
