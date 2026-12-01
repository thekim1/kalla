using System.Text.Json;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>The lethal-trifecta refusal (tools design §5.4): the three legs, <c>ContainsThirdPartyText</c> and <c>OpenWorldHint</c>.</summary>
public sealed class LethalTrifectaTests
{
    private static readonly Guid Website = Guid.NewGuid(), Diary = Guid.NewGuid(), Fee = Guid.NewGuid(), Web = Guid.NewGuid();

    private const string ClosedSchema = """{"type":"object","properties":{"fee_type":{"type":"string","enum":["bygglov"]},"quantity":{"type":"number"},"from":{"type":"string","format":"date"}},"additionalProperties":false}""";
    private const string UrlSchema = """{"type":"object","properties":{"url":{"type":"string","format":"uri"}},"additionalProperties":false}""";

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

    /// <summary>The cases before §5.4's fail-closed walk, each object closed with <c>additionalProperties: false</c>.</summary>
    [Theory]
    [InlineData(ClosedSchema, false)]
    [InlineData(UrlSchema, true)]
    [InlineData("""{"type":"object","properties":{"q":{"type":"string"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"type":["string","null"]}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":true},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"const":"x"}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","properties":{"id":{"type":"string","format":"uuid"}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","properties":{"list":{"type":"array","items":{"type":"string"}}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"type":"object","properties":{"deep":{"type":"string"}},"additionalProperties":false}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"anyOf":[{"type":"number"},{"type":"string"}]}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"o":{"anyOf":[{"type":"number"},{"type":"integer"}]}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","additionalProperties":{"type":"string"}}""", true)]
    [InlineData("""{"type":"object","additionalProperties":false}""", false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("\"not a schema\"", true)]
    public void Free_text_arguments(string schema, bool freeText) => LethalTrifecta.TakesFreeText(Json(schema)).ShouldBe(freeText);

    /// <summary>§5.4's *Free text, fail closed*: open objects, the further keywords, local and other <c>$ref</c>s, cycles.</summary>
    [Theory]
    [InlineData("""{"type":"object","properties":{"n":{"type":"integer"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"n":{"type":"integer"}},"additionalProperties":true}""", true)]
    [InlineData("""{"type":"object","properties":{"n":{"type":"integer"}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","properties":{"n":{"type":"integer"}},"additionalProperties":{"type":"integer"}}""", false)]
    [InlineData("""{"type":"object","properties":{"o":{"type":"object","properties":{"n":{"type":"integer"}}}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object"}""", true)]
    [InlineData("""{"type":"object","patternProperties":{"^x":{"type":"string"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","patternProperties":{"^x":{"type":"integer"}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","properties":{"t":{"type":"array","prefixItems":[{"type":"integer"},{"type":"string"}],"items":false}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"t":{"type":"array","prefixItems":[{"type":"integer"},{"type":"integer"}],"items":false}},"additionalProperties":false}""", false)]
    [InlineData("""{"type":"object","properties":{"t":{"type":"array","prefixItems":[{"type":"integer"}]}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"t":{"type":"array"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"#/$defs/text"}},"additionalProperties":false,"$defs":{"text":{"type":"string"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"#/definitions/text"}},"additionalProperties":false,"definitions":{"text":{"type":"string"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"n":{"$ref":"#/$defs/count"}},"additionalProperties":false,"$defs":{"count":{"type":"integer"}}}""", false)]
    [InlineData("""{"type":"object","properties":{"k":{"$ref":"#/$defs/kind"}},"additionalProperties":false,"$defs":{"kind":{"type":"string","enum":["a","b"]}}}""", false)]
    [InlineData("""{"type":"object","properties":{"p":{"$ref":"#/$defs/a~1b"}},"additionalProperties":false,"$defs":{"a/b":{"type":"string"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"#/$defs/missing"}},"additionalProperties":false,"$defs":{}}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"https://example.com/schema.json#/$defs/count"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"other.json"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":{"$ref":"#"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"n":{"$ref":"#/$defs/node"}},"additionalProperties":false,"$defs":{"node":{"type":"object","properties":{"next":{"$ref":"#/$defs/node"}},"additionalProperties":false}}}""", true)]
    [InlineData("""{"type":"object","properties":{"n":{"$ref":"#/$defs/a"}},"additionalProperties":false,"$defs":{"a":{"$ref":"#/$defs/b"},"b":{"$ref":"#/$defs/a"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/$defs/n"},"b":{"$ref":"#/$defs/n"}},"additionalProperties":false,"$defs":{"n":{"type":"integer"}}}""", false)]
    [InlineData("""{"type":"object","properties":{"q":{"type":"integer"}},"additionalProperties":false,"$defs":{"unused":{"type":"string"}}}""", false)]
    [InlineData("""{"properties":{"n":{"type":"integer"}},"additionalProperties":false}""", true)]
    [InlineData("""{"type":"object","properties":{"q":7},"additionalProperties":false}""", true)]
    public void Free_text_fails_closed(string schema, bool freeText) => LethalTrifecta.TakesFreeText(Json(schema)).ShouldBe(freeText);

    /// <summary>
    /// kalla-mcp-kommun's advertised tools (its <c>tools.golden.json</c>): every object closed, yet <c>fee_type</c> and
    /// <c>area</c> are open strings, so both take free text; <c>openWorldHint: false</c> keeps them from being a channel.
    /// </summary>
    [Fact]
    public void Kommuns_tools_are_closed_objects_and_no_channel()
    {
        using var golden = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Kalla.Mcp.Kommun", "Contracts", "tools.golden.json")));
        var tools = golden.RootElement.GetProperty("tools").EnumerateArray().ToList();
        tools.Select(t => t.GetProperty("name").GetString()).ShouldBe(["list_fee_types", "calculate_fee"], ignoreOrder: true);
        foreach (var tool in tools)
        {
            var schema = tool.GetProperty("inputSchema");
            schema.GetProperty("additionalProperties").ValueKind.ShouldBe(JsonValueKind.False);
            LethalTrifecta.TakesFreeText(schema).ShouldBeTrue();
            var openWorld = tool.GetProperty("annotations").GetProperty("openWorldHint").GetBoolean();
            openWorld.ShouldBeFalse();
            LethalTrifecta.Evaluate(new("internal", [], [new(Fee, "t", "internal", false, "read", openWorld, schema.Clone())]))
                .ExfiltrationChannel.ShouldBeFalse();
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Kalla.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void A_missing_schema_takes_free_text() => LethalTrifecta.TakesFreeText(default).ShouldBeTrue();

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
