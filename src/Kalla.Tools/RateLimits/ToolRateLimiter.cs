using Kalla.Domain.Tools;
using Kalla.Tools.Audit;

namespace Kalla.Tools.RateLimits;

/// <summary>
/// The three counters of a tool call (tools design §4.9) over <see cref="IRateLimitStore"/>, checked together: the tool's
/// calls a minute (<c>Tools.CallsPerMinute</c>, 600), the tool's calls a minute by one subject
/// (<c>Tools.CallsPerMinutePerUser</c>, 30), and one subject's calls a minute over every tool
/// (<c>Settings.Tools.CallsPerMinutePerUser</c>, 60). The subject is the keyed hash of client and subject, never the id.
/// </summary>
public sealed class ToolRateLimiter(IRateLimitStore store, ToolAuditHmac hmac, TimeProvider time)
{
    /// <summary><c>Settings.Tools.CallsPerMinutePerUser</c>'s default, used until the hub reads the platform setting.</summary>
    public const int DefaultCallsPerMinutePerUser = 60;

    /// <summary>The <c>scope</c> of <c>rag.tools.rate_limited</c>, by counter.</summary>
    public static IReadOnlyList<string> Scopes { get; } = ["tool", "tooluser", "user"];

    /// <summary>Null when the call may go ahead; else the scope of the limit it hit.</summary>
    public async ValueTask<string?> TryAcquireAsync(ToolEntry tool, Guid clientId, string subjectId, int callsPerMinutePerUser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var subject = hmac.Subject(clientId, subjectId);
        RateLimitCounter[] counters =
        [
            new($"kalla:rl:tool:{tool.Id:N}", tool.CallsPerMinute),
            new($"kalla:rl:tooluser:{tool.Id:N}:{subject}", tool.CallsPerMinutePerUser),
            new($"kalla:rl:tools:{subject}", callsPerMinutePerUser),
        ];
        var refused = await store.TryHitAsync(counters, time.GetUtcNow(), cancellationToken);
        return refused is { } i ? Scopes[i] : null;
    }
}
