using System.Data.Common;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Crawl;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Uploads;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// <c>CrawlHosts</c> in memory with the semantics of the Npgsql store: one lock per statement, the arithmetic of
/// <see cref="HostBudgetPolicy"/>, the clock of <paramref name="time"/> (the database's <c>now()</c>).
/// </summary>
internal sealed class InMemoryCrawlHostStore(TimeProvider time) : ICrawlHostStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, CrawlHostState> _rows = new(StringComparer.Ordinal);

    public CrawlHostState this[string host]
    {
        get
        {
            lock (_lock)
            {
                return _rows[host];
            }
        }

        set
        {
            lock (_lock)
            {
                _rows[host] = value;
            }
        }
    }

    public Task<CrawlHostState> EnsureAsync(CrawlHostState initial, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.TryGetValue(initial.Host, out var existing)
                ? existing with { Kind = initial.Kind, RequestsPerSecond = initial.RequestsPerSecond, MaxConnections = initial.MaxConnections }
                : initial;
            _rows[initial.Host] = row;
            return Task.FromResult(row);
        }
    }

    public Task<SlotTake?> TryTakeSlotAsync(string host, TimeSpan interval, TimeSpan maxWait, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_rows.TryGetValue(host, out var row))
            {
                return Task.FromResult<SlotTake?>(null);
            }

            var (state, slot) = HostBudgetPolicy.TakeSlot(row, interval, time.GetUtcNow(), maxWait);
            _rows[host] = state;
            return Task.FromResult(slot);
        }
    }

    public Task<CrawlHostState> RecordResponseAsync(string host, HostResponse response, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var state = HostBudgetPolicy.Apply(_rows[host], response, time.GetUtcNow());
            _rows[host] = state;
            return Task.FromResult(state);
        }
    }

    public Task EndVisitAsync(string host, TimeSpan interval, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _rows[host] = HostBudgetPolicy.EndVisit(_rows[host], interval, time.GetUtcNow());
            return Task.CompletedTask;
        }
    }

    public Task PauseAsync(string host, DateTimeOffset until, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows[host];
            _rows[host] = row with { PausedUntil = row.PausedUntil > until ? row.PausedUntil : until };
            return Task.CompletedTask;
        }
    }

    public Task RecordRobotsAsync(string host, RobotsStatus status, DateTimeOffset fetchedAt, int? crawlDelaySeconds, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_rows.TryGetValue(host, out var row))
            {
                _rows[host] = row with { RobotsStatus = status, RobotsFetchedAt = fetchedAt, CrawlDelaySeconds = crawlDelaySeconds };
            }

            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// The shared <c>CrawlFrontier</c>, each source's <c>CrawlClaims</c> and <c>CrawlRuns</c> in memory, with the store contracts'
