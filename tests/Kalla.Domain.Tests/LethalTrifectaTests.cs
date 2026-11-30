using System.Text.Json;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>The lethal-trifecta refusal (tools design §5.4): the three legs, <c>ContainsThirdPartyText</c> and <c>OpenWorldHint</c>.</summary>
public sealed class LethalTrifectaTests
{
    private static readonly Guid Website = Guid.NewGuid(), Diary = Guid.NewGuid(), Fee = Guid.NewGuid(), Web = Guid.NewGuid();

    private const string ClosedSchema = """{"type":"object","properties":{"fee_type":{"type":"string","enum":["bygglov"]},"quantity":{"type":"number"},"from":{"type":"string","format":"date"}}}""";
    private const string UrlSchema = """{"type":"object","properties":{"url":{"type":"string","format":"uri"}}}""";

    private static TrifectaCollectionEntry Collection(Guid id, string level, bool thirdParty) => new(id, "c", level, thirdParty);

    private static TrifectaToolEntry Tool(Guid id, string result = "public", bool serverThirdParty = false, string risk = "read", bool? openWorld = false,
        string schema = ClosedSchema) => new(id, "t", result, serverThirdParty, risk, openWorld, Json(schema));

    public static TheoryData<string, TrifectaComposition, bool, bool, bool> Cases() => new()
    {
        { "a public assistant over its own website, no tools", new("public", [Collection(Website, "public", false)], []), false, false, false },
        { "the mock fee calculator in an internal assistant", new("internal", [Collection(Website, "public", false)], [Tool(Fee)]), true, false, false },
        { "an internal assistant over third-party text, closed tools", new("internal", [Collection(Diary, "internal", true)], [Tool(Fee)]), true, true, false },
        { "ContainsThirdPartyText defaults to true", new("public", [new TrifectaCollectionEntry(Diary, "c", "public")], []), false, true, false },
        { "a server with third-party text", new("public", [], [Tool(Fee, serverThirdParty: true)]), false, true, false },
        { "OpenWorldHint absent counts as open", new("public", [], [Tool(Web, openWorld: null)]), false, true, false },
        { "an open tool taking a URL", new("public", [], [Tool(Web, openWorld: true, schema: UrlSchema)]), false, true, true },
        { "all three: internal, third-party, open URL tool", new("internal", [Collection(Website, "public", false)], [Tool(Web, openWorld: null, schema: UrlSchema)]), true, true, true },
        { "all three through a tool's result level", new("public", [Collection(Diary, "public", true)], [Tool(Fee, result: "internal"), Tool(Web, openWorld: true, schema: UrlSchema)]), true, true, true },
        { "a write tool is a channel", new("sensitive", [Collection(Diary, "sensitive", true)], [Tool(Fee, risk: "write")]), true, true, true },
        { "an open tool with closed arguments is no channel", new("internal", [Collection(Diary, "internal", true)], [Tool(Web, openWorld: true)]), true, true, false },
        { "a closed tool with a URL argument is no channel", new("internal", [Collection(Diary, "internal", true)], [Tool(Web, schema: UrlSchema)]), true, true, false },
        { "an unknown level counts as non-public", new("secret", [], []), true, false, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Legs(string name, TrifectaComposition composition, bool a, bool b, bool c)
    {
        _ = name;
        var result = LethalTrifecta.Evaluate(composition);
        result.NonPublicData.ShouldBe(a);
        result.ThirdPartyText.ShouldBe(b);
        result.ExfiltrationChannel.ShouldBe(c);
        result.Refused.ShouldBe(a && b && c);
    }

    [Fact]
    public void The_refusal_lists_the_contributing_collections_and_tools()
    {
        var result = LethalTrifecta.Evaluate(new("internal",
            [Collection(Website, "public", false), Collection(Diary, "public", true)],
            [Tool(Fee), Tool(Web, openWorld: true, schema: UrlSchema)]));
        result.Refused.ShouldBeTrue();
        TrifectaResult.Code.ShouldBe("lethal_trifecta");
        result.Collections.ShouldBe([Diary]);
        result.Tools.ShouldBe([Web]);
    }

    [Theory]
    [InlineData(ClosedSchema, false)]
    [InlineData(UrlSchema, true)]
    [InlineData("""{"type":"object","properties":{"q":{"type":"string"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"type":["string","null"]}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":true}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"const":"x"}}}""", false)]
    [InlineData("""{"type":"object","properties":{"id":{"type":"string","format":"uuid"}}}""", false)]
    [InlineData("""{"type":"object","properties":{"list":{"type":"array","items":{"type":"string"}}}}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"type":"object","properties":{"deep":{"type":"string"}}}}}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"anyOf":[{"type":"number"},{"type":"string"}]}}}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"anyOf":[{"type":"number"},{"type":"integer"}]}}}""", false)]
    [InlineData("""{"type":"object","additionalProperties":{"type":"string"}}""", true)]
    [InlineData("""{"type":"object"}""", false)]
    [InlineData("true", true)]
    [InlineData("\"not a schema\"", true)]
    public void Free_text_arguments(string schema, bool freeText) => LethalTrifecta.TakesFreeText(Json(schema)).ShouldBe(freeText);

    [Fact]
    public void A_missing_schema_takes_free_text() => LethalTrifecta.TakesFreeText(default).ShouldBeTrue();

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
