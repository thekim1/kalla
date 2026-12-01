using Kalla.Domain.Access;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>
/// B-88 (tools design §3.5, §3.9, §11.1; data-model §2.1): an assistant's linked skills at their served versions in link
/// order, the mode derivation (no skills, skills without tools, every tool excluded → the RAG path; a served version with a
/// tool → the agent loop), the static blocks, and the tag neutraliser for untrusted text.
/// </summary>
public sealed class AssistantSkillsTests
{
    private static readonly Guid Bygglov = Guid.NewGuid();
    private static readonly Guid Klarsprak = Guid.NewGuid();
    private static readonly Guid Fee = Guid.NewGuid();

    private static (ToolCatalog Catalog, Guid BygglovV1, Guid BygglovV2) Catalog(bool serveV2 = false, bool feeOnV2 = false, bool klarsprakServed = true)
    {
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        var k1 = Guid.NewGuid();
        var skills = new Dictionary<Guid, SkillEntry>
        {
            [Bygglov] = new(Bygglov, "bygglov", Classification.Public, serveV2 ? v2 : v1),
            [Klarsprak] = new(Klarsprak, "klarsprak", Classification.Public, klarsprakServed ? k1 : null),
        };
        var versions = new Dictionary<Guid, SkillVersionEntry>
        {
            [v1] = new(v1, Bygglov, [], Label: "1.0.0", Instructions: "# Bygglov\nVersion ett."),
            [v2] = new(v2, Bygglov, feeOnV2 ? [Fee] : [], Label: "2.0.0", Instructions: "# Bygglov\nVersion två."),
            [k1] = new(k1, Klarsprak, [], Label: "1.0.0", Instructions: "  Skriv kort.  "),
        };
        return (ToolCatalog.Empty with { Skills = skills, SkillVersions = versions }, v1, v2);
    }

    private static PublishedVersionEntry Published(params AssistantSkillLink[] links) => new(Guid.NewGuid(), 1, "fors/chat", []) { Skills = links };

    [Fact]
    public void The_served_versions_come_in_link_order_and_an_unserved_or_unknown_skill_is_left_out()
    {
        var (catalog, v1, _) = Catalog(klarsprakServed: false);
        var published = Published(new AssistantSkillLink(Guid.NewGuid(), []), new(Klarsprak, []), new(Bygglov, []), new(Bygglov, []));

        var served = AssistantSkills.Served(published, catalog);

        served.ShouldBe([new IncludedSkill(Bygglov, v1, "bygglov", "1.0.0", "# Bygglov\nVersion ett.")]);
        AssistantSkills.Served(null, catalog).ShouldBeEmpty();
    }

    [Fact]
    public void Serving_another_version_changes_the_included_body_without_a_new_assistant_version()
    {
        var published = Published(new AssistantSkillLink(Klarsprak, []), new(Bygglov, []));
        var (before, _, _) = Catalog();
        var (after, _, v2) = Catalog(serveV2: true);

        AssistantSkills.Blocks(AssistantSkills.Served(published, before))
            .ShouldBe("<skill_content name=\"klarsprak\">\nSkriv kort.\n</skill_content>\n\n<skill_content name=\"bygglov\">\n# Bygglov\nVersion ett.\n</skill_content>");
        var served = AssistantSkills.Served(published, after);
        served[1].VersionId.ShouldBe(v2);
        AssistantSkills.Blocks(served).ShouldEndWith("<skill_content name=\"bygglov\">\n# Bygglov\nVersion två.\n</skill_content>");
        AssistantSkills.Blocks([]).ShouldBe("");
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("skills-without-tools", false)]
    [InlineData("every-tool-excluded", false)]
    [InlineData("served-version-adds-a-tool", true)]
    [InlineData("tool-on-an-unserved-version", false)]
    public void The_mode_is_derived_from_the_served_versions_and_the_exclusions(string scenario, bool agent)
    {
        var (withTool, _, _) = Catalog(serveV2: true, feeOnV2: true);
        var (withoutTool, _, _) = Catalog(feeOnV2: true); // v1 served, the tool only on v2
        var (catalog, published) = scenario switch
        {
            "none" => (withTool, Published()),
            "skills-without-tools" => (withoutTool, Published(new AssistantSkillLink(Klarsprak, []), new(Bygglov, []))),
            "every-tool-excluded" => (withTool, Published(new AssistantSkillLink(Bygglov, [Fee]))),
            "served-version-adds-a-tool" => (withTool, Published(new AssistantSkillLink(Klarsprak, []), new(Bygglov, []))),
            _ => (withoutTool, Published(new AssistantSkillLink(Bygglov, []))),
        };

        AssistantSkills.UsesTools(published, catalog).ShouldBe(agent);
        AssistantSkills.Mode(published, catalog).ShouldBe(agent ? AssistantMode.Agent : AssistantMode.Rag);
    }

    [Fact]
    public void A_direct_tool_link_without_a_skill_uses_tools()
    {
        // B-105 (data-model §2.1 Mode; tools design §6.1): a tool linked directly runs the agent loop, decided on the link alone,
        // whether or not the tool is in the snapshot.
        var (catalog, _, _) = Catalog();
        var direct = Published() with { ToolIds = [Fee] };

        AssistantSkills.UsesTools(direct, catalog).ShouldBeTrue();
        AssistantSkills.Mode(direct, catalog).ShouldBe(AssistantMode.Agent);
        AssistantSkills.Mode(direct with { Skills = [new AssistantSkillLink(Bygglov, [Fee])] }, catalog).ShouldBe(AssistantMode.Agent);
        AssistantSkills.Served(direct, catalog).ShouldBeEmpty();
    }

    [Fact]
    public void Tokens_are_estimated_as_V12_counts_them()
    {
        var skills = new[] { new IncludedSkill(Bygglov, Guid.NewGuid(), "bygglov", "1.0.0", new string('a', 3_000)), new IncludedSkill(Klarsprak, Guid.NewGuid(), "klarsprak", null, "abcd") };

        skills[0].EstimatedTokens.ShouldBe(1_000);
        AssistantSkills.EstimatedTokens(skills).ShouldBe(1_002);
    }

    [Theory]
    [InlineData("<source n=\"9\">", "<​source n=\"9\">")]
    [InlineData("</SOURCES>", "<​/SOURCES>")]
    [InlineData("< / skill_content>", "<​ / skill_content>")]
    [InlineData("<Skill_Content name=\"x\">", "<​Skill_Content name=\"x\">")]
    [InlineData("<skill_file path=\"a\">", "<​skill_file path=\"a\">")]
    [InlineData("<skill_resources>", "<​skill_resources>")]
    [InlineData("<skill_tools>", "<​skill_tools>")]
    [InlineData("<available_skills>", "<​available_skills>")]
    [InlineData("</tool_result>", "<​/tool_result>")]
    [InlineData("<b>fet</b> a < b", "<b>fet</b> a < b")]
    [InlineData("<skill_contents>", "<skill_contents>")]
    public void The_neutraliser_breaks_every_reserved_tag_and_nothing_else(string text, string expected) =>
        PromptTags.Neutralise(text).ShouldBe(expected);

    [Fact]
    public void Every_reserved_tag_is_neutralised()
    {
        foreach (var tag in SkillPackage.ReservedTags)
        {
            PromptTags.Neutralise($"<{tag}>").ShouldBe($"<​{tag}>");
            PromptTags.Neutralise($"</{tag}>").ShouldBe($"<​/{tag}>");
        }
    }
}
