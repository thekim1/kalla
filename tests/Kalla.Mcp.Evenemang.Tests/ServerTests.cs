using System.Diagnostics.Tracing;
using System.Net;
using System.Net.Sockets;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Testing;
using Kalla.TestKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>What the process does around the tool (tools design §8.6): its start, its log, and no request of its own.</summary>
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
    [InlineData("Production", "Events:SourceUrl", "http://example.org/", "Events:SourceUrl must be an absolute https URL")]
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

    /// <summary>
    /// The rule that <c>OpenWorld = false</c> rests on: no call starts a request. The runtime's own events for name look-ups
    /// and socket connections are watched while the tool is called with everything a caller can send; the test reaches the
    /// server in process, so any such event would be the server's.
    /// </summary>
    [Fact]
    public async Task No_call_makes_the_process_send_a_request()
    {
        using var factory = new EvenemangFactory();
        await factory.SearchAsync("{}");
        using (var network = new NetworkEvents())
        {
            await factory.SearchAsync("""{"period":"alla","query":"skridskor","category":"Familj","only_free":true,"limit":15}""");
            await factory.SearchAsync("""{"query":"https://example.invalid/hemligt"}""");
            await factory.SearchAsync("""{"from":"2027-03-08","to":"2027-03-14"}""");
            await factory.CallAsync("""{"query":"example.invalid","period":"fel"}""");
            network.Seen.ShouldBeEmpty();
        }

        // The watch does see a connection when there is one.
        using var control = new NetworkEvents();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, TestContext.Current.CancellationToken);
        control.Seen.ShouldContain(e => e.Contains("Connect", StringComparison.Ordinal));
    }

    /// <summary>The server as a deployment starts it: no file, no set clock.</summary>
    private sealed class PlainFactory(string environment) : McpServerFactory<Program>(EvenemangFactory.Name)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environment);
        }

        protected override IHost CreateHost(IHostBuilder builder) => HostStarts.Create(builder, base.CreateHost);
    }

    private sealed class NetworkEvents : EventListener
    {
        private readonly List<string> _seen = [];

        public IReadOnlyList<string> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name is "System.Net.Sockets" or "System.Net.NameResolution")
            {
                EnableEvents(eventSource, EventLevel.Informational);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName is "ConnectStart" or "ResolutionStart")
            {
                lock (_seen)
                {
                    _seen.Add(eventData.EventSource.Name + " " + eventData.EventName);
                }
            }
        }
    }
}
