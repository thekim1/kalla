using Kalla.AdminApi.Handbook;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The handbook search's pure parts (admin design §19.3): a section's text cut at 2,000 characters, a page's Help address, and the
/// handbook page of an admin route as <c>scripts/handbook/check.py</c> names page files (<c>pages/&lt;route&gt;.md</c>, or one per tab).
/// </summary>
public sealed class HandbookSearchUnitTests
{
    [Fact]
    public void A_text_is_cut_within_2000_characters_and_never_inside_a_surrogate_pair()
    {
        HandbookSearch.Cut("short").ShouldBe("short");
        var exact = new string('a', HandbookSearch.MaxText);
        HandbookSearch.Cut(exact).ShouldBe(exact);
        var cut = HandbookSearch.Cut(new string('a', 3_000));
        (cut.Length, cut[^1]).ShouldBe((HandbookSearch.MaxText, '…'));
        // A pair across the cut is left out whole.
        var pair = HandbookSearch.Cut(new string('a', HandbookSearch.MaxText - 2) + "😀" + new string('b', 10));
        pair.ShouldBe(new string('a', HandbookSearch.MaxText - 2) + "…");
    }

    [Fact]
    public void A_pages_help_route_is_its_bundle_path_without_md()
    {
        HandbookSearch.HelpRoute("pages/assistants.md").ShouldBe("/help/pages/assistants");
        HandbookSearch.HelpRoute("operations/runbook.md").ShouldBe("/help/operations/runbook");
    }

    [Theory]
    [InlineData("/", "overview")]
    [InlineData("/assistants", "assistants")]
    [InlineData("/assistants/0190aaaa-0000-7000-8000-000000000001", "assistant")]
    [InlineData("/assistants/0190aaaa-0000-7000-8000-000000000001/", "assistant")]
    [InlineData("/collections/x", "collection")]
    [InlineData("/runs/x", "run")]
    [InlineData("/skills", "skills")]
    [InlineData("/skills/x", "skill")]
    [InlineData("/plattform/settings", "platform-settings")]
    [InlineData("/plattform/settings/admin-assistant", "platform-settings")]
    [InlineData("/plattform/gateway-models", "platform-models")]
    [InlineData("/setup", null)]
    [InlineData("/help/pages/assistants", null)]
    [InlineData("/no-such-page", null)]
    [InlineData("/assistants/x/y", null)]
    public void A_path_has_its_routers_route_name(string path, string? name) => HandbookPages.RouteName(path).ShouldBe(name);

    [Fact]
    public void A_route_names_its_page_file_or_every_tabs_file_the_bundle_lists()
    {
        string[] files = ["pages/assistants.md", "pages/assistant-build.md", "pages/assistant-access.md", "pages/collections.md", "pages/collection-overview.md",
            "reference/glossary.md", "pages/platform-settings.md"];
        HandbookPages.Of("/assistants", files).ShouldBe(["pages/assistants.md"]);
        HandbookPages.Of("/assistants/x", files).ShouldBe(["pages/assistant-access.md", "pages/assistant-build.md"]);
        HandbookPages.Of("/collections/x", files).ShouldBe(["pages/collection-overview.md"]);
        HandbookPages.Of("/plattform/settings/chat", files).ShouldBe(["pages/platform-settings.md"]);
        // Only listed files are named.
        HandbookPages.Of("/costs", files).ShouldBeEmpty();
        HandbookPages.Of("/setup", files).ShouldBeEmpty();
    }

    [Fact]
    public void The_open_tabs_file_comes_first_and_a_tab_without_a_listed_file_is_ignored()
    {
        // admin design §18.2, §19.3 (#1314): the page context's tab orders the files; nothing but a listed file is named.
        string[] files = ["pages/assistants.md", "pages/assistant-build.md", "pages/assistant-access.md", "pages/assistant-test-panel.md", "pages/collection-topics.md",
            "pages/collection-quality.md", "pages/collection-overview.md", "pages/platform-settings.md"];
        HandbookPages.Of("/collections/x", files, "topics").ShouldBe(["pages/collection-topics.md", "pages/collection-overview.md", "pages/collection-quality.md"]);
        HandbookPages.TabFile("/collections/x", files, "topics").ShouldBe("pages/collection-topics.md");
        HandbookPages.Of("/collections/x", files, "quality").ShouldBe(["pages/collection-quality.md", "pages/collection-overview.md", "pages/collection-topics.md"]);
        HandbookPages.Of("/assistants/x", files, "test-panel")[0].ShouldBe("pages/assistant-test-panel.md");

        foreach (var tab in new[] { null, "", "sharing", "Topics", "../collection-topics", "topics.md", "topics/x" })
        {
            HandbookPages.TabFile("/collections/x", files, tab).ShouldBeNull(tab);
            HandbookPages.Of("/collections/x", files, tab).ShouldBe(["pages/collection-overview.md", "pages/collection-quality.md", "pages/collection-topics.md"], tab);
        }

        // A page of one file, and a path without a page file: the tab changes nothing.
        HandbookPages.TabFile("/assistants", files, "build").ShouldBeNull();
        HandbookPages.Of("/assistants", files, "build").ShouldBe(["pages/assistants.md"]);
        HandbookPages.Of("/costs", files, "keys").ShouldBeEmpty();
        HandbookPages.TabFile("/setup", files, "x").ShouldBeNull();
    }
}
