using System.Net;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Testing;
using Kalla.TestKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>What the process does around the tool (tools design §8.6): its start and its log.</summary>
public sealed class ServerTests
{
    [Theory]
    [InlineData("Production", "Events:SourceFile", "page.html", "Events:SourceFile is for Development only")]
    [InlineData("Staging", "Events:SourceFile", "page.html", "Events:SourceFile is for Development only")]
    [InlineData("Testing", "Events:Now", "2026-12-22T08:00", "Events:Now is for Development only")]
    [InlineData("Production", "Events:Now", "2026-12-22T08:00", "Events:Now is for Development only")]
    [InlineData("Development", "Events:Now", "i morgon", "Events:Now must be a local time")]
    [InlineData("Development", "Events:SourceFile", "no-such-page.html", "there is no file")]
    [InlineData("Development", "Events:SourceFile", "Fixtures/questions.json", "was refused: the calendar's script was not found")]
    [InlineData("Production", "Events:LinkHosts:0", "https://alltomvasterbotten.se/", "Events:LinkHosts must list host names only")]
    [InlineData("Production", "Events:SourceUrl", "http://127.0.0.1:1/", "Events:SourceUrl must be an absolute https URL")]
    [InlineData("Testing", "Events:SourceUrl", "http://127.0.0.1:1/", "Events:SourceUrl must be an absolute https URL")]
    [InlineData("Development", "Events:SourceUrl", "ftp://127.0.0.1:1/", "Events:SourceUrl must be an absolute https URL")]
    [InlineData("Production", "Events:SourceUrl", "https://user:word@127.0.0.1:1/", "Events:SourceUrl must be an absolute https URL")]
    [InlineData("Production", "Events:SourceUrl", "/page.html", "Events:SourceUrl must be an absolute https URL")]
    [InlineData("Production", "Events:RefreshMinutes", "14", "Events:RefreshMinutes must be from 15 to 300")]
    [InlineData("Production", "Events:RefreshMinutes", "301", "Events:RefreshMinutes must be from 15 to 300")]
    public void A_setting_that_must_not_be_there_stops_the_start(string environment, string key, string value, string message)
    {
        using var factory = new PlainFactory(environment);
        factory.Settings[key] = value;

        var e = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        e.ToString().ShouldContain(message);
    }

    [Fact]
    public async Task Without_them_the_server_starts_in_production_and_is_ready()
    {
        using var factory = new PlainFactory(Environments.Production);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>No test leaves the machine: a server that names no page gets one that is nowhere, and one that names another does not start.</summary>
    [Fact]
    public void No_server_of_these_tests_can_ask_a_real_site()
    {
        using (var factory = new PlainFactory(Environments.Production))
        {
            factory.Services.GetRequiredService<IEventSource>().ShouldBeOfType<PageEventSource>();
            factory.Services.GetRequiredService<IOptions<EventOptions>>().Value.SourceUrl.ShouldBe(NoRealSite.Url);
        }

        using var plain = new PlainFactory(Environments.Production);
        using var other = new EvenemangFactory();
        foreach (var factory in new McpServerFactory<Program>[] { plain, other })
        {
            factory.Settings["Events:SourceUrl"] = "https://example.invalid/";
            Assert.ThrowsAny<Exception>(() => factory.CreateClient()).ToString().ShouldContain(NoRealSite.Refusal);
        }
    }

    /// <summary>Read from the options alone: no server starts on it here.</summary>
    [Fact]
    public void The_page_a_deployment_reads_is_the_municipalitys() =>
        new EventOptions().SourceUrl.ShouldBe("https://www.skola.umea.se/skolor/ung-i-umea-kommun/sidor/hander-pa-lovet.html");

    [Fact]
    public async Task No_log_line_has_an_events_text_or_the_querys_words()
    {
        const string word = "märkesord";
        var logs = new LogCapture();
        using var factory = new EvenemangFactory
        {
            Logs = logs,
            Source = new FixedSource(new EventCatalogue([Sample.Row("Titelmärke", "2026-12-23 09:00", "2026-12-23 10:00", "Textmärke och " + word)], Sample.Instant("2026-12-22 08:00"))),
        };

        Sample.At(await factory.SearchAsync($$"""{"query":"{{word}}"}"""), "status").ShouldBe("ok");
        Sample.At(await factory.SearchAsync("""{"query":"frågemärke"}"""), "status").ShouldBe("no_match");
        (await factory.CallAsync("""{"query":"frågemärke","limit":99}""")).IsError.ShouldBe(true);
        (await factory.CallAsync("""{"query":"frågemärke","from":"2026-12-24","to":"2026-12-23"}""")).IsError.ShouldBe(true);

        logs.Entries.ShouldNotBeEmpty();
        logs.Entries.ShouldNotContain(e => new[] { word, "Titelmärke", "Textmärke", "frågemärke", "m\\u00E4rke" }
            .Any(w => (e.Message + e.Exception).Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Reading_the_file_logs_counts_only()
    {
        var logs = new LogCapture();
        using var factory = new EvenemangFactory { Logs = logs };
        await factory.SearchAsync("{}");

        logs.Entries.ShouldContain(e => e.Category == typeof(FileEventSource).FullName && e.Message.Contains("63 rows", StringComparison.Ordinal));
        logs.Entries.ShouldNotContain(e => e.Message.Contains("Exempelhallen", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_servers_own_clock_starts_at_the_set_time()
    {
        using var factory = new EvenemangFactory { OwnClock = true };

        var now = (await factory.SearchAsync("{}")).GetProperty("now");

        Sample.At(now, "date").ShouldBe("2026-12-22");
        string.CompareOrdinal(Sample.At(now, "time"), "08:00").ShouldBeGreaterThanOrEqualTo(0);
    }

    /// <summary>The server as a deployment starts it: no file, no set clock.</summary>
    private sealed class PlainFactory(string environment) : McpServerFactory<Program>(EvenemangFactory.Name)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            NoRealSite.Guard(builder);
            builder.UseEnvironment(environment);
        }

        protected override IHost CreateHost(IHostBuilder builder) => HostStarts.Create(builder, base.CreateHost);
    }
}