/// semantics (one lock per statement).
/// </summary>
internal sealed class InMemoryCrawlStore(TimeProvider? time = null) : ICrawlFrontierStore, ICrawlRunStore
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<(string, string), UrlEntry> _urls = [];
    private readonly Dictionary<(Guid, string, string), ClaimEntry> _claims = [];
    private readonly Dictionary<Guid, CrawlRunRecord> _runs = [];
    private long _order;

    /// <summary>Stored responses by (level, content hash) that <see cref="ResponseOfAsync"/> answers with.</summary>
    public Dictionary<(string, string), StoredResponse> Responses { get; } = [];

    /// <summary>What <see cref="ResponseOfAsync"/> answers for a hash not in <see cref="Responses"/> (the rig writes no documents).</summary>
    public StoredResponse? AnyResponse { get; set; }

    public IReadOnlyList<FrontierRow> Rows(Guid sourceId)
    {
        lock (_lock)
        {
            return [.. _claims.Where(kv => kv.Key.Item1 == sourceId).Select(kv => Compose(kv.Key, kv.Value))];
        }
    }

    public FrontierRow? Row(Guid sourceId, string url)
    {
        lock (_lock)
        {
            return _claims.Where(kv => kv.Key.Item1 == sourceId && _urls[(kv.Key.Item2, kv.Key.Item3)].Url == url).Select(kv => Compose(kv.Key, kv.Value)).SingleOrDefault();
        }
    }

    /// <summary>The URL's shared frontier state: <c>idle</c>, <c>pending</c> or <c>released</c> (a request in flight).</summary>
    public FrontierState? UrlState(string classification, string url)
    {
        lock (_lock)
        {
            return _urls.Values.SingleOrDefault(u => u.Classification == classification && u.Url == url)?.State;
        }
    }

    public Task<AdmitResult> AdmitAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> urls, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var record = _runs[run.RunId];
            var admitted = new List<FrontierRow>();
            var limitHit = false;
            var now = _time.GetUtcNow();
            foreach (var url in FrontierAdmission.OnePerIdentity(urls))
            {
                var key = (run.SourceId, run.Classification, url.UrlHash);
                _claims.TryGetValue(key, out var claim);
                if (claim?.RunId == run.RunId)
                {
                    continue;
                }

                if (record.Admitted >= record.MaxPages)
                {
                    limitHit = true;
                    continue;
                }

                var entry = _urls.GetValueOrDefault((run.Classification, url.UrlHash))
                    ?? new UrlEntry { Classification = run.Classification, Url = url.Url, Host = url.Host, State = FrontierState.Idle };
                entry = entry with
                {
                    SitemapLastMod = url.SitemapLastMod ?? entry.SitemapLastMod,
                    State = entry.State == FrontierState.Idle ? FrontierState.Pending : entry.State,
                };
                _urls[(run.Classification, url.UrlHash)] = entry;
                claim = new ClaimEntry
                {
                    RunId = run.RunId, Depth = url.Depth, Leaf = url.Leaf, RemovalCheck = url.RemovalCheck, State = FrontierState.Pending, ClaimedAt = now,
                    Listed = (claim?.Listed ?? false) || url.SitemapLastMod is not null, FetchUrl = url.StoredFetchUrl ?? claim?.FetchUrl, Order = ++_order,
                    DocumentHash = claim?.DocumentHash,
                };
                _claims[key] = claim;
                admitted.Add(Compose(key, claim));
                record = record with { Admitted = record.Admitted + 1, Seeds = record.Seeds + (url.Depth == 0 && !url.RemovalCheck ? 1 : 0) };
            }

            _runs[run.RunId] = record with { LimitHit = record.LimitHit || limitHit };
            return Task.FromResult(new AdmitResult(admitted, limitHit));
        }
    }

    public Task<IReadOnlySet<string>> MarkListedAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> seeds, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var seed in FrontierAdmission.OnePerIdentity(seeds))
            {
                var key = (run.SourceId, run.Classification, seed.UrlHash);
                if (_claims.TryGetValue(key, out var claim) && claim.State == FrontierState.Idle && claim.RunId != run.RunId
                    && _urls[(run.Classification, seed.UrlHash)] is { LastFetchedAt: { } fetched } entry && (seed.SitemapLastMod is null || seed.SitemapLastMod <= fetched)
                    && entry.ContentHash is not null && claim.DocumentHash == entry.ContentHash)
                {
                    _claims[key] = claim with
                    {
                        RunId = run.RunId, RemovalCheck = false, Listed = claim.Listed || seed.SitemapLastMod is not null, FetchUrl = seed.StoredFetchUrl ?? claim.FetchUrl,
                    };
                    _urls[(run.Classification, seed.UrlHash)] = entry with { SitemapLastMod = seed.SitemapLastMod ?? entry.SitemapLastMod };
                    listed.Add(seed.UrlHash);
                }
            }

            return Task.FromResult<IReadOnlySet<string>>(listed);
        }
    }

    public Task<IReadOnlyList<FrontierRow>> LeftSitemapAsync(CrawlRunKey run, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<FrontierRow> rows = [.. _claims
                .Where(kv => kv.Key.Item1 == run.SourceId && kv.Key.Item2 == run.Classification && kv.Value.State == FrontierState.Idle
                    && kv.Value.RunId != run.RunId && kv.Value.Listed)
                .Select(kv => Compose(kv.Key, kv.Value))
                .OrderBy(r => r.Url, StringComparer.Ordinal)];
            return Task.FromResult(rows);
        }
    }

    public Task ClearListedAsync(CrawlRunKey run, IReadOnlyList<string> urlHashes, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var hash in urlHashes)
            {
                var key = (run.SourceId, run.Classification, hash);
                _claims[key] = _claims[key] with { Listed = false };
            }

            return Task.CompletedTask;
        }
    }

    public Task<FrontierRow?> GetAsync(Guid sourceId, string classification, string urlHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var key = (sourceId, classification, urlHash);
            return Task.FromResult(_claims.TryGetValue(key, out var claim) ? Compose(key, claim) : null);
        }
    }

    public Task<IReadOnlyList<HostLoad>> HostLoadAsync(CrawlRunKey run, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<HostLoad> loads = [.. OfRun(run).Where(r => r.State != FrontierState.Idle)
                .GroupBy(r => r.Host, StringComparer.Ordinal)
                .Select(g => new HostLoad(g.Key, g.Count(r => r.State == FrontierState.Pending), g.Count(r => r.State == FrontierState.Released)))];
            return Task.FromResult(loads);
        }
    }

    /// <summary>The in-memory store keeps no jobs: the rig enqueues every release, so nothing is orphaned.</summary>
    public Task<IReadOnlyList<ReleasedClaim>> OrphanedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ReleasedClaim>>([]);

    public Task<ReleaserLoad> OpenLoadAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var open = _claims.Where(kv => kv.Value.State != FrontierState.Idle).ToList();
            IReadOnlyList<RunHostLoad> loads = [.. open
                .GroupBy(kv => (kv.Value.RunId, _urls[(kv.Key.Item2, kv.Key.Item3)].Host))
                .Select(g => new RunHostLoad(g.Key.RunId, g.Key.Host, g.Count(kv => kv.Value.State == FrontierState.Pending),
                    g.Count(kv => kv.Value.State == FrontierState.Released)))];
            var released = open.Where(kv => kv.Value.State == FrontierState.Released)
                .GroupBy(kv => _urls[(kv.Key.Item2, kv.Key.Item3)].Host)
                .ToDictionary(g => g.Key, g => g.Select(kv => (kv.Key.Item2, kv.Key.Item3)).Distinct().Count(), StringComparer.Ordinal);
            return Task.FromResult(new ReleaserLoad(loads, released));
        }
    }

    public Task<IReadOnlyList<ReleasedClaim>> ReleaseHostAsync(string host, IReadOnlyList<Guid> eligible, IReadOnlyList<Guid> serve, IReadOnlySet<Guid> manual,
        int max, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var urls = _claims
                .Where(kv => eligible.Contains(kv.Value.RunId) && kv.Value.State == FrontierState.Pending && _urls[(kv.Key.Item2, kv.Key.Item3)].Host == host)
                .GroupBy(kv => (kv.Key.Item2, kv.Key.Item3))
                .Where(g => !_claims.Any(o => (o.Key.Item2, o.Key.Item3) == g.Key && o.Value.State == FrontierState.Released))
                .OrderByDescending(g => g.Any(kv => kv.Value.RemovalCheck)).ThenByDescending(g => g.Any(kv => manual.Contains(kv.Value.RunId)))
                .ThenBy(g => g.Min(kv => kv.Value.Depth)).ThenBy(g => g.Min(kv => kv.Value.Order))
                .Take(max)
                .Select(g => g.Key)
                .ToList();
            var released = new List<ReleasedClaim>();
            foreach (var url in urls)
            {
                var keys = _claims.Where(kv => (kv.Key.Item2, kv.Key.Item3) == url && kv.Value.State == FrontierState.Pending
                    && (serve.Contains(kv.Value.RunId) || eligible.Contains(kv.Value.RunId))).Select(kv => kv.Key).ToList();
                foreach (var key in keys)
                {
                    _claims[key] = _claims[key] with { State = FrontierState.Released };
                }

                var lead = keys.OrderByDescending(k => eligible.Contains(_claims[k].RunId)).ThenByDescending(k => manual.Contains(_claims[k].RunId))
                    .ThenBy(k => _claims[k].Depth).ThenBy(k => _claims[k].Order).First();
                released.Add(new ReleasedClaim(lead.Item2, lead.Item1, _claims[lead].RunId, lead.Item3));
            }

            return Task.FromResult<IReadOnlyList<ReleasedClaim>>(released);
        }
    }

    public Task CompleteAsync(CrawlRunKey run, string urlHash, FrontierFacts? facts, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Complete(run, urlHash, facts, null);
            return Task.CompletedTask;
        }
    }

    /// <summary>The engine's commit of a claim (<c>EngineCommit.CompleteFrontierAsync</c>): as <see cref="CompleteAsync"/>, with the run that served it.</summary>
    public void Complete(CrawlRunKey run, string urlHash, FrontierFacts? facts, Guid? sharedRunId)
    {
        lock (_lock)
        {
            var key = (run.SourceId, run.Classification, urlHash);
            if (!_claims.TryGetValue(key, out var claim) || claim.RunId != run.RunId)
            {
                return;
            }

            _claims[key] = claim with { State = FrontierState.Idle, SharedRunId = facts is null ? sharedRunId : null };
            var entry = _urls[(run.Classification, urlHash)];
            if (facts is not null)
            {
                _urls[(run.Classification, urlHash)] = Apply(entry, facts, run.RunId) with { State = FrontierState.Idle, LeaseUntil = null };
            }
            else if (entry.State == FrontierState.Pending && !AnyOpen(run.Classification, urlHash))
            {
                _urls[(run.Classification, urlHash)] = entry with { State = FrontierState.Idle };
            }
        }
    }

    /// <summary>The source's document for the URL now holds <paramref name="contentHash"/> (what the engine's commit stores; the rig writes no documents).</summary>
    public void RecordDocument(Guid sourceId, string classification, string urlHash, string? contentHash)
    {
        lock (_lock)
        {
            var key = (sourceId, classification, urlHash);
            if (_claims.TryGetValue(key, out var claim))
            {
                _claims[key] = claim with { DocumentHash = contentHash };
            }
        }
    }

    /// <summary>The run that served the source's claim on the URL, when it was another run's request.</summary>
    public Guid? SharedRunId(Guid sourceId, string classification, string url)
    {
        lock (_lock)
        {
            return _claims.Where(kv => kv.Key.Item1 == sourceId && kv.Key.Item2 == classification && _urls[(classification, kv.Key.Item3)].Url == url)
                .Select(kv => kv.Value.SharedRunId).SingleOrDefault();
        }
    }

    public Task RecordTargetAsync(CrawlRunKey run, FrontierAdmission target, FrontierFacts facts, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var entry = _urls.GetValueOrDefault((run.Classification, target.UrlHash))
                ?? new UrlEntry { Classification = run.Classification, Url = target.Url, Host = target.Host, State = FrontierState.Idle };
            _urls[(run.Classification, target.UrlHash)] = Apply(entry, facts, run.RunId) with
            {
                State = entry.State == FrontierState.Released ? FrontierState.Released : FrontierState.Idle,
            };
            var key = (run.SourceId, run.Classification, target.UrlHash);
            _claims[key] = (_claims.GetValueOrDefault(key) ?? new ClaimEntry()) with
            {
                RunId = run.RunId, Depth = target.Depth, Leaf = target.Leaf, RemovalCheck = target.RemovalCheck, State = FrontierState.Idle, SharedRunId = null,
                ClaimedAt = _time.GetUtcNow(), Order = ++_order,
            };
            return Task.CompletedTask;
        }
    }

    public Task<IReadOnlyList<OpenClaim>> OpenClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<OpenClaim> open = [.. _claims.Where(kv => kv.Key.Item2 == classification && kv.Key.Item3 == urlHash && kv.Value.State != FrontierState.Idle)
                .Select(kv => new OpenClaim(kv.Key.Item1, kv.Value.RunId, kv.Value.RemovalCheck))];
            return Task.FromResult(open);
        }
    }

    public Task<RequestLeaseResult> AcquireRequestAsync(CrawlRunKey run, string urlHash, TimeSpan lease, bool evenIfAnswered, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            var claim = _claims[(run.SourceId, run.Classification, urlHash)];
            var entry = _urls[(run.Classification, urlHash)];
            var answered = entry.LastFetchedAt is { } fetched && fetched >= claim.ClaimedAt;
            var free = entry.State != FrontierState.Released || entry.LeaseUntil is null || entry.LeaseUntil < now || entry.LeaseRunId == run.RunId;
            if (claim.RunId == run.RunId && claim.State == FrontierState.Released && free && (evenIfAnswered || !answered))
            {
                _urls[(run.Classification, urlHash)] = entry with { State = FrontierState.Released, LeaseUntil = now + lease, LeaseRunId = run.RunId };
                Requests++;
                return Task.FromResult(RequestLeaseResult.Acquired);
            }

            return Task.FromResult(answered ? RequestLeaseResult.Answered : RequestLeaseResult.Busy);
        }
    }

    /// <summary>The request leases taken: one per request the crawl made (§6.2: one request for every source).</summary>
    public int Requests { get; private set; }

    public Task<StoredResponse?> ResponseOfAsync(FrontierRow row, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(row is { ContentHash: { } hash, LastRunId: not null } ? Responses.GetValueOrDefault((row.Classification, hash)) ?? AnyResponse : null);
        }
    }

    public Task ReleaseRequestAsync(CrawlRunKey run, string urlHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var classification = run.Classification;
            if (_urls.TryGetValue((classification, urlHash), out var entry) && entry.State == FrontierState.Released && entry.LeaseRunId == run.RunId)
            {
                _urls[(classification, urlHash)] = entry with { State = AnyOpen(classification, urlHash) ? FrontierState.Pending : FrontierState.Idle, LeaseUntil = null };
            }

            return Task.CompletedTask;
        }
    }

    public Task StartAsync(CrawlRunRecord run, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _runs.TryAdd(run.RunId, run);
            return Task.CompletedTask;
        }
    }

    public Task<CrawlRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_runs.GetValueOrDefault(runId));
        }
    }

    public Task SeedFailedAsync(Guid runId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _runs[runId] = _runs[runId] with { SeedsFailed = _runs[runId].SeedsFailed + 1 };
            return Task.CompletedTask;
        }
    }

    public Task<int> PauseHostAsync(Guid runId, string host, string reason, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var run = _runs[runId];
            var count = (run.PausedHosts.GetValueOrDefault(host)?.Count ?? 0) + 1;
            _runs[runId] = run with { PausedHosts = new Dictionary<string, HostPause>(run.PausedHosts) { [host] = new HostPause(count, reason, until) } };
            return Task.FromResult(count);
        }
    }

    public Task RecordTrapsAsync(Guid runId, IReadOnlyDictionary<string, TrapStat> traps, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var run = _runs[runId];
            var stats = new Dictionary<string, TrapStat>(run.TrapStats);
            foreach (var (kind, stat) in traps)
            {
                stats[kind] = stats.TryGetValue(kind, out var existing) ? existing with { Count = existing.Count + stat.Count } : stat;
            }

            _runs[runId] = run with { TrapStats = stats };
            return Task.CompletedTask;
        }
    }

    public Task SetCompleteAsync(Guid runId, bool complete, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _runs[runId] = _runs[runId] with { Complete = complete };
            return Task.CompletedTask;
        }
    }

    public Task SetIncrementalAsync(Guid runId, bool incremental, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _runs[runId] = _runs[runId] with { Incremental = incremental };
            return Task.CompletedTask;
        }
    }

    private IEnumerable<FrontierRow> OfRun(CrawlRunKey run) =>
        _claims.Where(kv => kv.Key.Item1 == run.SourceId && kv.Key.Item2 == run.Classification && kv.Value.RunId == run.RunId).Select(kv => Compose(kv.Key, kv.Value));

    private bool AnyOpen(string classification, string urlHash) =>
        _claims.Any(kv => kv.Key.Item2 == classification && kv.Key.Item3 == urlHash && kv.Value.State != FrontierState.Idle);

    private FrontierRow Compose((Guid SourceId, string Classification, string UrlHash) key, ClaimEntry claim)
    {
        var entry = _urls[(key.Classification, key.UrlHash)];
        return new FrontierRow
        {
            Classification = key.Classification, SourceId = key.SourceId, UrlHash = key.UrlHash, Url = entry.Url, Host = entry.Host, State = claim.State,
            RunId = claim.RunId, Depth = claim.Depth, Leaf = claim.Leaf, RemovalCheck = claim.RemovalCheck, FetchUrl = claim.FetchUrl, Listed = claim.Listed,
            ClaimedAt = claim.ClaimedAt, SourceContentHash = claim.DocumentHash, LastFetchedAt = entry.LastFetchedAt, LastStatus = entry.LastStatus, RedirectTo = entry.RedirectTo, ETag = entry.ETag,
            LastModified = entry.LastModified, ContentHash = entry.ContentHash, SitemapLastMod = entry.SitemapLastMod, LastRunId = entry.LastRunId,
        };
    }

    private static UrlEntry Apply(UrlEntry entry, FrontierFacts facts, Guid runId) => entry with
    {
        LastFetchedAt = facts.FetchedAt,
        LastStatus = facts.LastStatus,
        ETag = facts.ETag,
        LastModified = facts.LastModified,
        ContentHash = facts.ContentHash,
        RedirectTo = facts.RedirectTo,
        LastRunId = runId,
    };

    private sealed record UrlEntry
    {
        public required string Classification { get; init; }
        public required string Url { get; init; }
        public required string Host { get; init; }
        public FrontierState State { get; init; }
        public DateTimeOffset? LeaseUntil { get; init; }
        public Guid? LeaseRunId { get; init; }
        public DateTimeOffset? LastFetchedAt { get; init; }
        public short? LastStatus { get; init; }
        public string? RedirectTo { get; init; }
        public string? ETag { get; init; }
        public string? LastModified { get; init; }
        public string? ContentHash { get; init; }
        public DateTimeOffset? SitemapLastMod { get; init; }
        public Guid? LastRunId { get; init; }
    }

    private sealed record ClaimEntry
    {
        public Guid RunId { get; init; }
        public short Depth { get; init; }
        public bool Leaf { get; init; }
        public bool Listed { get; init; }
        public bool RemovalCheck { get; init; }
        public string? FetchUrl { get; init; }
        public FrontierState State { get; init; }
        public Guid? SharedRunId { get; init; }
        public string? DocumentHash { get; init; }
        public DateTimeOffset ClaimedAt { get; init; }
        public long Order { get; init; }
    }
}

