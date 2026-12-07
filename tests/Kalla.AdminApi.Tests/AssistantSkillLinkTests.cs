using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Assistants;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// B-88 (tools design §3.5, §3.9, §5.1 layer 3; admin design §4.5, V4, V12, V34): an assistant draft's skill links, checked
/// on save as warnings and on publish as refusals; V12 refuses a seventh 1,000-token body on the RAG path; the links come along
/// on the next draft and on restore; the version and its diff carry them; <c>usesTools</c> is derived.
/// </summary>
[Collection(AdminDatabaseGroup6.Name)]
public sealed class AssistantSkillLinkTests(AdminDatabaseFixture database, AssistantEndpointsTests.Host host) : IClassFixture<AssistantEndpointsTests.Host>
{
    private const string Model = "fors/chat-eu";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static IEnumerable<string> Codes(JsonElement warnings) => warnings.EnumerateArray().Select(w => w.GetProperty("code").GetString()!);

    private sealed record Seed(string Code, Guid Department, Guid Collection, Guid[] Skills, Guid Foreign, Guid Unserved);

    /// <summary>
    /// A department with a live collection, seven skills of its own each served at 1.0.0 with a body of 3,000 characters (1,000
    /// estimated tokens), one of another department not shared with it, and one of its own never served.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        var code = "S" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Skills " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var other = new Department { Id = Guid.CreateVersion7(), Name = "Andra " + code, CostCenterCode = "O" + code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "skl-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.EmbeddingProfiles.Add(created);
            profile = created.Id;
        }

        if (!await db.GatewayModels.AnyAsync(m => m.Name == Model, Ct))
        {
            db.GatewayModels.Add(new GatewayModel { Name = Model, Residencies = ["Eu"], Source = GatewayModelSources.Catalog });
        }

        var collection = new Collection
        {
            Slug = "skl-" + code.ToLowerInvariant(), Name = "Bygglov " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, PublishedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, other, collection);
        await db.SaveChangesAsync(Ct);

        var skills = new List<Guid>();
        for (var i = 1; i <= 7; i++)
        {
            skills.Add(await SkillAsync(db, $"kunskap-{i}-{code.ToLowerInvariant()}", department.Id, new string((char)('a' + i), 3_000)));
        }

        var foreign = await SkillAsync(db, "annan-" + code.ToLowerInvariant(), other.Id, "Annan förvaltnings kunskap.");
        var unserved = await SkillAsync(db, "ny-" + code.ToLowerInvariant(), department.Id, null);
        return new Seed(code, department.Id, collection.Id, [.. skills], foreign, unserved);
    }

    /// <summary>A skill of <paramref name="department"/>, served at 1.0.0 with <paramref name="body"/> (null: no version, never served).</summary>
    internal static async Task<Guid> SkillAsync(Kalla.Infrastructure.Persistence.RagDbContext db, string slug, Guid? department, string? body,
        string classification = Classification.Public)
    {
        var skill = new Skill { Slug = slug, Name = "Skill " + slug, DepartmentId = department, Classification = classification, UpdatedAt = DateTimeOffset.UtcNow };
        db.Add(skill);
        await db.SaveChangesAsync(Ct);
        if (body is null)
        {
            return skill.Id;
        }

        var version = new SkillVersion
        {
            SkillId = skill.Id, VersionLabel = "1.0.0", VersionMajor = 1, VersionMinor = 0, VersionPatch = 0, Description = "Kunskap.", Instructions = body,
            ContentHash = new byte[32], State = SkillVersionStates.Published, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            PublishedAt = DateTimeOffset.UtcNow, PublishedBy = "test",
        };
        db.Add(version);
        await db.SaveChangesAsync(Ct);
        await db.Skills.Where(s => s.Id == skill.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.ServedVersionId, version.Id), Ct);
        return skill.Id;
    }

    [Fact]
    public void A_draft_save_takes_one_link_per_skill_and_keeps_the_links_when_skills_are_absent()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var tool = Guid.NewGuid();
        var draft = new AssistantVersion { Skills = [new SkillLink(first, [])] };

        new DraftRequest().ApplyTo(draft); // a client that does not send skills leaves them as they are
        draft.Skills.ShouldBe([new SkillLink(first, [])]);

        new DraftRequest
        {
            Skills =
            [
                new SkillLinkRequest { SkillId = second, ExcludedToolIds = [tool, tool] },
                new SkillLinkRequest { SkillId = first },
                new SkillLinkRequest { SkillId = second, ExcludedToolIds = [] },
            ],
        }.ApplyTo(draft);

        draft.Skills.ShouldBe([new SkillLink(second, [tool]), new SkillLink(first, [])]);
    }

    [Fact]
    public async Task Skill_links_are_checked_on_save_and_publish_and_V12_refuses_a_seventh_1000_token_body()
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        using var created = await admin.PostAsJsonAsync("/api/assistants", new
        {
            name = "Kunskapshjälpen " + seed.Code, departmentId = seed.Department, classification = "internal", description = "Svarar om bygglov.",
            contactName = "Bygglov", contactEmail = "bygglov@umea.se",
        }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var assistant = await Json(created);
        var id = assistant.GetProperty("id").GetGuid();
        var version = assistant.GetProperty("version").GetString();
        var draftVersion = assistant.GetProperty("draft").GetProperty("version").GetString();

        async Task<JsonElement> SaveAsync(IEnumerable<Guid>? skills)
        {
            using var saved = await admin.PutAsJsonAsync($"/api/assistants/{id}/draft", new
            {
                gatewayModel = Model, systemPrompt = "Svara kort.", collectionLinks = new[] { new { collectionId = seed.Collection, tags = Array.Empty<string>() } },
                skills = skills?.Select(s => new { skillId = s, excludedToolIds = Array.Empty<Guid>() }).ToArray(), version = draftVersion,
            }, Ct);
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
            var body = await Json(saved);
            draftVersion = body.GetProperty("version").GetString();
            return body;
        }

        async Task<HttpResponseMessage> PublishAsync() => await admin.PostAsJsonAsync($"/api/assistants/{id}/publish", new { version, draftVersion }, Ct);

        // An unknown skill, another department's unshared skill and one never served: warnings on save, the first refuses publish.
        var unknown = Guid.NewGuid();
        var warned = await SaveAsync([seed.Skills[0], unknown, seed.Foreign, seed.Unserved]);
        Codes(warned.GetProperty("warnings")).ShouldBe([AdminErrorCodes.VersionLinkMissing.Code, AdminErrorCodes.VersionLinkMissing.Code,
            AdminErrorCodes.SkillNotShared.Code, AdminErrorCodes.GatewayKeyRequired.Code], ignoreOrder: true);
        warned.GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("skillId").GetGuid()).ShouldBe([seed.Skills[0], unknown, seed.Foreign, seed.Unserved]);
        using (var refused = await PublishAsync())
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(refused)).GetProperty("code").GetString().ShouldBe(AdminErrorCodes.VersionLinkMissing.Code);
        }

        // Seven bodies of 1,000 estimated tokens: 7,000 > 6,000 on the RAG path (V12), a warning on save and the refusal on publish.
        warned = await SaveAsync(seed.Skills);
        Codes(warned.GetProperty("warnings")).ShouldBe([AdminErrorCodes.SkillBodiesTooLong.Code, AdminErrorCodes.GatewayKeyRequired.Code], ignoreOrder: true);
        using (var refused = await PublishAsync())
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            var problem = await Json(refused);
            problem.GetProperty("code").GetString().ShouldBe(AdminErrorCodes.SkillBodiesTooLong.Code);
            problem.GetProperty("params").GetProperty("tokens").GetString().ShouldBe("7000");
        }

        // Six fit exactly (6,000) and publish; the published version names its skills, and uses no tools.
        await SaveAsync(seed.Skills[..6]);
        using (var published = await PublishAsync())
        {
            published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync(Ct));
            var body = await Json(published);
            body.GetProperty("usesTools").GetBoolean().ShouldBeFalse();
            version = body.GetProperty("version").GetString();
        }

        var first = await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/1", Ct);
        first.GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("skillId").GetGuid()).ShouldBe(seed.Skills[..6]);

        // The first edit after a publish copies the links; a save without skills keeps them; the diff names the removed one.
        draftVersion = null;
        var next = await SaveAsync(null);
        next.GetProperty("skills").GetArrayLength().ShouldBe(6);
        await SaveAsync(seed.Skills[..5]);
        var diff = await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/1/diff?against=draft", Ct);
        var removed = diff.GetProperty("skillsRemoved").EnumerateArray().ShouldHaveSingleItem();
        removed.GetProperty("skillId").GetGuid().ShouldBe(seed.Skills[5]);
        removed.GetProperty("name").GetString().ShouldStartWith("Skill kunskap-6-");
        diff.GetProperty("changed").GetBoolean().ShouldBeTrue();
        using (var published = await PublishAsync())
        {
            published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync(Ct));
            version = (await Json(published)).GetProperty("version").GetString();
        }

        // Restoring version 1 brings its links back (never a skill version: the served one applies, tools design §3.5).
        using (var restored = await admin.PostAsJsonAsync($"/api/assistants/{id}/versions/1/restore", new { version }, Ct))
        {
            restored.StatusCode.ShouldBe(HttpStatusCode.OK, await restored.Content.ReadAsStringAsync(Ct));
        }

        (await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/3", Ct)).GetProperty("skills").GetArrayLength().ShouldBe(6);
    }
}
