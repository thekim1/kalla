using System.ComponentModel;
using Kalla.Mcp.Hosting;
using Kalla.Mcp.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// Tools design §8.1 (*Where the three live*, *Observability*): an unexpected exception in a tool is logged with the
/// tool's name and the exception's type, never the arguments (nor the exception's message, which may quote them), and
/// the caller gets the fixed Swedish text.
/// </summary>
public sealed class GuardLogTests
{
    private const string Marker = "MARKÖR-7f3a9c";

    [Fact]
    public async Task An_exception_is_logged_with_the_tool_and_its_type_and_without_the_arguments()
    {
        using var factory = new FailingToolFactory();
        var (client, _) = await factory.ConnectClientAsync(null, null, TestContext.Current.CancellationToken);
        await using var _c = client;

        var result = await client.CallToolAsync("fail_with_argument", new Dictionary<string, object?> { ["text"] = Marker },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ToolCallGuard.Failed, string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text)));
        var entry = Assert.Single(factory.Logs.Entries, e => e.Category == typeof(ToolCallGuard).FullName);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("fail_with_argument", entry.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(InvalidOperationException).FullName!, entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Message.Contains(Marker, StringComparison.Ordinal)
                                                         || (e.Exception?.ToString().Contains(Marker, StringComparison.Ordinal) ?? false));
    }

    /// <summary>kalla-mcp-kommun with one more tool, whose exception quotes its argument, and its logs captured.</summary>
    private sealed class FailingToolFactory() : McpServerFactory<Program>(McpKommunFactory.Name)
    {
        public LogCapture Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureLogging(l => l.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
            builder.ConfigureServices(services => services.AddMcpServer().WithTools<FailingTools>());
        }
    }

    [McpServerToolType]
    private sealed class FailingTools
    {
        [McpServerTool(Name = "fail_with_argument", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Misslyckas alltid.")]
        public static string Fail([Description("Text.")] string text) => throw new InvalidOperationException("Failed on " + text);
    }

    public sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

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
                    capture._entries.Add(new LogEntry(category, logLevel, formatter(state, exception), exception));
                }
            }
        }
    }
}
