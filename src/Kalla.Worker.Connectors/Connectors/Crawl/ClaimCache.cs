namespace Kalla.Worker.Connectors.Crawl;

/// <summary>
/// The nav-link claim cache of one run on one instance (connectors design §6.2; performance pass §3.6): the URL hashes this
/// instance already saw admitted in the run, least recently used dropped first beyond the capacity. Site-chrome links (most of
/// a page's links) then skip the claims upsert after the first page; the upsert stays the authority for each instance's first
/// sighting, so a miss costs only a no-op statement.
/// </summary>
internal sealed class ClaimCache(int capacity)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<string>> _index = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private long _lastUsed;

    /// <summary>When the run last used the cache on this instance.</summary>
    public DateTimeOffset LastUsed => new(Interlocked.Read(ref _lastUsed), TimeSpan.Zero);

    public void Touch(DateTimeOffset now) => Interlocked.Exchange(ref _lastUsed, now.UtcTicks);

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _index.Count;
            }
        }
    }

    /// <summary>Whether the hash is known; a hit makes it the most recently used.</summary>
    public bool Contains(string urlHash)
    {
        lock (_lock)
        {
            if (!_index.TryGetValue(urlHash, out var node))
            {
                return false;
            }

            _order.Remove(node);
            _order.AddFirst(node);
            return true;
        }
    }

    public void Add(string urlHash)
    {
        lock (_lock)
        {
            if (_index.TryGetValue(urlHash, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                return;
            }

            _index[urlHash] = _order.AddFirst(urlHash);
            if (_index.Count > capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _index.Remove(last.Value);
            }
        }
    }
}
