using System.Diagnostics.Tracing;
using System.Text;
using Kalla.Mcp.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>What the runtime reports is reported for the whole process, so nothing else runs beside these tests.</summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class AloneInTheProcess;

/// <summary>
/// The rule that <c>OpenWorld = false</c> rests on (tools design §8.6): no call starts a request. The runtime's own events
/// for HTTP requests, name look-ups and socket connections are watched; the calls are put straight into the server, without
/// an HTTP client, so any such event is the server's.
/// </summary>
[Collection(typeof(AloneInTheProcess))]
public sealed class NoRequestTests
{
    [Theory]
    [InlineData("""{"period":"alla","query":"skridskor","category":"Familj","only_free":true,"limit":15}""", "Exempelhallen")]
    [InlineData("""{"query":"https://example.invalid/hemligt"}""", "no_match")]
    [InlineData("""{"from":"2027-03-08","to":"2027-03-14"}""", "outside_data")]
    [InlineData("""{"query":"example.invalid","period":"fel"}""", "Ogiltiga argument")]
    public async Task No_call_makes_the_process_send_a_request(string arguments, string answer)
    {
        using var factory = new EvenemangFactory();
        _ = factory.Server; // Started before the watch.
        using var network = new NetworkEvents();

        var body = await PostAsync(factory, arguments);

        body.ShouldContain(answer);
        network.Seen.ShouldBeEmpty();
    }

    /// <summary>The page itself being the source and down: calls neither fetch it nor wait for it.</summary>
    [Fact]
    public async Task A_hundred_calls_during_an_outage_send_no_request()
    {
        await using var site = await CalendarSite.StartAsync();
        using var time = new SteppedTime();
        using var factory = EvenemangFactory.OnPage(site.Url, time);
        _ = factory.Server;
        await time.NextWaitAsync();
        site.Answer = CalendarSite.Status(500);
        time.Advance(TimeSpan.FromHours(1));
        await time.NextWaitAsync();
        site.Requests.Count.ShouldBe(2);

        using (var network = new NetworkEvents())
        {
            for (var i = 0; i < 100; i++)
            {
                (await PostAsync(factory, """{"period":"alla","query":"skridskor"}""")).ShouldContain("Exempelhallen");
            }

            network.Seen.ShouldBeEmpty();
        }

        site.Requests.Count.ShouldBe(2);
    }

    /// <summary>The watch sees a first request, and one that finds its connection open.</summary>
    [Fact]
    public async Task The_watch_sees_a_request_on_an_open_connection()
    {
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        await using var site = builder.Build();
        site.Run(http => http.Response.WriteAsync("ok"));
        await site.StartAsync(TestContext.Current.CancellationToken);
        using var client = new HttpClient { BaseAddress = new Uri(site.Urls.Single()) };

        using (var first = new NetworkEvents())
        {
            await client.GetStringAsync("/", TestContext.Current.CancellationToken);
            first.Seen.ShouldContain("System.Net.Sockets ConnectStart");
            first.Seen.ShouldContain("System.Net.Http RequestStart");
        }

        using var second = new NetworkEvents();
        await client.GetStringAsync("/", TestContext.Current.CancellationToken);
        second.Seen.ShouldBe(["System.Net.Http RequestStart"]);
    }

    private static async Task<string> PostAsync(EvenemangFactory factory, string arguments)
    {
        var request = $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{EvenemangFactory.Tool}}}","arguments":{{{arguments}}} }}""";
        var context = await factory.Server.SendAsync(http =>
        {
            http.Request.Method = "POST";
            http.Request.Path = "/mcp";
            http.Request.ContentType = "application/json";
            http.Request.Headers.Accept = "application/json, text/event-stream";
            http.Request.Headers["MCP-Protocol-Version"] = "2025-11-25";
            http.Request.Headers.Authorization = "Bearer " + McpTestTokens.Token(McpTestTokens.ToolHubClaims(EvenemangFactory.Name));
            http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(request));
        }, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(context.Response.Body);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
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
            if (eventSource.Name is "System.Net.Http" or "System.Net.Sockets" or "System.Net.NameResolution")
            {
                EnableEvents(eventSource, EventLevel.Informational);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName is "RequestStart" or "ConnectStart" or "ResolutionStart")
            {
                lock (_seen)
                {
                    _seen.Add(eventData.EventSource.Name + " " + eventData.EventName);
                }
            }
        }
    }
}
