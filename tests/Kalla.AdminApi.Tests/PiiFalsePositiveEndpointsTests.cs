using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Processing;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The false-positive summary (processing §9.5, admin §4.5 and §5.10): per fired type, the documents whose decision is
/// <c>false_positive</c> with <c>PiiDecidedAt</c> in the last 90 days, platform admins only.
/// </summary>
[Collection(AdminDatabaseGroup3.Name)]
public sealed class PiiFalsePositiveEndpointsTests(AdminDatabaseFixture database)
{
    private const string Url = "/api/pii/false-positives";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seed(string Code, Guid Source, Guid Collection, Guid Recent, Guid NearEdge, Guid Older, Guid Approved, Guid Rejected, Guid Deleted,
        Guid Undecided, Guid OfDeletedSource, Guid OfDeletedCollection);

    private async Task<Seed> SeedAsync()
    {
        var code = "F" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Fp " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = new EmbeddingProfile
        {
            Name = "fp-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
            CanaryText = EmbeddingCanaryText.Default, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var collection = new Collection
        {
            Slug = "fp-" + code.ToLowerInvariant(), Name = "Webb " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = profile.Id, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "fp-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor " + code, Classification = Classification.Public, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://www.umea.se/{{code}}"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        // A source deleted beside a live one, and a deleted knowledge base with a live source: their documents are not yet
        // marked deleted (the worker does that later, or never when its job dies).
        var deletedSource = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Borttagen " + code, Classification = Classification.Public, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://www.umea.se/{{code}}/borttagen"]}""", UpdatedAt = DateTimeOffset.UtcNow, DeletedAt = DateTimeOffset.UtcNow,
        };
        var deletedCollection = new Collection
        {
            Slug = "fp-del-" + code.ToLowerInvariant(), Name = "Borttagen " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = profile.Id, UpdatedAt = DateTimeOffset.UtcNow, DeletedAt = DateTimeOffset.UtcNow,
        };
        var sourceOfDeletedCollection = new Source
        {
            CollectionId = deletedCollection.Id, Type = SourceTypes.UrlList, Name = "Sidor " + code, Classification = Classification.Public, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://www.umea.se/{{code}}/kb"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, profile, collection, pipeline, source, deletedSource, deletedCollection, sourceOfDeletedCollection);
        await db.SaveChangesAsync(Ct);

        var now = DateTimeOffset.UtcNow;
        Document NewDocument(string path, string? decision, int daysAgo, params string[] types) => NewDocumentOf(source, path, decision, daysAgo, types);
        Document NewDocumentOf(Source of, string path, string? decision, int daysAgo, params string[] types) => new()
        {
            SourceId = of.Id, Classification = Classification.Public, IdentityKind = "url", CanonicalIdentity = $"https://www.umea.se/{code}/{path}",
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{code}/{path}")), Title = path, Url = $"https://www.umea.se/{code}/{path}",
            PiiDecision = decision, PiiDecidedAt = decision is null ? null : now.AddDays(-daysAgo), PiiDecidedBy = decision is null ? null : "editor-oid",
            PiiFalsePositiveTypes = types.Length == 0 ? null : types,
        };
        var recent = NewDocument("kontakt", PiiDecisions.FalsePositive, 10, PiiTypes.EmailExternal, PiiTypes.Phone);
        var nearEdge = NewDocument("personal", PiiDecisions.FalsePositive, 89, PiiTypes.EmailExternal);
        var older = NewDocument("arkiv", PiiDecisions.FalsePositive, 91, PiiTypes.EmailExternal, PiiTypes.Name);
        var approved = NewDocument("taxor", PiiDecisions.Approved, 5);
        var rejected = NewDocument("ansokan", PiiDecisions.Rejected, 5);
        var deleted = NewDocument("borttagen", PiiDecisions.FalsePositive, 3, PiiTypes.Phone);
        deleted.DeletedAt = now.AddDays(-1);
        // Reopened by a re-flag: the worker cleared the decision and its types.
        var undecided = NewDocument("lista", null, 0);
        var ofDeletedSource = NewDocumentOf(deletedSource, "kalla-kalla", PiiDecisions.FalsePositive, 2, PiiTypes.Phone);
        var ofDeletedCollection = NewDocumentOf(sourceOfDeletedCollection, "kb-sida", PiiDecisions.FalsePositive, 2, PiiTypes.EmailExternal);
        db.AddRange(recent, nearEdge, older, approved, rejected, deleted, undecided, ofDeletedSource, ofDeletedCollection);
        await db.SaveChangesAsync(Ct);
        return new Seed(code, source.Id, collection.Id, recent.Id, nearEdge.Id, older.Id, approved.Id, rejected.Id, deleted.Id, undecided.Id,
            ofDeletedSource.Id, ofDeletedCollection.Id);
    }

    private static Dictionary<string, (int Count, List<JsonElement> Documents)> Types(JsonElement summary) =>
        summary.GetProperty("types").EnumerateArray().ToDictionary(
            t => t.GetProperty("type").GetString()!,
            t => (t.GetProperty("count").GetInt32(), t.GetProperty("documents").EnumerateArray().ToList()));

    [Fact]
    public async Task It_counts_each_type_over_the_90_days_and_leaves_out_other_decisions_older_ones_and_deleted_sources_and_knowledge_bases()
    {
        await using var factory = database.HeaderFactory();
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);
        // Other tests of this database leave false positives behind: count what this seed adds.
        var before = Types(await admin.GetFromJsonAsync<JsonElement>(Url, Ct));
        var seed = await SeedAsync();

        var summary = await admin.GetFromJsonAsync<JsonElement>(Url, Ct);
        summary.GetProperty("days").GetInt32().ShouldBe(90);
        summary.GetProperty("since").GetDateTimeOffset().ShouldBe(DateTimeOffset.UtcNow.AddDays(-90), TimeSpan.FromMinutes(5));
        var after = Types(summary);
        // The types in PiiTypes.All's order, only those with a document.
        after.Keys.ShouldBe(PiiTypes.All.Where(after.ContainsKey));
        after.Values.ShouldAllBe(t => t.Count > 0);

        int Added(string type) => (after.TryGetValue(type, out var a) ? a.Count : 0) - (before.TryGetValue(type, out var b) ? b.Count : 0);
        PiiTypes.All.Select(t => (t, Added(t))).ShouldBe(PiiTypes.All.Select(t => (t, t switch
        {
            PiiTypes.EmailExternal => 2, // the recent one and the one at day 89; not day 91, nor a deleted knowledge base's
            PiiTypes.Phone => 1,         // the recent one; not the deleted document, nor the one of a deleted source
            _ => 0,                      // name only on the older one; approved, rejected and undecided name none
        })));

        List<Guid> Ours(string type) =>
        [
            .. after[type].Documents.Select(d => d.GetProperty("documentId").GetGuid())
                .Where(id => new[]
                {
                    seed.Recent, seed.NearEdge, seed.Older, seed.Approved, seed.Rejected, seed.Deleted, seed.Undecided, seed.OfDeletedSource,
                    seed.OfDeletedCollection,
                }.Contains(id)),
        ];
        // The newest decision first.
        Ours(PiiTypes.EmailExternal).ShouldBe([seed.Recent, seed.NearEdge]);
        Ours(PiiTypes.Phone).ShouldBe([seed.Recent]);

        var document = after[PiiTypes.Phone].Documents.Single(d => d.GetProperty("documentId").GetGuid() == seed.Recent);
        document.GetProperty("title").GetString().ShouldBe("kontakt");
        document.GetProperty("url").GetString().ShouldBe($"https://www.umea.se/{seed.Code}/kontakt");
        document.GetProperty("sourceId").GetGuid().ShouldBe(seed.Source);
        document.GetProperty("sourceName").GetString().ShouldBe("Sidor " + seed.Code);
        document.GetProperty("collectionId").GetGuid().ShouldBe(seed.Collection);
        document.GetProperty("collectionName").GetString().ShouldBe("Webb " + seed.Code);
        document.GetProperty("decidedAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.UtcNow.AddDays(-10), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Every_role_but_platform_admin_gets_403()
    {
        await using var factory = database.HeaderFactory();
        foreach (var role in RagRoles.All.Where(r => r != RagRoles.PlatformAdmin))
        {
            using var user = await AdminDatabaseFixture.UserAsync(factory, role, "1000");
            using var response = await user.GetAsync(Url, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
        }

        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);
        using var allowed = await admin.GetAsync(Url, Ct);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
