using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// The calendar from its page, <c>Events:SourceUrl</c>: the last good copy, kept in memory (tools design §8.6).
/// <see cref="EventRefresh"/> renews it on its own schedule. A copy is immutable and is replaced by one assignment, so a
/// call never waits for a fetch and never sees half of one.
/// </summary>
public sealed partial class PageEventSource : IEventSource
{
    /// <summary>The waits after the first failures in a row; then the ordinary interval.</summary>
    private static readonly TimeSpan[] Retries = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30)];

    private static readonly TimeSpan MaxJitter = TimeSpan.FromMinutes(5);

    /// <summary>The longest a <c>Retry-After</c> is kept.</summary>
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(6);

    private readonly EventPageClient _client;
    private readonly EventClock _clock;
    private readonly EventFetchTiming _timing;
    private readonly TimeSpan _interval;
    private readonly Counter<long> _fetches;
    private readonly ILogger<PageEventSource> _logger;

    /// <summary>Written by the one loop of <see cref="EventRefresh"/>, read by anyone.</summary>
    private volatile State _state = new(null, null);

    /// <summary>The loop's own: failures in a row.</summary>
    private int _failures;

    public PageEventSource(EventPageClient client, IOptions<EventOptions> options, EventClock clock, EventFetchTiming timing, IMeterFactory meters,
        ILogger<PageEventSource> logger)
    {
        (_client, _clock, _timing, _logger) = (client, clock, timing, logger);
        _interval = TimeSpan.FromMinutes(options.Value.RefreshMinutes);
        var meter = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName);
        _fetches = meter.CreateCounter<long>("rag.mcp.events.fetch",
            description: "Fetches of the holiday calendar's page by outcome (ok, http, timeout, too_large, format, emptied).");
        meter.CreateObservableGauge<double>("rag.mcp.events.age", ObserveAge, unit: "s",
            description: "Age of the holiday calendar's copy; from 6 hours on answers say that it is old, from 72 on there are none. Not emitted before the first good fetch.");
    }

    public EventCatalogue? Current => _state.Copy;

    /// <summary>
    /// Fetches the page once and takes its calendar or keeps the old one. Only a cancellation gets out as an exception.
    /// </summary>
    /// <returns>How long to wait before the next fetch.</returns>
    internal async Task<TimeSpan> RefreshAsync(CancellationToken stopping)
    {
        var fetch = Confirmed(await _client.GetAsync(stopping));
        var wait = Wait(fetch);
        _state = new(fetch.Outcome == FetchOutcome.Ok ? fetch.Catalogue : Current, fetch.Outcome);
        try
        {
            Report(fetch, wait);
        }
        catch (Exception)
        {
            // A log or a meter that throws must not end the fetching, and there is nowhere left to say so.
        }

        return wait;
    }

    /// <summary>
    /// A list without coming events, where the copy has some, is more often a fault of the page's than the truth: it is taken
    /// only when the fetch before said the same. A failure in between says neither, so the count starts again. A copy too old to
    /// answer from holds nothing back.
    /// </summary>
    private EventFetch Confirmed(EventFetch fetch)
    {
        var now = _clock.Now;
        return fetch.Catalogue is { } calendar && !HasComing(calendar, now) && Current is { } copy && copy.IsUsable(now) && HasComing(copy, now)
               && _state.Last != FetchOutcome.Emptied
            ? new(FetchOutcome.Emptied, Reason: "it has no coming events any more, and the next fetch must say the same", ErrorTypes: fetch.ErrorTypes)
            : fetch;
    }

    private static bool HasComing(EventCatalogue calendar, DateTimeOffset now) => calendar.Rows.Any(r => !r.HasEnded(now));

    /// <summary>A page that emptied was read well, so its confirmation waits the ordinary time: a glitch is not confirmed by itself.</summary>
    private TimeSpan Wait(EventFetch fetch)
    {
        _failures = fetch.Outcome is FetchOutcome.Ok or FetchOutcome.Emptied ? 0 : _failures + 1;
        var wait = _failures > 0 && _failures <= Retries.Length && Retries[_failures - 1] < _interval
            ? Retries[_failures - 1]
            : _interval + (MaxJitter * _timing.Jitter());
        var asked = fetch.RetryAfter is { } retry ? TimeSpan.FromTicks(Math.Min(retry.Ticks, MaxRetryAfter.Ticks)) : TimeSpan.Zero;
        return asked > wait ? asked : wait;
    }

    private void Report(EventFetch fetch, TimeSpan wait)
    {
        _fetches.Add(1, new KeyValuePair<string, object?>("outcome", fetch.OutcomeName));
        if (fetch.ErrorTypes is { Count: > 0 } types)
        {
            LogErrors(_logger, string.Join(", ", types));
        }

        var minutes = Math.Ceiling(wait.TotalMinutes);
        if (fetch.Catalogue is { } calendar)
        {
            LogRead(_logger, calendar.Rows.Count, calendar.SkippedRows, calendar.UnlinkedRows, minutes);
        }
        else
        {
            var copy = Current is { } kept ? $"the copy from {kept.FetchedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} is kept" : "there is no copy";
            LogNotRead(_logger, fetch.OutcomeName, fetch.Reason, copy, minutes);
        }
    }

    private IEnumerable<Measurement<double>> ObserveAge() =>
        Current is { } copy ? [new(Math.Max(0, (_clock.Now - copy.FetchedAt).TotalSeconds))] : [];

    /// <summary>What is wrong with the calendar, or null: no good fetch yet, a last fetch that failed, or an old copy.</summary>
    internal string? Trouble()
    {
        var state = _state;
        return state.Last is null ? "The calendar has not been read yet"
            : state.Last == FetchOutcome.Emptied ? "The calendar has no coming events any more, and the next fetch must say the same"
            : state.Last != FetchOutcome.Ok ? "The last fetch of the calendar failed"
            : state.Copy!.IsStale(_clock.Now) ? "The calendar's copy is old"
            : null;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information,
        Message = "Read the calendar from its page: {Rows} rows, {Skipped} left out, {Unlinked} without a link; the next fetch is in {Minutes} minutes")]
    private static partial void LogRead(ILogger logger, int rows, int skipped, int unlinked, double minutes);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Reading the calendar threw {ExceptionTypes}; the rows concerned count as unreadable")]
    private static partial void LogErrors(ILogger logger, string exceptionTypes);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning,
        Message = "The calendar's page was not taken ({Outcome}): {Reason}; {Copy}, and the next fetch is in {Minutes} minutes")]
    private static partial void LogNotRead(ILogger logger, string outcome, string? reason, string copy, double minutes);

    private sealed record State(EventCatalogue? Copy, FetchOutcome? Last);
}

/// <summary>
/// Fetches the calendar when the host has started and then again after each wait, for as long as it runs. The start does not
/// wait for it, and a stop ends it in the middle of a request. A file needs none of this.
/// </summary>
public sealed class EventRefresh(IServiceProvider services) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (services.GetRequiredService<IEventSource>() is not PageEventSource page)
        {
            return;
        }

        var time = services.GetRequiredService<EventFetchTiming>().Time;
        while (true)
        {
            await Task.Delay(await page.RefreshAsync(stoppingToken), time, stoppingToken);
        }
    }
}

/// <summary>
/// <c>/health/ready</c>: <i>Degraded</i> while the calendar's last fetch failed or its copy is old, and never <i>Unhealthy</i>,
/// since a restart would only throw the last good copy away.
/// </summary>
public sealed class EventSourceHealth(IEventSource source) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(source is PageEventSource page && page.Trouble() is { } trouble ? HealthCheckResult.Degraded(trouble) : HealthCheckResult.Healthy());
}
