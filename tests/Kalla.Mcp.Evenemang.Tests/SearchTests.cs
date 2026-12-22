using System.Text;
using System.Text.Json;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Evenemang.Tools;
using Kalla.Mcp.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>Filters, grouping, statuses, age and size of <c>search_events</c> (tools design §8.6), over the protocol.</summary>
public sealed class SearchTests
{
    private const string Now = "2026-12-22T08:00";

    [Theory]
    [InlineData("""{"period":"idag","from":"2026-12-22"}""", EventTools.PeriodAndDates)]
    [InlineData("""{"period":"alla","to":"2026-12-22"}""", EventTools.PeriodAndDates)]
    [InlineData("""{"from":"2026-12-24","to":"2026-12-23"}""", EventTools.ToBeforeFrom)]
    [InlineData("""{"query":"?!"}""", EventTools.NoWord)]
    [InlineData("""{"from":"2026-02-30"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"from":"22 december"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"from":"2026-12-22T08:00:00"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"period":"0"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"period":0}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"category":"Skollov"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"query":"a"}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"limit":0}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"limit":16}""", ToolCallGuard.InvalidArguments)]
    [InlineData("""{"age":5}""", ToolCallGuard.InvalidArguments)]
    public async Task A_call_that_makes_no_sense_is_an_error_with_a_short_text(string arguments, string text)
    {
        using var factory = new EvenemangFactory();

        var result = await factory.CallAsync(arguments);

        result.IsError.ShouldBe(true);
        EvenemangFactory.Text(result).ShouldBe(text);
        result.StructuredContent.ShouldBeNull();
    }

    [Theory]
    [InlineData("1900-01-01", "outside_data")]
    [InlineData("9999-12-31", "outside_data")]
    public async Task Days_far_away_are_ordinary_days(string day, string status)
    {
        using var factory = new EvenemangFactory();
        Sample.At(await factory.SearchAsync($$"""{"from":"{{day}}"}"""), "status").ShouldBe(status);
    }

    [Fact]
    public async Task One_name_with_two_texts_stays_two_events()
    {
        using var factory = Sample.Server(Now,
            Sample.Row("Skridskor", "2026-12-23 09:00", "2026-12-23 10:00", "Med klubba."),
            Sample.Row("Skridskor", "2026-12-23 11:00", "2026-12-23 12:00", "Utan klubba."),
            Sample.Row("Skridskor", "2026-12-24 09:00", "2026-12-24 10:00", "Med klubba."),
            Sample.Row("Skridskor", "2026-12-25 09:00", "2026-12-25 10:00", "Med klubba.", free: false),
            Sample.Row("Skridskor", "2026-12-25 11:00", "2026-12-25 12:00", "Med klubba.", categories: "Familj"));

        var events = (await factory.SearchAsync("{}")).GetProperty("events").EnumerateArray().ToList();

        events.Select(e => (Sample.At(e, "text"), e.GetProperty("occurrences").GetArrayLength()))
            .ShouldBe([("Med klubba.", 2), ("Utan klubba.", 1), ("Med klubba.", 1), ("Med klubba.", 1)]);
    }

    [Fact]
    public async Task Fourteen_occurrences_are_shown_and_the_rest_counted()
    {
        using var factory = Sample.Server(Now, [.. Enumerable.Range(0, 17).Reverse()
            .Select(i => Sample.Row("Bad", $"2026-12-23 {i:00}:00", $"2026-12-23 {i:00}:30", url: $"https://alltomvasterbotten.se/evenemang/{i}/"))]);

        var bad = (await factory.SearchAsync("""{"period":"alla"}""")).GetProperty("events").EnumerateArray().ShouldHaveSingleItem();

        bad.GetProperty("occurrences").EnumerateArray().Select(o => Sample.At(o, "start"))
            .ShouldBe(Enumerable.Range(0, 14).Select(i => $"{i:00}:00"));
        bad.GetProperty("more_occurrences").GetInt32().ShouldBe(3);
        Sample.At(bad, "url").ShouldBe("https://alltomvasterbotten.se/evenemang/0/");
    }

