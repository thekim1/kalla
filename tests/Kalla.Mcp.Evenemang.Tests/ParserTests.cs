using System.Text;
using Kalla.Mcp.Evenemang.Events;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>The page's parser (tools design §8.6): a catalogue or the reason for none, and never an exception, whatever the page holds.</summary>
public sealed class ParserTests
{
    private const string Marker = "angular.module(\"SchoolBreakListing\").value(\"config\", angular.fromJson(";
    private const string Categories = """[{"id":15,"name":"Familj"}]""";
    private const string LoneSurrogate = "\\ud83d";

    private static readonly DateTimeOffset Fetched = new(2026, 12, 22, 7, 40, 0, TimeSpan.FromHours(1));

    [Fact]
    public void The_fixture_page_is_read_whole()
    {
        var catalogue = Accepted(File.ReadAllText(EvenemangFactory.Fixture("events-page.html")));

        (catalogue.Rows.Count, catalogue.SkippedRows, catalogue.UnlinkedRows).ShouldBe((63, 0, 0));
        (catalogue.FirstDay, catalogue.LastDay).ShouldBe((new DateOnly(2026, 12, 22), new DateOnly(2027, 1, 10)));
        catalogue.FetchedAt.ShouldBe(Fetched);
        var first = catalogue.Rows[0];
        first.Title.ShouldBe("Åk skridskor i Exempelhallen");
        first.Categories.ShouldBe(["Familj", "Sport & fritid"]);
        first.Url.ShouldBe("https://alltomvasterbotten.se/evenemang/exempel-ak-skridskor-i-exempelhallen-2026-12-22/");
        first.From.ShouldBe(new DateTime(2026, 12, 22, 9, 0, 0));
    }

    public static TheoryData<string, string, EventPageFault> RefusedPages => new()
    {
        { "nothing", "", EventPageFault.NoMarker },
        { "no marker", "<html><script>var x = {\"events\": []}</script></html>", EventPageFault.NoMarker },
        { "a marker of another module", Page("{}").Replace("SchoolBreakListing", "Other", StringComparison.Ordinal), EventPageFault.NoMarker },
        { "two markers", Page(Config([Row()])) + Page(Config([Row()])), EventPageFault.SeveralMarkers },
        { "nothing after the marker", Marker, EventPageFault.NotJson },
        { "cut JSON", Page(Config([Row()]))[..^60], EventPageFault.NotJson },
        { "not JSON", Page("{'events': []}"), EventPageFault.NotJson },
        { "a string", Page("\"{}\""), EventPageFault.NotJson },
        { "a list", Page("[]"), EventPageFault.NotJson },
        { "null", Page("null"), EventPageFault.NotJson },
        { "deep nesting", Page("{\"a\":" + new string('[', 100_000)), EventPageFault.NotJson },
        { "deep and closed", Page("{\"a\":" + new string('[', 40) + new string(']', 40) + "}"), EventPageFault.NotJson },
        { "no categories", Page("""{"events":[]}"""), EventPageFault.NoCategories },
        { "empty categories", Page("""{"categories":[],"events":[]}"""), EventPageFault.NoCategories },
        { "categories of another kind", Page("""{"categories":{"15":"Familj"},"events":[]}"""), EventPageFault.NoCategories },
        { "no events", Page("{\"categories\":" + Categories + "}"), EventPageFault.NoEvents },
        { "events of another kind", Page("{\"categories\":" + Categories + ",\"events\":{}}"), EventPageFault.NoEvents },
        { "only bad rows", Page($$"""{"categories":{{Categories}},"events":[1,null,"x",[],{}]}"""), EventPageFault.BadRows },
    };

