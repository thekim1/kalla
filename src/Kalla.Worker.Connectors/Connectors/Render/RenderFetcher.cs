using System.Net;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;

namespace Kalla.Worker.Connectors.Render;

/// <summary>The page a <see cref="RenderFetcher"/> serves.</summary>
/// <param name="Url">The page's URL: only its host may receive a <c>POST</c>.</param>
/// <param name="For">Who the page is rendered for: what it embeds from another source's reserved host is refused (<see cref="HttpFetchRequest.For"/>).</param>
/// <param name="Classification">The source's level (the asset cache's partition).</param>
/// <param name="RunId">The run (or preview job) the page belongs to (the asset cache's partition).</param>
/// <param name="Robots">robots.txt for every request and redirect hop (<see cref="HttpFetchRequest.Robots"/>); null skips it.</param>
/// <param name="Limits">The page's request and byte limits.</param>
public sealed record RenderPage(Uri Url, Asker For, string Classification, Guid RunId, Func<Uri, CancellationToken, ValueTask<string?>>? Robots, RenderLimits Limits)
{
    /// <summary>
    /// The host whose connection the page's fetch job holds (its host-budget lease; the job's URL's authority): the page's
    /// requests to it go over that connection, one after another, and a navigation to it is paced only. Null, or any other
    /// host (a page reached by a redirect to another host), takes the host's own connection cap.
    /// </summary>
    public string? LeasedHost { get; init; }
}

/// <summary>Creates the <see cref="RenderFetcher"/> of each rendered page from the worker's shared fetch parts.</summary>
public sealed class RenderFetchers
{
    private readonly CrawlHttpClient _client;
    private readonly IEgressGuard _guard;
    private readonly ICrawlPolicySource _policy;
    private readonly HostBudget _budget;
    private readonly RenderAssetCache _assets;
    private readonly RenderBlocklist _blocklist;
    private readonly TimeProvider _time;

    /// <summary>Internal: the egress parts are the connectors' own (#511); the worker gets these from <see cref="ConnectorExtensions"/>.</summary>
    internal RenderFetchers(
        CrawlHttpClient client, IEgressGuard guard, ICrawlPolicySource policy, HostBudget budget, RenderAssetCache assets, RenderBlocklist blocklist, TimeProvider time)
    {
        _client = client;
        _guard = guard;
        _policy = policy;
        _budget = budget;
        _assets = assets;
        _blocklist = blocklist;
        _time = time;
    }

    /// <summary>
    /// The fetcher of one rendered page. The semaphore that stands for the job's connection on its leased host and the
    /// source that ends the page's waits are never disposed: a request still answering after the page may use them, and
    /// neither allocates a wait handle or a timer.
    /// </summary>
    public RenderFetcher For(RenderPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new(_client, _guard, _policy, _budget, _assets, _blocklist, _time, page, page.LeasedHost is null ? null : new SemaphoreSlim(1, 1),
            new CancellationTokenSource());
    }

    /// <summary>
    /// Ends a rendered page's visit on <paramref name="host"/> (connectors design §8.3; one of <see cref="RenderFetcher.End"/>'s
    /// hosts): it waits its full interval from now before its next visit.
    /// </summary>
    public Task EndVisitAsync(string host, CancellationToken cancellationToken) => _budget.EndVisitAsync(host, cancellationToken);
}

