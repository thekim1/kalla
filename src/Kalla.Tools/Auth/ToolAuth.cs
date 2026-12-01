using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Security;

namespace Kalla.Tools.Auth;

/// <summary>The headers a request to a tool server carries, and when they stop being valid (tools design §4.6).</summary>
public sealed record ToolAuth(IReadOnlyDictionary<string, string> Headers, DateTimeOffset? ExpiresAt);

/// <summary>
/// Resolves a tool server's credentials for each HTTP request (tools design §4.6). P2 has <c>client-credentials</c>
/// only; the call context that on-behalf-of needs comes with it in P3.
/// </summary>
public interface IToolCredentialResolver
{
    /// <summary>Throws <see cref="ToolAuthException"/> when there is none; the caller then sends nothing.</summary>
    ValueTask<ToolAuth> ResolveAsync(ToolServerEntry server, CancellationToken cancellationToken);

    /// <summary>The server refused the credential (401): forget what was cached for it.</summary>
    void Refused(ToolServerEntry server);
}

/// <summary><c>client-credentials</c>: a bearer token of the tool identity for the server's <c>AuthSettings.scope</c>.</summary>
public sealed class ClientCredentialsResolver(ClientCredentialsTokenClient tokens) : IToolCredentialResolver
{
    public async ValueTask<ToolAuth> ResolveAsync(ToolServerEntry server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (server.AuthMode != ToolServerAuthModes.ClientCredentials)
        {
            throw new ToolAuthException(ToolAuthException.CredentialUnavailable, $"Auth mode '{server.AuthMode}' is not supported.");
        }

        var token = await tokens.GetTokenAsync(server.AuthScope, cancellationToken);
        return new ToolAuth(new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }, null);
    }

    public void Refused(ToolServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        tokens.Invalidate(server.AuthScope);
    }
}

/// <summary>
/// Event 5013 (tools design §9.3), aggregated: the first refusal of a (server, reason) is logged at once, later ones in
/// the same minute are counted and logged with the next one after the minute (or at the next flush).
/// </summary>
public sealed class ToolRefusals(ILoggerFactory loggers, TimeProvider time)
{
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string Tls = "tls";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);
    private readonly ConcurrentDictionary<(Guid Server, string Reason), Bucket> _buckets = new();

    public void Record(Guid serverId, string reason, HttpStatusCode? status)
    {
        var now = time.GetUtcNow();
        var bucket = _buckets.GetOrAdd((serverId, reason), _ => new Bucket());
        int count;
        lock (bucket)
        {
            bucket.Pending++;
            if (bucket.LastLogged is { } last && now - last < Window)
            {
                return;
            }

            count = bucket.Pending;
            bucket.Pending = 0;
            bucket.LastLogged = now;
        }

        SecurityEvents.ToolUpstreamRefused(_security, serverId, reason, status is null ? null : (int)status, count);
    }

    private sealed class Bucket
    {
        public int Pending { get; set; }

        public DateTimeOffset? LastLogged { get; set; }
    }
}

/// <summary>
/// The credential on every request to a tool server (tools design §4.2, §4.6), so a pooled client picks up a refreshed
/// token. Fail closed: when no credential can be resolved, or the server is disabled after a token failure, the request
/// is never sent (event 5013, the server disabled in memory for the circuit's period). A redirect is an error, never
/// followed; a 401 or 403 answer is event 5013 (and a 401 drops the cached token).
/// </summary>
public sealed class ToolAuthHandler(ToolServerEntry server, IToolCredentialResolver resolver, ToolRefusals refusals, ToolDisableList disabled, TimeProvider time)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (disabled.IsServerDisabled(server.Id, time.GetUtcNow()))
        {
            throw new ToolAuthException(ToolAuthException.TokenFailed, "The tool server is disabled after a token failure.");
        }

        ToolAuth auth;
        try
        {
            auth = await resolver.ResolveAsync(server, cancellationToken);
        }
        catch (ToolAuthException e)
        {
            refusals.Record(server.Id, e.Code, null);
            disabled.DisableServer(server.Id, time.GetUtcNow() + ToolDisableList.ServerDisablePeriod);
            throw;
        }

        foreach (var (name, value) in auth.Headers)
        {
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value);
        }

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            refusals.Record(server.Id, ToolRefusals.Tls, null);
            throw;
        }

        var status = (int)response.StatusCode;
        if (status is >= 300 and < 400)
        {
            response.Dispose();
            throw new ToolConnectionException(ToolConnectionException.RedirectRefused, $"The tool server answered {status}; redirects are not followed.");
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            resolver.Refused(server);
            refusals.Record(server.Id, ToolRefusals.Unauthorized, response.StatusCode);
        }
        else if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            refusals.Record(server.Id, ToolRefusals.Forbidden, response.StatusCode);
        }

        return response;
    }
}
