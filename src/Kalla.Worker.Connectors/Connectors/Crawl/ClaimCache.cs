namespace Kalla.Worker.Connectors.Crawl;

/// <summary>
/// The nav-link claim cache of one run on one instance (connectors design §6.2; performance pass §3.6): the URL hashes this
/// instance admitted in the run, least recently used first out, so site-chrome links (header, footer, menus: most of a
/// page's links) skip the claims upsert after the first page. The upsert stays the authority: a hash missing here is admitted
/// by it as before, so the run's page counter stays exact.
/// </summary>
internal sealed class ClaimCache(int capacity)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<string>> _nodes = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _nodes.Count;
            }
        }
    }

    /// <summary>Whether the hash was admitted in the run on this instance; a hit makes it the most recently used.</summary>
    public bool Contains(string urlHash)
    {
        lock (_lock)
        {
            if (!_nodes.TryGetValue(urlHash, out var node))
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
            if (_nodes.TryGetValue(urlHash, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                return;
            }

            _nodes[urlHash] = _order.AddFirst(urlHash);
            if (_nodes.Count > capacity)
            {
                _nodes.Remove(_order.Last!.Value);
                _order.RemoveLast();
            }
        }
    }
}
