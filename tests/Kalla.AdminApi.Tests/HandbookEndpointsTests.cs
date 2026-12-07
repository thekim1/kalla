using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Kalla.Domain.Admin;
using Kalla.TestKit;
using Kalla.AdminApi.Handbook;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Help's handbook (admin design §19.4, <see cref="HandbookEndpoints"/>): the bundle's index and its files to every signed-in
/// role, only the files the manifest lists and only inside the bundle, and a deployment without the bundle says so instead
/// of failing. Each test host reads a small bundle of its own in a temporary directory, never the repository's handbook/.
/// </summary>
[Collection(AdminDatabaseGroup7.Name)]
public sealed class HandbookEndpointsTests(HandbookEndpointsTests.Host host) : IClassFixture<HandbookEndpointsTests.Host>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private const string Page = "---\ntitle: \"Assistants: the list\"\nkind: page\n---\n\n# Assistants: the list\n\n## What it is for\n\nText.\n";

    /// <summary>
    /// The class's admin host on a bundle in a temporary directory: three listed files, one listed file that is missing, a
    /// file in the bundle that the manifest does not list, a file beside the bundle, and manifest entries that leave the bundle
    /// or are of a type Help does not show.
    /// </summary>
    public sealed class Host(AdminDatabaseFixture database) : AdminHost(database)
    {
        public string Outer { get; } = Directory.CreateTempSubdirectory("kalla-handbook-").FullName;

        public string Bundle => Path.Combine(Outer, "handbook");

        protected override WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> host)
        {
            Directory.CreateDirectory(Path.Combine(Bundle, "pages"));
            Directory.CreateDirectory(Path.Combine(Bundle, "images"));
            Directory.CreateDirectory(Path.Combine(Bundle, "operations"));
            File.WriteAllText(Path.Combine(Bundle, "pages", "assistants.md"), Page);
            File.WriteAllText(Path.Combine(Bundle, "operations", "runbook.md"), "# Runbook\n\nSteps.\n");
            File.WriteAllBytes(Path.Combine(Bundle, "images", "map.png"), Png);
            File.WriteAllText(Path.Combine(Bundle, "pages", "unlisted.md"), "# Not listed\n");
            File.WriteAllText(Path.Combine(Bundle, "pages", "notes.txt"), "Not a page.\n");
            File.WriteAllText(Path.Combine(Outer, "secret.md"), "# Outside the bundle\n");
            File.WriteAllText(Path.Combine(Bundle, "manifest.json"), JsonSerializer.Serialize(new
            {
                version = "1.2.3",
                files = new[]
                {
                    new { path = "images/map.png", source = "handbook/images/map.png", sha256 = "0" },
                    new { path = "operations/runbook.md", source = "docs/runbook.md", sha256 = "0" },
                    new { path = "pages/assistants.md", source = "handbook/pages/assistants.md", sha256 = "0" },
                    new { path = "pages/gone.md", source = "handbook/pages/gone.md", sha256 = "0" },
                    new { path = "../secret.md", source = "secret.md", sha256 = "0" },
                    new { path = "pages/../../secret.md", source = "secret.md", sha256 = "0" },
                    new { path = "/etc/passwd.md", source = "passwd.md", sha256 = "0" },
                    new { path = "pages/notes.txt", source = "handbook/pages/notes.txt", sha256 = "0" },
                },
            }));
            return host.WithWebHostBuilder(web => web.UseSetting(HandbookSyncBundle.PathKey, Bundle));
        }

        protected override ValueTask CleanupAsync()
        {
            Directory.Delete(Outer, recursive: true);
            return default;
        }
    }

    [Fact]
    public async Task Every_role_reads_the_index_with_the_version_and_the_listed_files_inside_the_bundle()
    {
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, "1000");
        var index = await viewer.GetFromJsonAsync<JsonElement>("/api/handbook", Ct);

        index.GetProperty("available").GetBoolean().ShouldBeTrue();
        index.GetProperty("version").GetString().ShouldBe("1.2.3");
        // This database has no handbook knowledge base: Help shows no search box.
        index.GetProperty("search").GetBoolean().ShouldBeFalse();
        var files = index.GetProperty("files").EnumerateArray().ToList();
        // pages/gone.md is listed but not in the bundle; the entries that leave it, and the text file, are refused.
        files.Select(f => f.GetProperty("path").GetString()).ShouldBe(["images/map.png", "operations/runbook.md", "pages/assistants.md"]);
        // A page's title from its front matter, else its # heading; an image has none. Links between pages name the source.
        var page = files.Single(f => f.GetProperty("path").GetString() == "pages/assistants.md");
        page.GetProperty("title").GetString().ShouldBe("Assistants: the list");
        page.GetProperty("source").GetString().ShouldBe("handbook/pages/assistants.md");
        files.Single(f => f.GetProperty("path").GetString() == "operations/runbook.md").GetProperty("title").GetString().ShouldBe("Runbook");
        files.Single(f => f.GetProperty("path").GetString() == "images/map.png").GetProperty("title").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_listed_page_and_image_are_served_with_their_type()
    {
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, "1000");

        using var page = await viewer.GetAsync("/api/handbook/files/pages/assistants.md", Ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.Content.Headers.ContentType!.MediaType.ShouldBe("text/markdown");
        page.Content.Headers.ContentType.CharSet.ShouldBe("utf-8");
        (await page.Content.ReadAsStringAsync(Ct)).ShouldBe(Page);
        page.Headers.CacheControl!.NoStore.ShouldBeTrue();

        using var image = await viewer.GetAsync("/api/handbook/files/images/map.png", Ct);
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        (await image.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Png);
        image.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("sandbox");
    }

    [Theory]
    [InlineData("pages/unlisted.md")] // in the bundle, not in the manifest
    [InlineData("pages/notes.txt")] // listed, but not a type Help shows
    [InlineData("pages/gone.md")] // listed, but not in the bundle
    [InlineData("manifest.json")]
    [InlineData("..%2Fsecret.md")]
    [InlineData("pages%2F..%2F..%2Fsecret.md")]
    [InlineData("%2E%2E/secret.md")]
    [InlineData("..%5Csecret.md")]
    [InlineData("%2Fetc%2Fpasswd.md")]
    [InlineData("PAGES/ASSISTANTS.MD")]
    [InlineData("images/MAP.PNG")]
    public async Task Only_a_listed_file_inside_the_bundle_is_served(string path)
    {
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, "1000");
        using var response = await viewer.GetAsync("/api/handbook/files/" + path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldNotContain("Outside the bundle");
    }

    [Fact]
    public async Task The_handbook_needs_a_signed_in_user_with_a_role()
    {
        using var anonymous = host.Factory.CreateHttpsClient();
        (await anonymous.GetAsync("/api/handbook", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/api/handbook/files/pages/assistants.md", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var noRole = await AdminDatabaseFixture.UserAsync(host.Factory, "");
        (await noRole.GetAsync("/api/handbook", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await noRole.GetAsync("/api/handbook/files/pages/assistants.md", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Read, which every role holds (admin design §19.4): the route's own policy, beside the /api group's.
        PermissionMatrix.RolesFor(AdminPolicies.Read).ShouldBe(RagRoles.All, ignoreOrder: true);
        foreach (var role in RagRoles.All)
        {
            using var user = await AdminDatabaseFixture.UserAsync(host.Factory, role, "1000");
            (await user.GetAsync("/api/handbook/files/pages/assistants.md", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, role);
        }
    }

    [Fact]
    public async Task Without_a_bundle_help_is_not_available_and_no_file_is_served()
    {
        foreach (var setup in new Func<string, string>[]
                 {
                     dir => dir, // no directory at all
                     dir => { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "manifest.json"), "{ not json"); return dir; },
                 })
        {
            var dir = setup(Path.Combine(host.Outer, "other-" + Guid.NewGuid().ToString("N")));
            await using var factory = host.Factory.WithWebHostBuilder(web => web.UseSetting(HandbookSyncBundle.PathKey, dir));
            using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, "1000");

            using var index = await viewer.GetAsync("/api/handbook", Ct);
            index.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await index.Content.ReadFromJsonAsync<JsonElement>(Ct);
            body.GetProperty("available").GetBoolean().ShouldBeFalse();
            body.GetProperty("version").ValueKind.ShouldBe(JsonValueKind.Null);
            body.GetProperty("files").GetArrayLength().ShouldBe(0);
            body.GetProperty("search").GetBoolean().ShouldBeFalse();
            (await viewer.GetAsync("/api/handbook/files/pages/assistants.md", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public void Help_and_the_sync_read_one_bundle_beside_the_binaries_unless_configured()
    {
        HandbookSyncBundle.PathKey.ShouldBe("Handbook:Path");
        HandbookSyncBundle.Root(new ConfigurationBuilder().Build()).ShouldBe(Path.Combine(AppContext.BaseDirectory, "handbook"));
        HandbookSyncBundle.Root(new ConfigurationBuilder().AddInMemoryCollection([new(HandbookSyncBundle.PathKey, host.Bundle)]).Build()).ShouldBe(host.Bundle);
        // The containment both apply: plain relative segments only.
        foreach (var path in new[] { "../secret.md", "pages/../../secret.md", "/etc/passwd.md", "pages\\a.md", "pages//a.md", "./a.md", "" })
        {
            HandbookSyncBundle.Contained(path).ShouldBeFalse(path);
            HandbookSyncBundle.Resolve(host.Bundle, path).ShouldBeNull(path);
        }

        HandbookSyncBundle.Resolve(host.Bundle, "pages/assistants.md").ShouldBe(Path.Combine(host.Bundle, "pages", "assistants.md"));
    }
}
