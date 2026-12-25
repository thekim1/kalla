using Kalla.Domain.Entities;

namespace Kalla.Pipelines.Sources;

/// <summary>How a closed source's website lets the server in. Today there is one way.</summary>
public static class SourceMethods
{
    /// <summary>The site lets the server's address in; there is no account and no secret.</summary>
    public const string ServerAddress = "server-address";
}

/// <summary>What a platform admin's approval of a closed source's connection says now (<see cref="SourceApproval.State"/>).</summary>
public static class SourceApprovalStates
{
    /// <summary>In force: the source may fetch.</summary>
    public const string Approved = "approved";

    /// <summary>Never approved.</summary>
    public const string Waiting = "waiting";

    /// <summary>Approved, but not for what the source is now: a host, the method or who can read the pages is another.</summary>
    public const string Changed = "changed";

    /// <summary>A platform admin ended it, or it ran out. The answers go on until <see cref="SourceApproval.WithheldFrom"/>, as while it waits.</summary>
    public const string Ended = "ended";

    /// <summary>The content is out of the answers until a platform admin approves the source: for so long nobody has, or one took it out.</summary>
    public const string Withheld = "withheld";
}

/// <summary>
/// A platform admin's approval of a closed source's connection (Decisions "Sources that need a sign-in"), as its row holds it, and the one
/// rule of when it holds, for the admin, the worker and the answers. It covers the hosts, the method and the readers it was given for: the
/// source's settings are compared with it each time, so a change of them that nobody approved stops the fetching, whoever wrote it.
/// </summary>
/// <param name="Hosts">The approved hosts, as <see cref="SourceHosts.Of(string)"/> writes them.</param>
/// <param name="Method">How the site lets the crawler in, one of <see cref="SourceMethods"/>.</param>
/// <param name="Readers">Who could read the site's pages when it was approved, one of the source's readers.</param>
/// <param name="Until">The end; an approval that was ended early ends then. Null: never approved.</param>
/// <param name="ClosedAt">When the source was marked closed.</param>
/// <param name="WithheldAt">When a platform admin took the content out of the answers; null: it leaves them by its date.</param>
public sealed record SourceApproval(IReadOnlyList<string> Hosts, string? Method, string? Readers, DateTimeOffset? Until, DateTimeOffset? ClosedAt, DateTimeOffset? WithheldAt)
{
    /// <summary>When the content leaves the answers (<see cref="SourceApprovalTerms.WithheldFrom"/>).</summary>
    public DateTimeOffset? WithheldFrom => SourceApprovalTerms.WithheldFrom(ClosedAt, Until, WithheldAt);

    /// <summary>Whether the content is out of the answers.</summary>
    public bool IsWithheld(DateTimeOffset now) => WithheldFrom <= now;

    /// <summary>The hosts of <paramref name="settings"/> that the approval doesn't cover.</summary>
    public IReadOnlyList<string> Uncovered(string settings) => [.. SourceHosts.Of(settings).Except(Hosts, StringComparer.Ordinal)];

    /// <summary>
    /// The state for a source with <paramref name="settings"/> that <paramref name="readers"/> can read (<see cref="SourceApprovalStates"/>).
    /// Any other answer to who can read the pages takes a new approval, a narrower one too: the approver saw this one.
    /// </summary>
    public string State(string settings, string? readers, DateTimeOffset now) =>
        IsWithheld(now) ? SourceApprovalStates.Withheld
        : Until is not { } until ? SourceApprovalStates.Waiting
        : until <= now ? SourceApprovalStates.Ended
        : Covers(settings, readers) ? SourceApprovalStates.Approved
        : SourceApprovalStates.Changed;

    /// <summary>Whether it was given for what the source is now, its end aside.</summary>
    public bool Covers(string settings, string? readers) =>
        Until is not null && Method == SourceMethods.ServerAddress && string.Equals(Readers, readers, StringComparison.Ordinal) && Uncovered(settings).Count == 0;

    /// <summary>Whether the source may fetch.</summary>
    public bool InForce(string settings, string? readers, DateTimeOffset now) => State(settings, readers, now) == SourceApprovalStates.Approved;
}
