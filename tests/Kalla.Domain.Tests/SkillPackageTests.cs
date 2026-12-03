using System.Text.Json.Nodes;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>
/// The skill format and limits (tools design §3.1, §3.4; §11.1's spec cases): name rules, description length, a body over
/// 20,000 characters, reserved tags, a path with <c>..</c>, a 21st file, <c>scripts/</c>, the test questions' shape, and the
/// version labels of §3.5.
/// </summary>
public sealed class SkillPackageTests
{
    private static SkillPackageInput Valid(string name = "bygglov") => new(name, "Besvarar frågor om bygglov.", "# Bygglov\nSvara utifrån plan- och bygglagen.",
        [new("references/avgifter.md", "Avgifter …")], 1, null);

    private static IReadOnlyList<string> Fields(SkillPackageInput input) => [.. SkillPackage.Check(input).Select(p => p.Field)];

    [Fact]
    public void A_valid_package_passes()
    {
        SkillPackage.Check(Valid()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("bygglov", true)]
    [InlineData("hanvisa-till-kontaktcenter", true)]
    [InlineData("a", true)]
    [InlineData("klarsprak2", true)]
    [InlineData("", false)]
    [InlineData("Bygglov", false)]
    [InlineData("-bygglov", false)]
    [InlineData("bygglov-", false)]
    [InlineData("bygg--lov", false)]
    [InlineData("bygg lov", false)]
    [InlineData("bygg_lov", false)]
    [InlineData("klarspråk", false)] // the reference validator accepts Unicode letters; ours is ASCII only (§3.1)
    [InlineData("ålidhem", false)]
    public void The_name_is_ascii_lowercase_words_joined_by_single_hyphens(string name, bool valid)
    {
        SkillPackage.IsValidName(name).ShouldBe(valid);
        Fields(Valid(name)).Contains("slug").ShouldBe(!valid);
    }

    [Fact]
    public void The_name_is_at_most_64_characters()
    {
        SkillPackage.IsValidName(new string('a', 64)).ShouldBeTrue();
        SkillPackage.IsValidName(new string('a', 65)).ShouldBeFalse();
    }

    [Fact]
    public void The_description_is_required_and_at_most_1024_characters()
    {
        Fields(Valid() with { Description = " " }).ShouldBe(["description"]);
        Fields(Valid() with { Description = new string('x', 1_024) }).ShouldBeEmpty();
        Fields(Valid() with { Description = new string('x', 1_025) }).ShouldBe(["description"]);
    }

    [Fact]
    public void A_body_over_20000_characters_is_refused()
    {
        Fields(Valid() with { Instructions = new string('x', 20_000) }).ShouldBeEmpty();
        var problems = SkillPackage.Check(Valid() with { Instructions = new string('x', 20_001) });
        problems.Single().Field.ShouldBe("instructions");
        problems.Single().Rule.ShouldBe($"the instructions are longer than {20_000.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("sv-SE"))} characters"); // #1317
    }

    [Theory]
    [InlineData("Se </skill_content> nedan.", "skill_content")]
    [InlineData("< skill_file name=\"x\">", "skill_file")]
    [InlineData("<SKILL_TOOLS>", "skill_tools")]
    [InlineData("<available_skills>", "available_skills")]
    [InlineData("</ tool_result>", "tool_result")]
    [InlineData("<sources>", "sources")]
    [InlineData("<source n=\"1\">", "source")]
    [InlineData("<skill_resources>", "skill_resources")]
    public void A_reserved_tag_in_the_body_is_refused(string body, string tag)
    {
        SkillPackage.ReservedTagIn(body).ShouldBe(tag);
        var problem = SkillPackage.Check(Valid() with { Instructions = "# Bygglov\n" + body }).Single();
        problem.Field.ShouldBe("instructions");
        problem.Rule.ShouldContain($"<{tag}>");
    }

    [Theory]
    [InlineData("Läs <sourcecode> och <b>fet</b> text.")]
    [InlineData("Ange källa (source) i svaret.")]
    [InlineData("a < skill")]
    public void Text_that_only_resembles_a_tag_passes(string body)
    {
        SkillPackage.ReservedTagIn(body).ShouldBeNull();
    }

    [Theory]
    [InlineData("references/avgifter.md", true)]
    [InlineData("assets/taxa-2026.csv", true)]
    [InlineData("assets/data.json", true)]
    [InlineData("references/notes.txt", true)]
    [InlineData("references/../SKILL.md", false)]
    [InlineData("../references/a.md", false)]
    [InlineData("references/./a.md", false)]
    [InlineData("scripts/run.md", false)]
    [InlineData("scripts/run.py", false)]
    [InlineData("/references/a.md", false)]
    [InlineData("references/sub/a.md", false)]
    [InlineData("references/A.md", false)]
    [InlineData("references/bild.png", false)]
    [InlineData("other/a.md", false)]
    [InlineData("SKILL.md", false)]
    [InlineData("references\\a.md", false)]
    public void Paths_are_one_level_under_references_or_assets_text_only(string path, bool valid)
    {
        (SkillPackage.PathProblem(path) is null).ShouldBe(valid);
    }

    [Fact]
    public void A_path_with_dot_dot_and_a_scripts_path_say_why()
    {
        SkillPackage.PathProblem("references/../x.md")!.ShouldContain("..");
        SkillPackage.PathProblem("scripts/x.md")!.ShouldContain("scripts");
        SkillPackage.PathProblem("references/" + new string('a', 200) + ".md")!.ShouldContain("200");
    }

    [Fact]
    public void A_21st_file_is_refused()
    {
        var twenty = Enumerable.Range(1, 20).Select(i => new SkillFileInput($"references/f{i}.md", "x")).ToList();
        Fields(Valid() with { Files = twenty }).ShouldBeEmpty();
        Fields(Valid() with { Files = [.. twenty, new("references/f21.md", "x")] }).ShouldBe(["files"]);
    }

    [Fact]
    public void File_sizes_types_and_duplicates_are_checked()
    {
        Fields(Valid() with { Files = [new("references/a.md", new string('x', 32_001))] }).ShouldBe(["files[0].content"]);
        // 7 files of 30,000 characters: each within its limit, together above 200,000.
        var big = Enumerable.Range(1, 7).Select(i => new SkillFileInput($"references/f{i}.md", new string('x', 30_000))).ToList();
        Fields(Valid() with { Files = big }).ShouldBe(["files"]);
        Fields(Valid() with { Files = [new("references/a.md", "x"), new("references/a.md", "y")] }).ShouldBe(["files[1].path"]);
        Fields(Valid() with { Files = [new("references/a.md", "binär\u0001")] }).ShouldBe(["files[0].content"]);
        Fields(Valid() with { Files = [new("references/a.md", "Å")] }).ShouldBe(["files[0].content"]); // not NFC
        Fields(Valid() with { Files = [new("references/a.md", "</skill_file>")] }).ShouldBe(["files[0].content"]);
        SkillPackage.MediaTypeOf("references/a.md").ShouldBe("text/markdown");
        SkillPackage.MediaTypeOf("assets/a.csv").ShouldBe("text/csv");
    }

    [Fact]
    public void A_skill_links_at_most_15_tools()
    {
        Fields(Valid() with { ToolLinks = 15 }).ShouldBeEmpty();
        Fields(Valid() with { ToolLinks = 16 }).ShouldBe(["toolIds"]);
    }

    private const string Evals = """
        { "skill_name": "bygglov",
          "evals": [
            { "id": 1, "prompt": "Behöver jag bygglov för en altan på 25 kvadratmeter?",
              "expected_output": "Nej om altanen är lägre än 1,8 m.", "assertions": [ "Nämner höjdgränsen" ],
              "kalla": { "expected_documents": [ { "document_id": "0199a1b2-0000-7000-8000-000000000001" } ], "expect_skill": true, "expected_tools": [] } },
            { "id": 2, "prompt": "Vad kostar bygglov för en tillbyggnad på 25 m²?",
              "kalla": { "expect_skill": true, "expected_tools": [ "kommun/calculate_fee" ] } },
            { "id": 3, "prompt": "När töms soptunnorna på Ålidhem?", "kalla": { "expect_skill": false } } ] }
        """;

    [Fact]
    public void The_design_example_of_evals_json_passes_and_counts_its_negative()
    {
        var (count, problems) = SkillPackage.CheckTestQuestions(JsonNode.Parse(Evals));
        problems.ShouldBeEmpty();
        count.ShouldBe(new SkillTestQuestionCount(3, 1));
    }

    [Theory]
    [InlineData("""[]""", "testQuestions")]
    [InlineData("""{ "evals": {} }""", "testQuestions.evals")]
    [InlineData("""{ "evals": [ { "prompt": "x" } ] }""", "testQuestions.evals[0].id")]
    [InlineData("""{ "evals": [ { "id": 1, "prompt": "x" }, { "id": 1, "prompt": "y" } ] }""", "testQuestions.evals[1].id")]
    [InlineData("""{ "evals": [ { "id": 1, "prompt": " " } ] }""", "testQuestions.evals[0].prompt")]
    [InlineData("""{ "evals": [ { "id": 1, "prompt": "x", "kalla": { "expect_skill": "no" } } ] }""", "testQuestions.evals[0].kalla.expect_skill")]
    [InlineData("""{ "evals": [ { "id": 1, "prompt": "x", "kalla": { "expected_tools": [ "calculate_fee" ] } } ] }""", "testQuestions.evals[0].kalla.expected_tools")]
    [InlineData("""{ "evals": [ { "id": 1, "prompt": "x", "assertions": "a" } ] }""", "testQuestions.evals[0].assertions")]
    public void A_malformed_evals_json_is_refused_at_its_field(string json, string field)
    {
        SkillPackage.CheckTestQuestions(JsonNode.Parse(json)).Problems.Select(p => p.Field).ShouldBe([field]);
    }

    [Fact]
    public void At_most_100_test_questions()
    {
        JsonNode Questions(int n) => new JsonObject
        {
            ["evals"] = new JsonArray([.. Enumerable.Range(1, n).Select(i => (JsonNode?)new JsonObject { ["id"] = i, ["prompt"] = $"Fråga {i}" })]),
        };
        SkillPackage.CheckTestQuestions(Questions(100)).Problems.ShouldBeEmpty();
        SkillPackage.CheckTestQuestions(Questions(101)).Problems.Select(p => p.Field).ShouldBe(["testQuestions.evals"]);
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.4.0", true)]
    [InlineData("0.0.1", true)]
    [InlineData("10.20.30", true)]
    [InlineData("1.0", false)]
    [InlineData("01.0.0", false)]
    [InlineData("1.0.0-beta", false)]
    [InlineData("1.0.0+build", false)]
    [InlineData("v1.0.0", false)]
    [InlineData("", false)]
    public void Labels_are_three_numbers_without_tags(string text, bool valid)
    {
        SkillVersionLabel.TryParse(text, out var label).ShouldBe(valid);
        if (valid)
        {
            label.ToString().ShouldBe(text);
        }
    }

    [Fact]
    public void Labels_order_numerically_and_the_next_is_a_patch()
    {
        SkillVersionLabel.TryParse("1.10.0", out var a).ShouldBeTrue();
        SkillVersionLabel.TryParse("1.9.3", out var b).ShouldBeTrue();
        (a > b).ShouldBeTrue();
        SkillVersionLabel.Next(null).ShouldBe(SkillVersionLabel.First);
        SkillVersionLabel.Next(b).ToString().ShouldBe("1.9.4");
    }

    [Fact]
    public void The_content_hash_changes_with_any_part_and_not_with_order()
    {
        var file = (Path: "references/a.md", Sha256: SkillPackage.FileHash("x"));
        var other = (Path: "references/b.md", Sha256: SkillPackage.FileHash("y"));
        var tool = Guid.CreateVersion7();
        var hash = SkillPackage.ContentHash("bygglov", "d", "body", null, "{}", "{}", [file, other], [tool]);
        hash.Length.ShouldBe(32);
        SkillPackage.ContentHash("bygglov", "d", "body", null, "{}", "{}", [other, file], [tool]).ShouldBe(hash);
        SkillPackage.ContentHash("bygglov", "d", "body2", null, "{}", "{}", [file, other], [tool]).ShouldNotBe(hash);
        SkillPackage.ContentHash("bygglov", "d", "body", null, "{}", "{}", [file], [tool]).ShouldNotBe(hash);
        SkillPackage.ContentHash("bygglov", "d", "body", null, "{}", "{}", [file, other], []).ShouldNotBe(hash);
        // Length prefixes: moving text from one field to the next is another content.
        SkillPackage.ContentHash("bygglov", "db", "ody", null, "{}", "{}", [file, other], [tool]).ShouldNotBe(hash);
    }

    [Fact]
    public void Tokens_are_estimated_at_three_characters()
    {
        SkillPackage.EstimateTokens("").ShouldBe(0);
        SkillPackage.EstimateTokens("abcd").ShouldBe(2);
        SkillPackage.EstimateTokens(new string('x', 18_000)).ShouldBe(6_000);
    }
}
