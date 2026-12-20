using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.TestKit;
using Kalla.AdminApi.Handbook;

namespace Kalla.AdminApi.Tests;

// Help's search box (admin design §19.4): POST /api/handbook/search, the same search as search_handbook without a model, Read for every
// role, only while the search is available (the index's `search` flag says when), the words in the body; the sections with their Help
// routes and the search's cut; and nothing counted: the counts are the assistant's tool's. It uses this class's handbook seed and host.
public sealed partial class AdminAssistantTests
{
    private static async Task<(HttpStatusCode Status, JsonElement Body)> HelpSearchAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync("/api/handbook/search", body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task Help_searches_the_handbook_for_every_role_with_the_routes_and_the_cut_and_counts_nothing()
    {
        var marker = "zqhelp" + Guid.NewGuid().ToString("N")[..10];
        var query = $"why is publish greyed out {marker}";
        await PrepareAsync(EuModel, "Eu");
        var seed = await SeedHandbookAsync(query);
        try
        {
            await SetHandbookAsync(on: true);
            var day = StockholmTime.DayOf(host.Clock.GetUtcNow());
            var before = await DayAsync(day);
            foreach (var role in RagRoles.All)
            {
                using var client = await UserAsync(role);
                var index = await client.GetFromJsonAsync<JsonElement>("/api/handbook", Ct);
                index.GetProperty("search").GetBoolean().ShouldBeTrue(role);
                var (status, body) = await HelpSearchAsync(client, new { q = query });
                status.ShouldBe(HttpStatusCode.OK, role);
                body.GetProperty("found").GetBoolean().ShouldBeTrue(role);
                var first = body.GetProperty("hits").EnumerateArray().First();
                Members(first).ShouldBe(["title", "section", "route", "text"]);
                (first.GetProperty("title").GetString(), first.GetProperty("section").GetString(), first.GetProperty("route").GetString())
                    .ShouldBe(("Assistant: Build", "Why is Publish greyed out?", BuildSection));
                var text = first.GetProperty("text").GetString()!;
                (text.Length, text[^1]).ShouldBe((HandbookSearch.MaxText, '…'));
            }

            // At most `limit` sections; words the handbook does not hold are not found.
            using var viewer = await UserAsync(RagRoles.Viewer);
            (await HelpSearchAsync(viewer, new { q = query, limit = 1 })).Body.GetProperty("hits").GetArrayLength().ShouldBe(1);
            (await HelpSearchAsync(viewer, new { q = "xylophone quasar nebula" })).Body.GetProperty("found").GetBoolean().ShouldBeFalse();

            // Help's searches are not the assistant's: the day's row is as it was, and the words are in no log.
            (await DayAsync(day)).ShouldBe(before);
            string.Join("\n", host.Logs.GetSnapshot().Select(r => r.Text + "|" + string.Join("|", r.StructuredState?.Select(s => s.Key + "=" + s.Value) ?? [])))
                .ShouldNotContain(marker);
            (await TablesHoldingAsync(marker)).ShouldBeEmpty();
        }
        finally
        {
            await RemoveHandbookAsync(seed);
        }
    }

    [Fact]
    public async Task Help_search_keeps_the_querys_order_as_it_has_no_page_input()
    {
        // admin design §19.3 (#1551, K-42): only search_handbook puts the open tab's file first. Help's request has no page context, so
        // a page value in its body changes nothing.
        var query = $"why is publish greyed out {Code()}";
        await PrepareAsync(EuModel, "Eu");
        var seed = await SeedHandbookAsync(query);
        try
        {
            await AddAccessSectionAsync(seed, query);
            await SetHandbookAsync(on: true);
            using var viewer = await UserAsync(RagRoles.Viewer);
            typeof(HandbookSearchRequest).GetProperties().Select(p => p.Name).ShouldBe(["Q", "Limit"], ignoreOrder: true);
            var pageContext = new { route = "/assistants/" + Guid.NewGuid(), tab = "access" };
            foreach (var body in new object[] { new { q = query, limit = 1 }, new { q = query, limit = 1, pageContext }, new { q = query, limit = 1, tab = "access" } })
            {
                var (status, found) = await HelpSearchAsync(viewer, body);
                status.ShouldBe(HttpStatusCode.OK);
                found.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("route").GetString()).ShouldBe([BuildSection], JsonSerializer.Serialize(body));
            }

            (await HelpSearchAsync(viewer, new { q = query, pageContext })).Body.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("route").GetString())
                .ShouldBe([BuildSection, AccessSection, GlossarySection]);
        }
        finally
        {
            await RemoveHandbookAsync(seed);
        }
    }

    [Fact]
    public async Task Help_search_is_not_found_while_the_search_is_unavailable_and_the_index_says_so()
    {
        await PrepareAsync(EuModel, "Eu");
        using var viewer = await UserAsync(RagRoles.Viewer);
        // No handbook knowledge base at all.
        (await viewer.GetFromJsonAsync<JsonElement>("/api/handbook", Ct)).GetProperty("search").GetBoolean().ShouldBeFalse();
        (await HelpSearchAsync(viewer, new { q = "publish" })).Status.ShouldBe(HttpStatusCode.NotFound);

        var seed = await SeedHandbookAsync("publish " + Code());
        try
        {
            // The handbook with live content and the switch left out: on by default (admin design §19.1), so the search box is there.
            (await viewer.GetFromJsonAsync<JsonElement>("/api/handbook", Ct)).GetProperty("search").GetBoolean().ShouldBeTrue();
            await SetHandbookAsync(on: true);
            (await viewer.GetFromJsonAsync<JsonElement>("/api/handbook", Ct)).GetProperty("search").GetBoolean().ShouldBeTrue();
            await SetHandbookAsync(on: false);
            (await viewer.GetFromJsonAsync<JsonElement>("/api/handbook", Ct)).GetProperty("search").GetBoolean().ShouldBeFalse();
            var (status, body) = await HelpSearchAsync(viewer, new { q = "publish" });
            status.ShouldBe(HttpStatusCode.NotFound);
            body.GetProperty("code").GetString().ShouldBe("not_found");
        }
        finally
        {
            await RemoveHandbookAsync(seed);
        }
    }

    [Fact]
    public async Task Help_search_takes_1_to_200_characters_and_a_limit_of_1_to_10_and_needs_a_role()
    {
        using var viewer = await UserAsync(RagRoles.Viewer);
        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (new { }, "q"), (new { q = "" }, "q"), (new { q = "   " }, "q"), (new { q = new string('a', HandbookEndpoints.MaxQuery + 1) }, "q"),
                     (new { q = "publish", limit = 0 }, "limit"), (new { q = "publish", limit = HandbookSearch.MaxLimit + 1 }, "limit"),
                 })
        {
            var (status, problem) = await HelpSearchAsync(viewer, body);
            status.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
            problem.GetProperty("errorCodes").GetProperty(field)[0].GetProperty("code").GetString().ShouldBe("invalid_value");
        }

        // 200 characters, padded with spaces, is a query (not found here: this database has no handbook).
        (await HelpSearchAsync(viewer, new { q = "  " + new string('a', HandbookEndpoints.MaxQuery) + "  " })).Status.ShouldBe(HttpStatusCode.NotFound);

        using var noRole = await UserAsync("none");
        (await HelpSearchAsync(noRole, new { q = "publish" })).Status.ShouldBe(HttpStatusCode.Forbidden);
    }
}