/// <summary>Test sites that serve a Sitevision node under any path that ends in its id (#228: the crawler requests the path as found).</summary>
internal static class Sitevision
{
    /// <summary>The node a request path names: <c>section/sida-a.4.10000000000a.html</c> → <c>4.10000000000a.html</c>; another last segment as it is.</summary>
    public static string NodeOf(string path)
    {
        var last = path[(path.LastIndexOf('/') + 1)..];
        var at = last.IndexOf(".4.", StringComparison.Ordinal);
        return at < 0 ? last : last[(at + 1)..];
    }
}

/// <summary>A queue that records what was enqueued (dedup by key among the recorded, open jobs).</summary>
/// <summary>
/// A <see cref="RecordingJobQueue"/> whose enqueues also go into <c>content."Jobs"</c> (the frontier releaser reads which
/// URLs have a live <c>fetch</c> job), for the releaser's tests against the real schema.
/// </summary>
internal sealed class RecordingDatabaseQueue(RecordingJobQueue recording, IJobQueue database) : IJobQueue
{
    public RecordingJobQueue Recording => recording;

    public async Task<IReadOnlySet<Guid>> EnqueueAsync(IReadOnlyList<JobRequest> jobs, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        var inserted = await database.EnqueueAsync(jobs, transaction, cancellationToken);
        await recording.EnqueueAsync([.. jobs.Where(j => inserted.Contains(j.Id))], transaction, cancellationToken);
        return inserted;
    }

