using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Security;

namespace Kalla.Tools.Execution;

/// <summary>The 5002 reasons of the tool policy (tools design §9.3; <c>docs/security-events.md</c>).</summary>
public static class ToolDenyReasons
{
    public const string NotAllowed = "tool_not_allowed";
    public const string GrantMissing = "tool_grant_missing";
    public const string Clearance = "tool_clearance";
    public const string Unapproved = "tool_unapproved";
    public const string Drifted = "tool_drifted";
    public const string WriteDisabled = "tool_write_disabled";
    public const string ClientToolPolicy = "client_tool_policy";
}

/// <summary>
/// The hub's security events (tools design §9.3), with the throttles the table sets: 5002 at most once a minute per
/// (subject, reason, tool) with the count (identity §10); 5014 once a minute per (kind, resource) with the count of tags;
/// 5015 for every refused result. Ids only, never arguments, results or descriptions.
/// </summary>
public sealed class ToolSecurityEvents(ILoggerFactory loggers, TimeProvider time)
{
    private const int MaxTracked = 10_000;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);

    /// <summary>5002 for a refused call (<c>ResourceType</c> <c>tool</c>).</summary>
    public void Denied(ToolCallContext context, Guid toolId, string reason)
    {
        ArgumentNullException.ThrowIfNull(context);
        var subjectKind = context.SubjectKind.ToString();
        if (Due($"5002|{subjectKind}|{context.SubjectId}|{reason}|{toolId:N}", 1) is not { } count)
        {
            return;
        }

        SecurityEvents.AccessDenied(_security, reason, "tool.call", "tool", toolId.ToString("D"), subjectKind, SecurityEvents.Printable(context.SubjectId),
            context.ClientId, context.Run.Who.Key?.Id, context.Config.Version, null, count);
    }

    /// <summary>5014 for <paramref name="tags"/> neutralised tags in a result of <paramref name="toolId"/>.</summary>
    public void Neutralised(Guid toolId, int tags)
    {
        if (tags <= 0 || Due($"5014|tool_result|{toolId:N}", tags) is not { } count)
        {
            return;
        }

        SecurityEvents.ContentTagNeutralised(_security, "tool_result", toolId.ToString("D"), count);
    }

    /// <summary>5015 for a refused result (<c>too_large</c>, <c>level_refused</c>, <c>protocol_error</c>).</summary>
    public void ResultRefused(ToolServerEntry server, Guid toolId, string reason, int? resultBytes, string effectiveLevel)
    {
        ArgumentNullException.ThrowIfNull(server);
        SecurityEvents.ToolResultRefused(_security, server.Id, toolId, reason, resultBytes, server.ResultClassification, effectiveLevel);
    }

    /// <summary>The count to log now, or null while the key's minute runs (the count is kept for the next one).</summary>
    private int? Due(string key, int add)
    {
        if (_buckets.Count > MaxTracked)
        {
            _buckets.Clear();
        }

        var now = time.GetUtcNow();
        var bucket = _buckets.GetOrAdd(key, _ => new Bucket());
        lock (bucket)
        {
            bucket.Pending += add;
            if (bucket.LastLogged is { } last && now - last < Window)
            {
                return null;
            }

            var count = bucket.Pending;
            bucket.Pending = 0;
            bucket.LastLogged = now;
            return count;
        }
    }

    private sealed class Bucket
    {
        public int Pending { get; set; }

        public DateTimeOffset? LastLogged { get; set; }
    }
}
