using System.Text.Json;
using Kalla.Answering.Agent;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Tools.Execution;
using ModelContextProtocol.Protocol;

namespace Kalla.Api.Tests;

/// <summary>
/// Which addresses of a tool's result a run remembers (tools design §6.8): the string of a field named <c>url</c> in the structured
/// result, as the model read it, absolute <c>https</c>; nothing from a text. The results go through the hub's own normaliser.
/// </summary>
public sealed class ToolLinksTests
{
    private const string Event = "https://alltomvasterbotten.se/evenemang/prova-pa/";

    private static readonly ToolServerEntry Server = new(Guid.NewGuid(), "evenemang", "Evenemang", ToolServerStates.Active, Classification.Internal, Classification.Public,
        Residency.OnPrem, ContainsThirdPartyText: true);

    /// <summary>The addresses of a result with <paramref name="structured"/>, sent as the SDK sends it: the same JSON as its text (or <paramref name="text"/>).</summary>
    private static IReadOnlyList<string> Links(string? structured, string? text = null, int maxChars = 16_000)
    {
        var result = new CallToolResult
        {
            Content = text is null ? [] : [new TextContentBlock { Text = text }],
            StructuredContent = structured is null ? null : JsonDocument.Parse(structured).RootElement,
        };
        var normalised = CallResultNormaliser.Normalise(result, "evenemang_list_events", Server, maxChars);
        return ToolLinks.In(normalised.Structured, normalised.ModelText);
    }

    [Fact]
    public void A_field_named_url_counts_at_any_depth_once()
    {
        Links($$"""{"url":"{{Event}}","events":[{"title":"Prova på","url":"https://a.example/1"},{"where":{"url":"https://a.example/2"},"url":"{{Event}}"}]}""")
            .ShouldBe([Event, "https://a.example/1", "https://a.example/2"]);
        Links($$"""[[{"url":"{{Event}}"}]]""").ShouldBe([Event]);
    }

    [Theory]
    [InlineData("""{"text":"Läs mer på $"}""")] // in a text
    [InlineData("""{"text":"$"}""")]
    [InlineData("""{"link":"$","Url":"$","URL":"$","uri":"$","href":"$","url ":"$","source_url":"$"}""")] // a field with another name
    [InlineData("""{"text":"{\"url\":\"$\"}"}""")] // a text that looks like JSON
    [InlineData("""{"url":"{\"url\":\"$\"}"}""")]
    [InlineData("""{"url":"Se $"}""")]
    [InlineData("""{"url":["$"]}""")] // not the field's own string
    [InlineData("""{"url":{"text":"$"}}""")]
    [InlineData("\"$\"")]
    public void An_address_that_is_not_the_string_of_a_url_field_does_not_count(string structured) =>
        Links(structured.Replace("$", Event, StringComparison.Ordinal)).ShouldBeEmpty();

    [Fact]
    public void A_text_only_result_gives_none_even_when_its_text_is_json() => Links(null, $$"""{"url":"{{Event}}"}""").ShouldBeEmpty();

    [Theory]
    [InlineData("http://a.example/x")]
    [InlineData("HTTPS://a.example/x")]
    [InlineData("//a.example/x")]
    [InlineData("/evenemang/x")]
    [InlineData("a.example/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("ftp://a.example/x")]
    [InlineData("https://")]
    [InlineData("https:///x")]
    [InlineData("https://?x")]
    [InlineData("https://user@a.example/x")]
    [InlineData("https://user:pw@a.example/x")]
    [InlineData("https://@a.example/x")]
    [InlineData(" https://a.example/x")]
    [InlineData("https://a.example/x ")]
    [InlineData("https://a.example/x y")]
    [InlineData("https://a.example/x\ny")]
    [InlineData("https://a.example/x\ty")]
    [InlineData("https://a.example/x\u200by")]
    [InlineData("https://a.example/\u202ex")]
    [InlineData("https://a.example/x\u00a0y")]
    [InlineData("https://a.example/x\\y")]
    [InlineData("https://a.example/x\"y")]
    [InlineData("https://a.example/<x>")]
    [InlineData("https://a.example/x`y")]
    [InlineData("https://a.example/[x]")]
    [InlineData("https://a.example/x)y")]
    [InlineData("https://a.example/(x")]
    [InlineData("")]
    public void An_address_of_another_form_does_not_count(string address)
    {
        ToolLinks.IsLinkable(address).ShouldBeFalse();
        Links(JsonSerializer.Serialize(new { url = address })).ShouldBeEmpty();
    }

    [Fact]
    public void The_length_and_the_number_are_bounded()
    {
        var longest = "https://a.example/" + new string('x', ToolLinks.MaxLength - 18);
        Links(JsonSerializer.Serialize(new { url = longest })).ShouldBe([longest]);
        Links(JsonSerializer.Serialize(new { url = longest + "x" })).ShouldBeEmpty();
        Links(JsonSerializer.Serialize(Enumerable.Range(1, 300).Select(i => new { url = $"https://a.example/{i}" }))).Count.ShouldBe(ToolLinks.MaxPerRun);
    }

    [Fact]
    public void An_address_past_the_cut_or_across_it_does_not_count_and_neither_does_its_beginning()
    {
        // The text the model reads ends inside the second address: only the first was read whole.
        var structured = $$"""{"events":[{"url":"{{Event}}"},{"url":"https://a.example/langt/kapat"},{"url":"https://a.example/sist"}]}""";
        var cut = structured.IndexOf("/kapat", StringComparison.Ordinal) + CallCut;
        Links(structured, maxChars: cut).ShouldBe([Event]);
        // Over 32 KB the hub keeps no structured result at all.
        Links(JsonSerializer.Serialize(new { url = Event, text = new string('x', CallResultNormaliser.MaxStructuredBytes) })).ShouldBeEmpty();
    }

    /// <summary>The cut's marker and its line break, which take their part of the limit.</summary>
    private static readonly int CallCut = Kalla.Tools.Results.ToolResultTexts.SwedishTruncationMarker.Length + 1;

    [Fact]
    public void An_address_the_model_did_not_read_does_not_count()
    {
        // The server's text for the model says something else than its structured result.
        Links($$"""{"url":"{{Event}}"}""", "Inga evenemang.").ShouldBeEmpty();
        Links($$"""{"url":"{{Event}}"}""", $"Prova på: {Event}").ShouldBe([Event]);
    }

    [Theory]
    [InlineData("""{"url":"https://a.example/?a=1\u0026b=\u00e5"}""")]
    [InlineData("""{"url":"https:\/\/a.example\/?a=1&b=å"}""")]
    public void The_text_may_hold_the_address_with_jsons_escapes(string json) => Links(json, json).ShouldBe(["https://a.example/?a=1&b=å"]);

    [Fact]
    public void A_tool_that_returns_its_own_argument_as_a_url_makes_it_count()
    {
        // The design's rule: the field's name decides, and whoever approves the tool vouches for it (two approvals, §4.4). A tool
        // that echoes an argument in a field named url would let the model choose the address, so such a tool must not be approved.
        Links("""{"url":"https://evil.example/?d=hemligt"}""").ShouldBe(["https://evil.example/?d=hemligt"]);
        Links("""{"query":"https://evil.example/?d=hemligt"}""").ShouldBeEmpty();
    }
}