    public Task<ReadyDepartments> ReadyDepartmentsAsync(string jobClass, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<LeasedJob?> DequeueAsync(DequeueRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlySet<Guid>> HeartbeatAsync(Guid owner, IReadOnlyList<JobLease> running, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> CompleteAsync(Guid jobId, Guid owner, string? resultJson, DbTransaction? transaction, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<string?> FailAsync(Guid jobId, Guid owner, string error, bool fatal, TimeSpan? retryAfter, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> ReleaseAsync(Guid jobId, Guid owner, string reason, TimeSpan delay, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<int> CancelRunAsync(Guid runId, string reason, Guid? exceptJobId, CancellationToken cancellationToken) => throw new NotSupportedException();
}

internal sealed class RecordingJobQueue : IJobQueue
{
    private readonly Lock _lock = new();
    private readonly List<JobRequest> _jobs = [];

    public IReadOnlyList<JobRequest> Jobs
    {
        get
        {
            lock (_lock)
            {
                return [.. _jobs];
            }
        }
    }

    public List<JobRequest> Take()
    {
        lock (_lock)
        {
            var taken = _jobs.ToList();
            _jobs.Clear();
            return taken;
        }
    }

    public Task<IReadOnlySet<Guid>> EnqueueAsync(IReadOnlyList<JobRequest> jobs, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var inserted = new HashSet<Guid>();
            foreach (var job in jobs.Where(j => j.DedupKey is null || _jobs.All(o => o.DedupKey != j.DedupKey)))
            {
                _jobs.Add(job);
                inserted.Add(job.Id);
            }

            return Task.FromResult<IReadOnlySet<Guid>>(inserted);
        }
    }

    public Task<ReadyDepartments> ReadyDepartmentsAsync(string jobClass, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<LeasedJob?> DequeueAsync(DequeueRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlySet<Guid>> HeartbeatAsync(Guid owner, IReadOnlyList<JobLease> running, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> CompleteAsync(Guid jobId, Guid owner, string? resultJson, DbTransaction? transaction, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<string?> FailAsync(Guid jobId, Guid owner, string error, bool fatal, TimeSpan? retryAfter, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> ReleaseAsync(Guid jobId, Guid owner, string reason, TimeSpan delay, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<int> CancelRunAsync(Guid runId, string reason, Guid? exceptJobId, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Municipal hosts and politeness profiles by host name, set by the test; the ceilings let the test sites run at up to 1,000 req/s.</summary>
internal sealed class FixedCrawlPolicy(params string[] municipalHosts) : ICrawlPolicySource
{
    public Dictionary<string, HostPoliteness> Overrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    public PolitenessCeilings Ceilings { get; set; } = new(1000, PolitenessCeilings.DefaultMaxHostConnections, PolitenessCeilings.DefaultMaxRenderPerHost);

    public int FreshnessHours { get; set; } = CrawlPolicy.DefaultFreshnessHours;

    public CrawlPolicy Current => new(municipalHosts, Overrides) { Ceilings = Ceilings, FreshnessHours = FreshnessHours };

    /// <summary>A fast budget for a test host: <paramref name="rate"/> req/s and <paramref name="connections"/> connections.</summary>
    public static HostPoliteness Budget(double rate, int connections = 4) => new() { RequestsPerSecond = rate, MaxConnections = connections };
}

/// <summary>Applied site profiles by (level, host), set by the test.</summary>
internal sealed class InMemorySiteProfiles : ISiteProfileReader
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), AppliedSiteProfile> _profiles = new();

    /// <summary>Applies a profile with <c>lastmodReliable</c> as given to the host at the level.</summary>
    public AppliedSiteProfile Set(string classification, string host, bool lastmodReliable, int number = 1) =>
        Set(classification, host, new Pipelines.SiteProfiles.SiteProfile { MainRoot = "main", LastmodReliable = lastmodReliable }, number);

    /// <summary>Applies <paramref name="profile"/> to the host at the level.</summary>
    public AppliedSiteProfile Set(string classification, string host, Pipelines.SiteProfiles.SiteProfile profile, int number = 1)
    {
        var applied = new AppliedSiteProfile(Guid.NewGuid(), number, "sitevision", profile);
        _profiles[(classification, host)] = applied;
        return applied;
    }

    public Task<AppliedSiteProfile?> GetAppliedAsync(string classification, string host, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.GetValueOrDefault((classification, host)));
}

internal sealed class InMemoryUploadSlots : IUploadSlotReader
{
    public List<UploadSlot> Slots { get; } = [];

    public Task<IReadOnlyList<UploadSlot>> ListAsync(Guid sourceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UploadSlot>>([.. Slots.Where(s => s.SourceId == sourceId)]);
}

/// <summary>
/// A crawl wired to the test site, on in-memory stores or on the given (Postgres) ones; <see cref="DrainAsync"/> runs the
/// fetch jobs as the engine would.
/// </summary>
internal sealed class CrawlRig : IAsyncDisposable
{
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxRequeueWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MinRequeueWait = TimeSpan.FromMilliseconds(10);

    private readonly InMemoryCrawlStore? _memory;
    private readonly RigRuns _released;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, CrawlRunContext> _contexts = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, System.Collections.Concurrent.ConcurrentDictionary<string, CrawlFetchResult>> _results = new();

    private CrawlRig(FetchPath path, CrawlConnector connector, CrawlTraversal traversal, ICrawlFrontierStore frontier, ICrawlRunStore runs,
        InMemoryCrawlStore? memory, RecordingJobQueue queue, FrontierReleaser releaser, RigRuns released, InMemorySiteProfiles profiles, FakeTimeProvider profileClock)
    {
        Profiles = profiles;
        ProfileClock = profileClock;
        Path = path;
        Connector = connector;
        Traversal = traversal;
        Frontier = frontier;
        Runs = runs;
        _memory = memory;
        Queue = queue;
        Releaser = releaser;
        _released = released;
    }

    public FetchPath Path { get; }

    public CrawlConnector Connector { get; }

    public CrawlTraversal Traversal { get; }

    public ICrawlFrontierStore Frontier { get; }

    public ICrawlRunStore Runs { get; }

    /// <summary>The in-memory store (rigs created without database stores).</summary>
    public InMemoryCrawlStore Store => _memory ?? throw new InvalidOperationException("This rig runs on database stores.");

    public RecordingJobQueue Queue { get; }

    /// <summary>The frontier releaser over this rig's stores; it releases the claims of the runs this rig listed (<see cref="Track"/>).</summary>
    public FrontierReleaser Releaser { get; }

    /// <summary>The fetch jobs <see cref="DrainAsync"/> sent back (no host slot yet, a transient answer).</summary>
    public int Requeues { get; private set; }

    /// <summary>The hosts' site profiles, read by the traversal and the connector (none: no host marks <c>lastmod</c> reliable).</summary>
    public InMemorySiteProfiles Profiles { get; }

    /// <summary>The clock of the profile caches: advance it past <see cref="LastmodReliability.CacheFor"/> after changing a profile.</summary>
    public FakeTimeProvider ProfileClock { get; }

    /// <param name="site">The test site.</param>
    /// <param name="policy">Municipal hosts and politeness profiles; the default makes the test hosts fast (500 req/s, within numeric(5,2); 4 connections).</param>
    /// <param name="dns">Extra host names.</param>
    /// <param name="hosts">The <c>CrawlHosts</c> store; in memory when null.</param>
    /// <param name="store">The frontier and run store; in memory when null.</param>
    /// <param name="rule"><c>Crawl:CompletenessRule</c>.</param>
    /// <param name="renderer">The renderer of <c>browser</c> sources (none: every render is <c>render.unavailable</c>).</param>
    /// <param name="render"><c>Render:*</c> (default: no endpoint, <c>render.not_configured</c>).</param>
    /// <param name="clock">The host budget's clock and the rendered pages' (default: the system clock).</param>
    public static CrawlRig Create(
        TestSite site, FixedCrawlPolicy? policy = null, FakeDnsResolver? dns = null, ICrawlHostStore? hosts = null,
        (ICrawlFrontierStore Frontier, ICrawlRunStore Runs)? store = null, Worker.Connectors.Deletion.CompletenessRule rule = Worker.Connectors.Deletion.CompletenessRule.Ratio,
        IRenderer? renderer = null, RenderOptions? render = null, TimeProvider? clock = null)
    {
        if (policy is null)
        {
            policy = new FixedCrawlPolicy();
            foreach (var host in new[] { TestSite.Host, "kommun.test", "other.test" })
            {
                policy.Overrides[host] = FixedCrawlPolicy.Budget(500);
            }
        }

        clock ??= TimeProvider.System;
        var budget = new HostBudget(hosts ?? new InMemoryCrawlHostStore(clock), policy, clock);
        var path = site.Fetch(dns: dns, policy: policy, renderer: renderer, render: render, budget: budget, renderClock: clock);

        var profiles = new InMemorySiteProfiles();
        var profileClock = new FakeTimeProvider();
        var connector = new CrawlConnector(path.Fetcher, path.Pages, path.Robots, path.Blobs, TimeProvider.System, new SiteProfileCanonicalRules(profiles, profileClock));
        var memory = store is null ? new InMemoryCrawlStore() : null;
        var (frontier, runs) = store ?? (memory!, memory!);
        var queue = new RecordingJobQueue();
        var options = Options.Create(new CrawlOptions { CompletenessRule = rule });
        var released = new RigRuns();
        var releaser = new FrontierReleaser(frontier, runs, released, budget, policy, queue, clock);
        var traversal = new CrawlTraversal(connector, path.Robots, budget, path.Renders, policy, frontier, runs, path.Blobs,
            new LastmodReliability(profiles, profileClock), options, TimeProvider.System);
        return new CrawlRig(path, connector, traversal, frontier, runs, memory, queue, releaser, released, profiles, profileClock);
    }

    /// <summary>
    /// Opens the run, lists and admits the seeds, reports the listing's end (removal checks), then runs every released
    /// fetch until none is left; returns the context the run continued with and the fetch results by URL.
    /// </summary>
    public async Task<(CrawlRunContext Context, Dictionary<string, CrawlFetchResult> Results)> RunAsync(CrawlRunContext context)
    {
        context = await ListAsync(context);
        return (context, await DrainAsync(context));
    }

    /// <summary>The first half of <see cref="RunAsync"/>: the run opened, its seeds admitted and released as queued fetch jobs.</summary>
    public async Task<CrawlRunContext> ListAsync(CrawlRunContext context, bool release = true)
    {
        var ct = TestContext.Current.CancellationToken;
        context = await Traversal.StartAsync(context, ct);
        var batch = new List<ListingEvent<CrawlCheckpoint>>();
        var listing = new ListingContext(context.Run.SourceId, context.Run.Classification, context.Run.RunId, context.Settings);
        await foreach (var e in Connector.ListAsync(listing, new CrawlCheckpoint(), ct))
        {
            batch.Add(e);
            if (e is ListingEvent<CrawlCheckpoint>.Checkpoint)
            {
                await Traversal.AdmitSeedsAsync(context, batch, ct);
                batch.Clear();
            }
            else if (e is ListingEvent<CrawlCheckpoint>.Done done)
            {
                await Traversal.ListingDoneAsync(context, done.Completeness, ct);
            }
        }

        Track(context);
        if (release)
        {
            await Releaser.TickAsync(ct);
        }

        return context;
    }

    /// <summary>The releaser of this rig releases the run's claims from now on (as a running run of the engine).</summary>
    public void Track(CrawlRunContext context)
    {
        _released.Add(context);
        _contexts[context.Run.RunId] = context;
    }

    /// <summary><see cref="RunAsync"/> for a run that stays as given (no incremental downgrade expected).</summary>
    public async Task<Dictionary<string, CrawlFetchResult>> CrawlAsync(CrawlRunContext context) => (await RunAsync(context)).Results;

    /// <summary>
    /// Runs the queued fetch jobs, of every run this rig tracks, until none is left, and returns this run's results by URL (another
    /// run's claims a job served are that run's results, for its own drain). A round in which every job was requeued (no host slot yet: the budget's
    /// interval follows the host's latency, which a cold start can stretch past a second) waits for the shortest requeue
    /// delay, at most a second, as the queue would; the drain is bounded by time, not by rounds.
    /// </summary>
    public async Task<Dictionary<string, CrawlFetchResult>> DrainAsync(CrawlRunContext context)
    {
        var ct = TestContext.Current.CancellationToken;
        Track(context);
        var drain = System.Diagnostics.Stopwatch.StartNew();
        while (drain.Elapsed < DrainLimit)
        {
            var jobs = Queue.Take().Where(j => j.Class == "fetch").ToList();
            if (jobs.Count == 0)
            {
                // The releaser's next tick, as the engine's would come: done when it has nothing of this run left to release.
                if (await Releaser.TickAsync(ct) > 0)
                {
                    continue;
                }

                if (!(await Releaser.OutlookAsync(context, ct)).Releasable)
                {
                    return ResultsOf(context);
                }

                await Task.Delay(MaxRequeueWait, ct);
                continue;
            }

            TimeSpan? wait = MaxRequeueWait;
            foreach (var job in jobs)
            {
                switch (await UrlJobAsync(job))
                {
                    case CrawlFetchResult.Requeue requeue:
                        // As the queue would: the job comes back without an attempt.
                        await Queue.EnqueueAsync([job], null, ct);
                        Requeues++;
                        wait = wait is { } shortest && requeue.Delay is { } delay && delay < shortest ? delay : wait;
                        break;
                    default:
                        wait = null;
                        break;
                }
            }

            if (wait is { } pause)
            {
                await Task.Delay(pause > MinRequeueWait ? pause : MinRequeueWait, ct);
            }
        }

        throw new InvalidOperationException("The crawl did not finish.");
    }

    /// <summary>
    /// One URL's <c>fetch</c> job as the engine runs it (connectors design §6.2 step 4): the claim it names first, then every other
    /// tracked run's released claim of the URL, each committed as it ends; the first's requeue requeues the job at once, a later
    /// one's after the others. Returns the requeue, if any.
    /// </summary>
    private async Task<CrawlFetchResult.Requeue?> UrlJobAsync(Domain.Ports.JobRequest job)
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = System.Text.Json.JsonDocument.Parse(job.Payload).RootElement;
        var hash = payload.GetProperty("urlHash").GetString()!;
        var named = payload.GetProperty("runId").GetGuid();
        var claims = new List<CrawlRunContext>();
        foreach (var tracked in _contexts.Values.OrderByDescending(c => c.Run.RunId == named))
        {
            if (await Frontier.GetAsync(tracked.Run.SourceId, tracked.Run.Classification, hash, ct) is { State: FrontierState.Released } row
                && row.RunId == tracked.Run.RunId)
            {
                claims.Add(tracked);
            }
        }

        CrawlFetchResult.Requeue? retry = null;
        for (var i = 0; i < claims.Count; i++)
        {
            var url = (await Frontier.GetAsync(claims[i].Run.SourceId, claims[i].Run.Classification, hash, ct))!.Url;
            var result = await Traversal.ProcessAsync(claims[i], hash, ct);
            _results.GetOrAdd(claims[i].Run.RunId, _ => new System.Collections.Concurrent.ConcurrentDictionary<string, CrawlFetchResult>(StringComparer.Ordinal))[url] = result;
            switch (result)
            {
                case CrawlFetchResult.Requeue requeue when i == 0:
                    return requeue;
                case CrawlFetchResult.Requeue requeue:
                    retry ??= requeue;
                    break;
                case CrawlFetchResult.Done done:
                    await CommitAsync(claims[i], done);
                    break;
            }
        }

        return retry;
    }

    private Dictionary<string, CrawlFetchResult> ResultsOf(CrawlRunContext context) =>
        _results.TryGetValue(context.Run.RunId, out var results) ? new Dictionary<string, CrawlFetchResult>(results, StringComparer.Ordinal) : new(StringComparer.Ordinal);

    /// <summary>What the engine's document commit does with a fetched row (without a document): idle with its facts, a failed seed counted.</summary>
    public async Task CommitAsync(CrawlRunContext context, CrawlFetchResult.Done done)
    {
        var ct = TestContext.Current.CancellationToken;
        await Frontier.CompleteAsync(context.Run, done.Frontier.Row.UrlHash, done.Frontier.Facts, ct);
        // The document the engine's commit would store (the in-memory store keeps its hash on the claim).
        var stored = done.Fold.Kind == CanonicalFoldKind.Folded ? null : done.Outcome switch
        {
            FetchOutcome.Content content => content.Raw.ContentHash,
            FetchOutcome.NotModified => done.Frontier.Row.SourceContentHash ?? done.Frontier.Row.ContentHash,
            _ => done.Frontier.Row.SourceContentHash,
        };
        _memory?.RecordDocument(context.Run.SourceId, context.Run.Classification, done.Frontier.Row.UrlHash, stored);
        if (done.Frontier.SeedFailed)
        {
            await Runs.SeedFailedAsync(context.Run.RunId, ct);
        }
    }

    public ValueTask DisposeAsync() => Path.DisposeAsync();
}

/// <summary>The runs a rig's releaser treats as running: the ones it listed, with their trigger and night window.</summary>
internal sealed class RigRuns : IReleaseRuns
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ReleaseRun> _runs = new();

    public void Add(CrawlRunContext context)
    {
        var manual = context.Trigger == Pipelines.Jobs.RunTrigger.Manual;
        var window = manual ? null : Pipelines.Json.ContractJson.Deserialize<Pipelines.Sources.CrawlSettings>(context.Settings).CrawlWindow;
        _runs[context.Run.RunId] = new ReleaseRun(context.Run.RunId, context.Run.SourceId, context.DepartmentId, manual, window);
    }

    public Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReleaseRun>>([.. runIds.Where(_runs.ContainsKey).Select(id => _runs[id])]);
}

internal static class FrontierReleaseTestExtensions
{
    /// <summary>The releaser's statement for one run on one host (removal checks, depth, <c>ClaimedAt</c>), read back as rows.</summary>
    public static async Task<IReadOnlyList<FrontierRow>> ReleaseAsync(this ICrawlFrontierStore store, CrawlRunKey run, string host, int max,
        CancellationToken cancellationToken)
    {
        var rows = new List<FrontierRow>();
        foreach (var claim in await store.ReleaseHostAsync(host, [run.RunId], [run.RunId], new HashSet<Guid>(), max, cancellationToken))
        {
            rows.Add((await store.GetAsync(run.SourceId, claim.Classification, claim.UrlHash, cancellationToken))!);
        }

        return rows;
    }
}
