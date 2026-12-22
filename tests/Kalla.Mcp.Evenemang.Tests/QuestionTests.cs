using System.Globalization;
using System.Text.Json;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// The 15 questions of <c>Fixtures/questions.json</c> (tools design §8.6), each over the MCP protocol against the server
/// reading <c>events-page.html</c>, with the row's clock as <c>Events:Now</c> and the arguments a good call has.
/// </summary>
public sealed class QuestionTests
{
    public static TheoryData<int, string> Questions
    {
        get
        {
            var data = new TheoryData<int, string>();
            foreach (var row in Rows())
            {
                data.Add(row.GetProperty("id").GetInt32(), row.GetProperty("question").GetString()!);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Questions))]
    public async Task The_question_gets_the_expected_events(int id, string question)
    {
        var row = Rows().Single(r => r.GetProperty("id").GetInt32() == id);
        var expected = row.GetProperty("expected");
        using var factory = new EvenemangFactory();
        factory.Settings["Events:Now"] = row.GetProperty("now").GetString();

        var result = await factory.SearchAsync(row.GetProperty("arguments").GetRawText());

        Sample.At(result, "status").ShouldBe(Sample.At(expected, "status"), question);
        Sample.At(result, "period", "from").ShouldBe(Sample.At(expected, "from"));
        Sample.At(result, "period", "to").ShouldBe(Sample.At(expected, "to"));
        (Sample.At(result, "now", "date") + "T" + Sample.At(result, "now", "time") + ":00").ShouldBe(row.GetProperty("now").GetString());
        result.GetProperty("total").GetInt32().ShouldBe(expected.GetProperty("total").GetInt32());

        var events = result.GetProperty("events").EnumerateArray().ToList();
        var expectedEvents = expected.GetProperty("events").EnumerateArray().ToList();
        events.Count.ShouldBe(expectedEvents.Count);
        foreach (var (actual, wanted) in events.Zip(expectedEvents))
        {
            actual.GetProperty("title").GetString().ShouldBe(wanted.GetProperty("title").GetString());
            actual.GetProperty("free").GetBoolean().ShouldBe(wanted.GetProperty("free").GetBoolean());
            if (wanted.TryGetProperty("text", out var text))
            {
                actual.GetProperty("text").GetString().ShouldBe(text.GetString());
            }

            // The file lists every occurrence; the tool shows 14 and counts the rest.
            var all = wanted.GetProperty("occurrences").EnumerateArray().Select(o => o.GetString()!).ToList();
            actual.GetProperty("occurrences").EnumerateArray().Select(Occurrence).ShouldBe(all.Take(14));
            actual.GetProperty("more_occurrences").GetInt32().ShouldBe(Math.Max(0, all.Count - 14));
            actual.GetProperty("url").GetString()!.ShouldStartWith("https://alltomvasterbotten.se/evenemang/");
        }
    }

    [Fact]
    public void There_are_15_questions_and_the_page_holds_the_fixture()
    {
        Rows().Count.ShouldBe(15);
        var page = File.ReadAllText(EvenemangFactory.Fixture("events-page.html"));
        page.ShouldContain(File.ReadAllText(EvenemangFactory.Fixture("events.json")).Trim());
    }

    private static string Occurrence(JsonElement o)
    {
        var date = DateOnly.ParseExact(o.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        o.GetProperty("weekday").GetString().ShouldBe(date.ToString("dddd", CultureInfo.GetCultureInfo("sv-SE")));
        return $"{o.GetProperty("date").GetString()} {o.GetProperty("start").GetString()}/{o.GetProperty("end").GetString()}";
    }

    private static List<JsonElement> Rows()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(EvenemangFactory.Fixture("questions.json")));
        return [.. json.RootElement.EnumerateArray().Select(r => r.Clone())];
    }
}
