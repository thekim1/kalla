using System.Text.Json;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Testing;
using Kalla.TestKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// kalla-mcp-evenemang in process, in Development because it reads a file (tools design §8.6): the invented page of
/// <c>Fixtures/</c>, with the clock stopped at <c>Events:Now</c>, 2026-12-22 08:00, so that a slow machine changes nothing.
/// <see cref="Source"/> and <see cref="Time"/> replace the two.
/// </summary>
public sealed class EvenemangFactory : McpServerFactory<Program>
{
    public const string Name = "kalla-mcp-evenemang";
    public const string Tool = "search_events";

    public EvenemangFactory()
        : base(Name)
    {
        Settings["Events:SourceFile"] = Fixture("events-page.html");
        Settings["Events:Now"] = "2026-12-22T08:00";
    }

    /// <summary>The server on a page of the test's own site instead of the file, by the clock <paramref name="time"/>.</summary>
    public static EvenemangFactory OnPage(string url, SteppedTime time, LogCapture? logs = null)
    {
        var factory = new EvenemangFactory { Time = time, Logs = logs };
        factory.Settings["Events:SourceFile"] = null;
        factory.Settings["Events:Now"] = null;
        factory.Settings["Events:SourceUrl"] = url;
        return factory;
    }

    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    /// <summary>The copy the tool searches, instead of the file's.</summary>
    public IEventSource? Source { get; init; }

    /// <summary>The clock, instead of the stopped one.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>The chance in the fetching's jitter, from 0 up to 1, where <see cref="Time"/> is set.</summary>
    public double Jitter { get; set; }

    /// <summary>Leaves the server its own clock, which starts at <c>Events:Now</c> and goes on.</summary>
    public bool OwnClock { get; init; }

    /// <summary>Collects the log when set, under the server's own levels.</summary>
    public LogCapture? Logs { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        NoRealSite.Guard(builder);
        builder.UseEnvironment(Environments.Development);
        if (Logs is { } logs)
        {
            builder.ConfigureLogging(l => l.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        }

        builder.ConfigureTestServices(services =>
        {
            if (Source is { } source)
            {
                services.AddSingleton(source);
            }

            if (Time is { } time)
            {
                services.AddSingleton(new EventFetchTiming(time, () => Jitter));
            }

            if (!OwnClock)
            {
                services.AddSingleton(new EventClock(Time ?? new FakeTimeProvider(Sample.Instant(Settings["Events:Now"]!))));
            }
        });
    }

    /// <summary>A start that fails reports its own exception, not a disposed provider (<see cref="HostStarts"/>).</summary>
    protected override IHost CreateHost(IHostBuilder builder) => HostStarts.Create(builder, base.CreateHost);

    public Task<(McpClient Client, RecordingHandler Recorder)> ConnectAsync(string? protocolVersion = null) =>
        ConnectClientAsync(protocolVersion, null, TestContext.Current.CancellationToken);

    /// <summary>One call over the protocol, with the arguments as a JSON object.</summary>
    public async Task<CallToolResult> CallAsync(string arguments)
    {
        var (client, _) = await ConnectAsync();
        await using var _c = client;
        using var json = JsonDocument.Parse(arguments);
        return await client.CallToolAsync(Tool, json.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone()),
            cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>A call that must succeed: its structured result, which is also its text.</summary>
    public async Task<JsonElement> SearchAsync(string arguments)
    {
        var result = await CallAsync(arguments);
        Assert.True(result.IsError is not true, Text(result));
        using var mirror = JsonDocument.Parse(Text(result));
        Assert.True(JsonElement.DeepEquals(mirror.RootElement, result.StructuredContent!.Value), "the text differs from the structured result");
        return result.StructuredContent!.Value;
    }

    public static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
}

/// <summary>A copy given by the test.</summary>
public sealed class FixedSource(EventCatalogue? catalogue) : IEventSource
{
    public EventCatalogue? Current => catalogue;
}

/// <summary>Invented rows for the tests that need others than the fixture's.</summary>
public static class Sample
{
    public static readonly string[] Hosts = ["alltomvasterbotten.se"];

    public static DateTime Local(string time) => DateTime.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    public static DateTimeOffset Instant(string local) => SwedishTime.Instant(Local(local));

    public static EventRow Row(string title, string from, string to, string text = "Exempeltext.", string? url = null, bool free = true, params string[] categories) =>
        new(title, text, categories, free, Local(from), Local(to), url);

    /// <summary>A server over these rows, fetched just now, with its clock at <paramref name="now"/>.</summary>
    public static EvenemangFactory Server(string now, params EventRow[] rows) => new()
    {
        Source = new FixedSource(new EventCatalogue(rows, Instant(now))),
        Time = new FakeTimeProvider(Instant(now)),
    };

    public static string?[] Titles(JsonElement result) => [.. result.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("title").GetString())];

    public static string? At(JsonElement element, params string[] path) =>
        path.Aggregate(element, (e, name) => e.GetProperty(name)).GetString();
}

public sealed record LogEntry(string Category, LogLevel Level, string Message, string? Exception);

public sealed class LogCapture : ILoggerProvider
{
    private readonly List<LogEntry> _entries = [];

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(LogCapture capture, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (capture._entries)
            {
                capture._entries.Add(new LogEntry(category, logLevel, formatter(state, exception), exception?.ToString()));
            }
        }
    }
}