    [Fact]
    public async Task The_link_is_the_first_shown_one_there_is()
    {
        const string site = "https://alltomvasterbotten.se/";
        using var factory = Sample.Server(Now,
            Sample.Row("Bad", "2026-12-23 09:00", "2026-12-23 10:00"),
            Sample.Row("Bad", "2026-12-24 09:00", "2026-12-24 10:00"),
            Sample.Row("Bad", "2026-12-24 09:00", "2026-12-24 10:00", url: site + "b/"),
            Sample.Row("Bad", "2026-12-25 09:00", "2026-12-25 10:00", url: site + "c/"));

        var all = (await factory.SearchAsync("{}")).GetProperty("events").EnumerateArray().ShouldHaveSingleItem();
        all.GetProperty("occurrences").GetArrayLength().ShouldBe(3);
        Sample.At(all, "url").ShouldBe(site + "b/");

        var first = (await factory.SearchAsync("""{"period":"imorgon"}""")).GetProperty("events").EnumerateArray().ShouldHaveSingleItem();
        first.TryGetProperty("url", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2026-12-22T19:00", """{"period":"idag"}""", EventSearch.TodayOver)]
    [InlineData("2026-12-22T19:00", """{"from":"2026-12-22","query":"bad"}""", EventSearch.TodayOver)]
    [InlineData("2026-12-22T14:00", """{"period":"idag","query":"bad"}""", EventSearch.TodaysMatchesOver)]
    [InlineData("2026-12-22T19:00", """{"period":"idag","query":"schack"}""", EventSearch.NoMatch)]
    [InlineData("2026-12-22T19:00", """{"period":"imorgon"}""", EventSearch.NoMatch)]
    [InlineData("2026-12-22T19:00", """{"from":"2026-12-22","to":"2026-12-24"}""", EventSearch.NoMatch)]
    public async Task Late_in_the_day_the_note_says_that_it_is_over(string now, string arguments, string note)
    {
        using var factory = Sample.Server(now,
            Sample.Row("Bad", "2026-12-22 10:00", "2026-12-22 12:00"),
            Sample.Row("Lek", "2026-12-22 15:00", "2026-12-22 16:00"),
            Sample.Row("Senare", "2027-01-05 10:00", "2027-01-05 11:00"));

        var result = await factory.SearchAsync(arguments);

        Sample.At(result, "status").ShouldBe("no_match");
        Sample.At(result, "note").ShouldBe(note);
    }

    [Theory]
    [InlineData("SKRIDSKOR", "Åk skridskor")]
    [InlineData("åk", "Åk skridskor")]
    [InlineData("ak", null)]
    [InlineData("skridskor hallen", "Åk skridskor")]
    [InlineData("skridskor bad", null)]
    [InlineData("skor", null)]
    [InlineData("fritid", "Åk skridskor")]
    [InlineData("a\u030Ak", "Åk skridskor")]
    public async Task Every_word_of_the_query_begins_a_word_of_the_event(string query, string? title)
    {
        using var factory = Sample.Server(Now,
            Sample.Row("Åk skridskor", "2026-12-23 09:00", "2026-12-23 10:00", "I hallen.", categories: "Sport & fritid"),
            Sample.Row("Simma", "2026-12-23 09:00", "2026-12-23 10:00", "I badet."));

        var result = await factory.SearchAsync($$"""{"query":{{JsonSerializer.Serialize(query)}}}""");

        Sample.Titles(result).ShouldBe(title is null ? [] : [title]);
    }

    [Fact]
    public async Task No_match_names_what_else_there_is_those_days()
    {
        using var factory = Sample.Server(Now,
            [.. Enumerable.Range(1, 12).Select(i => Sample.Row($"Aktivitet {i:00}", $"2026-12-23 {i:00}:00", "2026-12-23 20:00")),
             Sample.Row("Aktivitet 01", "2026-12-23 19:00", "2026-12-23 20:00"),
             Sample.Row("En annan dag", "2026-12-26 10:00", "2026-12-26 11:00")]);

        var result = await factory.SearchAsync("""{"period":"imorgon","query":"schack","category":"Musik","only_free":true}""");

        Sample.At(result, "status").ShouldBe("no_match");
        Sample.At(result, "note").ShouldBe(EventSearch.NoMatch);
        result.GetProperty("total").GetInt32().ShouldBe(0);
        result.GetProperty("other_titles").EnumerateArray().Select(t => t.GetString()).ShouldBe(Enumerable.Range(1, 10).Select(i => $"Aktivitet {i:00}"));
    }

    [Theory]
    [InlineData("""{"from":"2027-01-11"}""", "Kalendern sträcker sig till 10 januari 2027. Inget är publicerat för de dagarna ännu.")]
    [InlineData("""{"from":"2026-12-20","to":"2026-12-21"}""", "Dagarna har passerat.")]
    public async Task Days_outside_the_calendar_are_said_to_be(string arguments, string note)
    {
        using var factory = new EvenemangFactory();

        var result = await factory.SearchAsync(arguments);

        Sample.At(result, "status").ShouldBe("outside_data");
        Sample.At(result, "note").ShouldBe(note);
        result.GetProperty("events").GetArrayLength().ShouldBe(0);
        result.GetProperty("other_titles").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_range_that_only_touches_the_calendar_is_searched()
    {
        using var factory = new EvenemangFactory();
        Sample.At(await factory.SearchAsync("""{"from":"2026-12-01","to":"2026-12-22"}"""), "status").ShouldBe("ok");
        Sample.At(await factory.SearchAsync("""{"from":"2027-01-10","to":"2027-02-28"}"""), "status").ShouldBe("ok");
    }

    [Fact]
    public async Task A_calendar_without_coming_events_is_empty()
    {
        using var none = Sample.Server(Now);
        var result = await none.SearchAsync("""{"period":"alla"}""");
        Sample.At(result, "status").ShouldBe("empty");
        Sample.At(result, "note").ShouldBe(EventSearch.Empty);
        result.GetProperty("calendar").TryGetProperty("last_day", out _).ShouldBeFalse();

        using var passed = Sample.Server(Now, Sample.Row("Förra veckan", "2026-12-15 10:00", "2026-12-15 11:00"));
        Sample.At(await passed.SearchAsync("""{"from":"2027-03-01"}"""), "status").ShouldBe("empty");
    }

    [Fact]
    public async Task An_old_copy_is_marked_stale_and_then_not_used()
    {
        // Fetched 07:40; the clock moves on and nothing newer comes.
        var time = new FakeTimeProvider(Sample.Instant("2026-12-22 07:40"));
        using var factory = new EvenemangFactory
        {
            Source = new FixedSource(new EventCatalogue([Sample.Row("Lov", "2026-12-22 08:00", "2027-01-10 20:00")], time.GetUtcNow())),
            Time = time,
        };

        time.Advance(TimeSpan.FromHours(6));
        var fresh = await factory.SearchAsync("{}");
        fresh.GetProperty("calendar").GetProperty("stale").GetBoolean().ShouldBeFalse();
        Sample.At(fresh, "note").ShouldBe(EventSearch.SignUp);
        Sample.At(fresh, "calendar", "fetched_at").ShouldBe("2026-12-22T07:40:00+01:00");

        time.Advance(TimeSpan.FromMinutes(1));
        var stale = await factory.SearchAsync("{}");
        stale.GetProperty("calendar").GetProperty("stale").GetBoolean().ShouldBeTrue();
        Sample.At(stale, "status").ShouldBe("ok");
        Sample.At(stale, "note").ShouldBe("Kalendern hämtades senast 22 december kl. 07:40 och kan ha ändrats. " + EventSearch.SignUp);

        time.Advance(TimeSpan.FromHours(66) - TimeSpan.FromMinutes(1));
        (await factory.CallAsync("{}")).IsError.ShouldNotBe(true);
        time.Advance(TimeSpan.FromMinutes(1));
        var gone = await factory.CallAsync("{}");
        gone.IsError.ShouldBe(true);
        EvenemangFactory.Text(gone).ShouldBe(EventTools.Unavailable);
    }

    [Fact]
    public async Task Without_a_copy_the_answer_is_an_error()
    {
        using var factory = new EvenemangFactory();
        factory.Settings["Events:SourceFile"] = "";

        var result = await factory.CallAsync("""{"period":"idag"}""");

        result.IsError.ShouldBe(true);
        EvenemangFactory.Text(result).ShouldBe(EventTools.Unavailable);
    }

    [Fact]
    public async Task The_limit_leaves_out_the_last_events_and_says_more()
    {
        using var factory = new EvenemangFactory();

        var result = await factory.SearchAsync("""{"period":"idag","limit":2}""");

        (result.GetProperty("total").GetInt32(), result.GetProperty("shown").GetInt32(), result.GetProperty("more").GetBoolean()).ShouldBe((6, 2, true));
        Sample.Titles(result).ShouldBe(["Åk skridskor i Exempelhallen", "Familjebad med jultema"]);
        (await factory.SearchAsync("""{"period":"idag"}""")).GetProperty("more").GetBoolean().ShouldBeFalse();
    }

    /// <summary>
    /// Long Swedish texts, quotation marks (two characters written), and alphabets and symbols that the response around the
    /// text writes with six or twelve bytes a character: the text stays within 12,000 characters as written and the response
    /// within the server's 64 KiB, with whole events only.
    /// </summary>
    [Theory]
    [InlineData("åäö ")]
    [InlineData("\"å\" ")]
    [InlineData("بفث ")]
    [InlineData("\U0001F600 ")]
    public async Task The_text_as_written_is_at_most_12000_characters_of_whole_events(string letters)
    {
        var text = string.Concat(Enumerable.Repeat(letters, 500))[..500];
        using var factory = Sample.Server(Now, [.. Enumerable.Range(1, 15).SelectMany(i => Enumerable.Range(23, 8)
            .Select(d => Sample.Row($"Aktivitet {i:00}", $"2026-12-{d} 09:00", $"2026-12-{d} 10:00", text, $"https://alltomvasterbotten.se/evenemang/{i}/")))]);

        var call = await factory.CallAsync("""{"period":"alla","limit":15}""");

        call.IsError.ShouldNotBe(true, EvenemangFactory.Text(call));
        var written = EvenemangFactory.Text(call);
        written.Length.ShouldBeLessThanOrEqualTo(EventResults.MaxTextLength);
        JsonSerializer.SerializeToUtf8Bytes(call).Length.ShouldBeLessThanOrEqualTo(ToolResults.MaxResultBytes);
        using var json = JsonDocument.Parse(written);
        var shown = json.RootElement.GetProperty("shown").GetInt32();
        shown.ShouldBeInRange(1, 14);
        json.RootElement.GetProperty("total").GetInt32().ShouldBe(15);
        json.RootElement.GetProperty("more").GetBoolean().ShouldBeTrue();
        Sample.Titles(json.RootElement).ShouldBe(Enumerable.Range(1, shown).Select(i => $"Aktivitet {i:00}"));
        json.RootElement.GetProperty("events").EnumerateArray().ShouldAllBe(e => e.GetProperty("text").GetString() == text && e.GetProperty("occurrences").GetArrayLength() == 8);
        if (letters == "åäö ")
        {
            // As many as fit: one more event of this size would pass the limit.
            (written.Length + (written.Length / shown)).ShouldBeGreaterThan(EventResults.MaxTextLength);
            written.ShouldContain("åäö");
        }
    }

    [Fact]
    public async Task The_largest_single_event_fits()
    {
        var title = string.Concat(Enumerable.Repeat("\U0001F600", 60));
        var text = string.Concat(Enumerable.Repeat("\U0001F600", 250));
        var url = "https://alltomvasterbotten.se/" + new string('a', 470);
        using var factory = Sample.Server(Now, [.. Enumerable.Range(0, 20).Select(i => Sample.Row(title, $"2026-12-23 {i:00}:00", "2026-12-24 02:00", text, url, true, [.. EventCategories.Names]))]);

        var result = await factory.CallAsync("""{"period":"alla"}""");

        EvenemangFactory.Text(result).Length.ShouldBeLessThanOrEqualTo(EventResults.MaxTextLength);
        result.StructuredContent!.Value.GetProperty("shown").GetInt32().ShouldBe(1);
        Encoding.UTF8.GetByteCount(EvenemangFactory.Text(result)).ShouldBeLessThan(ToolResults.MaxResultBytes);
    }
}
