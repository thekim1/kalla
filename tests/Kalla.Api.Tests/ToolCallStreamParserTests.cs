using Kalla.Answering.Chat;
using Kalla.Infrastructure.Gateway;

namespace Kalla.Api.Tests;

/// <summary>
/// <see cref="ToolCallStreamParser"/> (tools design §6.4, §6.7, §11.1): the calls of a step put together from their fragments,
/// whatever the split; malformed calls reported, never thrown; and the stream lines' <c>tool_calls</c> read only on a tool step.
/// </summary>
public sealed class ToolCallStreamParserTests
{
    private const string Arguments = """{"query":"bygglov altan","limit":3,"note":"åäö 🙂 \"citat\""}""";

    private static ToolCallStreamParser Parse(IEnumerable<GatewayStreamEvent> events)
    {
        var parser = new ToolCallStreamParser();
        foreach (var item in events)
        {
            parser.Add(item);
        }

        return parser;
    }

    /// <summary>The arguments cut at <paramref name="cuts"/>, the first fragment carrying the id and the name only.</summary>
    private static IEnumerable<GatewayStreamEvent> Fragments(int index, string id, string name, string arguments, params int[] cuts)
    {
        yield return new GatewayStreamEvent.ToolCallDelta(index, id, name, null);
        var at = 0;
        foreach (var cut in cuts.Append(arguments.Length))
        {
            yield return new GatewayStreamEvent.ToolCallDelta(index, null, null, arguments[at..cut]);
            at = cut;
        }
    }

    [Fact]
    public void Arguments_split_at_every_position_parse_the_same()
    {
        var expected = new ParsedToolCall(0, "call_1", "search_knowledge", Arguments, null);
        for (var cut = 0; cut <= Arguments.Length; cut++)
        {
            Parse(Fragments(0, "call_1", "search_knowledge", Arguments, cut)).Calls.ShouldBe([expected], $"cut at {cut}");
        }

        // One character per fragment, the emoji's surrogate pair split too, and a text before the call.
        var single = Parse([new GatewayStreamEvent.Delta("Ett ögonblick."), .. Fragments(0, "call_1", "search_knowledge", Arguments, [.. Enumerable.Range(1, Arguments.Length - 1)])]);
        single.Calls.ShouldBe([expected]);
        single.Text.ShouldBe("Ett ögonblick.");
    }

    [Fact]
    public void Interleaved_calls_come_out_in_the_models_order_with_their_own_id_name_and_arguments()
    {
        GatewayStreamEvent[] events =
        [
            new GatewayStreamEvent.ToolCallDelta(1, "call_b", "current_date", ""),
            new GatewayStreamEvent.ToolCallDelta(0, "call_a", "search_knowledge", """{"que"""),
            new GatewayStreamEvent.ToolCallDelta(2, "call_c", "kommun_calculate_fee", """{"area":"""),
            new GatewayStreamEvent.ToolCallDelta(0, null, null, """ry":"avgift"}"""),
            new GatewayStreamEvent.ToolCallDelta(2, null, null, "25}"),
            new GatewayStreamEvent.ToolCallDelta(1, "call_b", "current_date", null), // a provider repeating the id and name
            new GatewayStreamEvent.Finish("tool_calls"),
            new GatewayStreamEvent.Usage(new GatewayTokens(100, 0, 20)),
            new GatewayStreamEvent.End(0.0001m),
        ];

        var parser = Parse(events);

        parser.Calls.ShouldBe([
            new ParsedToolCall(0, "call_a", "search_knowledge", """{"query":"avgift"}""", null),
            new ParsedToolCall(1, "call_b", "current_date", "{}", null),
            new ParsedToolCall(2, "call_c", "kommun_calculate_fee", """{"area":25}""", null)]);
        (parser.HasToolCalls, parser.FinishReason, parser.Usage, parser.Ended, parser.CostUsd).ShouldBe((true, "tool_calls", new GatewayTokens(100, 0, 20), true, 0.0001m));
        parser.Text.ShouldBeEmpty();
    }

    [Fact]
    public void Malformed_calls_are_reported_per_call_and_the_others_parse()
    {
        GatewayStreamEvent[] events =
        [
            new GatewayStreamEvent.ToolCallDelta(0, "call_a", "get_overview", """{"broken": """),
            new GatewayStreamEvent.ToolCallDelta(1, "call_b", "list_assistants", "[1,2]"),
            new GatewayStreamEvent.ToolCallDelta(2, null, null, "{}"),
            new GatewayStreamEvent.ToolCallDelta(3, "call_d", "get_overview", "{}"),
        ];

        Parse(events).Calls.ShouldBe([
            new ParsedToolCall(0, "call_a", "get_overview", """{"broken": """, ToolCallProblem.InvalidJson),
            new ParsedToolCall(1, "call_b", "list_assistants", "[1,2]", ToolCallProblem.NotAnObject),
            new ParsedToolCall(2, "call_2", "", "{}", ToolCallProblem.MissingName),
            new ParsedToolCall(3, "call_d", "get_overview", "{}", null)]);
    }

    [Fact]
    public void Arguments_over_8_KiB_are_too_large_and_not_kept()
    {
        var big = "{\"q\":\"" + new string('x', ToolCallStreamParser.MaxArgumentBytes) + "\"}";
        var parser = Parse(Fragments(0, "call_a", "search_knowledge", big, 4000, 8000));
        parser.Calls.ShouldBe([new ParsedToolCall(0, "call_a", "search_knowledge", "", ToolCallProblem.TooLarge)]);

        // Counted in UTF-8 bytes: 3,000 'å' are 6,000 bytes and fit, 5,000 do not.
        Parse(Fragments(0, "c", "t", "{\"q\":\"" + new string('å', 3000) + "\"}")).Calls[0].Problem.ShouldBeNull();
        Parse(Fragments(0, "c", "t", "{\"q\":\"" + new string('å', 5000) + "\"}")).Calls[0].Problem.ShouldBe(ToolCallProblem.TooLarge);
    }

    [Fact]
    public void Text_deltas_are_returned_and_kept()
    {
        var parser = new ToolCallStreamParser();
        parser.Add(new GatewayStreamEvent.Delta("Hej")).ShouldBe("Hej");
        parser.Add(new GatewayStreamEvent.Delta(" då")).ShouldBe(" då");
        parser.Add(new GatewayStreamEvent.Finish("stop")).ShouldBeNull();
        (parser.Text, parser.HasToolCalls, parser.Calls.Count, parser.FinishReason).ShouldBe(("Hej då", false, 0, "stop"));
    }

    [Fact]
    public void Stream_lines_carry_tool_call_fragments_only_on_a_tool_step()
    {
        const string Line = """data: {"choices":[{"index":0,"delta":{"content":"x","tool_calls":[{"index":5,"id":"call_b","type":"function","function":{"name":"n","arguments":"{\"a\""}},{"function":{"arguments":"1"}},7]},"finish_reason":null}]}""";
        var answer = new List<GatewayStreamEvent>();
        GatewayStreamLine.Read(Line, answer).ShouldBeTrue();
        answer.ShouldBe([new GatewayStreamEvent.Delta("x")]);

        var step = new List<GatewayStreamEvent>();
        GatewayStreamLine.Read(Line, step, toolCalls: true).ShouldBeTrue();
        step.ShouldBe([
            new GatewayStreamEvent.Delta("x"), new GatewayStreamEvent.ToolCallDelta(5, "call_b", "n", "{\"a\""),
            new GatewayStreamEvent.ToolCallDelta(1, null, null, "1")]); // no index: its position in the array; a non-object carries nothing
    }
}
