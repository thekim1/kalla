using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Access;

namespace Kalla.Api;

/// <summary><c>Mcp:*</c> (repo-and-deployment §3, settings rule): <c>/mcp</c>'s endpoint-protection limits.</summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary><c>Mcp:CallsPerMinutePerUser</c> (tools design §7.6): tool calls a minute per client and user; 0 = no limit.</summary>
    public int CallsPerMinutePerUser { get; set; } = 60;

    /// <summary>The body limit of <c>/mcp</c> (tools design §7.1): 256 KB.</summary>
    public const long BodyLimit = 256 * 1024;
}

/// <summary>
/// Who calls <c>/mcp</c> (identity design §3, §8), after the <c>McpUse</c> policy: the token's client must be an enabled
/// <c>mcp-client</c> row of <c>config."Clients"</c> (pre-registered by its <c>azp</c>; Källa never registers clients, so a
/// client that registered itself with the identity provider is still unknown: 403 <c>client_unknown</c> and event 5009).
/// The principal is an <see cref="SubjectKind.EntraUser"/> with <c>oid</c> (Keycloak: <c>sub</c>) as subject, its
/// delegated permissions, and its group claim values for <c>group</c> audiences. A user over the rate limit gets 429 with
/// <c>Retry-After</c> before the JSON-RPC body is read (tools design §7.6).
/// </summary>
public sealed class McpCallers(IPolicySnapshotSource snapshots, KnowledgeSecurity security, McpRateLimiter limiter, IOptions<RagApiOptions> options)
    : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (context.User.Identity?.IsAuthenticated != true || context.GetEndpoint() is null)
        {
            await next(context); // the metadata document, or a method /mcp does not map
            return;
        }

        if (!snapshots.IsConfirmed)
        {
            security.StaleRefused();
            await RefuseAsync(context, 503, DenyReasons.ConfigUnconfirmed, "The configuration could not be confirmed. Try again shortly.");
            return;
        }

        var snapshot = snapshots.Current;
        var clientId = McpAuthentication.ClientIdOf(context.User);
        var subject = SubjectOf(context.User);
        var client = clientId is null ? null : snapshot.Clients.Values.FirstOrDefault(c =>
            c.Kind == ClientKinds.McpClient && string.Equals(c.OAuthClientId, clientId, StringComparison.Ordinal));
        if (client is not { IsEnabled: true })
        {
            security.McpClientRefused(context, clientId ?? "-", subject);
            await RefuseAsync(context, 403, client is null ? DenyReasons.ClientUnknown : DenyReasons.ClientDisabled,
                "This MCP client is not registered with Umeå kommun's knowledge service.");
            return;
        }

        var who = Principal(context.User, client, subject, snapshot.Version, options.Value);
        context.Items[KnowledgeCallers.PrincipalItem] = who;
        if (limiter.Exhausted(who) is { } retryAfter)
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await RefuseAsync(context, 429, "rate_limited", "Too many calls. Wait a moment and try again.");
            return;
        }

        await next(context);
    }

    /// <summary>The principal of a validated token from <paramref name="client"/> (identity §3, row "MCP client").</summary>
    public static RagPrincipal Principal(ClaimsPrincipal user, ClientEntry client, string subject, long version, RagApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        // Department audiences need the departments resolved from the token (identity §2.3), which the data plane does not do
        // yet: a department row matches no token caller. Groups come from the group claim; an overage token (Entra's
        // _claim_names.groups) has unknown membership, so group and department rows refuse with 503 rather than guess.
        var overage = user.FindFirst("_claim_names")?.Value.Contains("\"groups\"", StringComparison.Ordinal) == true;
        var groups = user.FindAll(options.GroupClaim).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
        return new RagPrincipal(SubjectKind.EntraUser, subject, user.FindFirst("name")?.Value, null, client, CredentialKind.AccessToken, null,
            McpAuthentication.DelegatedPermissions(user), new MembershipFacts(new HashSet<Guid>(), groups, !overage), version);
    }

    /// <summary><c>oid</c> when present, else <c>sub</c> (identity §3).</summary>
    public static string SubjectOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirst("oid")?.Value ?? user.FindFirst("sub")?.Value ?? "-";
    }

    private static Task RefuseAsync(HttpContext context, int status, string code, string detail) =>
        Results.Problem(statusCode: status, title: "The request could not be completed", detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
}

/// <summary>
/// <c>Mcp:CallsPerMinutePerUser</c> (tools design §7.6) per client and subject and minute, in process (as the chat limiter;
/// the shared <c>IRateLimitStore</c> on Redis arrives with the tool hub's limits). <see cref="TryCount"/> counts a
/// <c>tools/call</c>, and the first call over the limit gets the <c>isError</c> result; <see cref="Exhausted"/> only looks,
/// so after that every request of the user is refused with 429 before its body is read, until the minute ends.
/// </summary>
public sealed class McpRateLimiter(IOptions<McpOptions> options, TimeProvider time)
{
    private const int MaxTracked = 100_000;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, Counter> _windows = new(StringComparer.Ordinal);

    /// <summary>The seconds until the window ends when <paramref name="who"/> has gone over the limit in it, else null.</summary>
    public int? Exhausted(RagPrincipal who)
    {
        ArgumentNullException.ThrowIfNull(who);
        var limit = options.Value.CallsPerMinutePerUser;
        if (limit <= 0 || !_windows.TryGetValue(Key(who), out var counter))
        {
            return null;
        }

        var now = time.GetUtcNow();
        lock (counter)
        {
            return now - counter.Start < Window && counter.Count > limit ? RetryAfter(counter, now) : null;
        }
    }

    /// <summary>Counts one call; the seconds until the window ends when it is over the limit, else null.</summary>
    public int? TryCount(RagPrincipal who)
    {
        ArgumentNullException.ThrowIfNull(who);
        var limit = options.Value.CallsPerMinutePerUser;
        if (limit <= 0)
        {
            return null;
        }

        if (_windows.Count >= MaxTracked)
        {
            _windows.Clear();
        }

        var now = time.GetUtcNow();
        var counter = _windows.GetOrAdd(Key(who), _ => new Counter { Start = now });
        lock (counter)
        {
            if (now - counter.Start >= Window)
            {
                counter.Start = now;
                counter.Count = 0;
            }

            return ++counter.Count > limit ? RetryAfter(counter, now) : null;
        }
    }

    private static string Key(RagPrincipal who) => $"{who.Client.Id:N}|{who.SubjectId}";

    private static int RetryAfter(Counter counter, DateTimeOffset now) => Math.Max(1, (int)Math.Ceiling((counter.Start + Window - now).TotalSeconds));

    private sealed class Counter
    {
        public DateTimeOffset Start;
        public int Count;
    }
}
