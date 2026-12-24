using System.Collections.Concurrent;
using System.Net;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Connectors.Robots;

/// <summary><c>CrawlHosts.RobotsStatus</c>: fetched and parsed, absent (4xx), or unreachable (5xx, network).</summary>
public enum RobotsStatus
{
    Ok,
    Missing,
    Unreachable,
}

/// <param name="Rules">The rules that apply.</param>
/// <param name="Status">How the fetch ended.</param>
/// <param name="FetchedAt">When.</param>
/// <param name="EgressRefusal">Set when the guard refused robots.txt itself (<c>egress.*</c>, <c>host.*</c>): the host's pages are refused for the same reason.</param>
public sealed record RobotsEntry(RobotsTxt Rules, RobotsStatus Status, DateTimeOffset FetchedAt, string? EgressRefusal = null)
{
    /// <summary>
    /// The host's politeness profile ignores robots.txt (§6.6): nothing is disallowed and an unreachable robots.txt pauses
    /// nothing, but its <c>Sitemap:</c> lines and <c>Crawl-delay</c> are still read. Set per answer, never cached.
    /// </summary>
    public bool Ignored { get; init; }

    /// <summary>
    /// Why an unreachable robots.txt was read so (<c>http.&lt;code&gt;</c>, the fetch's error reason, or the kind of answer); null
    /// otherwise. It changes nothing the entry decides; it says what happened (#1200).
    /// </summary>
    public string? UnreachableCause { get; init; }

    /// <summary>Unreachable because the answer was a sign-in page, or a web page of another host (<see cref="RobotsTxt.IsWebPage"/>).</summary>
    public bool IsWebPage { get; init; }
}

