using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Kalla.ServiceDefaults;
using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>How a fetch ended: <c>outcome</c> in <c>rag.mcp.events.fetch</c>, by <see cref="EventFetch.OutcomeName"/>.</summary>
public enum FetchOutcome
{
    Ok,

    /// <summary>No connection, a certificate that is not trusted, a broken answer, or any status but 200.</summary>
    Http,

    /// <summary>No whole answer within <see cref="EventPageClient.Limit"/>.</summary>
    Timeout,

    /// <summary>Over <see cref="EventPageParser.MaxPageBytes"/> after decompression.</summary>
    TooLarge,

    /// <summary>An answer that is not the calendar as it is known.</summary>
    Format,

    /// <summary>A calendar with coming events became one with none, and only one fetch has said so.</summary>
    Emptied,
}

/// <summary>What one fetch gave: a catalogue when <see cref="Outcome"/> is <see cref="FetchOutcome.Ok"/>, else the reason for none.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Catalogue">The calendar, not yet compared with the copy there is.</param>
/// <param name="Reason">For the log: fixed words, statuses and types, never the page's text or its address.</param>
/// <param name="RetryAfter">How long the site asks to be left alone; it may be negative.</param>
/// <param name="ErrorTypes"><see cref="EventPageResult.ErrorTypes"/>.</param>
public sealed record EventFetch(FetchOutcome Outcome, EventCatalogue? Catalogue = null, string? Reason = null, TimeSpan? RetryAfter = null, IReadOnlyList<string>? ErrorTypes = null)
{
    public string OutcomeName => Outcome switch
    {
        FetchOutcome.Ok => "ok",
        FetchOutcome.Http => "http",
        FetchOutcome.Timeout => "timeout",
        FetchOutcome.TooLarge => "too_large",
        FetchOutcome.Format => "format",
        _ => "emptied",
    };
}

/// <summary>What the fetching lives by: the process's own time and the chance in its jitter, together so that a test sets both.</summary>
/// <param name="Time">Not <see cref="EventClock"/>, which <c>Events:Now</c> can move.</param>
/// <param name="Jitter">A number from 0 up to 1.</param>
public sealed record EventFetchTiming(TimeProvider Time, Func<double> Jitter);

/// <summary>
/// One GET of the calendar's page, <c>Events:SourceUrl</c> (tools design §8.6). There is one address, from the configuration,
/// so there is no guard against others: no redirect is followed, nothing is remembered between fetches, no proxy is taken
/// from the environment, and a certificate that does not verify is a failure. Its own <see cref="HttpClient"/>: the shared
/// defaults would retry, and log the address.
/// </summary>
public sealed class EventPageClient : IDisposable
{
    /// <summary>For the whole answer, connection and body included.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>The name the crawler has unless the deployment gives it another.</summary>
    public const string UserAgent = "KallaBot/1.0";

    private readonly HttpClient _http;
    private readonly EventOptions _options;
    private readonly EventClock _clock;
    private readonly TimeProvider _time;

    public EventPageClient(IOptions<EventOptions> options, EventClock clock, EventFetchTiming timing)
        : this(options, clock, timing, Handler())
    {
    }

    internal EventPageClient(IOptions<EventOptions> options, EventClock clock, EventFetchTiming timing, HttpMessageHandler handler)
    {
        (_options, _clock, _time) = (options.Value, clock, timing.Time);
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
    }

    internal static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        // Nothing more is read of a body that is not wanted.
        MaxResponseDrainSize = 0,
        // The span stays; its identifiers are not sent to a site that is not ours.
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
    };

    /// <summary>Whatever happens is a result; only <paramref name="stopping"/> gets an exception out.</summary>
    public async Task<EventFetch> GetAsync(CancellationToken stopping)
    {
        using var limit = new CancellationTokenSource(Limit, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopping, limit.Token);
        ReadOnlyMemory<byte> body;
        string? charset;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _options.SourceUrl);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, either.Token);
            if (Refusal(response) is { } refused)
            {
                return refused;
            }

            // One byte more than allowed tells a page over the limit; what is counted is what decompression gives.
            var buffer = new byte[EventPageParser.MaxPageBytes + 1];
            await using var stream = await response.Content.ReadAsStreamAsync(either.Token);
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, either.Token);
            if (length == buffer.Length)
            {
                return new(FetchOutcome.TooLarge, Reason: new EventPageResult(EventPageFault.TooLarge).Reason);
            }

            (body, charset) = (buffer.AsMemory(0, length), response.Content.Headers.ContentType?.CharSet);
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            throw new OperationCanceledException(stopping);
        }
        catch (Exception) when (limit.IsCancellationRequested)
        {
            return new(FetchOutcome.Timeout, Reason: FormattableString.Invariant($"no whole answer within {Limit.TotalSeconds} seconds"));
        }
        catch (Exception e)
        {
            // The message could name the address; the kind of error and the types say enough.
            var kind = e is HttpRequestException { HttpRequestError: var error } ? $" ({error})" : "";
            return new(FetchOutcome.Http, Reason: $"the request failed{kind} with {ExceptionText.Types(e)}");
        }

        return Read(body, charset);
    }

    /// <summary>Why the answer is not read any further, or null.</summary>
    private EventFetch? Refusal(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        if (response.StatusCode != HttpStatusCode.OK)
        {
            var redirect = status is >= 300 and < 400 ? ", and no redirect is followed" : "";
            var retry = response.Headers.RetryAfter;
            return new(FetchOutcome.Http, Reason: FormattableString.Invariant($"the answer was HTTP {status}{redirect}"),
                RetryAfter: retry?.Delta ?? retry?.Date - _time.GetUtcNow());
        }

        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            return new(FetchOutcome.Format, Reason: "the answer is not text/html");
        }

        // The handler takes the encodings it has undone out of the header.
        return response.Content.Headers.ContentEncoding.Count > 0
            ? new(FetchOutcome.Format, Reason: "the answer is compressed in a way that was not asked for")
            : null;
    }

    private EventFetch Read(ReadOnlyMemory<byte> body, string? charset)
    {
        try
        {
            if (PageCharset.ToUtf8(body, charset) is not { } page)
            {
                return new(FetchOutcome.Format, Reason: "the page's charset is not known");
            }

            var result = EventPageParser.Parse(page, _clock.Now, _options.LinkHosts);
            return new(result.Fault switch
            {
                null => FetchOutcome.Ok,
                EventPageFault.TooLarge => FetchOutcome.TooLarge,
                _ => FetchOutcome.Format,
            }, result.Catalogue, result.Reason, ErrorTypes: result.ErrorTypes);
        }
        catch (Exception e)
        {
            return new(FetchOutcome.Format, Reason: "reading it failed with " + ExceptionText.Types(e));
        }
    }

    public void Dispose() => _http.Dispose();
}
