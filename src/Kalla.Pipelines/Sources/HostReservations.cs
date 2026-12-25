namespace Kalla.Pipelines.Sources;

/// <summary>
/// Why a host is not asked: <c>host.*</c>, a reason of its own beside the crawl's (connectors design §7). The page is skipped: nothing is
/// known of it, its document stays, and the refusal counts towards no deletion.
/// </summary>
public static class HostRefusals
{
    /// <summary>The host belongs to a website that isn't open to everyone, and whoever asks isn't approved for it.</summary>
    public const string Reserved = "host.reserved";

    /// <summary>A closed source asks for a host that no approval in force covers for it.</summary>
    public const string NotApproved = "host.not_approved";

    private const string Prefix = "host.";

    public static bool Is(string? reason) => reason?.StartsWith(Prefix, StringComparison.Ordinal) == true;
}

/// <summary>
/// Who asks for an address, which every fetch has to say (connectors design §7): the source it is for, or nobody's source. A reserved host
/// is asked only for a source that is approved for it.
/// </summary>
/// <param name="SourceId">The source; null for a check, a preview or a sample of no saved source.</param>
/// <param name="Closed">The source is closed, as its row said when the work began: one the reservations don't know yet fetches nothing.</param>
public sealed record Asker(Guid? SourceId, bool Closed)
{
    /// <summary>A fetch for no source, such as the check of a form that isn't saved: no reserved host is asked for it.</summary>
    public static Asker NoSource { get; } = new(null, false);

    public static Asker Source(Guid sourceId, bool closed) => new(sourceId, closed);

    /// <summary>The closed source whose own part of the crawl frontier and of the raw content the fetch reads and writes (connectors design §6.2); null: what open sources share.</summary>
    public Guid? Partition => Closed ? SourceId : null;
}

/// <summary>A closed source's row as the reservations read it.</summary>
/// <param name="SourceId">The source, a deleted one too: its row holds the hosts until its last document is purged.</param>
/// <param name="Settings">Its settings now.</param>
/// <param name="Readers">Who can read its pages.</param>
/// <param name="Approval">Its approval.</param>
/// <param name="Reserved">Its reserved hosts.</param>
/// <param name="Deleted">Deleted: it is approved for nothing.</param>
public sealed record ClosedSourceRow(Guid SourceId, string Settings, string? Readers, SourceApproval Approval, IReadOnlyList<string> Reserved, bool Deleted);

/// <summary>
/// The hosts of closed sources and who may ask them (Decisions "Sources that need a sign-in"): one immutable reading of the closed sources'
/// rows, and the one rule for the fetchers and for the pages that tell an admin about it. An approval's end is read off the clock each time,
/// so it needs no new reading.
/// </summary>
public sealed class HostReservations
{
    private readonly Dictionary<Guid, Closed> _sources;
    private readonly HashSet<string> _reserved;

    public HostReservations(IEnumerable<ClosedSourceRow> closed)
    {
        ArgumentNullException.ThrowIfNull(closed);
        _sources = closed.ToDictionary(c => c.SourceId, c => new Closed(c, Keys(c.Approval.Hosts), Keys(c.Reserved)));
        _reserved = [.. _sources.Values.SelectMany(c => c.Reserved)];
        Hosts = [.. _sources.Values.SelectMany(c => c.Row.Reserved).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    public static HostReservations None { get; } = new([]);

    /// <summary>Every reserved host, in order.</summary>
    public IReadOnlyList<string> Hosts { get; }

    /// <summary>Whether <paramref name="host"/> is some closed source's, whoever asks.</summary>
    public bool IsReserved(string host) => _reserved.Count > 0 && _reserved.Contains(SourceHosts.ReservationKey(host));

    /// <summary>Whether <paramref name="sourceId"/> may fetch at all: an open source, or a closed one with an approval in force.</summary>
    public bool MayFetch(Guid sourceId, DateTimeOffset now) => !_sources.TryGetValue(sourceId, out var own) || own.InForce(now);

    /// <summary>
    /// Null when <paramref name="asker"/> may ask <paramref name="host"/>, else the reason (<see cref="HostRefusals"/>). A closed source asks
    /// nothing at all without an approval in force, and takes pages (<paramref name="page"/>) only from the hosts it is approved for; what
    /// its pages embed from an open host, a script say, is asked for as everyone's.
    /// </summary>
    public string? Refusal(string host, Asker asker, bool page, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(asker);
        var own = asker.SourceId is { } id ? _sources.GetValueOrDefault(id) : null;
        var closed = asker.Closed || own is not null;
        if (!closed && _reserved.Count == 0)
        {
            return null;
        }

        var approved = own?.InForce(now) == true;
        if (closed && !approved)
        {
            return HostRefusals.NotApproved;
        }

        var key = SourceHosts.ReservationKey(host);
        return approved && own!.Approved.Contains(key) ? null
            : _reserved.Contains(key) ? HostRefusals.Reserved
            : closed && page ? HostRefusals.NotApproved
            : null;
    }

    /// <summary>The hosts of <paramref name="settings"/> that a source which isn't approved for them would skip; none for a closed source waiting for its own approval.</summary>
    public IReadOnlyList<string> Skipped(string settings, Guid sourceId, DateTimeOffset now) =>
        _reserved.Count == 0 || !MayFetch(sourceId, now) ? []
            : [.. SourceHosts.Of(settings).Where(h => Refusal(h, Asker.Source(sourceId, _sources.ContainsKey(sourceId)), page: false, now) == HostRefusals.Reserved)];

    /// <summary>The closed sources that hold <paramref name="host"/>, approved now or not.</summary>
    public IEnumerable<Guid> HoldersOf(string host)
    {
        var key = SourceHosts.ReservationKey(host);
        return _sources.Values.Where(c => c.Reserved.Contains(key)).Select(c => c.Row.SourceId);
    }

    private static HashSet<string> Keys(IReadOnlyList<string> hosts) => [.. hosts.Select(SourceHosts.ReservationKey)];

    private sealed record Closed(ClosedSourceRow Row, HashSet<string> Approved, HashSet<string> Reserved)
    {
        // The settings are compared once per reading: the clock alone moves between two.
        private readonly bool _covers = !Row.Deleted && Row.Approval.Covers(Row.Settings, Row.Readers);

        public bool InForce(DateTimeOffset now) => _covers && Row.Approval.Until > now;
    }
}