/// <summary>
/// robots.txt per origin (scheme, host, port), fetched through the egress guard and kept for 24 h (connectors design §5.1):
/// 2xx parsed (the first 500 KiB), 4xx allow all, 5xx, 429, network failures and a sign-in page disallow all; an unreachable answer is
/// kept for 10 minutes only, so the next run asks again. A robots.txt the egress guard refused is not kept at all: the
/// guard's rules follow <c>Settings.Crawl</c>, so a port allowed or a host unblocked there counts from the next request (#360).
/// In memory per worker instance: the <c>CrawlHosts</c> row and the <c>crawl/{host}/robots.txt</c> blob take over with the
/// database (schema part 1). A host whose politeness profile ignores robots.txt (§6.6) is never refused by it, for
/// seeds and redirect hops alike; its robots.txt is still fetched for the <c>Sitemap:</c> lines. Whoever may not ask the host
/// (<see cref="Asker"/>) gets the refusal, never what was kept for a source that may: its lines name the site's addresses.
/// </summary>
public sealed class RobotsCache(HttpFetcher fetcher, ICrawlPolicySource policy, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan UnreachableLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Nothing is known of what robots.txt allows: a skip, never the site's word that a page may no longer be fetched.</summary>
    private const string Unreachable = Crawl.CrawlConnector.RobotsUnreachable;

    private readonly ConcurrentDictionary<string, Lazy<Task<RobotsEntry>>> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Null when robots.txt of <paramref name="url"/>'s origin allows it, or when the host's profile ignores robots.txt
    /// (robots.txt is then not asked); else <c>robots.disallow</c>, <c>robots.unreachable</c> when robots.txt could not be read, or the guard's <c>egress.*</c> reason when robots.txt
    /// itself was refused (<see cref="HttpFetchRequest.Robots"/>).
    /// </summary>
    public async ValueTask<string?> CheckAsync(Uri url, Asker asker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (Reserved(url, asker) is { } reserved)
        {
            return reserved;
        }

        if (policy.Current.ProfileOf(url.Authority).IgnoresRobots)
        {
            return null;
        }

        var entry = await GetAsync(url, asker, cancellationToken);
        return entry.EgressRefusal ?? (entry.Rules.IsAllowed(url) ? null : entry.Status == RobotsStatus.Unreachable ? Unreachable : "robots.disallow");
    }

    /// <summary><see cref="CheckAsync"/> as a fetch takes it (<see cref="HttpFetchRequest.Robots"/>), for the asker of that fetch.</summary>
    public Func<Uri, CancellationToken, ValueTask<string?>> For(Asker asker) => (url, cancellationToken) => CheckAsync(url, asker, cancellationToken);

    public async Task<RobotsEntry> GetAsync(Uri url, Asker asker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (Reserved(url, asker) is { } reserved)
        {
            return new(RobotsTxt.DisallowAll, RobotsStatus.Unreachable, time.GetUtcNow(), reserved);
        }

        var entry = await CachedAsync(url, asker, cancellationToken);
        return policy.Current.ProfileOf(url.Authority).IgnoresRobots ? entry with { Ignored = true } : entry;
    }

    /// <summary>The refusal of a reserved host: robots.txt is no page, so a host that nobody holds is asked for a closed source too.</summary>
    private string? Reserved(Uri url, Asker asker) => fetcher.Reserved(url, asker, page: false);

    private async Task<RobotsEntry> CachedAsync(Uri url, Asker asker, CancellationToken cancellationToken)
    {
        var origin = url.GetLeftPart(UriPartial.Authority);
        while (true)
        {
            var lazy = _entries.GetOrAdd(origin, o => new Lazy<Task<RobotsEntry>>(() => FetchAsync(o, asker, CancellationToken.None)));
            RobotsEntry entry;
            try
            {
                entry = await lazy.Value.WaitAsync(cancellationToken);
            }
            catch when (lazy.Value.IsFaulted)
            {
                // Not cached: the next caller fetches again.
                _entries.TryRemove(new KeyValuePair<string, Lazy<Task<RobotsEntry>>>(origin, lazy));
                throw;
            }

            if (entry.EgressRefusal is not null)
            {
                // Not cached either: the guard's rules follow Settings.Crawl, so the next caller asks the guard again.
                _entries.TryRemove(new KeyValuePair<string, Lazy<Task<RobotsEntry>>>(origin, lazy));
                return entry;
            }

            var lifetime = entry.Status == RobotsStatus.Unreachable ? UnreachableLifetime : Lifetime;
            if (time.GetUtcNow() - entry.FetchedAt < lifetime)
            {
                return entry;
            }

            _entries.TryRemove(new KeyValuePair<string, Lazy<Task<RobotsEntry>>>(origin, lazy));
        }
    }

    private async Task<RobotsEntry> FetchAsync(string origin, Asker asker, CancellationToken cancellationToken)
    {
        var request = new HttpFetchRequest(new Uri(origin + "/robots.txt"), asker, EgressPurpose.Robots, null, null,
            CanonicalizerOptions.Default, null, RobotsTxt.MaxBytes, Truncate: true);
        var result = await fetcher.FetchAsync(request, cancellationToken);
        var now = time.GetUtcNow();
        switch (result)
        {
            case HttpFetchResult.Ok ok:
                await using (ok.Body)
                {
                    await using var stream = ok.Body.OpenRead();
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, cancellationToken);
                    var rules = RobotsTxt.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), policy.Current.ProductToken);
                    return rules.IsWebPage && await IsSignInAsync(ok, cancellationToken)
                        ? new(RobotsTxt.DisallowAll, RobotsStatus.Unreachable, now) { UnreachableCause = "a sign-in page", IsWebPage = true }
                        : new(rules, RobotsStatus.Ok, now);
                }

            case HttpFetchResult.Refused { Outcome: RunItemOutcome.Blocked, Reason: var reason } when reason.StartsWith("egress.", StringComparison.Ordinal):
                return new(RobotsTxt.DisallowAll, RobotsStatus.Unreachable, now, reason);
            case HttpFetchResult.Skipped { Reason: var reason } when HostRefusals.Is(reason):
                return new(RobotsTxt.DisallowAll, RobotsStatus.Unreachable, now, reason);
            case HttpFetchResult.Status { Code: var code } when (int)code is >= 400 and < 500 && code != HttpStatusCode.TooManyRequests:
                return new(RobotsTxt.AllowAll, RobotsStatus.Missing, now);
            default:
                return new(RobotsTxt.DisallowAll, RobotsStatus.Unreachable, now) { UnreachableCause = Cause(result) };
        }
    }

    /// <summary>
    /// Whether the web page in robots.txt's place is a sign-in page or a page of another host (its <c>www.</c> name is the same
    /// host). Many ordinary sites answer every address with one page: theirs holds no rules, and everything may be fetched.
    /// </summary>
    private static async Task<bool> IsSignInAsync(HttpFetchResult.Ok ok, CancellationToken cancellationToken) =>
        (ok.Redirects.Count > 0 && !string.Equals(Name(ok.Redirects[0]), Name(ok.FinalUrl), StringComparison.OrdinalIgnoreCase))
        || await SignInPage.KindAsync(ok, null, cancellationToken) == PageKind.SignIn;

    private static string Name(Uri url) => url.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.IdnHost[4..] : url.IdnHost;

    private static string Cause(HttpFetchResult result) => result switch
    {
        HttpFetchResult.Status status => $"http.{(int)status.Code}",
        HttpFetchResult.Error error => error.Detail is null ? error.Reason : $"{error.Reason} ({error.Detail})",
        HttpFetchResult.Challenge => "http.challenge",
        HttpFetchResult.Refused refused => refused.Reason,
        HttpFetchResult.Skipped skipped => skipped.Reason,
        _ => result.GetType().Name,
    };
}