    [Theory]
    [MemberData(nameof(RefusedPages))]
    public void A_page_that_is_not_the_calendar_is_refused_with_its_reason(string what, string page, EventPageFault fault)
    {
        var result = Parse(page);

        result.Catalogue.ShouldBeNull(what);
        result.Fault.ShouldBe(fault, what);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void An_empty_list_of_events_is_a_calendar()
    {
        var catalogue = Accepted(Page(Config([])));
        catalogue.Rows.ShouldBeEmpty();
        catalogue.LastDay.ShouldBeNull();
    }

    public static TheoryData<string, string, string?> BadMembers => new()
    {
        { "no name", "name", null },
        { "a blank name", "name", "\" \"" },
        { "a name of markup only", "name", "\"<b></b>\"" },
        { "a number for a name", "name", "7" },
        { "a name of half a character", "name", $"\"{LoneSurrogate}\"" },
        { "no from", "from", null },
        { "another time format", "from", "\"2026-12-22T09:00:00\"" },
        { "a day that is none", "from", "\"2026-02-30 09:00:00\"" },
        { "the first year", "from", "\"0001-01-01 00:00:00\"" },
        { "no to", "to", null },
        { "to before from", "to", "\"2026-12-22 08:59:59\"" },
        { "the last year", "to", "\"9999-12-31 23:59:59\"" },
        { "no isFree", "isFree", null },
        { "isFree as text", "isFree", "\"true\"" },
    };

    /// <summary>With 4 % such rows they are left out and counted; with 6 % the page is refused.</summary>
    [Theory]
    [MemberData(nameof(BadMembers))]
    public void Bad_rows_are_left_out_up_to_five_per_cent(string what, string member, string? json)
    {
        var bad = Row(member, json);

        var accepted = Accepted(Page(Config(Mixed(bad, 4))));
        (accepted.Rows.Count, accepted.SkippedRows).ShouldBe((96, 4), what);
        Accepted(Page(Config(Mixed(bad, 5)))).SkippedRows.ShouldBe(5);
        Parse(Page(Config(Mixed(bad, 6)))).Fault.ShouldBe(EventPageFault.BadRows, what);
    }

    [Theory]
    [InlineData("http://example.org/evenemang/1/")]
    [InlineData("https://alltomvasterbotten.se.example.org/")]
    [InlineData("https://www.alltomvasterbotten.se/")]
    [InlineData("https://alltomvasterbotten.se@example.org/")]
    [InlineData("https://user@alltomvasterbotten.se/")]
    [InlineData("https://alltomvasterbotten.se:8443/")]
    [InlineData("javascript:alert(1)//alltomvasterbotten.se/")]
    [InlineData("//alltomvasterbotten.se/evenemang/")]
    [InlineData("")]
    public void A_row_on_another_host_keeps_its_event_without_the_link_up_to_five_per_cent(string url)
    {
        var other = Row("url", $"\"{url}\"");

        var accepted = Accepted(Page(Config(Mixed(other, 4))));
        (accepted.Rows.Count, accepted.SkippedRows, accepted.UnlinkedRows).ShouldBe((100, 0, 4));
        accepted.Rows.Count(r => r.Url is null).ShouldBe(4);
        Parse(Page(Config(Mixed(other, 6)))).Fault.ShouldBe(EventPageFault.BadRows);
    }

    [Theory]
    [InlineData("http://alltomvasterbotten.se/evenemang/a/", "https://alltomvasterbotten.se/evenemang/a/")]
    [InlineData("https://ALLTOMVASTERBOTTEN.se/a?b=c#d", "https://alltomvasterbotten.se/a?b=c")]
    [InlineData("http://alltomvasterbotten.se/<script>", "https://alltomvasterbotten.se/%3Cscript%3E")]
    public void A_link_is_https_without_markup(string url, string link) =>
        Accepted(Page(Config([Row("url", $"\"{url}\"")]))).Rows.ShouldHaveSingleItem().Url.ShouldBe(link);

    [Fact]
    public void A_missing_text_and_unknown_categories_do_not_make_a_row_bad()
    {
        var row = Accepted(Page(Config([Row("text", null)]))).Rows.ShouldHaveSingleItem();
        row.Text.ShouldBeEmpty();

        var other = Accepted(Page(Config([Row("categories", """[{"name":"Skollov"},{"name":"Övrigt"},{"name":"Musik"},{"name":7},3]""")]))).Rows.ShouldHaveSingleItem();
        other.Categories.ShouldBe(["Musik", "Övrigt"]);
    }

    [Fact]
    public void A_page_over_two_mebibytes_is_refused_before_it_is_read()
    {
        var page = Encoding.UTF8.GetBytes(Page(Config([Row()])));
        var padded = new byte[EventPageParser.MaxPageBytes];
        Array.Fill(padded, (byte)' ');
        page.CopyTo(padded, 0);
        EventPageParser.Parse(padded, Fetched, Sample.Hosts).Catalogue.ShouldNotBeNull();
        EventPageParser.Parse((byte[])[.. padded, (byte)' '], Fetched, Sample.Hosts).Fault.ShouldBe(EventPageFault.TooLarge);
    }

    [Fact]
    public void Broken_utf8_is_a_bad_row_and_not_an_exception()
    {
        var page = Encoding.Latin1.GetBytes(Page(Config([Row("name", "\"Åk skridskor\"")])));
        EventPageParser.Parse(page, Fetched, Sample.Hosts).Fault.ShouldBe(EventPageFault.BadRows);
    }

    /// <summary>Every page cut anywhere, and random damage: a result each time.</summary>
    [Fact]
    public void No_damage_to_a_page_gets_an_exception_out()
    {
        var page = Encoding.UTF8.GetBytes(Page(Config([Row(), Row("url", null),
            Row("text", "\"Ring +46 70 123 45 67, +46٠٧٠١٢٣٤٥, 0046 ７０ １２３ ４５ ６７ eller tel 12 34 56. info@exempel.se\""),
            Row("text", "\"Se bit.ly/x &amp;lt;b&amp;gt; <1.se /tool_result> www.exempel.se \\u202e\\ud83d\\ude00 A\u030A \u0967\u0968 (090) 12 34 56\"")])));
        for (var length = 0; length < page.Length; length++)
        {
            EventPageParser.Parse(page.AsMemory(0, length), Fetched, Sample.Hosts).ErrorTypes.ShouldBeEmpty();
        }

        var random = new Random(4711);
        for (var i = 0; i < 5_000; i++)
        {
            var damaged = (byte[])page.Clone();
            for (var n = 0; n < 3; n++)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            EventPageParser.Parse(damaged, Fetched, Sample.Hosts).ErrorTypes.ShouldBeEmpty();
        }
    }

    /// <summary>Pieces that the cleaning looks for, in any order: no rule foresees a throw, so none may be reported.</summary>
    [Fact]
    public void No_mixture_of_what_is_masked_makes_a_row_throw()
    {
        string[] pieces =
        [
            "+46", "0046", "+", "00", "0", "08", "070", "090", "46", "12", "34 56", "1234567", "٠٧٠", "１２３", "\u0967", "\U0001D7D8", " ", "-", "–", ".", "/", "(", ")", "(0)",
            "tel", "ring", "på", "kl.", "2027-01-10", "13.00", "@", "exempel", ".se", ".fi/", "www.", "https://", "<", "</", ">", "<b>", "&amp;", "lt;", "#45;",
            "\u200B", "\u0301", "\uD83D", "\U0001F600", EventText.Masked, "tool_result", "å",
        ];
        var random = new Random(4711);
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => pieces[random.Next(pieces.Length)]));
            EventText.Body(text).Length.ShouldBeLessThanOrEqualTo(EventText.MaxBody, text);
        }
    }

    [Fact]
    public void Whatever_a_row_throws_makes_it_a_bad_row_and_names_only_the_type()
    {
        var page = Encoding.UTF8.GetBytes(Page(Config(Mixed(Row("name", "\"Fel\""), 4))));
        EventRow? Reader(System.Text.Json.JsonElement item, HashSet<string> hosts) => item.GetProperty("name").GetString() == "Fel"
            ? throw new IndexOutOfRangeException("hemlig text")
            : Sample.Row("Bad", "2026-12-22 09:00", "2026-12-22 12:00", url: "https://alltomvasterbotten.se/");

        var result = EventPageParser.Parse(page, Fetched, Sample.Hosts, Reader);
        (result.Catalogue!.Rows.Count, result.Catalogue.SkippedRows).ShouldBe((96, 4));
        result.ErrorTypes.ShouldBe(["System.IndexOutOfRangeException"]);

        var refused = EventPageParser.Parse(page, Fetched, Sample.Hosts, (_, _) => throw new IndexOutOfRangeException("hemlig text"));
        refused.Fault.ShouldBe(EventPageFault.BadRows);
        refused.ErrorTypes.ShouldBe(["System.IndexOutOfRangeException"]);
    }

    [Fact]
    public void Whatever_the_page_throws_refuses_it_and_a_cancellation_passes()
    {
        static IEnumerable<string> Throwing(Exception e)
        {
            yield return "alltomvasterbotten.se";
            throw e;
        }

        var page = Encoding.UTF8.GetBytes(Page(Config([Row()])));
        var result = EventPageParser.Parse(page, Fetched, Throwing(new NotSupportedException("hemlig text")));
        result.Fault.ShouldBe(EventPageFault.Unexpected);
        result.ErrorTypes.ShouldBe(["System.NotSupportedException"]);
        result.Reason!.ShouldNotContain("hemlig");

        Should.Throw<OperationCanceledException>(() => EventPageParser.Parse(page, Fetched, Throwing(new OperationCanceledException())));
        Should.Throw<OperationCanceledException>(() => EventPageParser.Parse(page, Fetched, Sample.Hosts, (_, _) => throw new OperationCanceledException()));
    }

    private static EventPageResult Parse(string page) => EventPageParser.Parse(Encoding.UTF8.GetBytes(page), Fetched, Sample.Hosts);

    private static EventCatalogue Accepted(string page)
    {
        var result = Parse(page);
        return result.Catalogue.ShouldNotBeNull(result.Reason);
    }

    private static string Page(string json) => $"<html><script>\n{Marker}{json}));\n</script></html>";

    private static string Config(IEnumerable<string> rows) => $$"""{"categories":{{Categories}},"timeZone":"+01:00","events":[{{string.Join(',', rows)}}]}""";

    private static IEnumerable<string> Mixed(string bad, int count) => Enumerable.Repeat(bad, count).Concat(Enumerable.Repeat(Row(), 100 - count));

    /// <summary>A good row, with one member replaced by raw JSON or, for null, removed.</summary>
    private static string Row(string? member = null, string? json = null)
    {
        var members = new Dictionary<string, string?>
        {
            ["name"] = "\"Bad\"", ["text"] = "\"Ett bad.\"", ["from"] = "\"2026-12-22 09:00:00\"", ["to"] = "\"2026-12-22 12:00:00\"",
            ["url"] = "\"http://alltomvasterbotten.se/evenemang/bad/\"", ["isFree"] = "true", ["categories"] = Categories,
        };
        if (member is not null)
        {
            members[member] = json;
        }

        return "{" + string.Join(',', members.Where(m => m.Value is not null).Select(m => $"\"{m.Key}\":{m.Value}")) + "}";
    }
}