/// <summary>
/// The worker side of every request a rendered page makes (connectors design §8.3, <see cref="IRenderFetcher"/>), in this
/// order: images, fonts and media, and hosts on the <see cref="RenderBlocklist"/>, get an empty 204 (blocked); past
/// <c>Render:MaxRequests</c> or <c>Render:MaxBytes</c> a 204 (truncated); the method policy allows <c>GET</c> and
/// <c>HEAD</c> anywhere and <c>POST</c> only to the page's own host, every other method gets a 204 (refused); scripts and
/// stylesheets come from the <see cref="RenderAssetCache"/> when they can; everything else is fetched with the guarded
/// <see cref="CrawlHttpClient"/> under <see cref="EgressPurpose.Render"/>: the egress guard (event 5101 with
/// <c>Purpose = Render</c>), robots.txt and the host budget on every hop, the host's politeness User-Agent, the
/// request's method, headers (the browser's <c>Cookie</c> header included) and body, redirects followed here (a fulfilled
/// 30x would be continued by the browser unrouted, and fail; at a change of host the headers that belong to the first host and
/// the body are dropped, and a <c>POST</c> that would leave the page's host is refused) and https → http refused. The final response is handed back
/// with its headers (<c>Set-Cookie</c> included, so the page's own context keeps its cookies) but without
/// <c>content-encoding</c> and <c>content-length</c>. A refused request is aborted (<c>blockedbyclient</c>), a network
/// failure aborted as <c>failed</c>. A rendered page is one visit (§8.3): its subrequests take no slot of the host budget
/// (<see cref="HostBudget.SubrequestAsync"/>), only a connection of the host's cap, and on the host the page's fetch job
/// holds (<see cref="RenderPage.LeasedHost"/>) that connection, one request after another; a host in back-off gets slots one
/// by one, a blocked or paused host is refused. Cache hits and requests answered here (blocked, truncated, refused) reach no
/// host and cost nothing. <see cref="End"/> ends the page: it names the hosts the page reached, which wait a full interval
/// from then (<see cref="RenderFetchers.EndVisitAsync"/>), and refuses every request the browser still makes.
/// </summary>
public sealed class RenderFetcher : IRenderFetcher
{
    private static readonly HashSet<string> DroppedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "host", "connection", "keep-alive", "proxy-connection", "proxy-authorization", "transfer-encoding", "upgrade", "te", "trailer",
        "user-agent", "content-length", "accept-encoding",
    };

    /// <summary>
    /// What still goes along after a redirect to another host: how the page wants its answer, and the page's own origin, which a
    /// CORS answer names. Cookies, <c>Authorization</c>, the page's own <c>X-…</c> keys, validators and the referring address belong to the first host.
    /// </summary>
    private static readonly HashSet<string> HeadersForAnyHost = new(StringComparer.OrdinalIgnoreCase) { "accept", "accept-language", "origin" };

    private static readonly HashSet<string> DroppedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "connection", "keep-alive", "transfer-encoding", "content-encoding", "content-length", "set-cookie2", "alt-svc",
        "strict-transport-security", "report-to", "nel",
    };

    private readonly CrawlHttpClient _client;
    private readonly IEgressGuard _guard;
    private readonly ICrawlPolicySource _policy;
    private readonly HostBudget _budget;
    private readonly RenderAssetCache _assets;
    private readonly RenderBlocklist _blocklist;
    private readonly TimeProvider _time;
    private readonly RenderPage _page;

    // The connection the page's fetch job holds on its leased host: the page's requests there go over it one after another.
    private readonly SemaphoreSlim? _leased;
    private readonly Lock _visit = new();
    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _ended;

    // Cancelled by End(): a subrequest still waiting for a connection or a slot then gives up at once.
    private readonly CancellationTokenSource _end;
    private int _requests;
    private long _bytes;

    internal RenderFetcher(
        CrawlHttpClient client, IEgressGuard guard, ICrawlPolicySource policy, HostBudget budget, RenderAssetCache assets, RenderBlocklist blocklist,
        TimeProvider time, RenderPage page, SemaphoreSlim? leased, CancellationTokenSource end)
    {
        _client = client;
        _guard = guard;
        _policy = policy;
        _budget = budget;
        _assets = assets;
        _blocklist = blocklist;
        _time = time;
        _page = page;
        _leased = leased;
        _end = end;
        _hosts.Add(page.Url.Authority);
    }

    /// <summary>
    /// Ends the page (connectors design §8.3): returns its own host and every host a request of the page was sent to (cache
    /// hits and refusals reach none), and refuses every request after it, so a route handler still answering once the page
    /// is done sends nothing outside the visit.
    /// </summary>
    public IReadOnlyCollection<string> End()
    {
        IReadOnlyCollection<string> hosts;
        lock (_visit)
        {
            _ended = true;
            hosts = [.. _hosts];
        }

        _end.Cancel();
        return hosts;
    }

    public async ValueTask<RenderResponse> FetchAsync(RenderSubrequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ResourceType is "image" or "font" or "media" || _blocklist.Blocks(request.Url))
        {
            return RenderResponse.NoContent(RenderResponseKind.Blocked);
        }

        if (Interlocked.Increment(ref _requests) > _page.Limits.MaxRequests || Interlocked.Read(ref _bytes) >= _page.Limits.MaxBytes)
        {
            return RenderResponse.NoContent(RenderResponseKind.Truncated);
        }

        if (!Allowed(request.Method, request.Url))
        {
            return RenderResponse.NoContent(RenderResponseKind.Refused);
        }

        var cacheable = RenderAssetCache.Cacheable(request);
        if (cacheable && _assets.TryGet(_page.Classification, _page.RunId, request.Url, out var cached))
        {
            return cached;
        }

        var response = await SendAsync(request, cancellationToken);
        if (cacheable)
        {
            _assets.Put(_page.Classification, _page.RunId, request.Url, response);
        }

        return response;
    }

    /// <summary>
    /// The host budget's slot for a document the page navigates to (a redirect hop of the page, not a subrequest): pacing only
    /// on the page's own host, a slot and a connection elsewhere; a slot more than a second away is waited for (the page's
    /// deadline cancels the wait). Null when the host is blocked or paused.
    /// </summary>
    public Task<HostLease?> SlotAsync(Uri url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        return LeaseAsync(url, Leased(url) ? _budget.PaceAsync : _budget.AcquireAsync, subrequest: false, cancellationToken);
    }

    /// <summary>
    /// The host budget of one subrequest (<see cref="HostBudget.SubrequestAsync"/>), waited for until the page's deadline or
    /// its end; null when the host is blocked or paused, or the page has ended (then without taking a slot).
    /// </summary>
    private async Task<HostLease?> SubrequestAsync(Uri url, CancellationToken cancellationToken)
    {
        using var waits = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _end.Token);
        try
        {
            return await LeaseAsync(url, (host, ct) => _budget.SubrequestAsync(host, Leased(url) ? _leased : null, ct), subrequest: true, waits.Token);
        }
        catch (OperationCanceledException) when (_end.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private bool Leased(Uri url) => string.Equals(url.Authority, _page.LeasedHost, StringComparison.OrdinalIgnoreCase);

    private async Task<HostLease?> LeaseAsync(Uri url, Func<string, CancellationToken, Task<HostSlot>> take, bool subrequest, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (subrequest && _ended)
            {
                return null;
            }

            switch (await take(url.Authority, cancellationToken))
            {
                case HostSlot.Granted granted:
                    return granted.Lease;
                case HostSlot.Later later:
                    await Task.Delay(later.Delay, _time, cancellationToken);
                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>Records a host a request is about to be sent to; false once the page has ended (<see cref="End"/>).</summary>
    private bool Visit(string host)
    {
        lock (_visit)
        {
            if (_ended)
            {
                return false;
            }

            _hosts.Add(host);
            return true;
        }
    }

    /// <summary>The method policy: <c>GET</c> and <c>HEAD</c> anywhere, <c>POST</c> to the page's own host (CORS preflights never reach the worker).</summary>
    private bool Allowed(string method, Uri url) =>
        url.Scheme is "http" or "https"
        && (method is "GET" or "HEAD" || (method == "POST" && string.Equals(url.IdnHost, _page.Url.IdnHost, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The same host and port, or the same host's step from http to https on the default ports.</summary>
    private static bool SameHost(Uri from, Uri to) =>
        string.Equals(from.IdnHost, to.IdnHost, StringComparison.OrdinalIgnoreCase)
        && (from.Port == to.Port || (from is { Scheme: "http", IsDefaultPort: true } && to is { Scheme: "https", IsDefaultPort: true }));

    private async Task<RenderResponse> SendAsync(RenderSubrequest request, CancellationToken cancellationToken)
    {
        var url = request.Url;
        var method = request.Method;
        var body = request.Body;
        var headers = request.Headers;
        for (var hop = 0; ; hop++)
        {
            if (!(await _guard.CheckAsync(url, EgressPurpose.Render, _page.For, cancellationToken)).IsAllowed)
            {
                return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
            }

            if (_page.Robots is { } robots && await robots(url, cancellationToken) is not null)
            {
                return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
            }

            using var lease = await SubrequestAsync(url, cancellationToken);
            if (lease is null)
            {
                return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
            }

            if (!Visit(url.Authority))
            {
                return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
            }

            using var message = Message(method, url, headers, body);
            var started = _time.GetTimestamp();
            HttpResponseMessage response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(HttpFetcher.HeaderTimeout);
                response = await _client.Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            }
            catch (HttpRequestException e) when (Blocked(e))
            {
                return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                var timedOut = e is OperationCanceledException;
                await lease.CompleteAsync(new HostResponse(timedOut ? HostResponseKind.Failure : HostResponseKind.Neutral, _time.GetElapsedTime(started)), CancellationToken.None);
                return RenderResponse.Aborted(RenderResponseKind.Failed, timedOut ? "timedout" : "failed");
            }

            using (response)
            {
                var code = (int)response.StatusCode;
                await lease.CompleteAsync(Response(response, _time.GetElapsedTime(started)), CancellationToken.None);
                if (code is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
                {
                    var next = new Uri(url, location);
                    if (hop >= HttpFetcher.MaxRedirects || (url.Scheme == Uri.UriSchemeHttps && next.Scheme == Uri.UriSchemeHttp))
                    {
                        return RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient");
                    }

                    if (code is 301 or 302 or 303 && method is not ("GET" or "HEAD"))
                    {
                        (method, body) = ("GET", null);
                    }

                    if (!SameHost(url, next))
                    {
                        // What the browser sent was meant for the first host (RFC 9110 §15.4), and stays dropped for the later hops.
                        if (!Allowed(method, next))
                        {
                            return RenderResponse.NoContent(RenderResponseKind.Refused);
                        }

                        headers = [.. headers.Where(h => HeadersForAnyHost.Contains(h.Key))];
                        body = null;
                    }

                    url = next;
                    continue;
                }

                return await ReadAsync(response, method, keepCookies: SameHost(request.Url, url), cancellationToken);
            }
        }
    }

    private HttpRequestMessage Message(string method, Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        message.Options.Set(CrawlHttpClient.PurposeKey, EgressPurpose.Render);
        message.Headers.TryAddWithoutValidation("User-Agent", _policy.Current.UserAgentOf(url.Authority));
        if (body is not null)
        {
            message.Content = new ByteArrayContent(body);
        }

        foreach (var (name, value) in headers)
        {
            if (name.StartsWith(':') || DroppedRequestHeaders.Contains(name))
            {
                continue;
            }

            if (!message.Headers.TryAddWithoutValidation(name, value))
            {
                message.Content?.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return message;
    }

    /// <summary>
    /// The body within what is left of <c>Render:MaxBytes</c>; past it the request is truncated. Without
    /// <paramref name="keepCookies"/> the response's cookies stay out: they are another host's than the browser asked, and it
    /// would keep them for the one it asked.
    /// </summary>
    private async Task<RenderResponse> ReadAsync(HttpResponseMessage response, string method, bool keepCookies, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
        {
            if (!DroppedResponseHeaders.Contains(name) && (keepCookies || !name.Equals("set-cookie", StringComparison.OrdinalIgnoreCase)))
            {
                // Several Set-Cookie values go to Playwright one per line.
                headers[name.ToLowerInvariant()] = string.Join(name.Equals("set-cookie", StringComparison.OrdinalIgnoreCase) ? "\n" : ", ", values);
            }
        }

        if (method == "HEAD")
        {
            return new RenderResponse((int)response.StatusCode, headers, [], RenderResponseKind.Fetched);
        }

        var left = _page.Limits.MaxBytes - Interlocked.Read(ref _bytes);
        if (response.Content.Headers.ContentLength > left)
        {
            return RenderResponse.NoContent(RenderResponseKind.Truncated);
        }

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                Interlocked.Add(ref _bytes, read);
                if (buffer.Length + read > left)
                {
                    return RenderResponse.NoContent(RenderResponseKind.Truncated);
                }

                buffer.Write(chunk, 0, read);
            }

            return new RenderResponse((int)response.StatusCode, headers, buffer.ToArray(), RenderResponseKind.Fetched);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
        {
            return RenderResponse.Aborted(RenderResponseKind.Failed, "failed");
        }
    }

    /// <summary>What a response tells the host budget: a 429/503 backs off, a 5xx counts toward the breaker; a sub-resource's 404 does not.</summary>
    private static HostResponse Response(HttpResponseMessage response, TimeSpan latency) => (int)response.StatusCode switch
    {
        429 or 503 => new HostResponse(HostResponseKind.RateLimited, latency, response.Headers.RetryAfter?.Delta),
        >= 500 => new HostResponse(HostResponseKind.Failure, latency),
        < 400 => new HostResponse(HostResponseKind.Success, latency),
        _ => new HostResponse(HostResponseKind.Neutral, latency),
    };

    private static bool Blocked(Exception e)
    {
        for (Exception? inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is EgressBlockedException)
            {
                return true;
            }
        }

        return false;
    }
}
