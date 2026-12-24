using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Sources;
using Kalla.TestKit;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.Sources;
using SourceTypes = Kalla.Domain.Entities.SourceTypes;

namespace Kalla.AdminApi.Tests;

/// <summary>The admin host on a clock of its own, a little ahead of the real one, which a test moves to an approval's dates.</summary>
public sealed class ApprovalAdminHost(AdminDatabaseFixture database) : AdminHost(database)
{
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory("kalla-admin-approval-");

    protected override WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> host)
    {
        File.WriteAllText(Path.Combine(_files.FullName, "rag-blob-internal"), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + "\n");
        return host.WithWebHostBuilder(web =>
        {
            web.UseSetting("BlobStore:Root", Path.Combine(_files.FullName, "blobs"));
            web.UseSetting("KeyProvider:Directory", _files.FullName);
            web.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
        });
    }

    protected override ValueTask CleanupAsync()
    {
        _files.Delete(recursive: true);
        return default;
    }
}

/// <summary>
/// The approval of a closed source's connection through the API (Decisions "Sources that need a sign-in"): who gives and ends it, what takes a
/// new one, its dates, the sources that would stop, the hosts nobody else may add, check or preview, what Home says, and the ways around each.
/// </summary>
[Collection(AdminDatabaseGroup6.Name)]
public sealed class SourceApprovalTests(AdminDatabaseFixture database, ApprovalAdminHost host) : IClassFixture<ApprovalAdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Today => StockholmTime.DayOf(host.Clock.GetUtcNow()).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Two departments; the first owns a closed source at <c>staff-{n}.example</c>, the second an open one in a public knowledge base.</summary>
    private sealed record Seed(string N, string Code, string OtherCode, Guid Department, Guid Collection, Guid Source, Guid Other, Guid OtherCollection, Guid Pipeline)
    {
        public string Host => $"staff-{N}.example";
        public string Path => $"/api/sources/{Source}";
        public string OtherPath => $"/api/sources/{Other}";
    }

    private async Task<Seed> SeedAsync(bool closed = true, string? otherSettings = null, string otherLevel = Classification.Public)
    {
        var n = Guid.NewGuid().ToString("N")[..10];
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        var departments = new[] { "Personal", "Teknik" }.Select(name => new Department
        {
            Id = Guid.CreateVersion7(), Name = $"{name} {n}", CostCenterCode = $"{name[0]}{n}", SyncedAt = DateTimeOffset.UtcNow,
        }).ToArray();
        var pipeline = new Pipeline { Name = "approval-" + n, TemplateId = "website", UpdatedAt = DateTimeOffset.UtcNow };
        var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
        db.AddRange(pipeline, version);
        await db.SaveChangesAsync(Ct);
        pipeline.PublishedVersionId = version.Id;
        Collection NewCollection(string name, int department, string level) => new()
        {
            Slug = $"{name}-{n}", Name = $"{name} {n}", DepartmentId = departments[department].Id, Classification = level, EmbeddingProfileId = profile,
            SharedWith = CollectionSharingLevels.Municipality, PublishedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var (own, open) = (NewCollection("intra", 0, Classification.Internal), NewCollection("webb", 1, otherLevel));
        Source NewSource(Collection collection, string name, string settings) => new()
        {
            CollectionId = collection.Id, Type = SourceTypes.Crawl, Name = name, Classification = collection.Classification, UpdatedAt = DateTimeOffset.UtcNow, Settings = settings,
            PipelineId = pipeline.Id, CreatedAt = host.Clock.GetUtcNow(),
        };
        var source = NewSource(own, "Staff pages " + n, $$"""{"startUrls":["https://staff-{{n}}.example/"]}""");
        var other = NewSource(open, "Web pages " + n, (otherSettings ?? """{"startUrls":["https://open-N.example/"]}""").Replace("-N.", $"-{n}.", StringComparison.Ordinal));
        db.AddRange(departments[0], departments[1], own, open, source, other);
        await db.SaveChangesAsync(Ct);
        var seed = new Seed(n, departments[0].CostCenterCode, departments[1].CostCenterCode, departments[0].Id, own.Id, source.Id, other.Id, open.Id, pipeline.Id);
        if (closed)
        {
            using var admin = await AdminAsync(seed);
            await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/close", new
            {
                closed = new { readers = "everyone", everyoneGetsAnswers = true, ownerAgreed = true, ownerAgreedBy = "Web team", ownerAgreedOn = Today },
                version = await VersionAsync(admin, seed.Path),
            }, Ct));
        }

        return seed;
    }

    private Task<HttpClient> UserAsync(string role, string? code = null) => AdminDatabaseFixture.UserAsync(host.Factory, role, code ?? "");

    private Task<HttpClient> AdminAsync(Seed seed) => UserAsync(RagRoles.DepartmentAdmin, seed.Code);

    /// <summary>Another person than the one <see cref="UserAsync"/> signs in, whatever their roles.</summary>
    private async Task<HttpClient> PlatformAsync()
    {
        var client = host.Factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.RoleHeader, RagRoles.PlatformAdmin);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.SubjectHeader, "platform-user");
        return await client.WithXsrfTokenAsync();
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path) => await client.GetFromJsonAsync<JsonElement>(path, Ct);

    private static async Task<string> VersionAsync(HttpClient client, string path) => (await GetAsync(client, path)).GetProperty("version").GetString()!;

    private async Task<HttpResponseMessage> ApproveAsync(HttpClient client, Seed seed, string? token = null, string? version = null, bool @checked = true, object? agreedOn = null, string agreedBy = "Web team") =>
        await client.PostAsJsonAsync($"{seed.Path}/approval",
            new { version = version ?? await RowVersionAsync(seed.Source), @checked, ownerAgreedBy = agreedBy, ownerAgreedOn = agreedOn ?? Today, conflictToken = token }, Ct);

    private async Task<HttpResponseMessage> EndAsync(HttpClient client, Seed seed, bool? withhold = null) =>
        await client.PostAsJsonAsync($"{seed.Path}/approval/end", new { version = await RowVersionAsync(seed.Source), withhold = withhold ?? false }, Ct);

    private async Task<HttpResponseMessage> WithholdAsync(HttpClient client, Seed seed) =>
        await client.PostAsJsonAsync($"{seed.Path}/approval/withhold", new { version = await RowVersionAsync(seed.Source) }, Ct);

    private async Task<string> RowVersionAsync(Guid id) => (await RowAsync(id)).Version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<Source> RowAsync(Guid id)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.Sources.AsNoTracking().SingleAsync(s => s.Id == id, Ct);
    }

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        using (response)
        {
            response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }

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

    private async Task<List<AuditLogEntry>> AuditAsync(Guid id, string action)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.AuditLog.AsNoTracking().Where(a => a.EntityId == id.ToString() && a.Action == action).OrderBy(a => a.Id).ToListAsync(Ct);
    }

    private static JsonElement ApprovalOf(JsonElement source) => source.GetProperty("closed").GetProperty("approval");

    private static string? State(JsonElement source) => ApprovalOf(source).GetProperty("state").GetString();

    private static async Task<HttpResponseMessage> SaveAsync(HttpClient client, string path, object settings)
    {
        using var asked = await client.PostAsJsonAsync($"{path}/impact", new { settings }, Ct);
        var token = asked.IsSuccessStatusCode ? (await asked.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("impactToken").GetString() : null;
        var now = await GetAsync(client, path);
        return await client.PutAsJsonAsync(path, new
        {
            name = now.GetProperty("name").GetString(), classification = now.GetProperty("classification").GetString(), settings, version = now.GetProperty("version").GetString(), impactToken = token,
        }, Ct);
    }

    private async Task<List<JsonElement>> HomeAsync(HttpClient client, string kind, Guid source) =>
    [
        .. (await GetAsync(client, "/api/overview")).GetProperty("attention").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == kind && i.GetProperty("objectId").ValueKind == JsonValueKind.String && i.GetProperty("objectId").GetGuid() == source),
    ];

    [Fact]
    public async Task A_closed_source_waits_until_a_platform_admin_approves_it_for_twelve_months()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();

        var source = await GetAsync(admin, seed.Path);
        State(source).ShouldBe(SourceApprovalStates.Waiting);
        source.GetProperty("nextRunAt").ValueKind.ShouldBe(JsonValueKind.Null);
        await RefusedAsync(await admin.PostAsync($"{seed.Path}/sync", null, Ct), AdminErrorCodes.ClosedNotApproved);
        await RefusedAsync(await platform.PostAsync($"{seed.Path}/retry-failed", null, Ct), AdminErrorCodes.ClosedNotApproved);
        await RefusedAsync(await EndAsync(platform, seed), AdminErrorCodes.ClosedNotApproved);
        foreach (var who in new[] { admin, platform })
        {
            (await HomeAsync(who, AttentionKinds.ClosedWaiting, seed.Source)).ShouldHaveSingleItem().GetProperty("details").GetProperty("state").GetString()
                .ShouldBe(SourceApprovalStates.Waiting);
        }

        var review = await GetAsync(platform, $"{seed.Path}/approval");
        review.GetProperty("hosts").EnumerateArray().Select(h => h.GetString()).ShouldBe([seed.Host]);
        (review.GetProperty("method").GetString(), review.GetProperty("ownerAgreedBy").GetString(), review.GetProperty("own").GetBoolean(), review.GetProperty("conflicts").GetArrayLength())
            .ShouldBe((SourceMethods.ServerAddress, "Web team", false, 0));

        var now = host.Clock.GetUtcNow();
        var approved = await OkAsync(await ApproveAsync(platform, seed, agreedBy: " Web team, on the phone "));
        State(approved).ShouldBe(SourceApprovalStates.Approved);
        ApprovalOf(approved).GetProperty("until").GetDateTimeOffset().ShouldBe(now.AddMonths(12), TimeSpan.FromMilliseconds(1));
        approved.GetProperty("closed").GetProperty("ownerAgreedBy").GetString().ShouldBe("Web team, on the phone");
        approved.GetProperty("nextRunAt").ValueKind.ShouldNotBe(JsonValueKind.Null);
        (await HomeAsync(admin, AttentionKinds.ClosedWaiting, seed.Source)).ShouldBeEmpty();
        await OkAsync(await admin.PostAsync($"{seed.Path}/sync", null, Ct));

        var entry = (await AuditAsync(seed.Source, SourceApprovals.ApproveAction)).ShouldHaveSingleItem();
        (entry.DepartmentId, entry.ActorRoles!.Contains(RagRoles.PlatformAdmin, StringComparison.Ordinal)).ShouldBe(((Guid?)seed.Department, true));
        entry.Details!.ShouldContain(seed.Host);
        entry.Details!.ShouldContain("\"own\": false");
    }

    [Fact]
    public async Task Only_a_platform_admin_sees_what_an_approval_covers_gives_it_and_ends_it()
    {
        var seed = await SeedAsync();
        foreach (var role in RagRoles.All.Where(r => r != RagRoles.PlatformAdmin))
        {
            foreach (var code in new[] { seed.Code, seed.OtherCode })
            {
                using var user = await UserAsync(role, code);
                (await user.GetAsync($"{seed.Path}/approval", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
                (await ApproveAsync(user, seed)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
                (await EndAsync(user, seed)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
                (await WithholdAsync(user, seed)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
            }
        }

        var row = await RowAsync(seed.Source);
        (row.ApprovedAt, row.WithheldAt).ShouldBe((null, null));
        using var platform = await PlatformAsync();
        await RefusedAsync(await platform.GetAsync($"{seed.OtherPath}/approval", Ct), AdminErrorCodes.SourceNotClosed);
        await RefusedAsync(await platform.PostAsJsonAsync($"{seed.OtherPath}/approval/withhold", new { version = await RowVersionAsync(seed.Other) }, Ct), AdminErrorCodes.SourceNotClosed);
        (await platform.GetAsync($"/api/sources/{Guid.NewGuid()}/approval", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Everyone who can read the source sees where the approval stands, and by whom.
        await OkAsync(await ApproveAsync(platform, seed));
        using var viewer = await UserAsync(RagRoles.Viewer, seed.Code);
        ApprovalOf(await GetAsync(viewer, seed.Path)).GetProperty("approvedBy").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task An_approval_takes_the_check_the_owners_consent_and_the_source_as_it_was_read()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();

        await RefusedAsync(await ApproveAsync(platform, seed, @checked: false), AdminErrorCodes.ClosedNotConfirmed, "checked");
        await RefusedAsync(await ApproveAsync(platform, seed, agreedBy: " "), AdminErrorCodes.InvalidValue, "ownerAgreedBy");
        await RefusedAsync(await ApproveAsync(platform, seed, agreedOn: "2999-01-01"), AdminErrorCodes.InvalidValue, "ownerAgreedOn");
        var version = await RowVersionAsync(seed.Source);
        await OkAsync(await SaveAsync(admin, seed.Path, new { startUrls = new[] { $"https://{seed.Host}/", $"https://pay-{seed.N}.example/" } }));
        await RefusedAsync(await ApproveAsync(platform, seed, version: version), AdminErrorCodes.ConcurrentChange);
        (await RowAsync(seed.Source)).ReservedHosts.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_approval_by_whoever_marked_the_source_is_their_own_and_says_so()
    {
        var seed = await SeedAsync(closed: false);
        using var platform = await PlatformAsync();
        await OkAsync(await platform.PostAsJsonAsync($"{seed.Path}/close", new
        {
            closed = new { readers = "everyone", everyoneGetsAnswers = true, ownerAgreed = true, ownerAgreedBy = "Web team", ownerAgreedOn = Today },
            version = await RowVersionAsync(seed.Source),
        }, Ct));

        (await GetAsync(platform, $"{seed.Path}/approval")).GetProperty("own").GetBoolean().ShouldBeTrue();
        ApprovalOf(await OkAsync(await ApproveAsync(platform, seed))).GetProperty("own").GetBoolean().ShouldBeTrue();
        (await AuditAsync(seed.Source, SourceApprovals.ApproveAction)).ShouldHaveSingleItem().Details!.ShouldContain("\"own\": true");
    }

    [Fact]
    public async Task Another_host_takes_a_new_approval_and_one_taken_out_does_not_but_coming_back_does()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var editor = await UserAsync(RagRoles.Editor, seed.Code);
        using var platform = await PlatformAsync();
        var pay = $"pay-{seed.N}.example";
        object With(params string[] hosts) => new { startUrls = hosts.Select(h => $"https://{h}/").ToArray() };
        await OkAsync(await ApproveAsync(platform, seed));

        // However the settings name it: the source waits as a whole, and its content goes on answering.
        object[] wider = [With(seed.Host, pay), new { startUrls = new[] { $"https://{seed.Host}/" }, extraHosts = new[] { pay } }, new { startUrls = new[] { $"https://{seed.Host}/" }, include = new[] { $"{pay}/**" } }];
        foreach (var settings in wider)
        {
            var changed = await OkAsync(await SaveAsync(admin, seed.Path, settings));
            State(changed).ShouldBe(SourceApprovalStates.Changed);
            ApprovalOf(changed).GetProperty("newHosts").EnumerateArray().Select(h => h.GetString()).ShouldBe([pay]);
            await RefusedAsync(await admin.PostAsync($"{seed.Path}/sync", null, Ct), AdminErrorCodes.ClosedNotApproved);
            (await HomeAsync(admin, AttentionKinds.ClosedWaiting, seed.Source)).ShouldHaveSingleItem().GetProperty("details").GetProperty("state").GetString().ShouldBe(SourceApprovalStates.Changed);
            // Taken back, by an editor: the approval it had still covers it.
            State(await OkAsync(await SaveAsync(editor, seed.Path, With(seed.Host)))).ShouldBe(SourceApprovalStates.Approved);
        }

        // Approved with both. One out is as before; the host stays the source's, and a new approval lets it in again.
        await OkAsync(await SaveAsync(admin, seed.Path, With(seed.Host, pay)));
        State(await OkAsync(await ApproveAsync(platform, seed))).ShouldBe(SourceApprovalStates.Approved);
        State(await OkAsync(await SaveAsync(editor, seed.Path, With(seed.Host)))).ShouldBe(SourceApprovalStates.Approved);
        var row = await RowAsync(seed.Source);
        (string.Join(',', row.ApprovedHosts), string.Join(',', row.ReservedHosts)).ShouldBe((seed.Host, $"{pay},{seed.Host}"));
        State(await OkAsync(await SaveAsync(admin, seed.Path, With(seed.Host, pay)))).ShouldBe(SourceApprovalStates.Changed);

        // Straight in the table, past every page: the approval is compared with what the row says.
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.Database.ExecuteSqlAsync($$"""UPDATE config."Sources" SET "Settings" = jsonb_build_object('startUrls', jsonb_build_array('https://other.example/')) WHERE "Id" = {{seed.Source}}""", Ct);
        State(await GetAsync(admin, seed.Path)).ShouldBe(SourceApprovalStates.Changed);
    }

    [Fact]
    public async Task An_ended_approval_is_as_one_that_ran_out_from_that_moment_and_a_new_one_lasts_twelve_months_again()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        await OkAsync(await ApproveAsync(platform, seed));

        var now = host.Clock.GetUtcNow();
        var ended = await OkAsync(await EndAsync(platform, seed));
        State(ended).ShouldBe(SourceApprovalStates.Ended);
        ApprovalOf(ended).GetProperty("until").GetDateTimeOffset().ShouldBe(now, TimeSpan.FromMilliseconds(1));
        ApprovalOf(ended).GetProperty("withheldFrom").GetDateTimeOffset().ShouldBe(now.AddDays(90), TimeSpan.FromMilliseconds(1));
        ApprovalOf(ended).GetProperty("endedBy").GetString().ShouldNotBeNullOrEmpty();
        await RefusedAsync(await admin.PostAsync($"{seed.Path}/sync", null, Ct), AdminErrorCodes.ClosedNotApproved);
        await RefusedAsync(await EndAsync(platform, seed), AdminErrorCodes.ClosedNotApproved);
        (await HomeAsync(admin, AttentionKinds.ClosedEnded, seed.Source)).ShouldHaveSingleItem();
        (await AuditAsync(seed.Source, SourceApprovals.EndAction)).ShouldHaveSingleItem().DepartmentId.ShouldBe(seed.Department);

        var renewed = await OkAsync(await ApproveAsync(platform, seed));
        (State(renewed), ApprovalOf(renewed).GetProperty("endedAt").ValueKind).ShouldBe((SourceApprovalStates.Approved, JsonValueKind.Null));
    }

    [Fact]
    public async Task Home_reminds_thirty_days_before_the_end_and_says_what_the_end_does_on_each_day()
    {
        var seed = await SeedAsync();
        var start = host.Clock.GetUtcNow();
        using (var platform = await PlatformAsync())
        {
            await OkAsync(await ApproveAsync(platform, seed));
        }

        var until = start.AddMonths(12);
        async Task<string?> KindAsync(DateTimeOffset at, string role = RagRoles.DepartmentAdmin)
        {
            host.Clock.SetUtcNow(at);
            using var user = role == RagRoles.PlatformAdmin ? await PlatformAsync() : await UserAsync(role, seed.Code);
            var found = new List<string>();
            foreach (var kind in new[] { AttentionKinds.ClosedWaiting, AttentionKinds.ClosedEnding, AttentionKinds.ClosedEnded })
            {
                found.AddRange((await HomeAsync(user, kind, seed.Source)).Select(i => $"{kind} {i.GetProperty("details").GetProperty("state").GetString()}"));
            }

            return found.SingleOrDefault();
        }

        (await KindAsync(until.AddDays(-30).AddMinutes(-1))).ShouldBeNull();
        (await KindAsync(until.AddDays(-30).AddMinutes(1))).ShouldBe("closed_ending approved");
        (await KindAsync(until.AddMinutes(-1), RagRoles.PlatformAdmin)).ShouldBe("closed_ending approved");
        (await KindAsync(until.AddMinutes(-1), RagRoles.Editor)).ShouldBeNull(); // whoever can neither ask nor give is not told to
        (await KindAsync(until.AddMinutes(1))).ShouldBe("closed_ended ended");
        var document = await PageAsync(seed.Source, Classification.Internal, $"https://{seed.Host}/a");
        Task<HttpResponseMessage> ShownAsync(HttpClient who) => who.PostAsJsonAsync($"/api/pipelines/{seed.Pipeline}/preview",
            new { collectionId = seed.Collection, sourceId = seed.Source, documentIds = new[] { document } }, Ct);
        using var admin = await AdminAsync(seed);
        (await admin.GetAsync($"/api/documents/{document}/chunks", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await OkAsync(await ShownAsync(admin), HttpStatusCode.Accepted);

        // Out of the answers, its text is not shown here either.
        (await KindAsync(until.AddDays(90).AddMinutes(1), RagRoles.PlatformAdmin)).ShouldBe("closed_ended withheld");
        State(await GetAsync(admin, seed.Path)).ShouldBe(SourceApprovalStates.Withheld);
        await RefusedAsync(await admin.GetAsync($"/api/documents/{document}/chunks", Ct), AdminErrorCodes.ClosedWithheld);
        await RefusedAsync(await ShownAsync(admin), AdminErrorCodes.ClosedWithheld);
    }

    [Fact]
    public async Task A_source_that_nobody_approves_answers_for_ninety_days_after_the_mark_and_says_the_day_from_the_start()
    {
        var seed = await SeedAsync();
        using (var admin = await AdminAsync(seed))
        {
            var waiting = ApprovalOf(await GetAsync(admin, seed.Path));
            var day = (await RowAsync(seed.Source)).ClosedAt!.Value.AddDays(90);
            waiting.GetProperty("withheldFrom").GetDateTimeOffset().ShouldBe(day);
            var home = (await HomeAsync(admin, AttentionKinds.ClosedWaiting, seed.Source)).ShouldHaveSingleItem().GetProperty("details");
            DateTimeOffset.Parse(home.GetProperty("withheldFrom").GetString()!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(day);

            host.Clock.SetUtcNow(day.AddTicks(-1));
        }

        using var later = await AdminAsync(seed);
        State(await GetAsync(later, seed.Path)).ShouldBe(SourceApprovalStates.Waiting);
        host.Clock.Advance(TimeSpan.FromTicks(1));
        State(await GetAsync(later, seed.Path)).ShouldBe(SourceApprovalStates.Withheld);
        // Still a source that waits for its first approval, which brings the content back.
        (await HomeAsync(later, AttentionKinds.ClosedWaiting, seed.Source)).ShouldHaveSingleItem().GetProperty("details").GetProperty("state").GetString()
            .ShouldBe(SourceApprovalStates.Withheld);
        using var platform = await PlatformAsync();
        State(await OkAsync(await ApproveAsync(platform, seed))).ShouldBe(SourceApprovalStates.Approved);
    }

    [Theory]
    [InlineData("ending")] // chosen where the approval is ended
    [InlineData("ended")] // afterwards, within the 90 days
    [InlineData("run out")]
    [InlineData("waiting")] // never approved
    public async Task A_platform_admin_takes_the_pages_out_of_the_answers_at_once_and_only_a_new_approval_brings_them_back(string when)
    {
        var seed = await SeedAsync();
        var document = await PageAsync(seed.Source, Classification.Internal, $"https://{seed.Host}/a");
        if (when == "run out")
        {
            using var early = await PlatformAsync();
            await OkAsync(await ApproveAsync(early, seed));
            host.Clock.Advance(TimeSpan.FromDays(370));
        }

        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        if (when is "ending" or "ended")
        {
            await OkAsync(await ApproveAsync(platform, seed));
            await RefusedAsync(await WithholdAsync(platform, seed), AdminErrorCodes.ClosedApprovalInForce);
        }

        if (when == "ended")
        {
            // Not chosen: the 90 days hold.
            var ended = ApprovalOf(await OkAsync(await EndAsync(platform, seed)));
            (ended.GetProperty("state").GetString(), ended.GetProperty("withheldAt").ValueKind).ShouldBe((SourceApprovalStates.Ended, JsonValueKind.Null));
            host.Clock.Advance(TimeSpan.FromDays(2));
        }

        await RefusedAsync(await platform.PostAsJsonAsync($"{seed.Path}/approval/{(when == "ending" ? "end" : "withhold")}", new { version = "1" }, Ct), AdminErrorCodes.ConcurrentChange);
        (await admin.GetAsync($"/api/documents/{document}/chunks", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var now = host.Clock.GetUtcNow();
        var taken = ApprovalOf(await OkAsync(when == "ending" ? await EndAsync(platform, seed, withhold: true) : await WithholdAsync(platform, seed)));
        taken.GetProperty("state").GetString().ShouldBe(SourceApprovalStates.Withheld);
        foreach (var date in new[] { "withheldFrom", "withheldAt" })
        {
            taken.GetProperty(date).GetDateTimeOffset().ShouldBe(now, TimeSpan.FromMilliseconds(1));
        }

        taken.GetProperty("withheldBy").GetString().ShouldBe("platform-user");
        await RefusedAsync(await admin.GetAsync($"/api/documents/{document}/chunks", Ct), AdminErrorCodes.ClosedWithheld);
        var home = (await HomeAsync(admin, when == "waiting" ? AttentionKinds.ClosedWaiting : AttentionKinds.ClosedEnded, seed.Source)).ShouldHaveSingleItem().GetProperty("details");
        home.GetProperty("state").GetString().ShouldBe(SourceApprovalStates.Withheld);
        DateTimeOffset.Parse(home.GetProperty("withheldFrom").GetString()!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(now, TimeSpan.FromMilliseconds(1));
        var audit = (await AuditAsync(seed.Source, when == "ending" ? SourceApprovals.EndAction : SourceApprovals.WithholdAction)).ShouldHaveSingleItem();
        (audit.DepartmentId, audit.Details!.Contains("\"withheldBy\": \"platform-user\"", StringComparison.Ordinal)).ShouldBe(((Guid?)seed.Department, true));

        // Not a second time, and nothing that isn't an approval takes it back: not an edit, a pause, or the end once more.
        await RefusedAsync(await WithholdAsync(platform, seed), AdminErrorCodes.ClosedWithheld);
        await RefusedAsync(await EndAsync(platform, seed), AdminErrorCodes.ClosedNotApproved);
        await OkAsync(await SaveAsync(admin, seed.Path, new { startUrls = new[] { $"https://{seed.Host}/x" } }));
        await OkAsync(await admin.PostAsJsonAsync($"{seed.Path}/pause", new { version = await RowVersionAsync(seed.Source) }, Ct));
        State(await GetAsync(admin, seed.Path)).ShouldBe(SourceApprovalStates.Withheld);

        var back = ApprovalOf(await OkAsync(await ApproveAsync(platform, seed)));
        (back.GetProperty("state").GetString(), back.GetProperty("withheldAt").ValueKind).ShouldBe((SourceApprovalStates.Approved, JsonValueKind.Null));
        back.GetProperty("withheldFrom").GetDateTimeOffset().ShouldBe(back.GetProperty("until").GetDateTimeOffset().AddDays(90));
        (await admin.GetAsync($"/api/documents/{document}/chunks", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Nothing_made_from_the_pages_is_shown_while_they_are_out_of_the_answers()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var viewer = await UserAsync(RagRoles.Viewer, seed.Code);
        using var platform = await PlatformAsync();
        var document = await PageAsync(seed.Source, Classification.Internal, $"https://{seed.Host}/a");
        var set = new EvaluationSet { CollectionId = seed.Collection, Classification = Classification.Internal, CreatedAt = host.Clock.GetUtcNow() };
        EvaluationQuestion Question(string layer, string question, params Guid[] expected) => new()
        {
            SetId = set.Id, Classification = Classification.Internal, Layer = layer, Question = question, ExpectedAnswer = "Svaret: " + question, ExpectedDocumentIds = expected,
        };
        var generated = Question(EvaluationLayers.Generated, "Vad kostar hemligheten?", document);
        var written = Question(EvaluationLayers.Human, "Egen fråga om sidan?", document);
        var purged = Question(EvaluationLayers.Generated, "Om en gallrad sida?", Guid.NewGuid());
        var elsewhere = Question(EvaluationLayers.Human, "Fråga utan dokument?");
        var assistant = new Assistant
        {
            Slug = "withheld-" + seed.N, Name = "Withheld " + seed.N, DepartmentId = seed.Department, Classification = Classification.Internal, UpdatedAt = host.Clock.GetUtcNow(),
        };
        var version = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "m", SystemPrompt = "Svara.", CollectionLinks = [CollectionLink.Whole(seed.Collection)],
            CreatedAt = host.Clock.GetUtcNow(), UpdatedAt = host.Clock.GetUtcNow(),
        };
        EvaluationRun Run(string kind, Guid? ofSet = null, Guid? subject = null) => new()
        {
            LinkedCollectionIds = subject is null ? null : [seed.Collection],
            SetId = ofSet, Classification = Classification.Internal, Kind = kind, SubjectId = subject, SubjectVersion = subject is null ? null : 1, StartedAt = host.Clock.GetUtcNow(), FinishedAt = host.Clock.GetUtcNow(),
        };
        var (nightly, tests, testsLater) = (Run(EvaluationRunKinds.Nightly, set.Id), Run(EvaluationRunKinds.AssistantTests, subject: assistant.Id), Run(EvaluationRunKinds.AssistantTests, subject: assistant.Id));
        var (unknown, elsewhereRun) = (Run(EvaluationRunKinds.AssistantTests, subject: assistant.Id), Run(EvaluationRunKinds.AssistantTests, subject: assistant.Id));
        (unknown.LinkedCollectionIds, elsewhereRun.LinkedCollectionIds) = (null, [seed.OtherCollection]);
        testsLater.StartedAt = testsLater.FinishedAt!.Value.AddHours(1);
        testsLater.FinishedAt = testsLater.StartedAt;
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            db.AddRange(set, generated, written, purged, elsewhere, assistant, version, nightly, tests, testsLater, unknown, elsewhereRun);
            await db.SaveChangesAsync(Ct);
            db.AddRange(new[] { generated, written, elsewhere }.Select(q => new EvaluationResult { RunId = nightly.Id, QuestionId = q.Id, Classification = Classification.Internal, Hit = true }));
            db.AddRange(new[] { tests, testsLater, unknown, elsewhereRun }.Select(r => new EvaluationResult
            {
                RunId = r.Id, QuestionId = Guid.NewGuid(), Classification = Classification.Internal, Question = "Vad kostar det?", Answer = "hemligt svar", JudgeNote = "hemlig not", Verdict = TestVerdicts.Pass,
            }));
            await db.SaveChangesAsync(Ct);
        }

        var preview = (await OkAsync(await admin.PostAsJsonAsync($"/api/pipelines/{seed.Pipeline}/preview",
            new { collectionId = seed.Collection, sourceId = seed.Source, documentIds = new[] { document } }, Ct), HttpStatusCode.Accepted)).GetProperty("jobId").GetGuid();
        await FinishAsync(preview);
        var evaluation = $"/api/collections/{seed.Collection}/evaluation";
        async Task<Dictionary<Guid, (string? Question, string? Answer, bool Withheld)>> QuestionsAsync(string search = "") =>
            (await GetAsync(viewer, $"{evaluation}/questions{search}")).GetProperty("items").EnumerateArray().ToDictionary(q => q.GetProperty("id").GetGuid(),
                q => (q.GetProperty("question").GetString(), q.GetProperty("expectedAnswer").GetString(), q.GetProperty("withheld").GetBoolean()));
        async Task<List<string?>> ResultsAsync() => [.. (await GetAsync(viewer, $"/api/evaluation-runs/{nightly.Id}/results")).EnumerateArray().Select(r => r.GetProperty("question").GetString())];
        async Task<JsonElement> TestAsync(EvaluationRun run) => (await GetAsync(viewer, $"/api/assistants/{assistant.Id}/test-runs/{run.Id}")).GetProperty("results")[0];
        async Task<HttpStatusCode> PiiAsync() => (await admin.PostAsync($"/api/documents/{document}/pii-preview", null, Ct)).StatusCode;
        Task<HttpResponseMessage> EditAsync(EvaluationQuestion q) => admin.PutAsJsonAsync($"{evaluation}/questions/{q.Id}", new { question = q.Question, expectedAnswer = "x", expectedDocumentIds = q.ExpectedDocumentIds }, Ct);
        async Task<List<Guid>> AskedAsync()
        {
            await using var db = TestPostgres.Context(database.Connection(null));
            return [.. (await Assistants.AnswerEvaluationService.QuestionsAsync(db, version, 10, host.Clock.GetUtcNow(), Ct)).Select(q => q.Id)];
        }

        async Task ShownAsync()
        {
            var questions = await QuestionsAsync();
            questions[generated.Id].ShouldBe((generated.Question, generated.ExpectedAnswer, false));
            questions[written.Id].ShouldBe((written.Question, written.ExpectedAnswer, false));
            questions[purged.Id].ShouldBe((purged.Question, purged.ExpectedAnswer, false), "an ordinary page that is gone takes no text with it");
            (await QuestionsAsync("?q=hemligheten")).Keys.ShouldBe([generated.Id]);
            (await ResultsAsync()).ShouldBe([written.Question, elsewhere.Question, generated.Question], ignoreOrder: true);
            (await TestAsync(tests)).GetProperty("answer").GetString().ShouldBe("hemligt svar");
            (await PiiAsync()).ShouldBe(HttpStatusCode.OK);
            await OkAsync(await admin.GetAsync($"/api/jobs/{preview}", Ct));
            (await admin.GetStringAsync($"/api/previews/{preview}/documents/0/stages/parse/output", Ct)).ShouldBe("hemlig text");
            (await AskedAsync()).ShouldContain(generated.Id);
        }

        await GiveSetAsync(document, seed);
        await ShownAsync();
        await OkAsync(await WithholdAsync(platform, seed));

        var held = await QuestionsAsync();
        held[generated.Id].ShouldBe((null, null, true));
        held[written.Id].ShouldBe((written.Question, null, true)); // the person's own question, without what the page says
        held[elsewhere.Id].ShouldBe((elsewhere.Question, elsewhere.ExpectedAnswer, false));
        (await QuestionsAsync("?q=hemligheten")).ShouldBeEmpty("a search doesn't tell of a text that isn't shown");
        (await QuestionsAsync("?q=gallrad")).Keys.ShouldBe([purged.Id]);
        (await QuestionsAsync("?q=Egen")).Keys.ShouldBe([written.Id]);
        (await ResultsAsync()).ShouldBe([written.Question, elsewhere.Question, null], ignoreOrder: true);
        await RefusedAsync(await EditAsync(written), AdminErrorCodes.ClosedWithheld);
        var result = await TestAsync(tests);
        (result.GetProperty("answer").ValueKind, result.GetProperty("judgeNote").ValueKind, result.GetProperty("withheld").GetBoolean(), result.GetProperty("question").GetString())
            .ShouldBe((JsonValueKind.Null, JsonValueKind.Null, true, "Vad kostar det?"));
        (await TestAsync(testsLater)).GetProperty("answer").GetString().ShouldBe("hemligt svar", "the run came after, and could not use the pages");
        (await TestAsync(elsewhereRun)).GetProperty("answer").GetString().ShouldBe("hemligt svar", "it linked another knowledge base");
        (await TestAsync(unknown)).GetProperty("answer").ValueKind.ShouldBe(JsonValueKind.Null, "what it linked isn't known, so it could be this one");
        // The knowledge base taken out of the draft: the run used it all the same.
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            (await db.AssistantVersions.SingleAsync(v => v.Id == version.Id, Ct)).CollectionLinks = [];
            await db.SaveChangesAsync(Ct);
        }

        (await TestAsync(tests)).GetProperty("answer").ValueKind.ShouldBe(JsonValueKind.Null);
        await RefusedAsync(await admin.PostAsync($"/api/documents/{document}/pii-preview", null, Ct), AdminErrorCodes.ClosedWithheld);
        foreach (var who in new[] { admin, platform })
        {
            await RefusedAsync(await who.GetAsync($"/api/jobs/{preview}", Ct), AdminErrorCodes.ClosedWithheld);
            await RefusedAsync(await who.GetAsync($"/api/previews/{preview}/documents/0/stages/parse/output", Ct), AdminErrorCodes.ClosedWithheld);
        }

        (await AskedAsync()).ShouldNotContain(generated.Id);
        // The lists of titles and addresses stay, for the department to decide on.
        (await GetAsync(viewer, $"/api/documents?sourceId={seed.Source}")).GetProperty("items").GetArrayLength().ShouldBe(1);

        await OkAsync(await ApproveAsync(platform, seed));
        await ShownAsync();
        await OkAsync(await EditAsync(written), HttpStatusCode.Accepted);

        // Deleted and purged, whether or not it was out of the answers then: what was made from the pages went with them.
        (await admin.DeleteAsync($"{seed.Path}?version={await VersionAsync(admin, seed.Path)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Documents.Where(d => d.SourceId == seed.Source).ExecuteDeleteAsync(Ct);
            await db.Database.ExecuteSqlAsync($"SELECT config.rag_retention_config_step(1000)", Ct);
            (await db.Sources.CountAsync(s => s.Id == seed.Source, Ct)).ShouldBe(0);
        }

        var left = await QuestionsAsync();
        left[generated.Id].ShouldBe((null, null, true));
        left[written.Id].ShouldBe((written.Question, null, false));
        left[elsewhere.Id].ShouldBe((elsewhere.Question, elsewhere.ExpectedAnswer, false));
        (await ResultsAsync()).ShouldBe([written.Question, elsewhere.Question, null], ignoreOrder: true);
        var gone = await TestAsync(tests);
        (gone.GetProperty("answer").ValueKind, gone.GetProperty("judgeNote").ValueKind, gone.GetProperty("withheld").GetBoolean(), gone.GetProperty("verdict").GetString())
            .ShouldBe((JsonValueKind.Null, JsonValueKind.Null, true, TestVerdicts.Pass));
        (await TestAsync(elsewhereRun)).GetProperty("answer").GetString().ShouldBe("hemligt svar");
    }

    [Fact]
    public async Task The_test_panel_searches_what_the_answers_search()
    {
        var seed = await SeedAsync();
        using var admin = await AdminAsync(seed);
        using var platform = await PlatformAsync();
        var word = "sop" + seed.N;
        Guid profile;
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            profile = (await db.Collections.SingleAsync(c => c.Id == seed.Collection, Ct)).EmbeddingProfileId;
        }

        await using (var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin)))
        {
            await writer.AddDocumentAsync(new FixtureDocumentSpec
            {
                CollectionId = seed.Collection, EmbeddingProfileId = profile, SourceId = seed.Source, Classification = Classification.Internal, Url = $"https://{seed.Host}/sopor", Title = "Sopor",
            }, [new FixtureChunk($"Så hämtas {word}.")], Ct);
        }

        async Task<int> FoundAsync() => (await OkAsync(await admin.PostAsJsonAsync($"/api/collections/{seed.Collection}/test-retrieval", new { question = word, mode = "Keyword" }, Ct)))
            .GetProperty("candidates").GetArrayLength();
        (await FoundAsync()).ShouldBe(1);
        await OkAsync(await WithholdAsync(platform, seed));
        (await FoundAsync()).ShouldBe(0);
        await OkAsync(await ApproveAsync(platform, seed));
        (await FoundAsync()).ShouldBe(1);
    }

    /// <summary>A live chunk set for the document, as its processing leaves it.</summary>
    private async Task GiveSetAsync(Guid document, Seed seed)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var version = (await db.Pipelines.SingleAsync(p => p.Id == seed.Pipeline, Ct)).PublishedVersionId!.Value;
        var profile = (await db.Collections.SingleAsync(c => c.Id == seed.Collection, Ct)).EmbeddingProfileId;
        var chunks = new ChunkSet
        {
            DocumentId = document, CollectionId = seed.Collection, Classification = Classification.Internal, EmbeddingProfileId = profile, PipelineVersionId = version,
            InputHash = SHA256.HashData(document.ToByteArray()), ContentHash = SHA256.HashData(document.ToByteArray()), State = ChunkSetStates.Live, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(chunks);
        await db.SaveChangesAsync(Ct);
        await db.Documents.Where(d => d.Id == document).ExecuteUpdateAsync(u => u.SetProperty(d => d.LiveChunkSetId, chunks.Id), Ct);
    }

    [Fact]
    public async Task The_sources_that_would_stop_are_shown_public_pages_first_and_approving_takes_exactly_that_confirmation()
    {
        // The other department's source names the host, by its www. name; a third holds a page of it that it reached by a redirect.
        var seed = await SeedAsync(otherSettings: """{"startUrls":["https://open-N.example/","https://www.staff-N.example/x"]}""");
        using var platform = await PlatformAsync();
        Guid third;
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var source = new Source
            {
                CollectionId = seed.Collection, Type = SourceTypes.UrlList, Name = "A list", Classification = Classification.Internal, PipelineId = seed.Pipeline,
                Settings = """{"urls":["https://short.example/a"]}""", UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Add(source);
            await db.SaveChangesAsync(Ct);
            third = source.Id;
        }

        await PageAsync(seed.Other, Classification.Public, $"https://www.staff-{seed.N}.example/x");
        await PageAsync(seed.Other, Classification.Public, $"https://www.staff-{seed.N}.example/y");
        await PageAsync(third, Classification.Internal, $"https://{seed.Host}:8443/z", port: ":8443");
        await PageAsync(third, Classification.Internal, $"https://old.{seed.Host}/z"); // another name

        var review = await GetAsync(platform, $"{seed.Path}/approval");
        review.GetProperty("conflicts").EnumerateArray().Select(c => (c.GetProperty("sourceId").GetGuid(), c.GetProperty("pages").GetInt32(), c.GetProperty("public").GetBoolean()))
            .ShouldBe([(seed.Other, 2, true), (third, 1, false)]);
        review.GetProperty("conflicts")[0].GetProperty("departmentName").GetString().ShouldBe("Teknik " + seed.N);
        var token = review.GetProperty("conflictToken").GetString();

        await RefusedAsync(await ApproveAsync(platform, seed), AdminErrorCodes.HostInUse);
        await RefusedAsync(await ApproveAsync(platform, seed, token: "another"), AdminErrorCodes.HostInUse);
        // One more source names the host since it was read: read again, and confirmed again.
        using var other = await UserAsync(RagRoles.DepartmentAdmin, seed.OtherCode);
        var late = (await OkAsync(await other.PostAsJsonAsync($"/api/collections/{seed.OtherCollection}/sources", NewSource($"https://{seed.Host}/"), Ct), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await RefusedAsync(await ApproveAsync(platform, seed, token), AdminErrorCodes.HostInUse);
        (await RowAsync(seed.Source)).ApprovedAt.ShouldBeNull();

        review = await GetAsync(platform, $"{seed.Path}/approval");
        review.GetProperty("conflicts").GetArrayLength().ShouldBe(3);
        State(await OkAsync(await ApproveAsync(platform, seed, review.GetProperty("conflictToken").GetString()))).ShouldBe(SourceApprovalStates.Approved);
        (await AuditAsync(seed.Source, SourceApprovals.ApproveAction)).ShouldHaveSingleItem().Details!.ShouldContain(seed.Other.ToString());

        // Their page and Home say it, to them and not to another department; what they have stays.
        (await GetAsync(other, seed.OtherPath)).GetProperty("skippedHosts").EnumerateArray().Select(h => h.GetString()).ShouldBe([$"www.staff-{seed.N}.example"]);
        (await HomeAsync(other, AttentionKinds.HostReserved, seed.Other)).ShouldHaveSingleItem().GetProperty("details").GetProperty("hosts").GetString().ShouldBe($"www.staff-{seed.N}.example");
        (await HomeAsync(other, AttentionKinds.HostReserved, late)).ShouldHaveSingleItem();
        using var admin = await AdminAsync(seed);
        (await HomeAsync(admin, AttentionKinds.HostReserved, seed.Other)).ShouldBeEmpty();
        // The third is told once a run of it has met the host.
        (await HomeAsync(admin, AttentionKinds.HostReserved, third)).ShouldBeEmpty();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            db.Runs.Add(new Run
            {
                SourceId = third, Classification = Classification.Internal, Kind = RunKinds.Sync, Trigger = RunTriggers.Manual, State = RunStates.Succeeded,
                StartedAt = host.Clock.GetUtcNow(), FinishedAt = host.Clock.GetUtcNow(), Report = """{"hostReserved":1}""",
            });
            await db.SaveChangesAsync(Ct);
            (await db.Documents.CountAsync(d => d.SourceId == seed.Other && d.DeletedAt == null, Ct)).ShouldBe(2);
        }

        (await HomeAsync(admin, AttentionKinds.HostReserved, third)).ShouldHaveSingleItem().GetProperty("details").GetProperty("pages").GetString().ShouldBe("1");
        // Nothing stops anew at the renewal.
        (await GetAsync(platform, $"{seed.Path}/approval")).GetProperty("conflicts").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task No_open_source_takes_in_a_reserved_host_and_a_closed_one_takes_its_own_approval()
    {
        var seed = await SeedAsync();
        using var platform = await PlatformAsync();
        using var admin = await AdminAsync(seed);
        using var other = await UserAsync(RagRoles.DepartmentAdmin, seed.OtherCode);
        await OkAsync(await ApproveAsync(platform, seed));

        foreach (var address in new[] { $"https://{seed.Host}/", $"http://WWW.{seed.Host.ToUpperInvariant()}.:8080/x" })
        {
            await RefusedAsync(await other.PostAsJsonAsync($"/api/collections/{seed.OtherCollection}/sources", NewSource(address), Ct), AdminErrorCodes.HostReserved);
            await RefusedAsync(await admin.PostAsJsonAsync($"/api/collections/{seed.Collection}/sources", NewSource(address), Ct), AdminErrorCodes.HostReserved);
            var settings = new { startUrls = new[] { $"https://open-{seed.N}.example/", address } };
            await RefusedAsync(await other.PostAsJsonAsync($"{seed.OtherPath}/impact", new { settings }, Ct), AdminErrorCodes.HostReserved);
            await RefusedAsync(await SaveAsync(other, seed.OtherPath, settings), AdminErrorCodes.HostReserved);
        }

        await RefusedAsync(await SaveAsync(other, seed.OtherPath, new { startUrls = new[] { $"https://open-{seed.N}.example/" }, include = new[] { $"{seed.Host}/**" } }), AdminErrorCodes.HostReserved);
        await OkAsync(await SaveAsync(other, seed.OtherPath, new { startUrls = new[] { $"https://open-{seed.N}.example/", $"https://old.{seed.Host}/" } }));

        // Another closed source may name it: it waits for its own approval, and stops nobody's.
        var second = (await OkAsync(await admin.PostAsJsonAsync($"/api/collections/{seed.Collection}/sources", NewSource($"https://{seed.Host}/", closed: true), Ct), HttpStatusCode.Created));
        State(second).ShouldBe(SourceApprovalStates.Waiting);
        second.GetProperty("skippedHosts").GetArrayLength().ShouldBe(0);
        (await GetAsync(platform, $"/api/sources/{second.GetProperty("id").GetGuid()}/approval")).GetProperty("conflicts").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_host_is_free_again_when_no_approval_covers_it_and_nothing_of_it_is_left()
    {
        var seed = await SeedAsync();
        using var platform = await PlatformAsync();
        using var admin = await AdminAsync(seed);
        var pay = $"pay-{seed.N}.example";
        await OkAsync(await SaveAsync(admin, seed.Path, new { startUrls = new[] { $"https://{seed.Host}/", $"https://{pay}/" } }));
        await OkAsync(await ApproveAsync(platform, seed));
        await PageAsync(seed.Source, Classification.Internal, $"https://{seed.Host}/a");
        await PageAsync(seed.Source, Classification.Internal, $"https://www.{pay}:8443/b", port: ":8443");
        async Task<string> ReservedAsync()
        {
            await using var db = TestPostgres.Context(database.Connection(RagDatabase.Admin));
            await db.Database.ExecuteSqlAsync($"SELECT config.rag_release_reserved_hosts({host.Clock.GetUtcNow()})", Ct);
            return string.Join(',', (await RowAsync(seed.Source)).ReservedHosts);
        }

        // Taken out of the source: held while a page of it is stored, deleted ones too, and free when the last is purged.
        await OkAsync(await SaveAsync(admin, seed.Path, new { startUrls = new[] { $"https://{seed.Host}/" } }));
        (await ReservedAsync()).ShouldBe($"{pay},{seed.Host}");
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Documents.Where(d => d.SourceId == seed.Source && d.Url!.Contains(pay)).ExecuteUpdateAsync(u => u.SetProperty(d => d.DeletedAt, DateTimeOffset.UtcNow), Ct);
            (await ReservedAsync()).ShouldBe($"{pay},{seed.Host}");
            var run = new Run { SourceId = seed.Source, Classification = Classification.Internal, Kind = RunKinds.Sync, Trigger = RunTriggers.Manual, State = RunStates.Running, StartedAt = DateTimeOffset.UtcNow };
            db.Add(run);
            await db.SaveChangesAsync(Ct);
            await db.Documents.Where(d => d.SourceId == seed.Source && d.Url!.Contains(pay)).ExecuteDeleteAsync(Ct);
            (await ReservedAsync()).ShouldBe($"{pay},{seed.Host}", "a run that is going could store one");
            await db.Runs.Where(r => r.Id == run.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.State, RunStates.Cancelled), Ct);
        }

        (await ReservedAsync()).ShouldBe(seed.Host);

        // The approval ended: held as long as the pages are, whatever the time; then free, for an open source too.
        await OkAsync(await EndAsync(platform, seed));
        (await ReservedAsync()).ShouldBe(seed.Host);
        using var other = await UserAsync(RagRoles.DepartmentAdmin, seed.OtherCode);
        await RefusedAsync(await other.PostAsJsonAsync($"/api/collections/{seed.OtherCollection}/sources", NewSource($"https://{seed.Host}/"), Ct), AdminErrorCodes.HostReserved);
        (await admin.DeleteAsync($"{seed.Path}?version={await VersionAsync(admin, seed.Path)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ReservedAsync()).ShouldBe(seed.Host);
        await RefusedAsync(await other.PostAsJsonAsync($"/api/collections/{seed.OtherCollection}/sources", NewSource($"https://{seed.Host}/"), Ct), AdminErrorCodes.HostReserved);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Documents.Where(d => d.SourceId == seed.Source).ExecuteDeleteAsync(Ct);
        }

        (await ReservedAsync()).ShouldBeEmpty();
        await OkAsync(await other.PostAsJsonAsync($"/api/collections/{seed.OtherCollection}/sources", NewSource($"https://{seed.Host}/"), Ct), HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_check_or_a_preview_of_the_host_is_for_manage_in_the_owning_department_and_audited()
    {
        var seed = await SeedAsync();
        using var platform = await PlatformAsync();
        using var admin = await AdminAsync(seed);
        using var editor = await UserAsync(RagRoles.Editor, seed.Code);
        using var pipelines = await UserAsync(RagRoles.PipelineEditor, seed.Code);
        using var other = await UserAsync(RagRoles.DepartmentAdmin, seed.OtherCode);
        var settings = new { startUrls = new[] { $"https://{seed.Host}/" } };
        Task<HttpResponseMessage> CheckAsync(HttpClient who, Guid collection, Guid? source, object? form = null) =>
            who.PostAsJsonAsync("/api/sources/preflight", new { collectionId = collection, sourceId = source, type = "crawl", settings = form ?? settings }, Ct);
        Task<HttpResponseMessage> PreviewAsync(HttpClient who, Guid collection, Guid? source, string address, string[]? sitemaps = null) =>
            who.PostAsJsonAsync($"/api/pipelines/{seed.Pipeline}/preview", new { collectionId = collection, sourceId = source, urls = new[] { address }, documentIds = Array.Empty<Guid>(), sitemaps }, Ct);

        // Before the approval nothing of the closed source is asked, by anyone.
        await RefusedAsync(await CheckAsync(admin, seed.Collection, seed.Source), AdminErrorCodes.ClosedNotApproved);
        await RefusedAsync(await PreviewAsync(platform, seed.Collection, seed.Source, $"https://{seed.Host}/"), AdminErrorCodes.ClosedNotApproved);
        // A form that is not saved is no closed source yet, and its host nobody's: as before.
        var early = (await OkAsync(await CheckAsync(editor, seed.Collection, null))).GetProperty("jobId").GetGuid();

        await OkAsync(await ApproveAsync(platform, seed));
        foreach (var who in new[] { editor, pipelines })
        {
            (await CheckAsync(who, seed.Collection, seed.Source)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            await RefusedAsync(await PreviewAsync(who, seed.Collection, seed.Source, $"https://{seed.Host}/"), AdminErrorCodes.ClosedPreviewManageOnly);
        }

        // Without the source, and from another department, the host is somebody else's, also for an administrator, also as a sitemap.
        foreach (var address in new[] { $"https://{seed.Host}/", $"http://www.{seed.Host}:8080/" })
        {
            await RefusedAsync(await CheckAsync(admin, seed.Collection, null, new { startUrls = new[] { address } }), AdminErrorCodes.HostReserved);
            await RefusedAsync(await CheckAsync(other, seed.OtherCollection, seed.Other, new { startUrls = new[] { address } }), AdminErrorCodes.HostReserved);
            await RefusedAsync(await PreviewAsync(other, seed.OtherCollection, null, address), AdminErrorCodes.HostReserved);
            await RefusedAsync(await PreviewAsync(other, seed.OtherCollection, null, $"https://open-{seed.N}.example/", [address]), AdminErrorCodes.HostReserved);
        }

        (await CheckAsync(other, seed.OtherCollection, seed.Source)).StatusCode.ShouldBe(HttpStatusCode.NotFound); // not a source of that knowledge base
        await RefusedAsync(await PreviewAsync(admin, seed.Collection, seed.Source, $"https://open-{seed.N}.example/"), AdminErrorCodes.ClosedNotApproved); // not its host

        var check = (await OkAsync(await CheckAsync(admin, seed.Collection, seed.Source))).GetProperty("jobId").GetGuid();
        var preview = (await OkAsync(await PreviewAsync(admin, seed.Collection, seed.Source, $"https://{seed.Host}/a"), HttpStatusCode.Accepted)).GetProperty("jobId").GetGuid();
        (await JobAsync(check)).Payload.ShouldContain(seed.Source.ToString());
        (await AuditAsync(seed.Collection, "preflight"))[^1].Details!.ShouldContain(seed.Host);
        (await AuditAsync(seed.Pipeline, "preview"))[^1].Details!.ShouldContain(seed.Host);

        // What they stored: the same rule when it is read, also for the check from before the host was reserved.
        await FinishAsync(preview);
        foreach (var job in new[] { early, check, preview })
        {
            foreach (var who in new[] { editor, pipelines })
            {
                await RefusedAsync(await who.GetAsync($"/api/jobs/{job}", Ct), AdminErrorCodes.ClosedPreviewManageOnly);
            }

            (await other.GetAsync($"/api/jobs/{job}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            await OkAsync(await admin.GetAsync($"/api/jobs/{job}", Ct));
        }

        var output = $"/api/previews/{preview}/documents/0/stages/parse/output";
        await RefusedAsync(await pipelines.GetAsync(output, Ct), AdminErrorCodes.ClosedPreviewManageOnly);
        await RefusedAsync(await editor.GetAsync(output, Ct), AdminErrorCodes.ClosedPreviewManageOnly);
        (await AuditAsync(seed.Source, "preview.view")).ShouldBeEmpty();
        (await admin.GetStringAsync(output, Ct)).ShouldBe("hemlig text");
        (await AuditAsync(seed.Source, "preview.view")).ShouldHaveSingleItem().Details!.ShouldContain(preview.ToString());

        // A preview another department made of the host while it was open to all is no longer theirs.
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var collection = await db.Collections.SingleAsync(c => c.Id == seed.OtherCollection, Ct);
            await db.Jobs.Where(j => j.Id == early).ExecuteUpdateAsync(u => u.SetProperty(j => j.DepartmentId, collection.DepartmentId), Ct);
        }

        await RefusedAsync(await other.GetAsync($"/api/jobs/{early}", Ct), AdminErrorCodes.ClosedPreviewManageOnly);
        await OkAsync(await platform.GetAsync($"/api/jobs/{early}", Ct));
    }

    private object NewSource(string address, bool closed = false) => new
    {
        // Internal in the closed source's own knowledge base, which "public" is below; an open source is refused for its host before either.
        type = "crawl", name = "New", classification = closed ? "internal" : "public",
        settings = new { startUrls = new[] { address } },
        closed = closed ? new { readers = "everyone", everyoneGetsAnswers = true, ownerAgreed = true, ownerAgreedBy = "Web team", ownerAgreedOn = Today } : null,
    };

    /// <summary>A page the source holds: its document, and its claim on the shared frontier row.</summary>
    private async Task<Guid> PageAsync(Guid source, string level, string url, string port = "")
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var (id, hash) = (Guid.CreateVersion7(), SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "Url", "IdentityHash", "ContentHashVersion", "ConsecutiveFailures",
                                             "FirstSeenAt", "LastSeenAt")
            VALUES ({id}, {source}, {level}, 'url', {url}, {url}, {hash}, 1, 0, now(), now());
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State") VALUES ({level}, {hash}, {url}, {new Uri(url).Host + port}, 'idle') ON CONFLICT DO NOTHING;
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "State", "ClaimedAt")
            VALUES ({level}, {hash}, {source}, {Guid.NewGuid()}, 0, false, false, false, 'idle', now())
            """, Ct);
        return id;
    }

    private async Task<Job> JobAsync(Guid id)
    {
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        return await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == id, Ct);
    }

    /// <summary>The preview as the worker ends it, with one stage's output stored.</summary>
    private async Task FinishAsync(Guid job)
    {
        var key = $"previews/{job:D}/parse.md";
        var blobs = host.Factory.Services.GetRequiredService<IBlobStore>().ForLevel(Classification.Internal);
        var text = Encoding.UTF8.GetBytes("hemlig text");
        await blobs.PutAsync(new BlobKey(key), new MemoryStream(text), text.Length, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        var result = JsonSerializer.Serialize(new { documents = new[] { new { url = "x", stages = new[] { new { stage = "parse", output = key } } } } });
        await db.Database.ExecuteSqlAsync($"""UPDATE content."Jobs" SET "State" = 'succeeded', "Result" = {result}::jsonb, "CompletedAt" = now() WHERE "Id" = {job}""", Ct);
    }
}
