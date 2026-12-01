using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>
/// The loop guard of tools design §6.10 (<see cref="RepeatedToolCalls"/>) and the neutraliser's count (<see cref="PromptTags"/>,
/// event 5014), the values the agent loops decide on.
/// </summary>
public sealed class RepeatedToolCallsTests
{
    [Fact]
    public void The_third_identical_call_is_a_repeat_whatever_the_member_order_or_whitespace()
    {
        var first = RepeatedToolCalls.Key("search_knowledge", """{"query":"bygglov","limit":3}""");
        var second = RepeatedToolCalls.Key("search_knowledge", """{ "limit": 3, "query": "bygglov" }""");
        var third = RepeatedToolCalls.Key("search_knowledge", """{"query":"bygglov","limit":3}""");

        second.ShouldBe(first);
        RepeatedToolCalls.IsRepeat([], first).ShouldBeFalse();
        RepeatedToolCalls.IsRepeat([first], second).ShouldBeFalse();
        RepeatedToolCalls.IsRepeat([first, second], third).ShouldBeTrue();
        RepeatedToolCalls.IsRepeat([first, second, third], third).ShouldBeTrue(); // and every one after it
    }

    [Fact]
    public void Another_tool_other_arguments_or_invalid_json_are_different_calls()
    {
        var key = RepeatedToolCalls.Key("get_overview", "{}");
        RepeatedToolCalls.Key("list_assistants", "{}").ShouldNotBe(key);
        RepeatedToolCalls.Key("get_overview", """{"q":1}""").ShouldNotBe(key);
        RepeatedToolCalls.Key("get_overview", """{"q":1.0}""").ShouldBe(RepeatedToolCalls.Key("get_overview", """{"q":1}""")); // canonical numbers

        var broken = RepeatedToolCalls.Key("get_overview", """{"broken": """);
        broken.ShouldBe("get_overview\n{\"broken\": ");
        RepeatedToolCalls.IsRepeat([broken, broken], RepeatedToolCalls.Key("get_overview", """{"broken": """)).ShouldBeTrue();
        RepeatedToolCalls.IsRepeat([key, broken], key).ShouldBeFalse();
    }

    [Fact]
    public void The_neutraliser_counts_what_it_changed_and_a_second_pass_changes_nothing()
    {
        var once = PromptTags.Neutralise("<tool_result>x</TOOL_RESULT> < source > <b>", out var count);
        count.ShouldBe(3);
        PromptTags.Neutralise(once, out var again).ShouldBe(once);
        again.ShouldBe(0);
        PromptTags.Neutralise(once).ShouldBe(once);
    }
}
