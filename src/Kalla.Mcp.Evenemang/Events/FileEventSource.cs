using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// <c>Events:SourceFile</c>: a saved calendar page, read once when the host starts, for development and tests. A page that
/// is refused stops the start. The copy ages from then as a fetched one would, by the calendar's own clock.
/// </summary>
public sealed partial class FileEventSource : IEventSource
{
    public FileEventSource(IOptions<EventOptions> options, EventClock clock, ILogger<FileEventSource> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        var path = options.Value.ResolvedSourceFile;
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new InvalidOperationException($"Events:SourceFile: there is no file {path}.");
        }

        var result = file.Length > EventPageParser.MaxPageBytes
            ? new EventPageResult(EventPageFault.TooLarge)
            : EventPageParser.Parse(File.ReadAllBytes(path), clock.Now, options.Value.LinkHosts);
        if (result.ErrorTypes.Count > 0)
        {
            LogErrors(logger, string.Join(", ", result.ErrorTypes));
        }

        Current = result.Catalogue
                  ?? throw new InvalidOperationException($"Events:SourceFile: the page {path} was refused: {result.Reason}.");
        LogRead(logger, Current.Rows.Count, Current.SkippedRows, Current.UnlinkedRows);
    }

    public EventCatalogue Current { get; }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information,
        Message = "Read the calendar from Events:SourceFile: {Rows} rows, {Skipped} left out, {Unlinked} without a link")]
    private static partial void LogRead(ILogger logger, int rows, int skipped, int unlinked);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Reading the calendar threw {ExceptionTypes}; the rows concerned count as unreadable")]
    private static partial void LogErrors(ILogger logger, string exceptionTypes);
}

/// <summary>Creates the source when the host starts, so a file that cannot be used stops it before it serves a call.</summary>
public sealed class EventSourceStartup(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        services.GetRequiredService<IEventSource>();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
