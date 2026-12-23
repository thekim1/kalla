using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Kalla.Mcp.Evenemang.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// The fetch of the calendar's page (tools design §8.6), from the test's own site in process and by a clock that stands
/// still: what each answer becomes, when the page is asked again, and what the tool, the metrics, the log and the health say.
/// </summary>
public sealed class FetchTests : IAsyncLifetime
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly SteppedTime _time = new();
    private readonly EventMeters _meters = new();
    private readonly LogCapture _logs = new();
    private readonly Dictionary<string, string?> _settings = [];
    private CalendarSite _site = null!;
    private EvenemangFactory? _factory;

    public async ValueTask InitializeAsync() => _site = await CalendarSite.StartAsync();

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _site.DisposeAsync();
        _meters.Dispose();
        _time.Dispose();
    }

    [Fact]
    public async Task A_good_page_is_fetched_at_the_start_and_answers()
    {
        (await StartAsync()).ShouldBe(Hour);

        var result = await Factory.SearchAsync("""{"period":"alla","query":"skridskor"}""");
        Sample.Titles(result).ShouldContain("Åk skridskor i Exempelhallen");
        Sample.At(result, "calendar", "fetched_at").ShouldBe("2026-12-22T08:00:00+01:00");
        Outcomes.ShouldBe(["ok"]);
        _meters.Age(Factory.Services).ShouldBe(0);
        (await HealthAsync("ready")).ShouldBe("200 Healthy");
        Log(LogLevel.Information).ShouldBe("Read the calendar from its page: 63 rows, 0 left out, 0 without a link; the next fetch is in 60 minutes");
        _logs.Entries.ShouldNotContain(e => e.Category.StartsWith("Kalla.Mcp.Evenemang", StringComparison.Ordinal) && e.Level > LogLevel.Information);
    }

    [Fact]
    public async Task The_request_is_one_plain_get_under_the_crawlers_name_and_nothing_is_remembered()
    {
        // Traced, as in a deployment with telemetry: the trace's identifiers would otherwise be a header of their own.
        using var traces = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(traces);
        _site.Answer = http =>
        {
            http.Response.Headers.SetCookie = "session=1; path=/";
            return CalendarSite.Page(CalendarSite.Fixture())(http);
        };
        await StartAsync();
        await NextAsync(Hour);

        _site.Requests.Count.ShouldBe(2);
        foreach (var request in _site.Requests)
        {
            (request.Method, request.Path).ShouldBe(("GET", "/kalender.html"));
            request.Headers.Keys.Order(StringComparer.Ordinal).ShouldBe(["Accept", "Accept-Encoding", "Host", "User-Agent"]);
            request.Headers["User-Agent"].ShouldBe("UmeaKommunBot/1.0");
            request.Headers["Accept"].ShouldBe("text/html");
            request.Headers["Accept-Encoding"].ShouldBe("gzip, deflate, br");
        }
    }

    [Fact]
    public void The_client_takes_no_proxy_cookie_or_redirect_and_checks_certificates_itself()
    {
        using var handler = EventPageClient.Handler();

        (handler.UseProxy, handler.UseCookies, handler.AllowAutoRedirect).ShouldBe((false, false, false));
        handler.SslOptions.RemoteCertificateValidationCallback.ShouldBeNull();
        handler.Credentials.ShouldBeNull();
    }

    [Theory]
    [InlineData(404, "the answer was HTTP 404")]
    [InlineData(500, "the answer was HTTP 500")]
    [InlineData(203, "the answer was HTTP 203")]
    [InlineData(206, "the answer was HTTP 206")]
    public async Task Another_status_than_200_is_a_failure_and_the_copy_stays(int status, string reason)
    {
        await StartAsync();
        _site.Answer = http =>
        {
            http.Response.ContentType = "text/html";
            return CalendarSite.Status(status)(http);
        };

        (await NextAsync(Hour)).ShouldBe(TimeSpan.FromMinutes(5));

        await ShouldHaveKeptTheCopyAsync("http", reason);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_redirect_is_not_followed(int status)
    {
        await StartAsync();
        _site.Answer = CalendarSite.Status(status, ("Location", "/annan-sida-hemlig-nyckel.html"));

        (await NextAsync(Hour)).ShouldBe(TimeSpan.FromMinutes(5));

        _site.Requests.Select(r => r.Path).ShouldBe(["/kalender.html", "/kalender.html"]);
        await ShouldHaveKeptTheCopyAsync("http", $"the answer was HTTP {status}, and no redirect is followed");
    }

    /// <summary>Kept when it is longer than the wait there would be anyway, and never beyond six hours.</summary>
    [Theory]
    [InlineData(429, "7200", 120)]
    [InlineData(503, "7200", 120)]
    [InlineData(429, "0", 5)]
    [InlineData(429, "299", 5)]
    [InlineData(429, "21600", 360)]
    [InlineData(429, "21601", 360)]
    [InlineData(429, "2147483647", 360)]
    [InlineData(429, "99999999999999999999", 5)]
    [InlineData(429, "-60", 5)]
    [InlineData(429, "snart", 5)]
    [InlineData(429, "Tue, 22 Dec 2026 09:00:00 GMT", 120)]
    [InlineData(429, "Tue, 22 Dec 2026 07:00:00 GMT", 5)]
    [InlineData(429, "Fri, 31 Dec 9999 23:59:59 GMT", 360)]
    public async Task A_retry_after_is_kept_within_bounds(int status, string retryAfter, int minutes)
    {
        _site.Answer = CalendarSite.Status(status, ("Retry-After", retryAfter));

        // The clock stands at 07:00 GMT.
        (await StartAsync()).ShouldBe(TimeSpan.FromMinutes(minutes));

        Outcomes.ShouldBe(["http"]);
    }

    [Fact]
    public async Task No_request_is_sent_before_the_retry_after_has_passed()
    {
        _site.Answer = CalendarSite.Status(429, ("Retry-After", "7200"));
        await StartAsync();

        _time.Advance(TimeSpan.FromHours(2) - TimeSpan.FromSeconds(1));
        _time.IsWaiting.ShouldBeFalse();
        _site.Requests.Count.ShouldBe(1);

        await NextAsync(TimeSpan.FromSeconds(1));
        _site.Requests.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(60, 0, "5 15 30 60 60")]
    [InlineData(60, 0.5, "5 15 30 62.5 62.5")]
    [InlineData(15, 0, "5 15 15 15 15")]
    [InlineData(15, 0.5, "5 17.5 17.5 17.5 17.5")]
    [InlineData(300, 0, "5 15 30 300 300")]
    public async Task Failures_wait_longer_and_longer_up_to_the_interval_and_a_good_fetch_starts_over(int interval, double jitter, string minutes)
    {
        _settings["Events:RefreshMinutes"] = interval.ToString(CultureInfo.InvariantCulture);
        _site.Answer = CalendarSite.Status(500);
        var wait = await StartAsync(jitter);
        var waits = new List<double> { wait.TotalMinutes };
        for (var i = 0; i < 4; i++)
        {
            wait = await NextAsync(wait);
            waits.Add(wait.TotalMinutes);
        }

        string.Join(' ', waits.Select(w => w.ToString(CultureInfo.InvariantCulture))).ShouldBe(minutes);

        _site.Answer = CalendarSite.Page(CalendarSite.Fixture());
        wait = await NextAsync(wait);
        wait.ShouldBe(TimeSpan.FromMinutes(interval + (5 * jitter)));
        _site.Answer = CalendarSite.Status(500);
        (await NextAsync(wait)).ShouldBe(TimeSpan.FromMinutes(5));
        Outcomes.ShouldBe(["http", "http", "http", "http", "http", "ok", "http"]);
    }

    /// <summary>No headers, or half a page: the 20 seconds are for the whole answer.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_slow_answer_is_cut_off_after_twenty_seconds(bool headers)
    {
        await StartAsync();
        (await _time.NextLimitAsync()).ShouldBe(TimeSpan.FromSeconds(20));
        _site.Answer = async http =>
        {
            if (headers)
            {
                await CalendarSite.Page(CalendarSite.Fixture()[..2000])(http);
                await http.Response.Body.FlushAsync(http.RequestAborted);
            }

            await _site.HangAsync(http);
        };
        _time.Advance(Hour);
        await _site.ArrivedAsync();

        _time.Advance(TimeSpan.FromSeconds(20) - TimeSpan.FromMilliseconds(1));
        _time.IsWaiting.ShouldBeFalse();
        Outcomes.ShouldBe(["ok"]);
        _time.Advance(TimeSpan.FromMilliseconds(1));

        (await _time.NextWaitAsync()).ShouldBe(TimeSpan.FromMinutes(5));
        await _site.AbortedAsync();
        await ShouldHaveKeptTheCopyAsync("timeout", "no whole answer within 20 seconds");
    }

    /// <summary>The client is known to be in the middle of the body when the time runs out.</summary>
    [Fact]
    public async Task The_twenty_seconds_go_on_through_the_body()
    {
        var body = new StalledBody();
        using var handler = new AnsweringHandler(() =>
        {
            var content = new StreamContent(body);
            content.Headers.ContentType = new("text/html");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var client = new EventPageClient(Options.Create(new EventOptions { SourceUrl = _site.Url }), new EventClock(_time), new EventFetchTiming(_time, () => 0), handler);

        var fetch = client.GetAsync(TestContext.Current.CancellationToken);
        await body.Reading.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        fetch.IsCompleted.ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(20));

        (await fetch.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken)).Outcome.ShouldBe(FetchOutcome.Timeout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("gzip")]
    [InlineData("br")]
    [InlineData("deflate")]
    public async Task The_limit_counts_the_page_after_decompression(string? encoding)
    {
        await StartAsync();
        var page = CalendarSite.Fixture();
        var padding = EventPageParser.MaxPageBytes - Encoding.UTF8.GetByteCount(page);

        _site.Answer = CalendarSite.Bytes(Compressed(page + new string(' ', padding), encoding), encoding: encoding);
        await NextAsync(Hour);
        Outcomes.ShouldBe(["ok", "ok"]);

        _site.Answer = CalendarSite.Bytes(Compressed(page + new string(' ', padding + 1), encoding), encoding: encoding);
        (await NextAsync(Hour)).ShouldBe(TimeSpan.FromMinutes(5));
        await ShouldHaveKeptTheCopyAsync("too_large", "the page is over the size limit", good: 2);
    }

    /// <summary>A body without a length and without an end ends the fetch at the limit, and the old copy stays.</summary>
    [Fact]
    public async Task A_body_without_end_is_too_large()
    {
        await StartAsync();
        _site.Answer = async http =>
        {
            http.Response.ContentType = "text/html";
            var block = new byte[64 * 1024];
            while (!http.RequestAborted.IsCancellationRequested)
            {
                await http.Response.Body.WriteAsync(block, http.RequestAborted);
            }
        };

        await NextAsync(Hour);

        await ShouldHaveKeptTheCopyAsync("too_large", "the page is over the size limit");
    }

    /// <summary>
    /// Counted where it is read: the site can't tell, since Kestrel goes on taking a body for a while after the client has hung up.
    /// </summary>
    [Fact]
    public async Task A_body_without_end_is_read_no_further_than_one_byte_over_the_limit()
    {
        await using var endless = new EndlessBody();
        using var handler = new BodyHandler(endless);
        using var client = new EventPageClient(Options.Create(new EventOptions { SourceUrl = _site.Url }), new EventClock(_time), new EventFetchTiming(_time, () => 0), handler);

        (await client.GetAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(FetchOutcome.TooLarge);

        endless.Taken.ShouldBe(EventPageParser.MaxPageBytes + 1);
    }

    /// <summary>Lengths that are not the page's: too short, the page is cut; too long, the answer never ends well; nonsense, it counts as missing.</summary>
    [Theory]
    [InlineData("Content-Length: 100\r\n", "format")]
    [InlineData("Content-Length: 99999999\r\n", "http")]
    [InlineData("Content-Length: -5\r\n", "ok")]
    [InlineData("Content-Length: 1\r\nContent-Length: 2\r\n", "format")]
    [InlineData("", "ok")]
    public async Task A_missing_or_lying_content_length_is_no_page_or_the_whole_page(string header, string outcome)
    {
        var (site, url) = await CalendarSite.RawAsync(Encoding.UTF8.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n{header}\r\n{CalendarSite.Fixture()}"));
        await using var _ = site;

        await StartAsync(url: url);

        Outcomes.ShouldBe([outcome]);
    }

    [Theory]
    [InlineData("application/json", "the answer is not text/html")]
    [InlineData("text/plain; charset=utf-8", "the answer is not text/html")]
    [InlineData("application/xhtml+xml", "the answer is not text/html")]
    [InlineData("nonsens", "the answer is not text/html")]
    [InlineData(null, "the answer is not text/html")]
    [InlineData("text/html; charset=x-okand", "the page's charset is not known")]
    [InlineData("text/html; charset=utf-7", "the page's charset is not known")]
    public async Task Another_content_type_is_refused(string? contentType, string reason)
    {
        await StartAsync();
        _site.Answer = CalendarSite.Bytes(Encoding.UTF8.GetBytes(CalendarSite.Fixture()), contentType);

        (await NextAsync(Hour)).ShouldBe(TimeSpan.FromMinutes(5));

        await ShouldHaveKeptTheCopyAsync("format", reason);
    }

    [Theory]
    [InlineData("zstd", "format")]
    [InlineData("gzip", "http")]
    public async Task A_body_that_cannot_be_decompressed_is_refused(string encoding, string outcome)
    {
        await StartAsync();
        _site.Answer = CalendarSite.Bytes(Encoding.UTF8.GetBytes(CalendarSite.Fixture()), encoding: encoding);

        await NextAsync(Hour);

        await ShouldHaveKeptTheCopyAsync(outcome, outcome == "http" ? "System.IO.InvalidDataException" : "compressed in a way that was not asked for");
    }

    public static TheoryData<string, string, string, string> Charsets => new()
    {
        // The page's own encoding, the header, a tag in the page, a byte order mark.
        { "utf-8", "text/html", "", "" },
        { "utf-8", "TEXT/HTML; Charset=\"UTF-8\"", "", "" },
        { "utf-8", "text/html; charset=utf-8", "<meta charset=\"windows-1252\">", "" },
        { "utf-8", "text/html; charset=windows-1252", "", "utf-8" },
        { "utf-8", "text/html", "<meta charset=\"utf-16\">", "" },
        { "windows-1252", "text/html; charset=windows-1252", "", "" },
        { "windows-1252", "text/html; charset=ISO-8859-1", "<meta charset=\"utf-8\">", "" },
        { "windows-1252", "text/html", "<meta charset=\"iso-8859-1\">", "" },
        { "windows-1252", "text/html", "<META http-equiv='Content-Type' content='text/html; charset=windows-1252'>", "" },
        { "iso-8859-15", "text/html; charset=iso-8859-15", "", "" },
        { "utf-16le", "text/html", "", "utf-16le" },
        { "utf-16be", "text/html; charset=utf-16be", "", "" },
    };

    [Theory]
    [MemberData(nameof(Charsets))]
    public async Task A_page_in_another_charset_is_converted_before_it_is_read(string encoding, string contentType, string meta, string mark)
    {
        var writer = CodePagesEncodingProvider.Instance.GetEncoding(encoding) ?? Encoding.GetEncoding(encoding);
        // The dash is only in windows-1252 of the two, and the euro sign is another byte in each.
        var title = encoding == "iso-8859-15" ? "Åk på räls för 5 €" : "Åk på räls – 'nu' för 5 €";
        byte[] preamble = mark.Length > 0 ? Encoding.GetEncoding(mark).GetPreamble() : [];
        _site.Answer = CalendarSite.Bytes([.. preamble, .. writer.GetBytes($"<html>{meta}\n" + CalendarSite.Calendar(CalendarSite.Row(title, "2026-12-22 09:00:00", "2026-12-22 12:00:00")))], contentType);

        await StartAsync();

        Sample.Titles(await Factory.SearchAsync("{}")).ShouldBe([title]);
    }

    [Fact]
    public async Task A_page_that_grows_over_the_limit_when_converted_is_too_large()
    {
        _site.Answer = CalendarSite.Bytes(Encoding.Latin1.GetBytes(new string('å', EventPageParser.MaxPageBytes - 10)), "text/html; charset=iso-8859-1");
        await StartAsync();
        Outcomes.ShouldBe(["too_large"]);
    }

    /// <summary>Half of a page in UTF-16 is within the limit once converted, so the cut has to be told before that.</summary>
    [Fact]
    public async Task A_page_over_the_limit_is_too_large_also_where_its_conversion_is_not()
    {
        var page = CalendarSite.Fixture() + new string(' ', EventPageParser.MaxPageBytes / 2);
        _site.Answer = CalendarSite.Bytes(Encoding.Unicode.GetBytes(page), "text/html; charset=utf-16");
        await StartAsync();
        Outcomes.ShouldBe(["too_large"]);
    }

    /// <summary>The page is redesigned: the tool goes on with the old copy, and the metric, the log and the health say what is wrong.</summary>
    [Fact]
    public async Task A_changed_format_leaves_the_old_copy_and_is_told_everywhere()
    {
        await StartAsync();
        _site.Answer = CalendarSite.Page("<html><body><h1>Sidmärke</h1><a href=\"mailto:namn@example.invalid\">Textmärke</a></body></html>");

        (await NextAsync(Hour)).ShouldBe(TimeSpan.FromMinutes(5));

        await ShouldHaveKeptTheCopyAsync("format", "the calendar's script was not found");
        Log(LogLevel.Warning).ShouldBe("The calendar's page was not taken (format): the calendar's script was not found; "
                                      + "the copy from 2026-12-22 08:00 is kept, and the next fetch is in 5 minutes");

        _site.Answer = CalendarSite.Page(CalendarSite.Fixture());
        await NextAsync(TimeSpan.FromMinutes(5));
        (await HealthAsync("ready")).ShouldBe("200 Healthy");
        _meters.Age(Factory.Services).ShouldBe(0);
    }

    /// <summary>No events, or only events that are over, where the copy has some that are to come.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_calendar_that_empties_is_taken_when_the_next_fetch_says_the_same(bool ended)
    {
        var empty = CalendarSite.Page(ended ? CalendarSite.Calendar(CalendarSite.Row("Förbi", "2026-12-20 09:00:00", "2026-12-20 12:00:00")) : CalendarSite.Calendar());
        await StartAsync();
        _site.Answer = empty;

        (await NextAsync(Hour)).ShouldBe(Hour);
        await ShouldHaveKeptTheCopyAsync("emptied", "it has no coming events any more, and the next fetch must say the same");

        (await NextAsync(Hour)).ShouldBe(Hour);
        Outcomes.ShouldBe(["ok", "emptied", "ok"]);
        Sample.At(await Factory.SearchAsync("{}"), "status").ShouldBe("empty");
        (await HealthAsync("ready")).ShouldBe("200 Healthy");
        await NextAsync(Hour);
        Outcomes.ShouldBe(["ok", "emptied", "ok", "ok"]);
    }

    [Fact]
    public async Task An_empty_calendar_between_others_is_never_taken()
    {
        await StartAsync();
        var wait = Hour;
        foreach (var answer in new[] { CalendarSite.Page(CalendarSite.Calendar()), CalendarSite.Page(CalendarSite.Fixture()), CalendarSite.Page(CalendarSite.Calendar()), CalendarSite.Status(500), CalendarSite.Page(CalendarSite.Calendar()) })
        {
            _site.Answer = answer;
            wait = await NextAsync(wait);
            Sample.At(await Factory.SearchAsync("{}"), "status").ShouldBe("ok");
        }

        Outcomes.ShouldBe(["ok", "emptied", "ok", "emptied", "http", "emptied"]);
    }

    /// <summary>With no copy to compare with, or one whose events are over, an empty calendar is only that.</summary>
    [Fact]
    public async Task A_calendar_that_was_empty_or_has_run_out_is_taken_at_once()
    {
        _site.Answer = CalendarSite.Page(CalendarSite.Calendar());
        await StartAsync();
        Sample.At(await Factory.SearchAsync("{}"), "status").ShouldBe("empty");

        _site.Answer = CalendarSite.Page(CalendarSite.Calendar(CalendarSite.Row("Kort", "2026-12-22 09:00:00", "2026-12-22 09:30:00")));
        await NextAsync(TimeSpan.FromMinutes(60));
        _site.Answer = CalendarSite.Page(CalendarSite.Calendar());
        await NextAsync(TimeSpan.FromMinutes(60));

        Outcomes.ShouldBe(["ok", "ok", "ok"]);
    }

    /// <summary>The copy can no longer be answered from, so the first good page after the outage is, though it is empty.</summary>
    [Fact]
    public async Task An_empty_calendar_after_an_outage_that_outlasted_the_copy_is_taken_at_once()
    {
        _site.Answer = CalendarSite.Page(CalendarSite.Calendar(CalendarSite.Row("Senare", "2027-01-05 09:00:00", "2027-01-05 12:00:00")));
        await StartAsync();
        _site.Answer = CalendarSite.Status(500);
        await NextAsync(TimeSpan.FromHours(73));
        _site.Answer = CalendarSite.Page(CalendarSite.Calendar());
        await NextAsync(Hour);

        Outcomes.ShouldBe(["ok", "http", "ok"]);
        Sample.At(await Factory.SearchAsync("{}"), "status").ShouldBe("empty");
    }

    [Fact]
    public async Task In_a_long_outage_the_answers_say_that_they_are_old_and_then_stop()
    {
        await StartAsync();
        _site.Answer = CalendarSite.Status(500);

        await NextAsync(TimeSpan.FromHours(6));
        (await Factory.SearchAsync("{}")).GetProperty("calendar").GetProperty("stale").GetBoolean().ShouldBeFalse();
        _meters.Age(Factory.Services).ShouldBe(6 * 3600);

        _time.Advance(TimeSpan.FromSeconds(1));
        var stale = await Factory.SearchAsync("{}");
        stale.GetProperty("calendar").GetProperty("stale").GetBoolean().ShouldBeTrue();
        Sample.At(stale, "note").ShouldStartWith("Kalendern hämtades senast 22 december kl. 08:00 och kan ha ändrats.");

        await NextAsync(TimeSpan.FromHours(66) - TimeSpan.FromSeconds(1));
        (await Factory.SearchAsync("{}")).GetProperty("calendar").GetProperty("stale").GetBoolean().ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(1));
        var error = await Factory.CallAsync("{}");
        (error.IsError, EvenemangFactory.Text(error)).ShouldBe((true, Tools.EventTools.Unavailable));
        (await HealthAsync("ready")).ShouldBe("200 Degraded");
        (await HealthAsync("live")).ShouldBe("200 Healthy");
    }

    /// <summary>A last fetch that was good and a copy that is old all the same, as when the machine has slept.</summary>
    [Fact]
    public async Task An_old_copy_alone_makes_the_health_degraded()
    {
        await StartAsync();
        _site.Answer = _site.HangAsync;
        _time.Advance(TimeSpan.FromHours(6));
        (await HealthAsync("ready")).ShouldBe("200 Healthy");
        _time.Advance(TimeSpan.FromSeconds(1));
        (await HealthAsync("ready")).ShouldBe("200 Degraded");
        Outcomes.ShouldBe(["ok"]);
    }

    /// <summary>A page that hangs from the first fetch: the server is up, says that it has no calendar, and stops at once.</summary>
    [Fact]
    public async Task A_hanging_page_holds_up_neither_the_start_nor_the_stop()
    {
        _site.Answer = _site.HangAsync;
        await Task.Run(() => Create(), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        (await HealthAsync("live")).ShouldBe("200 Healthy");
        await _site.ArrivedAsync();
        (await HealthAsync("ready")).ShouldBe("200 Degraded");
        EvenemangFactory.Text(await Factory.CallAsync("{}")).ShouldBe(Tools.EventTools.Unavailable);
        _meters.Age(Factory.Services).ShouldBeNull();

        // The clock stands still, so only the stop itself can end the request.
        await StopAsync();
        await _site.AbortedAsync();
        Outcomes.ShouldBeEmpty();
        _logs.Entries.ShouldNotContain(e => e.Level >= LogLevel.Warning && e.Category.StartsWith("Kalla.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stop_between_two_fetches_does_not_wait_for_the_next()
    {
        await StartAsync();
        await StopAsync();
        _site.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_call_during_a_slow_fetch_gets_the_old_copy_at_once()
    {
        await StartAsync();
        _site.Answer = _site.HangAsync;
        _time.Advance(Hour);
        await _site.ArrivedAsync();

        Sample.At(await Factory.SearchAsync("{}"), "calendar", "fetched_at").ShouldBe("2026-12-22T08:00:00+01:00");
        _time.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task A_site_that_cannot_be_reached_is_a_failure_and_the_server_starts()
    {
        // A port that is taken but that nobody listens on.
        using var taken = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        taken.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        await StartAsync(url: $"http://{taken.LocalEndPoint}/kalender.html?nyckel=hemlig-nyckel");

        Outcomes.ShouldBe(["http"]);
        Log(LogLevel.Warning).ShouldStartWith("The calendar's page was not taken (http): the request failed (ConnectionError) with System.Net.Http.HttpRequestException ← System.Net.Sockets.SocketException; there is no copy, ");
        LogsShouldNameNothing();
    }

    [Fact]
    public async Task A_certificate_that_does_not_verify_is_a_failure_and_no_request_is_sent()
    {
        using var certificate = CalendarSite.SelfSigned();
        await using var site = await CalendarSite.StartAsync(certificate);

        await StartAsync(url: site.Url);

        site.Requests.ShouldBeEmpty();
        Outcomes.ShouldBe(["http"]);
        Log(LogLevel.Warning)!.ShouldContain("the request failed (SecureConnectionError)");
    }

    /// <summary>Whatever is thrown, by the connection or by the log itself, the fetching goes on.</summary>
    [Fact]
    public async Task No_exception_ends_the_fetching()
    {
        var calls = 0;
        using var handler = new AnsweringHandler(() => throw (++calls == 3
            ? (Exception)new OperationCanceledException("hemlig-nyckel")
            : new InvalidTimeZoneException("hemlig-nyckel")));
        var logger = new ThrowingLogger();
        var timing = new EventFetchTiming(_time, () => 0);
        var options = Options.Create(new EventOptions { SourceUrl = _site.Url });
        using var client = new EventPageClient(options, new EventClock(_time), timing, handler);
        await using var services = new ServiceCollection().AddMetrics().AddSingleton(timing)
            .AddSingleton<IEventSource>(sp => new PageEventSource(client, options, new EventClock(_time), timing, sp.GetRequiredService<IMeterFactory>(), logger))
            .BuildServiceProvider();
        using var refresh = new EventRefresh(services);

        await refresh.StartAsync(TestContext.Current.CancellationToken);
        foreach (var minutes in new[] { 5, 15, 30, 60 })
        {
            (await _time.NextWaitAsync()).ShouldBe(TimeSpan.FromMinutes(minutes));
            _time.Advance(TimeSpan.FromMinutes(minutes));
        }

        await _time.NextWaitAsync();
        await refresh.StopAsync(TestContext.Current.CancellationToken);
        calls.ShouldBe(5);
        _meters.Outcomes(services).ShouldBe(["http", "http", "http", "http", "http"]);
        logger.Lines.Count.ShouldBe(5);
        logger.Lines.ShouldAllBe(l => l.Contains("(http): the request failed with System.", StringComparison.Ordinal) && !l.Contains("hemlig", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rows_that_are_left_out_are_counted_in_the_log()
    {
        var rows = Enumerable.Repeat(CalendarSite.Row("Bad", "2026-12-23 09:00:00", "2026-12-23 12:00:00"), 98)
            .Concat(["{}", CalendarSite.Row("Bad", "2026-12-23 09:00:00", "2026-12-23 12:00:00").Replace("alltomvasterbotten.se", "example.invalid", StringComparison.Ordinal)]);
        _site.Answer = CalendarSite.Page(CalendarSite.Calendar([.. rows]));
        await StartAsync();
        Log(LogLevel.Information)!.ShouldStartWith("Read the calendar from its page: 99 rows, 1 left out, 1 without a link;");
    }

    private EvenemangFactory Factory => _factory!;

    private string[] Outcomes => _meters.Outcomes(Factory.Services);

    private void Create(double jitter = 0, string? url = null)
    {
        _factory = EvenemangFactory.OnPage(url ?? _site.Url, _time, _logs);
        _factory.Jitter = jitter;
        foreach (var (key, value) in _settings)
        {
            _factory.Settings[key] = value;
        }

        _ = _factory.Server;
    }

    /// <summary>Starts the server and waits for its first fetch to end.</summary>
    private async Task<TimeSpan> StartAsync(double jitter = 0, string? url = null)
    {
        Create(jitter, url);
        return await _time.NextWaitAsync();
    }

    /// <summary>Moves the clock and waits for the fetch that this starts to end; gives the wait after it.</summary>
    private Task<TimeSpan> NextAsync(TimeSpan step)
    {
        _time.Advance(step);
        return _time.NextWaitAsync();
    }

    private async Task StopAsync() =>
        await Factory.Services.GetRequiredService<IHost>().StopAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

    /// <summary>The state after a good first fetch and one that was refused.</summary>
    private async Task ShouldHaveKeptTheCopyAsync(string outcome, string reason, int good = 1)
    {
        var result = await Factory.SearchAsync("""{"period":"alla","query":"skridskor"}""");
        Sample.Titles(result).ShouldContain("Åk skridskor i Exempelhallen");
        Outcomes.ShouldBe([.. Enumerable.Repeat("ok", good), outcome]);
        _meters.Age(Factory.Services)!.Value.ShouldBeGreaterThanOrEqualTo(3600);
        var warning = Log(LogLevel.Warning).ShouldNotBeNull();
        warning.ShouldStartWith($"The calendar's page was not taken ({outcome}): ");
        warning.ShouldContain(reason);
        warning.ShouldContain("the copy from 2026-12-22 ");
        (await HealthAsync("ready")).ShouldBe("200 Degraded");
        (await HealthAsync("live")).ShouldBe("200 Healthy");
        LogsShouldNameNothing();
    }

    /// <summary>Neither the page's text nor its address, in any line at any level.</summary>
    private void LogsShouldNameNothing() =>
        _logs.Entries.ShouldNotContain(e => new[] { "hemlig-nyckel", "kalender.html", "Sidmärke", "Textmärke", "example.invalid", "Exempelhallen" }
            .Any(w => (e.Message + e.Exception).Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The source's last line of this level.</summary>
    private string? Log(LogLevel level) => _logs.Entries.LastOrDefault(e => e.Category == typeof(PageEventSource).FullName && e.Level == level)?.Message;

    private async Task<string> HealthAsync(string which)
    {
        using var client = Factory.CreateClient();
        using var response = await client.GetAsync("/health/" + which, TestContext.Current.CancellationToken);
        return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}";
    }

    private static byte[] Compressed(string page, string? encoding)
    {
        using var buffer = new MemoryStream();
        using (Stream? stream = encoding switch
        {
            "gzip" => new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true),
            "br" => new BrotliStream(buffer, CompressionLevel.Optimal, leaveOpen: true),
            "deflate" => new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true),
            _ => null,
        })
        {
            (stream ?? buffer).Write(Encoding.UTF8.GetBytes(page));
        }

        return buffer.ToArray();
    }

    private sealed class AnsweringHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer());
    }

    /// <summary>A body that never comes, and that tells when it is asked for.</summary>
    private sealed class StalledBody : MemoryStream
    {
        private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reading => _reading.Task;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _reading.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class ThrowingLogger : ILogger<PageEventSource>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Lines.Add(formatter(state, exception));
            throw new InvalidOperationException("the log is broken");
        }
    }

    private sealed class BodyHandler(Stream body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(body);
            content.Headers.ContentType = new("text/html");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>Zeros for as long as somebody reads, a network's piece at a time.</summary>
    private sealed class EndlessBody : Stream
    {
        public long Taken { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var piece = Math.Min(buffer.Length, 16 * 1024);
            buffer.Span[..piece].Clear();
            Taken += piece;
            return new(piece);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
